# Broiler.HtmlBridge

An embeddable HTML control for .NET: a live DOM, a running JavaScript realm, and the
host seam that lets an application drive both — the role WebView2 and `mshtml.dll` fill,
built out of Broiler's own engines rather than someone else's browser process.

This component is the part of Broiler that turns *parsed markup* into *a document that
behaves like one*. Broiler.DOM holds the tree, Broiler.CSS resolves style, Broiler.Layout
does the box model and Broiler.HTML paints. HtmlBridge is what makes
`document.getElementById('x').style.color = 'red'` reach all four and repaint — and what
lets a host reach in from the other side.

It was extracted from
[Broiler.Browser](https://github.com/Broiler-Platform/Broiler.Browser) in September 2026,
with its history, because everything here is about *hosting a document* and nothing is
about *being a browser*. The browser is now one embedder among the possible ones.

## Status

**Preview.** The bridge is real and heavily exercised — the same suite runs on either JavaScript
engine, with 6,050 passing tests at `Release`, on Broiler.JS, and 5,850 at `Release-VM`, on Broiler.VM
(20 skipped in each, both measured on 2027-01-02) — but the *named control surface* described in
[docs/html-control.md](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/docs/html-control.md) is not written yet. Today a host composes
`DomBridge`, `ScriptEngine` and a layout view itself, which is what
`Broiler.Browser.Core` does. That document is the plan for closing the gap, feature by
feature, against what WebView2 and MSHTML actually offer.

## The assemblies

| Assembly | What it is |
| --- | --- |
| `Broiler.HtmlBridge.Core` | Shared models with no engine in them: CSP, origins, the microtask queue, navigation requests, the render logger, fetch timing. |
| `Broiler.HtmlBridge.DomBridgeUtils` | The bridge's static helpers that need no bridge instance: tree, attribute, CSS, layout-geometry and serialization utilities. Sits *below* `Dom`. |
| `Broiler.HtmlBridge.Dom` | The DOM bridge itself: tree building, the 227 files of DOM/CSSOM/canvas/forms/frames/workers bindings, and the polyfills shipped as embedded JavaScript. |
| `Broiler.HtmlBridge.Scripting.Core` | `IScriptEngine`, the interactive session, and the pipeline that runs a page's scripts and modules. Names no engine. |
| `Broiler.HtmlBridge.Scripting` | `ScriptEngine`: pages on Broiler.JS. References `Broiler.JSeal.BroilerJs`. |
| `Broiler.HtmlBridge.Scripting.Vm` | `VmScriptEngine`: pages on Broiler.VM, as machine code where the process can run it. References `Broiler.JSeal.Vm`. |
| `Broiler.HtmlBridge.WebGL` | `WebGLCanvasContexts`: WebGL for the canvases of pages, on either engine. References `Broiler.Graphics.WebGL.JSeal`. Nothing else here knows of it. |

A host takes the engine it wants, and has nothing of the other in its closure:

```csharp
IScriptEngine engine = new ScriptEngine(bridges);      // Broiler.HtmlBridge.Scripting
IScriptEngine engine = new VmScriptEngine(bridges);    // Broiler.HtmlBridge.Scripting.Vm
```

An application that is compiled by Native AOT needs the second: one that has Broiler.JS in it does not start.
Broiler.VM also gives each of a page's tasks an end: a script that runs for ever stops the page's scripts
(`InteractiveSession.ScriptsStopped`), and the document stays.

What scripts draw on a `<canvas>` is not in the document that a session hands out. The document has a number for it
(`data-broiler-surface`), and the session has the surfaces under these numbers. Whoever draws the document needs both:

```csharp
string html = session.CurrentHtml();
container.CanvasSurfaces = session.CanvasSurfaces;     // Broiler.HTML's HtmlContainer; also a parameter of HtmlRender's methods
container.SetHtmlWithStyleSet(html);
```

So an animation leaves the document as it is (`RenderVersion` stays), and a host only paints again when a surface has another
`ContentVersion`. To draw a page after its session is closed, take `session.CopyCanvasPictures()` before that.

A window that shows the page as it runs sets `DomBridgeSessionOptions.AnimatesInRealTime`, and runs the page with
`session.RunStep()`, once for each frame that it shows. Then an animation does not keep the page from being loaded, and its timers
come when it is time for them. Without the option, no page waits for a timer, which is what a picture of a page needs.

A canvas has a context of two dimensions in every page. A host can supply the others, and
`Broiler.HtmlBridge.WebGL` has one for `webgl` and `webgl2`:

```csharp
using var webgl = new WebGLCanvasContexts(new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.UntrustedAtOwnRisk });
var bridges = new DomBridgeFactory(new DomBridgeSessionOptions { CanvasContexts = webgl });
```

**WebGL is an early preview.** It does not conform to the specification yet, and nobody has reviewed it, so a host should
have it only for somebody who has turned it on. Without `CanvasContexts`, `getContext('webgl')` answers `null`.

External engine abstraction contracts and reference providers arrive via the [Broiler.JSeal](https://github.com/Broiler-Platform/Broiler.JSeal) NuGet packages (`Broiler.JSeal`, `Broiler.JSeal.BroilerJs`, `Broiler.JSeal.Vm`).

The network arrives the same way: `Broiler.HtmlBridge.Core` references `Broiler.Net`, whose
profile-owned `IBrowserRequestTransport` every bridge loader sends through when the host
supplies one (`DomBridgeSessionOptions.Network`, and `ScriptFetchContext` for
`ScriptExtractionService.ExtractAll`). The transport owns cookies, redirects and CORS; the
bridge supplies each request's document context. Page script reaches the same transport only
through gates: `fetch()`, `XMLHttpRequest` and `sendBeacon` carry their credentials and CORS modes,
script cannot set `Cookie` or other forbidden headers, never reads `Set-Cookie`, and
`document.cookie` is the profile's non-HTTP cookie API (`DomBridgeSessionOptions.Cookies`, or a
store private to the bridge). Without a transport, the loaders fall back to process-wide clients
that send and keep no cookies.

Every document shares one realm, so which document a script speaks for travels with it: a frame's
microtasks, promise reactions, `await`s, timers and module scripts run as the frame, and are dropped
once the frame has navigated or left the page. So do the listeners, observers and custom element
reactions the bridge calls, each as the document it belongs to, whichever document set it off; and
what a frame's script makes — `new Image()`, the fragment of a range, a custom element — is its own
document's, not the page's. An address goes by the document it is written in: a frame's link names a
file beside the frame's document, and an empty one that document, not the page. Origins are judged
from the documents' request contexts, never from anything page script can assign: a frame of another
origin (an opaque one — a sandboxed or `file:` frame — is same-origin with nothing but itself) is
withheld from `contentDocument`, `contentWindow` and `window.frames`. One exception is kept from
earlier releases: a page may reach into its unsandboxed `data:` frames, whose markup it wrote (HTML
makes them cross-origin). It goes one way: such a frame has its opaque origin in all it does itself,
and reaches nothing of the page. A message's `source` from a cross-origin frame can only be posted
to, and its messages carry its real `origin`; a cross-origin linked sheet's `cssRules` throw
`SecurityError`; `document.cookie` answers only a script of its document's origin; and a web
document never has the bridge read a `file:` URL (scripts, modules, stylesheets, frames, workers).

The dependency rule that shapes all of it: **a binding never names an engine.** It names
JSEAL, and a *provider* names the engine. `eng/jseal-budget.json` records how much
engine coupling each project still has, `scripts/check-engine-neutrality.sh` recounts it
on every push, and those numbers may fall and may never rise. See
[docs/jseal.md](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/docs/jseal.md).

## Building

```bash
git clone https://github.com/Broiler-Platform/Broiler.HtmlBridge.git
cd Broiler.HtmlBridge
dotnet build Broiler.HtmlBridge.slnx -c Release
dotnet test  Broiler.HtmlBridge.slnx -c Release
```

Four build types, and the `-VM` pair is not cosmetic — it decides which engine the test suite has:

| Configuration | JavaScript engine | Notes |
| --- | --- | --- |
| `Debug` / `Release` | Broiler.JS | The tests reference `Scripting`. |
| `Debug-VM` / `Release-VM` | Broiler.VM JavaScript profile | The tests reference `Scripting.Vm` and nothing of Broiler.JS, and `BROILER_VM_JS` is defined. |

Either engine can also be selected without changing configuration:
`dotnet build … -p:BroilerJavaScriptEngine=Vm`.

External Broiler components, including both JavaScript engines, are pinned NuGet
dependencies restored from nuget.org, the only package source `NuGet.config` lists. A
fresh clone restores anonymously; no feed credentials are needed.

The tests of WebGL need OpenGL ES 3.0 or OpenGL 4.3, for which Mesa on the CPU will do (`libegl1` on Ubuntu). Without a driver
they are skipped, and with `BROILER_REQUIRE_OPENGL=1` they fail instead.

The solution builds all seven shipping assemblies in every configuration, and
`tests/Broiler.HtmlBridge.NativeAot`, an application with a page on Broiler.VM that CI compiles by
Native AOT and runs. This repository has no submodules: every Broiler component outside
it arrives as a NuGet package, so no external component checkout is required.

## Packaging

Every shipping project carries NuGet metadata and `eng/pack.ps1` builds and validates every
packable project in the solution — seven today, the three under `tests/` setting `IsPackable=false` —
including symbols, metadata and internal dependency versions.

CI follows Broiler.JS and Broiler.VM: .NET 10 and Node.js 24, `Release` and `Release-VM` builds and
tests on Linux and Windows, preview-version tests, and package artifacts from Windows. HtmlBridge
also keeps its Native AOT page, engine-neutrality guard and test-report artifacts.
The coupling guard counts direct engine package references as well as project references.

Packages are published to nuget.org only. `publish.yml` resolves one preview version, calls
CI with that version, then runs `eng/verify-feed.ps1` against an isolated consumer cache
before pushing the validated artifacts and their symbol packages. Every run pushes (there is
no dry-run mode; CI packs and verifies a consumer restore without pushing); pushing a `v*` tag
publishes that exact version. Every external dependency must
already be on nuget.org, and publication requires the `NUGET_TOKEN` secret.

Preview numbers are cumulative. `eng/resolve-preview-version.mjs` picks one past the highest
`X.Y.Z-preview.N` ever used, reading nuget.org and the retired GitHub Packages feed
(read-only; `0.1.0-preview.1` to `.5` were published there). With `preview.3` on GitHub
Packages and `preview.2` on nuget.org, the next publish is `preview.4`, never a second
`preview.3`.

## Documentation

- [Fingerprinting compatibility roadmap](docs/fingerprinting-compatibility-roadmap.md) —
  completed Sannysoft/CreepJS compatibility scope, validation and deferred work, coordinated with Browser.
- [docs/html-control.md](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/docs/html-control.md) — the control surface: what WebView2 and
  MSHTML offer, what this component already does, and what is missing.
- [docs/jseal.md](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/docs/jseal.md) — engine neutrality, the contracts, the providers, the
  budget.
- [docs/script-initiated-navigation.md](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/docs/script-initiated-navigation.md) — how a
  script's navigation reaches the host.

## License

Apache-2.0. See [LICENSE](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/LICENSE) and [THIRD_PARTY_NOTICES.md](https://github.com/Broiler-Platform/Broiler.HtmlBridge/blob/main/THIRD_PARTY_NOTICES.md).
