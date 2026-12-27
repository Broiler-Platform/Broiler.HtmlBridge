# When a script navigates

A page that leaves by calling `location.replace(url)` used to render as the page it was leaving.
This is what that cost, what the fix is, and what is still not wired.

## The bug was invisible, and it looked like a working capture

The whole failure was one line of debug output:

```
[Debug] [JavaScript/DomBridge.location] location.replace(https://www.google.de/search?…&q=test&…&gbv=1&…)
requested; the capture renders the document it was given and does not navigate
```

Read that URL rather than the message and the picture changes: `/search` rather than `/`,
`q=test`, `source=hp` (submitted from the homepage), `btnG=Google+Suche` (the submit button),
`gbv=1` (Google's no-JavaScript variant). A search had been typed and submitted, Google's script
turned the submission into a navigation, and the browser stayed on the homepage. **The render was
of the box the query was typed into.**

That is the shape of the whole class: nothing throws, nothing is blank, and the output is a real
page — just not the one that was asked for. Only the log says so, and only if someone reads the
URL in it.

## What follows a redirect, and what did not

| Mechanism | Followed? |
| --- | --- |
| HTTP 3xx | yes, inside `HttpClient` |
| `location.href = url`, `assign`, `replace`, `reload` | **now yes** |
| `<meta http-equiv="refresh">` | **now yes**, up to a stated wait |
| `form.submit()` | **now yes** |

JS-initiated navigation was the gap, and it was the one pages reach for most.

## Why a binding cannot just navigate

`LocationBinding` has no loader, no session history and no window. It cannot fetch the target, and
it must not tear down the JavaScript context it is running inside — the script that called
`location.replace` has more to do before the document goes away, and a browser lets it finish.

So the work is split, and the split is the design:

- **The binding resolves and records.** `location.*` resolves the target against the base URL of the
  document whose script gives it and hands the host a `NavigationRequest` — the URL and which method
  was called. Then it returns. Returning rather than throwing is the original point of these methods
  existing at all: a throw aborts the caller exactly as `undefined is not a function` did. A target
  that names nothing there, as a relative one in a `data:` document does, is logged and dropped.
- **The host decides and performs.** `IDomBridgeRuntime.TakePendingNavigation` carries the request
  out; `InteractiveSession.TakePendingNavigation` is where a browser reads it. Following is policy, and
  policy differs: an interactive browser navigates, a capture pinned to one document may not.

A **fragment** navigation never reaches the host as a navigation. It is same-document — no fetch, just a
moved `location.hash`, a scroll to the element it names, a `popstate` at once and a `hashchange` in a later
task — so the binding performs it outright; the entry it adds to the session history is reported through
`InteractiveSession.TakeHistoryChanges`, with `pushState`'s. A **`javascript:`** URL never reaches the host
either: its script runs in the document, as a task, for a script of the document's own origin only.

## Reading it at the right moment

Two ordering constraints, both easy to get wrong and both silent when you do:

- **After the load window settles**, not straight after the synchronous scripts. The script that
  decides to leave usually runs on a timer, so asking early misses exactly the pages that navigate.
- **Before the session is disposed.** The request lives on the bridge, and disposal takes the bridge
  with it.

`BrowserApp.LoadUrlOnWorkerAsync` does both, in that order, and
`ANavigationRequestedFromATimerIsStillWaitingAfterTheLoadWindow` pins the first.

## Following, and knowing when to stop

The browser follows by default, in a loop around load-execute-settle. Three rules bound it:

- **`MaxScriptNavigations` = 10.** A page that navigates on load is ordinary; a page that navigates
  to itself on every load is also ordinary, and following that one forever is a hang with nothing on
  screen to explain it. The cap separates the two without having to tell them apart.
- **A request for the URL already loaded is not followed** — unless it came from `reload()`, where
  asking for the current document is the entire meaning of the call. From `assign`/`replace` it is a
  page re-stating where it is, and following it would fetch the same bytes to run the same script to
  ask again.
- **`SamePathLoadLimit` = 2**, counted per URL path within one navigation. This is the rule that
  actually fires, and the section below is why.

### The rule that exact-URL equality could not catch

Following shipped with only the first two rules, and google.de answered **429 Too Many Requests**.

The chain looked like this — one path, a longer query every hop:

```
/search?…&q=test&gbv=1&oq&gs_l
/search?…&q=test&gbv=1&oq&gs_l&sei=9Q2fauioIY…
/search?…&q=test&gbv=1&oq&gs_l&sg_ss=*pJiamMLyAAZ5zFMzWcx9…(900 chars)…&sei=9w2farjGL7X…
```

Google's bootstrap re-navigates to the page it is already on, carrying one more token each round:
first `sei`, then a large `sg_ss` signal blob. **Every hop is a URL nobody has seen before**, so the
"already loaded" check never fires, and the chain runs to the hop cap.

Two things were wrong, and only one of them was the guard:

- **The guard tested the wrong thing.** What repeats in a re-submission loop is the *path*; the query
  is what changes. Counting loads per path catches it on the second round.
- **The round does not converge for this engine at all.** Each `sg_ss` is Google collecting more
  signal because it is not satisfied with what it has — the same wall as
  `google-search-post-consent-challenge.md`. Following harder was never going to reach the results
  page. The budget stops paying for a conversation that is not going anywhere. It does not make the
  search work.

#### The 429 was not about the number of requests

This was first written up as a rate verdict — ten requests at one endpoint inside twenty seconds
being what a rate limiter is for. **That was wrong, and the fix disproved it.** With the per-path
budget in place the same page produced three loads instead of ten, and google.de answered 429 just
the same.

So the 429 is the anti-abuse verdict, not a rate one: Google has decided what this client is, and
the count is not what it is objecting to. The budget is worth keeping for the reason above — hops
that buy nothing — but it was never going to change the answer, and a smaller number will not
either. Reading a 429 here as "slow down" would send the next person tuning a constant instead of
looking at the bot check.

A 429 is not swallowed, incidentally: `PageLoader.FetchAsync` calls `EnsureSuccessStatusCode`, so
the throw ends the loop and the error page is what the user sees. The loop stops on the first
failing hop rather than retrying it.

The document that asked to leave is never shown. Frames already published for it stay on screen
until the next load publishes its own, because a blank pane for the length of another fetch is worse
than a stale one.

### History

A followed chain is **one** history entry, rewritten to the final URL once the load lands. Back
should return to where the user came from, not step them through a bot-check interstitial, and the
entry is what reload and back/forward re-issue.

The rewrite happens only when a script navigation was actually followed. History entries can carry a
POST body — that is how revisiting a submission re-issues it, behind a confirmation — and rewriting
unconditionally would quietly turn every form submission into a GET of its own action URL.

## The one whose target the bridge cannot finish

`form.submit()` is the only navigation where naming the URL is not enough. A GET form's target
*includes* its data set — the fields go in the query — so knowing where it goes means serializing
the form, and the bridge has no serializer.

It also must not grow one. `HtmlFormSerializer` and `HtmlFormState` already do this for a clicked
submit button and for Enter pressed in a field: entry list, `enctype`, `multipart`, `text/plain`,
action resolution. A second implementation on the bridge side would be the two drifting apart, and
the bug that results is a form that submits differently depending on what triggered it.

So the request carries **which form**, and the host builds the rest:

- The bridge resolves the form's `action` into `Url` — the whole target for a POST, the stem of it
  for a GET — so a log line names where the page was going.
- `FormIndex` names the form **by position in document order**, because that is what survives the
  trip. The host re-parses the serialized document rather than sharing the bridge's nodes, and a
  form with no `id` or `name` has nothing else to be identified by. Both walks are the same order.
- `HtmlFormState.TryBuildScriptSubmitRequest` turns that into the `PageRequest`, with **no
  submitter** — `form.submit()` submits without any button contributing its name and value, which is
  exactly what separates it from a click on one.

Two guards needed adjusting for it. A form with no `action` submits to its own page, so the
"already loaded" refusal had to stop catching it — the resulting request is not the one already
made, since a GET carries a new query and a POST a body. The same reasoning applies to the
post-load check below, which refuses a repeat only when the request is repeatable.

`form.submit()` fires no `submit` event, so no listener stops it: that is what a browser does, and
why a page that cancelled its form's `submit` to check it first calls `submit()` to send it after
all. It used to fire one of its own, and the cancelling listener then held such a form back for
good. The submissions that do fire `submit` — `requestSubmit()`, a submit button the user or a
script clicks, Enter in a field — are validated first, and a listener that cancels one stops it.

## After the page has loaded

The load loop reads the pending navigation while a page is loading. That is the wrong and only
moment for `form.submit()`, whose usual shape is a user filling a form and a click handler
submitting it — long after the load window closed.

`BrowserApp.StepAnimation` asks the same question on the UI thread, which is the one place
`NavigateTo` can be called from, and `BrowserViewport.TakePendingNavigation` answers it using the
viewport's own `HtmlFormState` — by then its control overrides hold what the user actually typed,
where during a load there was nothing to hold.

**A post-load navigation is not a hop in a chain.** It goes through `NavigateTo` like a link click:
its own history entry, and a fresh set of loop budgets. A page navigating five seconds after load is
not redirecting; it is doing what the user asked for.

### Taking, not reading — and why that is not a detail

Two moments ask for the pending navigation, and the fresh budgets above are exactly what makes the
second one dangerous. Reading left the request in place, so a navigation the load **declined** was
still sitting there when the post-load path asked, and it performed it — several seconds later, with
none of the decision that had just refused it. Measured on google.de:

```
20:29:56.788 [Warning] …&sg_ss=… not followed: …/search has been loaded 2 times already
20:30:05.119 location.replace(…&emsg=SG_REL&sg_ss=…) requested        ← same sei, via Google's redirect
```

The guard fired, and the request went out anyway. `TakePendingNavigation` consumes, so the load
answers everything the page asked for before it finished and the post-load path sees only what it
asked for since. A page that still wants to leave asks again, and that is a new decision rather than
an old one resurfacing — both halves are pinned by tests.

## The one that is not script at all

`<meta http-equiv="refresh">` reaches the host as the same `NavigationRequest`, so it inherits the
guards above without knowing they exist — a refresh loop is bounded by the same per-path budget that
stopped the search re-submission.

**It does not come through the bridge, and that is the point.** `MetaRefreshDiscovery` reads the
fetched markup directly, because `ExecuteInteractive` returns `null` for a page with no
scripts and a refresh interstitial is usually exactly that page. Discovering it on the bridge would
have missed every document that actually uses it. A script navigation found later supersedes it —
both are this document asking to leave, and the script asked second.

Two things are specific to it:

- **The `content` attribute has more forms than its one job suggests** — `0;url=/next`,
  `0, URL='next'`, `0.0;url=…`, a bare `5` meaning "reload me". `MetaRefreshDiscovery.TryParseContent`
  covers those. A value with no leading time is rejected rather than guessed at: the time is the one
  part the syntax requires, so a `content` without one more likely belongs to a different
  `http-equiv`.
- **The wait is the only part of a navigation request a host has to weigh rather than act on.** A
  second or two is a redirect with a courtesy message; half a minute is a notice meant to be read,
  and replacing it immediately would take away the thing it exists to show.
  `MetaRefreshFollowLimit` is two seconds, and it is a judgement rather than a rule — see below for
  what would replace it.

## Frames, and `location = url`

**Frames navigate in the bridge, not through the host.** A frame's Location has a host of its own
(`DomBridge.FrameLocationHost`): a navigation loads the frame's next document in a later task, in
place of its `src` or `srcdoc`, and fires the frame element's `load`; a fragment navigation fires
`popstate` and, in a later task, `hashchange` at the frame's window. A document around the frame that is
still loading waits for it, and does not get its `load` before the frame is where it was sent. A frame that asks
for the URL it shows more than three times in a row is left alone, and one that is sent to the URL that two
documents around it have stays where it is, as in Chromium. The frame keeps its window: the old document's
members, expandos and listeners are taken off it and the new document is built into it, so a `contentWindow`
the page kept is still the frame's, as a browsing context keeps its WindowProxy.

**A frame's `top` and `parent` are a view of the top window.** Every document shares one global
object, and in a frame's script it answers for the frame, so handing it over as `top` made
`top.location` the frame's own Location. A frame of the page's origin gets a view that forwards to the
global but answers the page's `location`, `document`, `name` and `postMessage` (`TopWindowView`); a
frame-busting `top.location = self.location` asks the host to navigate the tab, as in a browser. A
frame of another origin gets the top window's cross-origin view, whose `location` it may only navigate,
and only within five seconds of the user pressing something in it (`DomBridge.HasTransientActivation`),
as Chromium allows; otherwise the request is logged and dropped. A message the page posts to a frame
names that view as its `source`, so `e.source === parent` holds in the frame.

**A URL goes by the document that says it, not by the one it moves.** `frames[0].location = "next.html"`
in the page's script is a file beside the page, and `top.location = "next.html"` in a frame's one beside
the frame's document; a `<base>` of the one that says it counts (Chromium, measured). It was the
document the Location is of, so a frame of another origin sent the page to a file beside the page, whose
address it cannot read, and a `srcdoc` frame's own `location = "next.html"` went to `about:next.html`,
which is nothing. A bare fragment is the exception: it moves the document in hand. In a browser it goes by
the base too, and so takes a `srcdoc` frame to the page's address.

**A link into the page the host followed.** The host scrolls to the fragment; the page hears it as
its own fragment navigation (`InteractiveSession.NavigateToFragment`): `location.hash` moves,
`popstate` fires and `hashchange` follows as a task, and the element the fragment names is the
document's `:target`. A host that
scrolled without telling the page left its `location.hash` at the one it loaded with.

**`location = url`.** The global's `location` is an accessor now, answering the Location of the
document whose script is running and forwarding an assignment to its `href`, as a frame's window's
and document's do (`[PutForwards=href]`). Assigning it replaced the Location with a string before,
and nothing navigated.

## Still not wired

**The non-interactive `ScriptEngine.Execute` path.** It returns serialized HTML with nowhere to put
a pending navigation. A host on that path calls `IDomBridgeRuntime.TakePendingNavigation` directly,
which is why the member is on the runtime interface rather than only on `InteractiveSession`.

**A scheduled navigation.** Nothing here can navigate *later*, which is why a long meta refresh is
declined rather than deferred. A browser honours any wait by scheduling it, and doing the same would
retire `MetaRefreshFollowLimit` entirely — the threshold exists only because the choice today is
between acting now and not acting. It needs a timer that survives the load loop and respects the
navigation generation, so it is a real piece of work rather than a constant to delete.

### What the value reflection did

`input.value` reached the serialized document only when the input had **no `value` attribute** and
the value was **non-empty**. So an author's `value="…"` outlived every script that overwrote it, and
clearing a prefilled field left the old text in the markup. Since a submission is built by
re-parsing that markup, what went to the server was the value the page shipped with rather than the
one on screen — silently, and looking entirely correct.

`textarea` and `select` did not reflect at all, which is the same bug reached from further back:
there was no machinery to loosen. Each control now writes into the place HTML actually keeps its
value — an `input`'s attribute, a `textarea`'s child text (§4.10.11), and for a `select` the
`selected` attribute moving to the option it chose, through the same option walk the select binding
selects with, so "the third option" cannot mean two things.

`RuntimeValue.TryGet` answers "did a script set this", which is the only condition any of it needed;
a control the page never touched is left exactly as authored.

### Two serialization paths, and both had to learn it

Document serialization reflects by **rewriting a render projection** — `ReflectRenderState` mutates
a copy, which is also what the renderer draws, so the value shows on screen as well as in a
submission. `element.outerHTML` does not go anywhere near that projection: it serializes the live
node directly, so each control has to answer for itself.

That path reflects through the two hooks the serializer already had. An `input`'s and an option's
`selected` go through the attribute enumeration, which now skips the stale attribute rather than
emitting it beside the new one. A `textarea`'s goes through `SerializationChildrenOf`, standing a
minted text node in for the authored children — the same shape as a `<template>` serializing its
contents fragment instead of its own empty child list.

An option is the awkward one: `select.value = x` writes an index on the *select*, so which option
that makes selected is a question only the select can answer. The option is asked about its
ancestor, through the same option walk the select binding selects with.
