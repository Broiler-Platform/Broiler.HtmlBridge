# JSEAL — the JavaScript Engine Abstraction Layer

JSEAL is the seam between the HTML bridge and a JavaScript engine. The bridge binds a document
against JSEAL's contracts; a **provider** implements those contracts over one engine; and which
provider serves a page is a registration, not a compile-time fact about the bridge.

This document says what the contracts are, why they have the shape they do, how to add an engine, and
— the part most worth reading before planning work — exactly how much of the bridge has actually
moved and what is still in the way.

## The problem it exists to solve

The browser already had an engine abstraction before this one: `IScriptEngine`, in
`src/Broiler.HtmlBridge.Scripting`. It is a good interface and it is at the wrong altitude.

`IScriptEngine` abstracts *running a list of scripts*. That is enough for the document-free entry
points. It is not enough for a page: when this was written, the engine reappeared in the signature
the moment a document was involved.

| Where | What leaked |
|---|---|
| `IDomBridgeRuntime`, in `Broiler.HtmlBridge.Core` | `Attach(JSContext, …)` — the "engine-neutral" core assembly took a Broiler.JS type |
| `InteractiveSession` | `internal InteractiveSession(JSContext …)` — the only session type could not be built from outside Broiler.JS |
| `src/Broiler.HtmlBridge.Dom` | 891 `Broiler.JavaScript` references across 250 files — the DOM named Broiler.JS's object types directly |

So a host could choose whichever `IScriptEngine` it liked, and a page still ran on Broiler.JS, which
was in every host's closure. An application that has it there and is compiled by Native AOT does not
start.

**A realm is the right altitude.** A realm is what a document has. JSEAL's central type is therefore
`IJsRealm`, and `Attach` takes one. None of the three rows is left: see
[where the migration stands](#where-the-migration-actually-stands).

## Layering

```
        ┌─────────────────────────────┐   ┌─────────────────────────────┐
        │ Broiler.HtmlBridge          │   │ Broiler.HtmlBridge          │   a host takes ONE of them
        │   .Scripting                │   │   .Scripting.Vm             │   (or both): each names its
        │ ScriptEngine, ContextPage,  │   │ VmScriptEngine              │   provider, and makes the
        │ BridgeModuleContext         │   │                             │   realms of its pages
        └──────────────┬──────────────┘   └──────────────┬──────────────┘
                       └────────────────┬────────────────┘
                    ┌───────────────────▼─────────────────────┐
                    │  Broiler.HtmlBridge.Scripting.Core       │   the page pipeline, and a
                    │    PageScriptEngine, InteractiveSession  │   page driven by nothing but
                    │    ContractPage, RealmModules            │   the contract
                    └───────────────────┬─────────────────────┘
                                        │
                    ┌───────────────────▼─────────────────────┐
                    │  Broiler.HtmlBridge.Dom                  │   the DOM bindings —
                    │    DomBridge + ~130 feature bindings     │   the "base component"
                    └───────────────────┬─────────────────────┘
                                        │  binds the document against
                    ┌───────────────────▼─────────────────────┐
                    │  Broiler.JSeal (package)       ◄─ JSEAL  │   ZERO ProjectReferences
                    │    JsValue JsCall IJsRealm              │
                    │    JsCapabilities JsEngineRegistry      │
                    └───────────────────┬─────────────────────┘
                                        │  implemented by
              ┌─────────────────────────┴─────────────────────────┐
              │                                                   │
  ┌───────────▼──────────────┐                    ┌───────────────▼──────────────┐
  │ Broiler.JSeal.BroilerJs  │                    │ Broiler.JSeal.Vm             │
  │   over Broiler.JavaScript│                    │   over Broiler.VM's profile  │
  │   Scripting brings it    │                    │   Scripting.Vm brings it     │
  └──────────────────────────┘                    └──────────────────────────────┘
```

**`Broiler.JSeal` has no `ProjectReference` and no `PackageReference`, and that is the
whole neutrality claim.** Everywhere else in this repository engine neutrality is asserted by
grepping for a namespace. In JSEAL it is asserted by the compiler: an assembly that references
nothing cannot name a `Broiler.JavaScript` type, a `Broiler.VM` type, or anything either drags in.
Adding a reference is a diff a reviewer sees. The contracts and both reference providers live in the
[Broiler.JSeal](https://github.com/Broiler-Platform/Broiler.JSeal) repository and arrive here as
NuGet packages, so enforcing that claim is that repository's job;
`scripts/check-engine-neutrality.sh` counts coupling in the projects under `src/` and cannot
see inside a package.

The corollary is that JSEAL cannot reach `Broiler.HtmlBridge.Core` either — no `ContentSecurityPolicy`,
no `MicroTaskQueue`, no `RenderLogger`. That costs less than it looks: what JSEAL needs from those is
a *capability*, not a dependency.

## The value model

`JsValue` is a `readonly struct` of three fields — a kind, a `double`, and an `object?` reference.
24 bytes.

**Why not an interface hierarchy.** The obvious design is `IJsValue` with `IJsObject`/`IJsFunction`
beneath it, implemented by provider types deriving from the engine's own. For objects that is exactly
what happens. It cannot work for primitives: Broiler.JS's `JSNumber` is `sealed`, so a provider cannot
derive from it, and an interface would force a carrier allocation per number on a path that already
runs per property read.

**Why this layout in particular.** Tag + double + reference is what Broiler.VM's own `JsValue`
(`src/Broiler.VM.Profile.JavaScript/JsValue.cs:83` in that repository, `internal readonly
struct`) chose, for the reason it records: the collector is the CLR's, so a value that must sometimes
hold a managed reference cannot be a NaN-boxed word. Matching it means the Broiler.VM provider
re-tags rather than converts.

**`Missing` is kind zero.** Broiler.JS's `Arguments` indexer returns a CLR `null` — not `undefined` —
past the end, and the bridge's argument reads (598 on 2026-09-08) depend on telling those apart
before coercing:
`scrollTo()` and `scrollTo(undefined)` are different calls. Broiler.VM's `JsType.Empty` is zero for
the same reason.

**The reference is the engine's own value, not a wrapper.** Under the Broiler.JS provider an object
handle carries the `JSObject` the engine already has. That is what keeps wrapper identity working:
`el === el`, and the seven `ConditionalWeakTable<object, …>` the bridge keys on
`JsValue.ObjectIdentity`, one of them `JsObjectRegistry`'s reverse map, all keep asking the question
they always asked. A provider whose engine hands out pointers or stack slots is expected to
canonicalise handles itself.

**`==` is `===`; `Equals` is reflexive.** The two deliberately differ on NaN alone — the same split
`System.Double` makes, and for the same reason: the bridge stores JS values in `List<>`s (event
listeners, collection contents) and the BCL reaches `Equals`/`GetHashCode` when it searches them, so a
value that is not equal to itself could not be found in the collection it was put into.

**`JsValue.ToString()` never enters the engine.** This is not a small point. On Broiler.JS,
`JSValue.ToString()` on an object *runs the object's JavaScript `toString`* — so what reads like a
debug rendering is the observable ECMAScript coercion, and can execute page script, throw, or
re-enter the realm. The bridge has 343 such calls. JSEAL's renders `[object]` and the real coercion is
`IJsValues.ToJsString`, which is honest about entering the engine.

**`AsBoolean` decides every kind but BigInt, and `IJsValues.ToBoolean` is the member for that one.**
The handle's switch sends every kind above `String` to `true`, which is right for a symbol and for
every object and wrong for `0n`: `JsValueKind.BigInt` is 7 and `Object` is 8, so "every object is
truthy" never covered it. A BigInt handle is an opaque provider reference, so the contract assembly
has nothing to test. `ToBoolean` sits beside `ToJsString` and `ToNumber` for a different reason from
theirs — it runs no script, and is there because only a provider may look inside the value. Under
Broiler.JS a BigInt-kind handle may also carry that engine's decimal (`0m`), and the provider asks the
engine about both. Broiler.VM's profile has no BigInt at all, so its provider answers from the handle
and refuses a BigInt handle as foreign. The same opacity is why `==` compares two BigInt handles by
reference rather than by value: BigInt is the one kind for which "`==` is `===`" above does not hold.

## The realm

`IJsRealm` aggregates seven narrow contracts, the way `IScriptEngine` was split in this repository's
Phase 8. Every binding depends on the aggregate, so nothing at a call site gets longer; the split is
for the provider implementing them one at a time, and for the reviewer asking what an engine must be
able to do.

| Contract | What it covers |
|---|---|
| `IJsValues` | creating objects, arrays, methods, constructors, exotics; the two coercions that can run user code, and `ToBoolean`, which runs none but is the only truthiness test a BigInt can be given |
| `IJsMembers` | `DefineValue` / `DefineAccessor` / `DefineIndex`, reads and writes, own keys, prototype link |
| `IJsCalls` | `Invoke`, `Construct`, and raising an `Error` or a `DOMException` from host code |
| `IJsJobs` | the microtask queue, and promises the host can settle |
| `IJsSource` | evaluating **host** script, the page's **classic** scripts and **dynamic** source (`eval`, `new Function`) — separately, because the page's policy exempts the first and governs the other two by different directives |
| `IJsClone` | structured clone: `Clone` in one realm, and `Detach`/`Adopt` across two |
| `IJsExotic` | host-completed property lookup, for the six DOM objects whose members are not a fixed list |

Four shapes in there are load-bearing.

**The realm is on the call, not ambient.** `JsCall` carries its `IJsRealm`. A
`[ThreadStatic] Js.Current` would read better at every one of the ~900 callback sites and would be
wrong here: three threads run one page's JavaScript. `ScriptEngine` installs a synchronization context
before building a document's realm precisely because promise and generator continuations were resuming
on the thread pool; `BrowserEventLoop`'s queues are all `ConcurrentDictionary` for the same reason;
a Worker builds a second realm on a thread of its own. An ambient realm turns each of those into a null
reference at run time that no compiler can see — in code being migrated file by file, which is where a
missing realm is exactly the mistake a reviewer cannot spot.

*This hazard does not go away underneath.* Broiler.JS resolves realm intrinsics from a thread-static:
`new JSObject()` reads the current context's `Object.prototype`, and with no context current it mints
an object with a null prototype and **no error**. The provider pays for that with a scope on every
entry point, so the contract does not have to expose it.

**`NewMethod` and `NewConstructor` are different methods.** WebIDL says only interface objects are
constructors: `el.setAttribute.prototype` is `undefined` and `new el.setAttribute()` throws. On
Broiler.JS that is one boolean — `createPrototype: false` — which also makes the function
non-constructable, because `JSConstructorOperations.IsConstructor` tests
`prototype != null || IsConstructable`. The same boolean is a load-bearing memory fix: an element
wrapper's members were each minting an unreachable prototype object plus its `constructor`
back-reference, and dropping them was the difference between a WPT test fitting the memory budget and
being aborted. Only the interface objects a page may legitimately `new` therefore use
`NewConstructor`, and as of 2026-09-21 that is what the tree does: ten sites, for `CSSStyleSheet`,
`FormData`, `Headers`, `MediaSource`, `MessageChannel`, `Notification`, `PerformanceObserver`,
`Request`, `Response` and `Worker`. It was 104 sites over 71 names until then, most of them ordinary
operations — every member of the document, of a `Headers`/`FormData`/`Response` object, and a dozen
stubs. `tests/OperationsAreNotConstructorsTests.cs` pins the distinction from the page's side.

**Ordinary properties beat exotic handlers.** `IJsExotic` is consulted only when the object's own
property storage found nothing. This is what WebIDL's named-property semantics require and what all
six existing subclasses do — each calls the base lookup first. Getting it backwards is silently wrong
rather than loudly wrong: a collection that happens to contain an element named `item` would start
shadowing its own `item()` method.

**A message crossing to a Worker is cloned twice, and the contract says which realm does which.**
`IJsClone` is three operations because a browser does three different things. Same-document messaging
(`window.postMessage`, a `MessagePort`) clones once, in one realm, and delivers the copy: `Clone`. A
message crossing to a Worker is cloned on the *sending* thread into a graph no script can reach
(`Detach`, which answers a `JsDetachedValue`), and again on the *receiving* thread into the receiving
realm (`Adopt`). Cloning once and handing the result over would put one realm's object graph in
another thread's hands; cloning once on the receiver, from the sender's live value, is worse, because
the sending script keeps running and can mutate that graph while the receiver walks it.

`JsDetachedValue` is a third kind of thing on purpose, and it is what the earlier attempts at this
were missing. A `JsValue` handle is only meaningful to the realm that minted it, and a clone's result
may be a *primitive*, for which a handle carries no engine instance at all — so a worker's inbox
cannot be a queue of handles. The carrier belongs to no realm, carries the engine that made it so
`Adopt` can refuse a graph from another engine, and exposes nothing: `Providers.JsProviderClone` is
the only way in or out, the way `Providers.JsProviderValue` is for a handle.

Putting the clone *on the realm* rather than in a free function taking two realms is the load-bearing
part. Broiler.JS's `structuredClone` mints its objects against the current context, which is
thread-static; a clone taken between two JSEAL calls would mint into whichever realm the thread last
touched — silently, and on exactly the path where the two realms are supposed to stop touching. A
provider enters its realm for the duration of a contract call, so making the clone a contract call is
what brings it inside that bracket.

The transfer list is split the same way it is owned. `ClassifyTransferable` answers in the
specification's vocabulary — is this a transferable object, and is it already detached — so the host
can walk the list itself and classify only what it does not recognise. That matters because a
`MessagePort` is transferable and is a thing the *bridge* owns; no engine knows what one is. Building
the `{ transfer: [...] }` options the clone actually reads stays in the provider, because that is the
clone's own signature.

**Source is split by the Content-Security-Policy decision that governs it, not by who wrote it.**
`IJsSource` has three members. `EvaluateHostScript` runs JavaScript the bridge authors — two
embedded `.js` assets totalling 1,891 lines, plus in-source evaluations that install polyfills,
probe for a global, or re-link a prototype. That source ships with this repository and is not
subject to the page's policy. `EvaluateClassicScript` runs a classic script the page carries — a
script element another script inserted, a sub-document's scripts, an event-handler attribute's
wrapper, a worker's top-level script and each `importScripts` body — and expects its caller to have
taken the `script-src` decision already (`script-src-attr`, for a handler), which every caller but
the worker path does today. `VmScriptEngine` runs the top-level document's own scripts with it, too;
`ScriptEngine` evaluates them on the context it built.
`EvaluateDynamicSource` is what `eval` and `new Function` ask for on the page's behalf;
`'unsafe-eval'` governs it, through `JsCapabilities.GuestEval`, and it is exactly what a CSP may
forbid. Nothing in the bridge calls it, though: the page's own `eval`, `new Function` and
`ShadowRealm.prototype.evaluate` never reach a host member, and each provider refuses them inside a
realm built without `GuestEval`. A dedicated worker's realm is
built with the constructing page realm's `GuestEval` decision, so what `'unsafe-eval'` refuses the page
it refuses the worker. `ScriptEngine`'s document-free
`Execute(scripts)` and `ExecuteDetailed(scripts)` build no bridge, so they adopt the context they build
themselves, through the same `ContextAdoption.Adopt` and the same policy mapping, from the policy a host
sets on `ScriptEngine.Csp`; a script there, and work it leaves to run after the call returns, meets the
same refusal: neither entry point disposes that realm, and disposing the context does not unsubscribe the
refusal, so it stays on the context for as long as anything can still run there. Work a document's script
leaves to run after the document's bridge is torn down is not guaranteed the refusal. A dynamic
`import()` is none of the three members: modules have a contract of their own (see
[capabilities](#capabilities)). Whichever engine loads them, `ModuleSourceReader` reads each under the
policy of the document that asks for it, with `AllowsExternalScript` (`script-src-elem`, then
`script-src`, then `default-src`). On Broiler.JS a page without module roots runs in a plain context,
where `import()` rejects. `BridgeModuleContext` reads only what it compiles itself, so a page there loads
no module as text (`with { type: 'text' }`), and none into a `ShadowRealm`: neither says which document
asks, and a cross-site frame got the page's modules, fetched with the page's cookies. Separating the members is what
lets an engine declare each on its own: `HostScriptSource` can be met by compiling the bridge's own
JavaScript when the engine is built, `ClassicScriptSource` needs a compiler over text nobody saw
then, and `GuestEval` is a permission a realm may be built without.

## Capabilities

`JsCapabilities` is declared, not discovered. The Broiler.JS side still *discovers* one — `EngineModuleSupport`
runs a real ES module and checks the binding, on a worker thread behind a five-second timeout, because
on an engine without the fix the probe **hangs** rather than failing. That is what discovery costs when
a contract could have said so.

A realm's capabilities may be **narrower** than its provider's but never wider: a page whose CSP forbids
evaluation gets a realm without `GuestEval` from an engine that has it.

Three capabilities are more than a member of `IJsRealm`:

* **`WorkerRealms`**: "a second realm can be created on another thread" is `IJsEngineProvider.CreateRealm`,
  and "values moved between the two by structured clone" is `IJsClone`.
* **`Modules` and `DynamicImport`** are `IJsModules`, which a realm implements that has them: a module map
  that the host opens, and for which it says what a specifier names and hands over the source
  (`IJsModuleHost`). `RealmModules` is the bridge's, and it gives each document modules of its own in the one
  map a page and its frames share. The realm makes an empty `import.meta`, so a module's first line puts its
  address there; a function of it that a cyclic importer calls before that finds none. Broiler.VM's provider has the
  contract. Broiler.JS's has none to offer
  in public, so `BridgeModuleContext` derives from that engine's own module context instead, in
  `Broiler.HtmlBridge.Scripting`.
* **`JobContexts`**: the realm asks the host whose a promise job is as it is registered, and has the host run it
  as that one's (`JsRealmOptions.JobContexts`). `WindowJobContexts` answers with the window whose script is running.
  Broiler.JS's provider does not ask; there, `ContextEngine` makes the window's queue the synchronization context that the
  engine posts the job to.

One flag decides whether an engine can host a DOM at all:

> **`ReentrantHostCalls`** — a host function may call back into JavaScript while the engine is inside a
> host call. An event listener, a promise reaction and a `toString` coercion are all exactly that. An
> engine without it can run a page's script; it cannot dispatch a `click`.

## Choosing an engine

**A host chooses by constructing the engine it wants**: `ScriptEngine`, on Broiler.JS, from
`Broiler.HtmlBridge.Scripting`, or `VmScriptEngine`, on Broiler.VM, from `Broiler.HtmlBridge.Scripting.Vm`.
Neither assembly has anything of the other engine in its closure, so the one that a host leaves out is not
in the application, and `EngineClosureTests` holds that.

`JsEngineRegistry` is the process-wide registry the providers are in, keyed by name. It does not choose a page's
engine. It is how each of the two finds its provider, and how a worker gets a realm of the engine its page is on.

**What is a build-time decision, and should be:** whether an engine's assemblies are *linked at
all*. That is a `PackageReference` under a configuration condition, which is what keeps `Debug`
free of Broiler.VM and `Debug-VM` free of Broiler.JS, and keeps meaningful the duplicate-assembly pass
Broiler.Browser runs over its own graph (`scripts/check-component-graph.sh`, in that repository).

Two things want more than one engine in a process, and a `#if` cannot give either: a conformance suite
that runs the same assertions against every registered provider, and a bisect asking whether a page
renders differently on the other engine — a question about a *run*, not a *build*.

## Adding an engine

1. A new provider project referencing the `Broiler.JSeal` contracts package and the engine. The two
   reference providers live in the Broiler.JSeal repository beside the contracts, which is where a
   third one belongs; a host is free to keep its own elsewhere.
2. `IJsRealm` over the engine's realm. Split it by capability, one file per contract — the Broiler.JS
   provider does, and the shape is worth copying.
3. `IJsEngineProvider` with a stable lower-case hyphenated `Name`, an honest `Capabilities`, and a
   `[ModuleInitializer]` that registers it.
4. Optionally `IJsRealmAdoption`, if the engine's realms can be host-constructed and then wrapped.
5. If the provider lives in this repository, under `src/`, add it to `eng/jseal-budget.json` — a
   provider is the one kind of project whose engine references are *supposed* to be high. A provider
   that ships as a package is outside what `scripts/check-engine-neutrality.sh` can see at all.
6. Run the conformance suite. It is data-driven over `JsEngineRegistry.All`, so a new provider adds no
   test code.

The trap to know about before starting: **the provider is where ambient engine state is paid for.**
Broiler.JS's is the thread-static current context described above. A provider that skipped it would
work in every test that happened to run right after an evaluation.

The second half of that trap is the reverse mistake, and this repository made it: a provider must not
install its *own* scheduling over a host's. `BroilerJsRealm` makes its job pump the thread's
synchronization context while a contract call runs, which is right for a realm it built — the
`JSContext` was constructed with that pump and `DrainJobs` empties it — and wrong for one it merely
adopted, because the host built that context with its own scheduling and drains that queue. Installing
the pump over an adopted context diverted every promise reaction created inside a JSEAL call into a
queue nothing in the process emptied: no error, no reaction, no way to see it from the outside. An
adopted realm now leaves the thread's context alone.

## Where the migration actually stands

`eng/jseal-budget.json` is the ratchet. Per project it records engine references, engine project
references, and `.Eval(` sites (`guestEvalSites`, whatever they run);
`scripts/check-engine-neutrality.sh` fails when a count *rises* — for a provider, only its engine
project references — and reports when one *falls* so the budget is lowered in the same commit. A CI
job runs it. This is what lets the remaining files migrate incrementally instead of in one
cliff-edge merge, and what stops in-flight feature work re-adding coupling behind the migration's
back.

**Core and Dom are at 0.** `Broiler.HtmlBridge.Dom`'s engine references have gone from **891 to 0** and its
eval sites from 55 to 0, and Core lost its last one when `Attach` took an `IJsRealm`. What names Broiler.JS is
`Broiler.HtmlBridge.Scripting`, whose job that is.

What an engine does for the bridge beyond the realm is `IPageEngine`, in Dom's `Runtime`, and each side
implements it once:

| `IPageEngine` | Broiler.JS: `ContextEngine` | Broiler.VM, and any engine with the contracts: `ContractPage` |
|---|---|---|
| `AsJobQueue` | a window's queue as the synchronization context that the engine posts promise jobs to | none: the realm asks (`JobContexts`) |
| `TryOfferToRunningScript` | the running context's own job queue | `IJsJobs.EnqueueJob`, while the realm is entered |
| `EnterBridgeScript` | the code cache that the process's documents share | nothing: the provider keeps what it compiles of host script |
| `Modules` | `BridgeModuleContext`, for a page with module roots | `RealmModules`, for every page |

**What a second engine needs from a host that the first did by itself**, each found by running the suite on it:

* **Promise jobs.** Broiler.JS runs them as its outermost execution ends. JSEAL leaves them to the host
  (`DrainJobs`), so the bridge has HTML's microtask checkpoint where a callback has returned and no script is
  running (`DomBridgeUtils.RunJobsAfterCallback`), and the page's microtask queue drains the realm's with its own
  (`IEngineJobQueue`).
* **The thread.** Broiler.VM runs script on a thread of the realm's while the host's waits. Nothing that a
  callback needs may be in a thread-static. What has to go with a task is in an `AsyncLocal` (`TaskClock`).
* **Whose an `import()` is.** Broiler.JS asks the bridge, which knows whose window is current. A realm with the module
  contract gives the label of the script that calls it, and resolves a specifier once for a label. So the bridge puts the
  document into the label of every script it evaluates for one (`IPageModules.LabelScript`), and refuses a label without.
  The text that `eval` runs as a listener or a reaction is in no script of its own, and the realm takes it for the running
  one's. The bridge therefore calls the callbacks of a window from a script of that window's while another is running
  (`IPageModules.RunCallback`). Where none is, such text is nobody's, and imports nothing.
* **What it evaluates stays.** A realm of Broiler.VM keeps every script for as long as it lives, and takes some tenths of a
  millisecond over each. What the bridge needs more than once it evaluates once, and calls the function that answers:
  one for all the handlers with the same text, for one.
* **An end.** Broiler.VM gives each task so many instructions, and one that spends them ends the realm. The page
  stays as it was, without its scripts (`PageRealm.HasEnded`, `InteractiveSession.ScriptsStopped`), and a worker reports
  an `error`.
* **What a constructor returns** stays as it is, and a host's has to have its interface's prototype put into it
  (`JsMembers.NewInterface`). Broiler.JS does that to whatever a constructor returns.
* **The order of questions.** Broiler.JS asks an exotic object for its length before every read. Broiler.VM asks for
  what it needs, and a write to a name that the object has of its own is not offered.

**Two contract gaps this document recorded are closed, and both were closed by adding to JSEAL rather
than by working around it in the bridge.**

`IJsExoticDelete` is the deletion half of a host-completed lookup. `Storage` was the only one of the
six lookup-completing objects whose behaviour includes taking something away, and converting it
without a delete hook would have left the ordinary property deleted and the item still in the store —
a wrong answer rather than a missing feature, which is why it was reported rather than worked around.
It is a second interface rather than a sixth member of `IJsExotic` because the two providers do
different things about it: Broiler.JS overrides a virtual its exotic object already overrides the
neighbours of and pays nothing, and Broiler.VM had no delete hook on its host-object surface then, and
put a deleting handler behind the realm's own `Proxy`. A proxy costs a trap lookup on every
operation, so the declaration has to be askable at mint time — otherwise every live collection's
indexed reads would have paid for a feature only `Storage` uses.

`IJsValues.NewArrayBuffer` and `IJsValues.TryGetArrayBufferBytes` are the binary-data members, and
`JsCapabilities.BinaryData` is the capability. `BlobBinding` specified them: three operations, not
one — mint, test, read — because `new Blob([buf])` has to tell a buffer from an object it must
stringify and no JS-visible property answers that. The test and the read landed as one member because
they are one question to an engine: a brand check is what produces the bytes.

**Both were served without a Broiler.VM change, by the same move.** The provider reaches an intrinsic
the guest already has — `Proxy` and `Reflect.deleteProperty` for the one, `ArrayBuffer`, `Uint8Array`
and `ArrayBuffer.prototype`'s own `byteLength` getter for the other — captured at realm creation for
the reason `Promise` is captured there, because every one of them is a writable global or a writable
prototype member. That is now three times this route has answered a gap that looked like it needed a
new host-surface member.

**One gap was worked around in the bridge.** `IJsMembers` has no indexed delete, so a list of rules that gets
shorter drops its last indices with the realm's own `Reflect.deleteProperty` (`ProxyBuiltIns.DeleteIndex`).

**What used to be listed here as "the one real cost of the value design" was a mistake, and it is
worth recording rather than quietly dropping.** Six doc comments, the table this section used to carry and the budget file all
said a `ConditionalWeakTable` could not be keyed from a handle, because such a table needs a
reference key and `JsValue` is a struct. The struct was never the key: the reference it *carries* is,
and a provider is already required to make that canonical per guest object because handle equality is
defined by it. `JsValue.ObjectIdentity` says so out loud, neither provider needed a line of change to
satisfy it, and five of the bridge's per-object tables crossed on it without changing an answer. One
of the six comments had already cost something real — `NavigatorSurfacesBinding` dropped weakness on
that reasoning and leaked an entry per `permissions.query()` for the life of a document.

The belief survived four attempts to act on it. What broke it was asking what the *provider* promises
rather than what the *struct* can be.

**Another gap is half closed.** `IJsExotic` routes an integer-index key to the indexed hooks and
gives a handler no way to declare that it has no indexed properties at all. `Storage` has named
property getters and setters and no indexed ones, so `localStorage[8]` is a name — and both engines
treat it as an index. `WebStorageTests.ADigitOnlyKeyIsANamedPropertyLikeAnyOther` carries the case,
skipped, with the contract named rather than the module. The indexed *write* hook it also lacked is
`IJsExoticIndexedSet`, added for `HTMLOptionsCollection` and `HTMLSelectElement`, whose indexed
setters replace, append or remove an option: Broiler.JS asks it before its ordinary assignment, and
Broiler.VM puts it behind a `Proxy`, as a `set` trap.

**The conformance suite has earned its place three times, and it is what both contract additions were
measured against.** Every one of its tests is a theory over every registered provider and none of them
names an engine type, so a contract member is not landed until both providers answer it identically —
which is how the delete hook's index-versus-name filter and the binary members' `SharedArrayBuffer`
exclusion were found, both being cases where one engine would have disagreed with the other in
silence. It found `JsCall.NewTarget` always
reporting `Missing` inside a host constructor; an exotic object's supported names being filtered out
of `Object.keys` and object spread, so `Object.keys(form.elements)` saw no named controls; and
`DefineIndex` not growing an Array's length, which made an index written through the contract
invisible to every array generic. A fourth defect — an adopted realm installing its own job pump as
the thread's synchronization context, stranding the host's promise reactions — was caught by the
contract's own remarks during the worker migration. All four are fixed, and all four would have
reached a page.

## Broiler.VM: the second engine

There is a `Broiler.JSeal.Vm`, it declares `JsCapabilities.Document`, and `VmScriptEngine` runs whole pages on it,
as machine code where the process can. **This section
twice said that was impossible, and was twice wrong in the same shape** — a true statement about one
mechanism, read as a statement about every mechanism. Both are kept below rather than deleted,
because the shape is available to anyone reasoning about a second engine from its contracts rather
than from a probe, and the second one survived a whole section written to correct the first.

**The argument that was wrong.** A DOM accessor returns an object; a Broiler.VM value capability
answers a `long` or a `VmOpaqueRef`; an opaque reference is by construction not dereferenceable;
therefore no registration any composition could make would deliver a DOM object to a guest. Every
step of that is true, and the conclusion does not follow. It assumes the object has to travel
through the **capability channel**, and it does not: a host object in Broiler.VM's JavaScript
profile is an ordinary object in the realm, its methods are ordinary native functions, and calling
one is the interpreter's own call path — the same one the standard library takes when
`Array.prototype.map` invokes the function it was handed. Nothing about it reaches the VM core, so
no core member has to be able to carry it.

**The reentrancy argument was wrong in a second way, and a probe settled it.** This section used to
say the VM core refuses a re-entrant call for the duration of a host frame. It does, but it refuses
on the *declaration*: the binding hands the descriptor's own mode to the runtime, which raises the
in-capability depth only for `NonReentrant`, and the source-level contract says the refusal applies
"where the capability declared `NonReentrant`". Nothing refused a re-entrant **value** capability;
nothing had ever declared one. A test in that repository now declares one and watches a nested call
complete, with a control that flips the declaration and gets the refusal back.

**What is true, and is the part worth carrying forward,** is that the wall is somewhere else than
this document said. A host callback re-entering *the instance that is executing* is refused by a
different gate that never reads the declaration, and lifting that gate is not a small change: the
VM's per-operation scope is not nestable and has no restore, its load mediator's fan-out bounds
reset for a nested operation and never restore, a nested meter bills its interval twice, and
cancellation does not reach the inner operation. The seam described below needs none of that,
because nothing nests.

### What Broiler.VM now provides

`Broiler.VM.Profile.JavaScript` publishes a host surface: a realm object an embedder holds, a value
type carrying a stable opaque identity per guest object, minting for objects, arrays, methods,
constructors and exotic objects, property definition including accessors, reads and writes, and a
call back into the guest. A composition supplies its embedder when it builds the profile
descriptor, and **registration is still the permission**: a realm reaches an embedder only where the
composition also registered an optional capability whose handler is never invoked, so a build that
linked an embedder has no host object in its realms unless the composition that ran it said so. The
decision record is `JSD-0024` in that repository; the programme around it is its hosting roadmap.

Three properties of that seam matter to a provider written against it. Every crossing charges a host
call and fuel proportional to what it carries, so an embedder cannot buy unmetered work. The realm
is valid only inside a step, on the guest's own thread, and refuses by name outside it. And an abort
— a spent allowance, a cancellation — reaching host code is latched: catching it clears nothing, and
the operation still ends the way the core was told it would. **A provider that wraps guest calls in
`catch (Exception)`, which is ordinary defensive style, cannot turn a spent allowance into a
completed page load.**

### The provider

`Broiler.JSeal.Vm` exists and **passes the conformance suite in full**. It registers
as `broiler-vm`, and `Broiler.HtmlBridge.Scripting.Vm` brings it. The `-VM` configurations of this
repository have that engine and no other.

**It declares every capability.** Why it can:

| Flag | Declared | Why |
|---|---|---|
| `HostScriptSource` | yes | Through the realm's own indirect `eval`, which is the only thing that evaluates *into* an existing realm rather than making a second one |
| `ClassicScriptSource` | yes | The same route, under a single-use permit that the one compile it authorises spends, so a realm built without `GuestEval` still runs the page's script elements |
| `GuestEval` | yes, unless the realm was built without it | A realm built with `AllowGuestEval: false` keeps host script and classic scripts and refuses the page's `eval` and `new Function` outside a host script, which the provider enforces by marking host script and arming a single-use permit per classic script |
| `ExoticObjects` | yes | The profile's exotic object consults ordinary storage first, which is the order WebIDL requires |
| `GlobalIsVariableScope` | yes | Measured, not assumed: a top-level `var` becomes an own property of the global |
| `ReentrantHostCalls` | yes | A host method calling a guest listener is the interpreter's own call path and meets no lifecycle gate |
| `Promises` | yes | The realm's own `Promise` is read off the global, an executor is minted with `NewMethod`, and `Construct` runs it — so the pair a host settles is the pair the language made |
| `WorkerRealms`, `StructuredClone` | yes | A realm of its own for each worker, on a thread of its own, and a clone that belongs to neither |
| `Modules`, `DynamicImport` | yes | The profile's module map asks the embedder what a specifier names and for the source, which is what `IJsModuleHost` answers |
| `JobContexts` | yes | The profile asks its embedder for a context as the guest registers a callback, and hands the job back with it |

**`JsCapabilities.Document` was missing one bit for long, and that was `Promises`.**

**The argument that kept it missing is the second instructive mistake in this section.** `NewPromise`
refused, and the reason it gave was that the only way to fake a settleable promise is to *evaluate* a
snippet capturing the resolvers — so a page whose Content-Security-Policy forbids evaluation would be
handed a `fetch` promise built out of the capability it had just refused. That objection is correct
about the route it names. It is not correct about the engine, because evaluation is not the only way
to reach a constructor: `GetProperty`, `NewMethod` and `Construct` are three ordinary crossings of
the host surface and none of them compiles a character. The profile's own hosting roadmap said as
much in the clause bounding what its promise stage would add — *"an embedder can already build one
out of `Construct`"* — and this repository did not read it.

`JsealConformanceTests.APromiseIsStillAvailableInARealmThatForbidsGuestEvaluation` is that claim
turned into an assertion: a realm built with `AllowGuestEval: false` refuses dynamic source and
still hands back a promise that settles. It runs against both engines.

**What declaring `Document` says** is that a host may build a document-bearing page in a realm this provider
made, and `VmScriptEngine` does. Scripts that come without a document go to the profile directly, interpreted and with a
cache of their own (`VmScriptEngine.ExecuteDetailed`); that is an older and separate integration.

### What writing it found

Six defects, each caught by a contract the provider had to satisfy rather than by review.

- **The step-jobs path did not open the host window.** A drain worked and a step did not, so a
  promise reaction reaching a host method was refused — and the refusal named the realm rather than
  the path that had failed to open it.
- **A turn took no artifact-load mediator**, so an embedder's own script met "this composition
  registered no artifact provider" in a composition that had registered one.
- **A host constructor was handed no receiver.** The profile's built-in constructors make and return
  their own object; an embedder describing an interface expects the language's behaviour, which is
  an object created from `new.target.prototype` and passed as `this`.
- **A member the realm installed reached the exotic handler as an assignment**, which made an
  embedder unable to install a member whose name its own handler claimed — an `item()` method on a
  collection containing something called `item` is the ordinary case, not a corner.
- **Property attributes did not travel**, so a non-enumerable member was enumerable.
- **Top-level declarations reached the global in the wrong order.** `GlobalDeclarationInstantiation`
  creates every function binding before every var binding, and the lowering emitted vars first — so
  a host recovering a frame's declarations by diffing the global's own names read them in an order
  no other engine produces.

The first five are the seam's; the last is the profile's lowering, and it is the one that would have
reached a page.

**The measurement that answers "is this working" has moved for the last time.**
It was never "the bridge no longer names Broiler.JS" — that is relocation. Then it was "how many DOM
operations are expressible without a host→guest re-entry and without a host capability returning an
object", and then "how much of a page loads on a realm that declares everything except `Promises`". What it is now
is **this repository's own suite**: in the `-VM` configurations it has no other engine, and every page in it is one on this
provider's realm. All of it passes there as it does on Broiler.JS, but for what is about one of the two alone.

**The upstream ask that is left.** One row remains genuinely blocked, and it is not about the DOM:
the VM's capability channel still cannot answer a guest with bytes, so a global the *guest* reaches
without an embedder — a shell-shaped `read` — can exist and refuse and nothing more. That row is
filed in that profile's amendment register and is unaffected by anything here.
