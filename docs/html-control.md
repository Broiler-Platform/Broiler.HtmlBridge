# The HTML control

This component's purpose is to be an **embeddable HTML control**: the thing an application
drops into a window to get a live document — the role `WebView2` fills today and
`mshtml.dll` filled for twenty years before it.

It is not that yet. It has the hard half and not the easy one. This document says exactly
which half is which, so that "full-featured HTML control" is a checklist rather than a
slogan.

## What a host has to do today

There is no `HtmlControl` type. A host composes the pieces itself, which is what
`Broiler.Browser.Core` does:

```csharp
// The profile's network (Broiler.Net): one per profile, shared by navigation and every loader.
var network = new BrowserNetworkSession(new() { Cookies = profileCookies });
var page    = DocumentRequestContext.CreateTopLevel(finalUrl);

var engine  = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
{
    Network = network,                                  // scripts, imports, sheets, frames, fetch()
    Cookies = network,                                  // document.cookie
}));
var content = ScriptExtractionService.ExtractAll(       // Broiler.HtmlBridge.Core
    html, url, deliveredPolicy, new ScriptFetchContext(network, page, cancellation));

using var session = engine.ExecuteInteractive(
    content.Scripts, content.DeferredScripts, html, url, content.ModuleRoots);

var settled = session.SettleLoadWindow();               // run the load window
var document = session.CurrentDocument();               // a live Broiler.Dom tree

if (session.TakePendingNavigation() is { } request)     // the page wants to leave
    /* the host's loader decides */;
```

Everything in that snippet works and is tested. The network is optional: without
`Network` and a `ScriptFetchContext` the loaders use process-wide fallback clients that
send and keep no cookies. What is missing is that the host also has to own the
navigation request, the session history, the paint loop, the input routing and the
lifetime — and every embedder re-answers those the same way.

## The surface, feature by feature

`WebView2` is the comparison because it is the one people have in mind. MSHTML is listed
where it offers something WebView2 dropped and a control of this shape should keep.

### Navigation

| Capability | WebView2 | Here today |
| --- | --- | --- |
| `Navigate(uri)` | ✔ | **Host's own loader.** No HTTP client in this component by design; `Broiler.Browser.Core` owns one. |
| `NavigateToString(html)` | ✔ | ✔ effectively — `ExecuteInteractive(scripts, …, html, url)` is exactly this. Needs a name. |
| `Source`, `Reload`, `Stop` | ✔ | Partly. `NavigationKind.Reload` is *reported*; performing it is the host's. |
| `GoBack` / `GoForward` / history | ✔ | ✔ The page's session history: `pushState`/`replaceState` move the document's URL (`location`, `document.URL`, what relative URLs resolve against) and keep a clone of the state, fragment navigations add entries, and `back()`/`forward()`/`go()` traverse in a later task with `popstate` (and `hashchange` between two fragments of one URL), as Chromium does. The host keeps the window's history: `InteractiveSession.TakeHistoryChanges` reports the page's pushes, replacements and traversals, a traversal past the page's entries is the host's to make, `TraverseHistory` brings the host's back and forward to the page's entries, and `SetSessionHistory` tells the page how many entries surround its own. The page and its frames share one joint history, as in Chromium: a frame's `pushState` or fragment navigation, and its navigation to another document, is an entry the page's `back()` and the host's back go through -- the host hears it at the page's URL -- and going back to a frame's earlier document loads it again. A traversal puts the scroll back where its entry was left, after `popstate`, unless the entry's `scrollRestoration` is `manual`, which is each entry's own. |
| `NavigationStarting` / `NavigationCompleted` | events | **Polled, not evented.** `TakePendingNavigation()` returns a `NavigationRequest` — and the *taking* semantics are deliberate, see `IDomBridgeRuntime`. A control turns it into an event with a cancellable argument. |
| Navigation kinds distinguished | partly | ✔ **Better than WebView2 here.** `NavigationKind` separates `Assign` / `Replace` / `Reload` / `MetaRefresh` / `FormSubmit`, which is what a host needs to keep history right. |
| Who started a navigation | ✖ | ✔ `NavigationRequest.Initiator` is the requesting document's `DocumentRequestContext` (a frame's, when a frame's script navigated the top window; the form's document for `form.submit()`), which the host passes to `RequestContext.TopLevelNavigation` so SameSite is decided from the real initiator. `MetaRefreshDiscovery.Find(html, url, initiator)` does the same for a refresh. |
| Same-document fragment navigation | ✔ | ✔ Performed outright by `LocationBinding`; the host never sees it. Correct. |

### Script

| Capability | WebView2 | Here today |
| --- | --- | --- |
| `ExecuteScriptAsync(js)` | ✔ | ✔ `ScriptEngine.Execute` / `ExecuteDetailed`, synchronous. An async wrapper is a name, not work. |
| Script errors surfaced | partly | ✔ `ScriptExecutionResult` / `ScriptError`. |
| `AddScriptToExecuteOnDocumentCreated` | ✔ | ✖ No document-created hook. The polyfill mechanism (embedded JS in `Broiler.HtmlBridge.Dom`) is the same machinery and could carry it. |
| `AddHostObjectToScript` | ✔ | ✖ **The largest single gap.** JSEAL has the shape for it — `IJsRealm` can define properties — but nothing projects a CLR object into the realm. |
| `WebMessageReceived` / `PostWebMessageAsJson` | ✔ | ✖ No host↔page message channel. |
| Modules, dynamic `import()` | ✔ | ✔ `ModuleRoot` / `ModuleMap`, and the VM provider declares its module capability explicitly. |
| Timers, User Timing, `PerformanceObserver` | ✔ | ✔ `setTimeout` and `setInterval` hand their callback the arguments after the delay, with the window -- a frame's own, a worker's global -- that registered it as `this`. `performance.mark`, `measure`, `clearMarks` and `clearMeasures` record and clear `PerformanceMark` and `PerformanceMeasure` entries, the entry getters answer from the document's buffer in order of start, and a `PerformanceObserver` hears of the marks, measures, resource entries, long tasks and navigation entry it observes in a task, buffered or not; every conversion, ordering and error is Chromium's. Each document keeps its own timeline, a frame's navigation entry its own URL. |
| Animations and transitions | ✔ | ✔ A script hears those of the styles start and end (`animationstart`, `animationiteration`, `animationend`, `animationcancel`, `transitionrun`, `transitionstart`, `transitionend`, `transitioncancel`, and the names with `webkit`), on the page's clock and as Chromium tells them, of an element, its `::before` and its `::after`. `getAnimations()` lists them, and `element.animate()` starts one of its own: an `Animation` has the promises `ready` and `finished`, the events `finish` and `cancel`, and its time and its state to read and to set. A host draws no frames of them. What `animate()` draws it has in the page's text as long as the animation lasts, and after it what that leaves. An animation that no script waits for does not count as pending (`HasPendingTimers`), unless it is asked by when something is due (`HasPendingTimersDueBy`) and ends by then. An animation frame gets its time, which is that of `document.timeline` and on the clock of `performance.now()`. It is the real time where a host shows the page on its way (`Step`, or `SettleLoadWindow` with a callback). Elsewhere, as in a capture, nothing is waited for, and that clock goes on by what is skipped: by up to 5 seconds for frames that follow each other. |
| Resource Timing | ✔ | ✔ A `PerformanceResourceTiming` entry for each script, style sheet and `@import`, frame document, worker script, `fetch()` (once its body is read), `XMLHttpRequest` and beacon a document fetches, and for the scripts its host fetched before running it (`ScriptEngine.DocumentResourceTimings`, measured from the navigation's start when the host hands that over as `ScriptEngine.DocumentFetchTiming`). What another origin may see is gated as Chromium gates it -- `Timing-Allow-Origin` for timings, sizes and protocol, CORS for status and type -- and `Server-Timing` is parsed. The buffer holds 250 entries unless resized, and fires `resourcetimingbufferfull` at `performance` when full. |
| Long Tasks | ✔ | ✔ A `PerformanceLongTaskTiming` entry for each task -- a page script, a timer, an animation frame, a message, a user's input -- that ran for more than 50 ms, to its document (`self`) and its ancestors of the same origin (`same-origin-descendant`, with the frame element). A frame's share of a task, and the loading of its document, is the frame's task; a wait on the network is no task's. |
| Workers | ✔ | ✔ Worker realms inherit the page realm's eval decision. A web page's worker script is fetched from its own origin (another origin's is a `SecurityError`, and so is one the document's `worker-src` → `child-src` → `script-src` → `default-src` refuses), as JavaScript; `importScripts` loads by URL from anywhere; `data:` and `blob:` workers run. A worker's global has `location`, `performance`, `atob`/`btoa`, `crypto` (with `subtle` for a secure page's worker), `isSecureContext`, `TextEncoder`/`TextDecoder`, `URL`, `MessageChannel` and `MessagePort`. A port transferred between a worker and its page, either way, stays entangled with its peer across the two threads and takes its undelivered messages along; the object left behind is inert. A drain lets a busy worker answer before the page's virtual clock moves on, thirty seconds per piece of work at most: compiling a large worker script takes this engine seconds that a browser does not spend. |
| Web Crypto | ✔ | Partial — `crypto.getRandomValues` and `randomUUID`, and in a secure context (HTTPS, or HTTP to a loopback address or a localhost name, for the running script's document and every document containing it, none of them a `data:` document; `isSecureContext` reports it) `crypto.subtle` with `digest` (SHA-1, SHA-256, SHA-384, SHA-512) and AES-GCM's raw `importKey`, `encrypt` and `decrypt`, answering and refusing as Chromium does. Every other algorithm, format and method rejects with `NotSupportedError`. |
| Which engine runs the page | fixed (V8) | ✔ **A choice.** JSEAL makes the engine a provider, and two exist. Nothing in WebView2 or MSHTML can do this. |

### Document

| Capability | WebView2 | MSHTML | Here today |
| --- | --- | --- | --- |
| Live DOM from the host | ✖ (CDP only) | ✔ `IHTMLDocument2` | ✔ `session.CurrentDocument()` hands back a real `Broiler.Dom.DomDocument`. |
| Serialize current state | ✖ | ✔ | ✔ `CurrentHtml()` / `SerializeToHtml()`. |
| CSSOM, computed style | ✖ | ✔ | ✔ Bound. |
| Canvas 2D producing real pixels | ✔ | ✔ | ✔ Rasterises into a `BBitmap`; `getImageData`/`toDataURL` report real pixels. |
| Forms | ✔ | ✔ | ✔ Bound, including submission — with the one seam noted below. A submission a submit button, Enter or `requestSubmit()` asks for is validated on the live value first, as Chromium does: each invalid control gets `invalid`, the first that can have the focus is scrolled to and focused, and nothing is submitted; otherwise `submit` fires with its `submitter`, then `formdata` — for `form.submit()` and `new FormData(form, submitter)` too — whose `formData` holds the submitter's entry and whose listeners' `set`/`append`/`delete` reach the submission: the request names the submitter (`SubmitterIndex`, an image button's point) and carries those changes (`FormDataEdits`) for the host to replay on the entry list it builds; the submitter's `formaction` is the submission's. It carries the submission encoded too (`Submission`: the URL, with a `get`'s entries in its query, and a `post`'s body and its type), built from what the page's controls hold -- an option a script chose after the user, a file input a script emptied -- which a host that draws its own controls sends rather than an entry list made from its own record of the user's choices. A `method="dialog"` form closes its dialog with the submitter's value instead. A submission into a frame -- one whose target names it, or a form in the frame's own document -- loads its answer in the frame, the bridge sending it itself: a `get` with its entries in the query, a `post` URL-encoded, `multipart/form-data` or `text/plain`; a frame's form into the page is the page's navigation (`FormIndex` -1): a `get` to the URL built, a `post` with the body encoded (`Body`, `BodyContentType`). A script's submission into a new window is not followed. A file input asks the host for its picker (`TakePendingFilePick`) when a click that nobody cancelled reaches it -- the user's on it or its label, Enter or Space, a script's `click()` -- or a script calls `showPicker()`: only on the user's activation, which the picker uses up, so one press opens one. The request says which input it is, by its place among the page's file inputs, displayed or not (-1 for one that is not in the page, or is in a frame), whether it is `multiple`, its `accept` and the files it holds; the answer is for the input that asked, wherever the page has put it since. It holds the files the user chose in that picker (`SetFilesByUser`, with `input` and `change`; `CancelFilePickByUser` fires `cancel`): `files` lists them, `value` is `C:\fakepath\` and the first one's name, and the entry list, a `FormData` and a multipart body carry them; with nothing chosen it is an empty, nameless `application/octet-stream` file. A blob a page appends to a `FormData` is a `File`. Each option of a select is selected or not as HTML has it -- `option.selected`, `selectedOptions`, `selectedIndex`, `value`, a reset, `multiple`, the tree changing -- a select-one keeps one and a multiple select submits each; `select.remove(index)` and `options.remove(index)` take an option out, `length` set on the select or its options takes the last ones out or appends empty ones (none past 100,000), and `new Option(text, value, defaultSelected, selected)` makes one, as Chromium does; `options` is an `HTMLOptionsCollection` (`add`, `remove`, `length`, `selectedIndex`), and `options[i] = option` or `select[i] = option` puts an option at an index -- replacing the one there, or after empty ones that pad the select to it -- while `null` takes it out and anything else is a `TypeError`; a host that draws its own control for a select passes the user's choice through `SelectOptionByUser`, or a multiple select's whole choice through `SelectOptionsByUser`, and the select hears `input` and `change`. `checkValidity()` and `reportValidity()` judge the same values. `:user-valid` and `:user-invalid` match a control once the user has committed a change to it or tried to submit its form. `form.submit()` fires no `submit` and validates nothing; a submission asked for from the form's own `submit` or `formdata` listener is ignored. A reset — `form.reset()` or a reset button — fires the form's cancelable `reset` first, and one asked for from that listener is ignored. |
| Frames / sub-documents | ✔ | ✔ | ✔ Including per-frame origins and CSP, a frame navigated through its `location`, which keeps its window, and a frame's `top` and `parent`, which are the page's window — the whole of it for a frame of the page's origin, its cross-origin view for another, whose navigation of the page needs the user's activation. A frame's document has its own `readyState` and gets `DOMContentLoaded`, `load` and `pageshow` in Chromium's order, and a frame's script that calls `addEventListener` or sets `onload` without naming a window reaches its own window. A document waits for the frames in it, and those for theirs: their scripts run as the page loads, an inner frame's `load` comes before the outer one's, and a frame that a script adds or sends elsewhere meanwhile is waited for too. A frame that comes into a document later loads then, whichever way it came; a document that frames itself ends where it does in Chromium, which lets a frame have the URL of one document around it and no more; and the frames in a document go when that does. A frame sandboxed without `allow-scripts` runs no script. |

MSHTML wins that column on purpose: an in-process control whose host can *hold the tree*
is the thing WebView2 gave up and the thing this component already has.

### Rendering and input

| Capability | Here today |
| --- | --- |
| Paint | ✖ Not in this component. `Broiler.Layout` boxes it and `Broiler.HTML` paints it; the control would own the loop that connects them. The page they are handed (`CurrentHtml`) carries what neither can know: the top layer -- an open modal dialog, a showing popover or a fullscreen element, stamped with its place in it (`data-broiler-top-layer`) and its `::backdrop` (`data-broiler-backdrop`; a modal dialog's is the UA's `rgba(0, 0, 0, 0.1)` scrim), which Broiler.HTML paints above everything, out of its ancestors' clips and transforms -- and a showing popover's implicit anchor, the button or `source` that showed it, named in its `position-anchor`. A box placed by an anchor is left to the renderer's anchor placement (Broiler.HTML's `PlacesAnchoredBoxes`), which has it go with its anchor as the host scrolls the page, and fall back where it does not fit any more. The markup says which of its places it has had last (`data-broiler-position-try`), as what is drawn from that starts anew. The bridge writes explicit insets for placements that need a gap, alignment within an area, or a size the renderer cannot resolve. When the renderer handles scrolling for a bridge-placed box, the markup carries the axes on which it follows its anchor (`data-broiler-anchored`). With that placement on, Broiler.Layout also moves what is in a scrolled box or frame, by what `data-broiler-scroll-top` and `data-broiler-scroll-left` on it say. It moves all that is in the box, so an element with its containing block outside of that carries insets that keep it in its place; the page's own viewport is the host's to scroll, and is not marked. A script can turn a style sheet on or off and leave no trace of that in the markup, so the page says that, too: a sheet that is off is `disabled`, and one that is on has no `title` and is not an `alternate`. The page's own document carries none of it. |
| Hit testing, mouse, keyboard, focus | ✔ A host delivers a pointer press, release, move or leave through `InteractiveSession.DispatchPointer`: hit-tested against the document's layout, with what is in a scrolled box or frame where that has moved it, and what is fixed in the window, sticks to it or goes with an anchor where that is shown on a page that is scrolled (`PointerInput.ScrollX`/`ScrollY`), and into frames, in Chromium's painting order (CSS 2.1 Appendix E -- positioned and stacked boxes over in-flow ones, `z-index`, floats and inline-blocks -- and the top layer above it; `elementsFromPoint` too) and only where an element shows: not where an ancestor's `overflow` or paint containment clips it away, an absolutely positioned or fixed box escaping the clips outside its containing block, and a modal dialog or an open popover every clip around it, with the rest of the document inert under an open modal dialog's backdrop, which takes the presses outside the dialog; and dispatched as trusted `pointerdown`/`mousedown`/`pointerup`/`mouseup`/`click`/`dblclick`/`auxclick` with a checkbox's, radio button's or label's activation, as the target's own window's script — the pointer events and the click `PointerEvent`s, the mouse events `MouseEvent`s. Where an area of an image map covers an image that is hit, the area is hit in its place, as in Chromium: it is `elementFromPoint`'s answer (`elementsFromPoint` lists the image), it is hovered and a press focuses it, its events go through its map and what that is in, and a click follows the link it is, or is in, by the page itself, telling the host so (`PointerInputResult.Handled`): a host finds links by their boxes, and an area has none. An element that calls `setPointerCapture` in `pointerdown` gets `gotpointercapture`, then the gesture's pointer and mouse events wherever the pointer goes, then `lostpointercapture` before the click. A script's `click()` — or a `MouseEvent` click it dispatches — is the same click, untrusted: a checkbox changes with its `input` and `change`, a label focuses its control and clicks it, a summary opens its `<details>` or closes it, a submit button submits its form validated, a reset button resets it, a file input asks for its picker if the user has just activated the page, and a link is followed (not one to another window or a download); a disabled control, by its own `disabled` or a fieldset's, is not clicked. The nearest element with something to do for a click does it, and no other: one on a link, a button or a field in a label or a summary goes no further. A `<details>` opens and closes at its first summary, by a click, Enter or Space, fires its `toggle` in a task whoever changed it, and also when it comes open with the page, closes the others with its `name`, and what it hides while it is closed takes no focus. A `javascript:` URL a link, a key or `location` navigates to runs its script in that document, as a task, if its Content-Security-Policy allows inline script and the script that navigated is of that document's origin -- another origin's `location` navigation throws the `SecurityError` Chromium throws, and its link runs nothing; a host passes the user's through `RunJavaScriptUrl`. A string the script answers is a document, which replaces the one it ran in at its URL: a frame's here, the page's through `NavigationRequest.Document` for the host to show. A `<dialog>` is displayed while it is open; `show()`, `showModal()` and `close()` fire `beforetoggle` at once, `toggle` in a task and `close` with the next frame, and `requestClose()` -- or Escape on a modal dialog -- a cancelable `cancel` first. Opening a dialog focuses an `autofocus` element in it, else its first focusable one, else the dialog itself, and closing it gives focus back to what had it; while a modal dialog is open the rest of its document is inert -- `focus()`, a press and Tab do not reach it, and Tab goes round the dialog -- as is what an `inert` attribute covers, which a press passes through to what is behind it; a modal dialog taken out of its document is modal no more. A focused element that can no longer have focus -- made inert, disabled or not rendered -- loses it at the next frame, in a task, with `blur` and `focusout`. One taken out of its document -- by itself, with an ancestor, by `innerHTML` or by a move -- loses it before it goes, in the call that removes it, with `blur` and `focusout` while it is still connected; a `blur` listener that moves it makes the removal throw the `NotFoundError` Chromium throws. The popover API is every HTML element's: `showPopover()`, `hidePopover()`, `togglePopover()` and `popover`, with a cancelable `beforetoggle` and a `toggle` task a later change coalesces and re-queues; an auto popover closes the others it is not in, a `hint` popover only the hint popovers it is not in (one shown in a hint popover is a hint one, and hiding the auto popover the first hint one was shown in hides them all), no popover shows while another of its document shows or hides (`InvalidStateError`), a dialog's `show()` and `showModal()` close the popovers it is not in, a `popovertarget` button shows and hides its popover after its click, a press outside the open popovers -- after its `mousedown` -- or Escape closes them, each in its own document, and a closed popover is not displayed -- an open one is the renderer's to place, centred by HTML's own rule (`:popover-open` and `:modal` match by state, and are stamped into the renderer's page). A move fires the `over`/`out`/`enter`/`leave` boundary events of every document it changed in, then `pointermove`/`mousemove`, in Chromium's order; the first of these alone when the pointer has not moved and something else has come under it (`PointerInputKind.ContentMoved`), which a host says once the wheel has come to rest. A press moves focus (`focus`/`blur`/`focusin`/`focusout`, and a window's own `focus`/`blur` when focus crosses a frame); `focus()`, `blur()`, `document.activeElement` and `hasFocus()` follow it, in frames too, and what gets it is scrolled to (see Scrolling). When a page has loaded, its first element with an `autofocus` attribute that can have the focus gets it, or one that a script puts into the page later: once for a page and its frames of the same origin, and not when something has the focus already or the page's URL names an element. A component is no border to any of this: what is in its shadow tree, open or closed, is hit, hovered, focused and clicked like the rest of the page, and so is what is in its slots. Its events come by the shadow root and the host, tell the page of the host alone (`target`, `relatedTarget`, `composedPath()`) and stay inside when they are not composed; a click in it activates what is around the component, while ids, labels, radio groups and forms are those of its own tree; a host that delegates its focus passes a press, `focus()` and Tab on; and `document.activeElement` and `elementFromPoint` answer the host where the shadow root's own answer what is in it. Keys arrive through `DispatchKey` as `keydown`/`keyup` at the focused element, typed text through `DispatchText` as `keypress` and, in a text field, `beforeinput`/`input`, and a host editor's other changes through `DispatchEdit`; Tab moves focus through the page and its frames, Enter follows a link, clicks a button and submits a text field's form (`change`, the default button's `click`, `submit`), Space clicks a button or checkbox, and leaving an edited field fires `change` — all in Chromium's order. `:hover`, `:active`, `:focus`, `:focus-visible` and `:focus-within` match what the user is doing, in the bridge's selectors and computed style and, stamped as `data-broiler-user-action`, in the page the renderer is handed; a hover, a press or a focus the page's sheets only paint -- a colour, a background, an underline, a ring -- does not lay the page out again, and neither does handing the page to the renderer, which also leaves the page's resolved styles standing; such a hover resolves again only the styles of the elements a `:hover` rule can reach from those whose hover changed, unless the sheets use `:has()` or `:host`. A field's selection is the page's too: `selectionStart`, `selectionEnd`, `selectionDirection`, `setSelectionRange()`, `select()` and `setRangeText()`, with `selectionchange` at the field and, for a selection the user makes (`DispatchSelection`), `select`; a Tab into an input selects it all. A host editor's input-method composition arrives through `DispatchComposition` as `compositionstart`/`compositionupdate`/`compositionend` and `insertCompositionText` edits, in the UI Events specification's order. `:target` matches the element the document's fragment names, and a host following a link into the page tells the page (`NavigateToFragment`), which moves its `location.hash`. A fragment navigation fires `popstate` at once and `hashchange` in a later task, as Chromium does. |
| Scrolling | Partial — `VisualViewport` scroll events dispatch; the scroller is the host's, and the page's viewport follows it (`ScrollViewportTo`, at the host's position as it is, with no layout, and with the page's `scroll` when something listens for it) and it the page's (`ViewportScroll`): a script's `scrollTo`, `scrollIntoView` or fragment navigation, which scrolls the element named to the top as Chromium does, and a change of focus. A turn of the wheel is the page's first (`DispatchWheel`): a trusted `wheel` event at what the pointer is over, hit-tested as a press is, which a script can cancel -- one that listens on the window, the document, its root or its body only with `passive: false`, as in Chromium. What listens for `mousewheel` alone hears it by that name. Then the innermost box or frame under the pointer that has some way left to go scrolls, as far as it goes, and the next turn is for what is around it, by containing blocks and from a frame to its page, unless an `overscroll-behavior` keeps it; an axis that is `hidden` is not the user's to scroll. The turns that the host says belong together (`WheelInput.Continues`) scroll what the first of them did, as with a wheel turned by hand in Chromium, and only that one can be cancelled. What is left for the page the host is told (`WheelInputResult.PageDeltaX`, `PageDeltaY`), and scrolls. When all that a turn changed is that what is in a box or a frame moved, the host is told which part of the page that is and how far it went (`Scrolled`), so that it can move that on the screen and need not lay the page out again. Shift has a turn go across, and Control scroll nothing, for a host that zooms. A box that snaps goes on to its next place. What scrolls is what Chromium scrolls, and the same for all of these: a box whose `overflow` is `hidden`, `scroll` or `auto` on one axis, and then on the other as well unless that is `clip`; a modal dialog and a popover, by the user agent's sheet, which keeps a dialog inside the window and leaves a popover as high as what is in it; and the page, whatever the `overflow` of its root and its body. What runs from right to left, by its `direction` or by `dir`, scrolls to the left of where it starts, to positions below zero; so does a flex box with `row-reverse`, and one with `column-reverse`, as of a chat that shows its end, up from there. The page's position is in the pixels of the window, so that a page with `zoom: 2` scrolls twice as far; a box's is in its own. What gets the focus -- by a Tab, a click on its label, `focus()` without `preventScroll`, `autofocus`, or as the control that keeps a form from being submitted -- comes into view before it hears its `focus`, in every box and frame around it that scrolls and in the page: not at all when it is in view, by as little as shows it when it is partly in view, and to the middle when it is out of view (a form's invalid control to the nearest edge; a text area by the line of its caret), by its `scroll-margin` and the box's `scroll-padding`. A press on the element itself, and what a closing dialog or popover gives the focus back to, scroll nothing. Where a script is told that something is follows every one of these scrolls, as in Chromium: `getBoundingClientRect()`, `getClientRects()`, a range's, `elementFromPoint()` and `elementsFromPoint()` count from the viewport of the element's own document, a frame's in that frame's own pixels, with every box around it scrolled, through its transforms, with what is `position: sticky` where it sticks (by as much as `offsetTop` says too) what is placed by an anchor where that has gone, and what is fixed or in the top layer where the window has it. No scroll takes another layout for this. A host that scrolls the page has all of it in the same places: Broiler.Layout says how a box sticks to the window and where it goes with its anchor (`BoxGeometry.Sticky` and `Anchored`), and Broiler.HTML and the bridge both go by that. A box or a frame is drawn as it is scrolled, too, by a script or to the focus: `CurrentHtml()` says so, and the page is to be drawn again (`RenderVersion`). One that is further than its content goes, since some of that went, is scrolled back, and so is the page, by as much as a change has made it shorter, once something on it is measured; one that is taken out of the page and put back is at the top; and one that is hidden is where it was once it is shown again. The script of a frame scrolls the frame with a bare `scrollTo()`, and finds where that is in `scrollY`; `parent` is the page around it. A frame goes as far as its document does, in the box that the layout has for it, however that is sized. `scroll` and `scrollend` come with the next frame, once per target however often it moved, for the page's own scrolls as for the host's -- not in the call that scrolled. A scroll of the viewport is fired at the document and bubbles to the window, as Chromium fires it: the document's listeners and `document.onscroll` hear it, and the window's, whose `onscroll` a body's `onscroll` is, as attribute and as property; the root element and the body do not. |
| `ZoomFactor`, DPI | ✖ |

### Policy and safety

| Capability | WebView2 | Here today |
| --- | --- | --- |
| CSP enforcement | ✔ | ✔ `ContentSecurityPolicy`, including per-sub-document policies. A `javascript:` URL's document keeps the policy of the document it replaced, with its own added, as Chromium does: a frame's here, the page's through `NavigationRequest.InheritedPolicy` for the host to run it under. |
| Eval / `Function` refusal honoured everywhere | ✔ | ✔ Including `ShadowRealm`, zero-arg `Function`, document-free engines, and work that outlives the call. |
| `User-Agent` control | ✔ | Partial — one constant, `BroilerUserAgent.Value`. |
| Permissions, cookies, storage partitioning | ✔ | Partial — every sub-resource loader sends and stores the profile's cookies through the host's `IBrowserRequestTransport` (per-hop, SameSite and CHIPS by Broiler.Net), with a request context per document and frame; `document.cookie` (the top document and every frame document) is the profile's `IDocumentCookieAccess`, so HttpOnly cookies stay out of reach, an opaque-origin document throws `SecurityError` and a non-HTTP(S) document reads and writes nothing; `localStorage` and `sessionStorage` are partitioned as Chromium partitions them: a document uses the areas of its storage key (its origin, the top-level site, and whether it or a frame above it is cross-site), which are the page's own only when that key is the page's, and a document with an opaque origin (sandboxed, `data:`, or inside one) throws `SecurityError` reading either. |
| What page script can send and read | ✔ | ✔ `fetch()`, `XMLHttpRequest` and `navigator.sendBeacon` honour their credentials, mode and redirect modes through the transport (CORS, preflight, tainting); script-set forbidden headers (`Cookie`, `Host`, `Origin`, `Sec-*`, …) never reach the wire; responses expose only Fetch's filtered headers — never `Set-Cookie` — with opaque responses empty. Bodies are bytes, as Fetch extracts them: a typed array, `DataView` or `ArrayBuffer` is sent as its bytes, a `Blob` with its type, a `FormData` as `multipart/form-data`, a `URLSearchParams` as form data, anything else as UTF-8 text, and a `Content-Type` the page set goes out as written; `new URLSearchParams(new FormData(form))` has the fields of the form, as it has the pairs of whatever lists some, and an element, a `FormData` and a `URLSearchParams` say by `Object.prototype.toString` what they are, by which libraries such as axios choose how to send a thing; a response reads back as received through `arrayBuffer()`, `blob()` and `body`, and `text()` decodes UTF-8 (XHR's `responseText` the response's charset). XHR and beacons use the native fetch core, so replacing `window.fetch` cannot intercept them. A document requests each stylesheet once and answers its other uses -- an `@import` read again, a render projection -- with what that request got, a failure included. A linked or `@import`ed stylesheet reaches `getComputedStyle`, `cssRules` and the render projection only as `text/css` (a quirks-mode document may also apply a same-origin or CORS response of another type, unless it is `nosniff`), so a no-cors sheet request cannot read another site's credentialed HTML or JSON. A frame's classic-script `import()` is the frame's request, resolved against the frame's URL and checked against the frame's policy. Without a transport, the cookie-less fallback client applies the same header gates but no CORS or redirect modes. |
| Documents of other origins | ✔ | ✔ Judged from the documents' request contexts, never from `location` or an attribute: a cross-origin frame — any frame with an opaque origin (sandboxed, `file:`) included — is withheld from `contentDocument` (but for an unsandboxed `data:` frame, which the page that has it may reach into, kept from earlier releases; HTML makes the two cross-origin, and the frame reaches nothing of the page), and `contentWindow`, `window.frames` and `MessageEvent.source` give a script its cross-origin window: one object per frame, which answers only `window`, `self`, `frames`, `parent`, `top`, `opener`, `length`, `closed`, `close`, `focus`, `blur`, `postMessage`, its child frames by index and by name and a `location` it can only navigate, and throws `SecurityError` for everything else; a cross-origin window reached another way throws `SecurityError` on `document`; `MessageEvent.origin` is the sender's real origin; a linked sheet another origin served without CORS applies, but its `cssRules`, `insertRule` and `deleteRule` throw `SecurityError`; `document.cookie` throws `SecurityError` for a script of another origin. A frame's scripts, an XHTML document's included, its jobs (microtasks, reactions, `await`s, timers, module scripts), and the listeners, observers and custom element reactions the bridge calls for it, run as the frame and are dropped once it has navigated away or left the page; those of the page's run as the page, also when a frame's script sets them off. What a frame of another origin declares under a name that the page has too, a function or a `var`, is its own, and the page keeps what it has. What a frame's script makes is its document's -- `new Image()`, `new Option()`, a fragment, what a range parses, clones or extracts, a custom element -- and so are the selection, a label's control, the path of an event and the names `customElements` has defined: none of them leads it to the page's document. A document it makes with `createHTMLDocument` or `createDocument` goes by the frame's origin. An address in a frame goes by the frame's document, whether a script reads it (`a.href`, `img.src`, `styleSheets[i].href`, `Response.redirect()`) or it is loaded, submitted to or navigated to: by its `<base>`, else its URL, which its `pushState` moves, else -- a `srcdoc` or `about:blank` document, sandboxed or not -- the base its container's document had when it was made. In a `data:` document and in one a script made, a relative address names nothing and reads as written. So a frame of another origin cannot read off a link where the page is, but for a sandboxed `srcdoc` one, which inherits that, as in a browser. Nor does a `<base>` widen the policy of the frame it is in: `'self'` is where a document came from. A web document never has a local file read for it — scripts, modules, stylesheets, frames and workers alike. |
| Download interception, new-window policy | ✔ | ✖ |

## Known gaps

Found while the window was brought level with Chromium, and not fixed yet. Each says what is wrong
and where the fix would go.

- **Anchored boxes the layout engine does not place.** A box in the subset Broiler.Layout's anchor
  placement takes (`IsMvpNativeAnchorBox`) is placed by the renderer, for what is drawn and for what a
  script measures. The bridge places any other, in both: a menu with a gap to its button, by a margin or a
  `calc()` around `anchor()`, or as wide as that, by `anchor-size()`, or one with a fallback. It takes a
  layout to know where the button is, so a page with such a menu open can take two at first, and again when
  the button has moved (`DomBridge/AnchorResolver/PlacedBoxes.cs`). They are of a page on which nothing is
  scrolled, and a script is told that a box has gone from there as far as its anchor. That is not so for one
  that is stretched from its anchor to the edge of the window, or at the end of its area, or for which
  another `@position-try` rule fits on the scrolled page. A press finds these all the same, where they are
  drawn. A menu that nothing contains has the room of the page, and one in a box that scrolls that of what is
  in the flow there, as in Chromium. But its `right` and its `bottom`, and a percentage without an area, count
  from the window, and from what the box shows. And neither turns a box to the other side for a keyword of
  `position-try-fallbacks`, such as `flip-block`, or for an area that stands there in place of a rule. In a
  rule, a `var()` and a flow-relative name, such as `margin-block`, do not count.
- **Where an anchored box still goes otherwise**, measured. An anchor that is transformed counts where it is laid
  out, where Chromium goes by what is drawn. And a popover with an `anchor()` or an `anchor-center` that names no
  anchor goes by the button that showed it, where Chromium 159 asks for a `position-anchor: auto` besides.
- **Fixed anchor placement resolved by the bridge.** When the bridge writes fixed insets into the render markup,
  the host keeps drawing the menu at those insets during a viewport scroll. The bridge updates the placement
  when it serializes the page again.

- **Anchors in frames.** A frame's top layer is stamped into the markup the frame is rendered from, but
  nothing in a frame's document resolves `anchor()`, `position-area` or a popover's implicit anchor.
- **Indexed option entries.** `delete options[i]` and `delete select[i]` answer `true` and take nothing
  away, and their entries are described read-only; Chromium answers `false` (a `TypeError` in strict
  code) and describes them `writable: true`. Both come from JSEAL's exotic contract, which describes
  every handler entry read-only and gives an indexed deletion the ordinary path (Broiler.JSeal
  `docs/jseal.md`).
- **A select-one with nothing selected.** A script's `selectedIndex = -1` leaves no option selected,
  and the markup a host renders then marks none -- which is also what a select with nothing marked looks
  like, whose first option is selected. A host that draws its own drop-down shows the first option;
  Chromium draws the select blank. The markup needs a way to say "none".
- **What `element.style` still takes and says otherwise**, measured. A value that is not valid is ignored where
  Broiler.CSS.Dom knows what the property takes (`CssDeclarationValidator`), and declared elsewhere, as with
  `color = 'nocolor'`. A shorthand and its longhands are kept side by side, so `marginTop = null` takes nothing away
  from `margin = '1px'`. A value is said as it was written, `RED`, and not in Chromium's form. And what is no
  property, such as `style.foo` or `style['--x']`, gets into the `style` attribute.
- **The numbers of `progress`, `meter` and `li`.** Their `value` is the text of the attribute, so it is `"50"` and not
  `50`, and `null` is written as the word. `max`, `min`, `low`, `high`, `optimum` and `position` are missing, so
  `progress.max = 100` is lost.
- **What `document.write()` writes in parts.** Each call is parsed on its own. So a link that is written in three
  calls is empty and has its text after it, and a table has its rows after it. In Chromium a call goes on where the
  last one has ended, and so does the page. And what is written stays in the element that its script is in, also a
  block in a `<p>`, which that ends in Chromium.
- **The `overflow` of controls and replaced elements.** In Chromium a text field, a drop-down, an `iframe`,
  an `embed` and an `object` compute to `overflow: clip` whatever the page says, an image, a video and a
  canvas do where it says nothing, and an `hr` and an `svg` to `hidden`. Here `getComputedStyle()` answers
  what the page says, or `visible`. And an `all: unset` does not take from a modal dialog, a popover or a
  list box what the user agent's sheet gives it. Both would go into `UsedOverflowOf`
  (`DomBridge/HitTesting.cs`), by which a box scrolls and clips as well.
- **One policy at run time.** `ScriptEngine` runs a document under its own `<meta>` policy when it
  declares one, otherwise under the one the host set (`Csp`): a policy the host delivered -- a header,
  or a `javascript:` document's inherited one -- is dropped when the document declares its own, where
  CSP enforces every policy. Frames already keep a set (`ContentSecurityPolicySet`); the page should too.
- **Removing a frame that holds focus.** The pre-removal hook blurs a focused element taken out of its
  document, but `DomRemoval.Removes` does not look into a frame's document, so removing an `iframe`
  whose document holds focus moves no focus and fires nothing. Not measured in Chromium yet.
- **What does not load a frame**, measured, in the page and in a frame. `setAttribute()` with a `src` or a `srcdoc`,
  the removal of a `srcdoc` and an object's new `data` change the attribute and load nothing: only the properties
  `src` and `srcdoc` do (`IframeElementBinding.SetFrameAttribute`). Nor does a `<meta http-equiv="refresh">` in a
  frame, a `src` that is a `javascript:` URL, or a frame's move to another place, for which Chromium loads it anew.
  A frame without a `src` gets no `load`, where Chromium fires that in the call that inserts the frame. And one with
  `loading="lazy"` loads with the others.
- **What does not run in a frame**, measured. The handlers of the window that a `<body>` has as attributes, such as
  `onload` and `onmessage`: a page that submits its form with `<body onload="document.forms[0].submit()">`, as one on
  the way to a bank does, stays where it is in a frame. The scripts that a frame's script inserts, those of a
  `<template>` too, as `ScriptInsertionRunner` listens to the page's document alone. Those that `document.write()`
  writes, which do not run in the page either, and `document.close()` brings what was written into a frame no
  `load`. And a `<template shadowrootmode>` in the markup of a frame stays a template.
- **What a script finds that is inserted with other nodes**, measured. The children of a fragment go in one after the
  other, and a script among them runs as it goes in, so what is behind it is not there yet. In Chromium it is.
- **What the scripts of a frame in a frame have drawn.** The renderer is handed what the page's own frames have
  become (`ProjectScriptedFrameDocuments`, `DomBridge/Serialization.Rendering.cs`), and what `srcdoc` frames in them
  have. A frame in a frame that has a `src` it reads anew, as it was served.
- **What else says that it is loaded**, measured. Of what a `<link>` loads, style sheets alone say so, also those that
  it only preloads (`DomBridge/LinkLoads.cs`): in Chromium a preloaded script, a `modulepreload`, a `prefetch` and a
  `<style>` get a `load` as well. A link in the markup is told once the document has had its `DOMContentLoaded`, and
  there as soon as its sheet has come. What waits for one by a promise in a frame that is loading goes on after the
  `load` of the frame, and there before it. And here a sheet is loaded and applied whatever `type` its link has.
- **How deep frames go.** Chromium loads each frame in tasks of its own, and stops at a thousand of them in a page.
  Here the frames of a document load one inside the other before its `load`, so they also stop at 32 documents, and a
  document whose frames go on adding others or navigating without an end gets its `load` after twenty rounds of them
  (`DomBridge/NestedFrames.cs`).
- **`eval` refused by a policy throws `Error`.** On Broiler.JS the eval stub (`ScriptEngine.cs`) throws a
  plain `Error`, on every page, where Chromium throws `EvalError`; `new Function` gets the realm's
  `SyntaxError`. Its comment says what retiring the stub would take. On Broiler.VM both get the `SyntaxError`.
- **Web storage lives as long as the page.** `localStorage` and `sessionStorage` are in-memory areas
  built with each page's window, so nothing carries over to the next page, where Chromium keeps
  `localStorage` for the origin and its partition, and `sessionStorage` for the tab. A frame that shares
  the page's areas also shares the page's two `Storage` objects, where each Chromium window has its own
  over the same area, so `frames[0].localStorage === localStorage` holds here. A store the host supplies,
  keyed by the storage keys `DomBridge/WebStorage.cs` computes, would close the first.
- **Streaming request bodies.** A `ReadableStream` body is sent as its string conversion; Chromium
  sends one only with `duplex: 'half'`, and refuses it otherwise with a `TypeError`.
- **What a page that sends a form still finds otherwise**, measured. `form.elements` cannot be gone through with
  `for…of` or a spread, has no `item()` and no `namedItem()`, and has the first of several controls of one name, so
  `form.elements.choice.value` is the first radio button's and not the chosen one's. `form[0]` is missing. And
  `new URLSearchParams(form)`, which throws in Chromium, has the members of the form for parameters. `formData()` of a
  request or a response takes any body for a URL-encoded one, also one that is `multipart/form-data`, and a `Headers`
  cannot be gone through either. A link has no `pathname`, `search`, `hash` or `host`, without which axios 0.x does
  not load.
- **The rest of Web Crypto.** `crypto.subtle` does digests and AES-GCM with a raw key only. .NET's
  `AesGcm` takes a 96-bit IV and a tag of 96 bits or more, so another IV length or a 32- or 64-bit tag is
  an `OperationError` where Chromium computes it. `crypto.subtle` reads `undefined` outside a secure
  context, where Chromium has no such property at all (`'subtle' in crypto` is `true` here).
- **`getRandomValues` fills one byte per element.** A `Uint16Array` or `Uint32Array` gets values below
  256 (`CryptoBinding.GetRandomValues` sets each element to a random byte); Chromium fills every byte.
- **`frames` is not the window.** In a browser `frames === window`. Here a window's `frames` is a list of
  its frames that answers every other member from the window, so `frames.performance` and
  `frames.x = 1` act on the window, but the two are not one object, and a frame's bare `frames` is the
  page's list: every document shares the one global object, which cannot be given indexed lookup.
- **What the performance timeline does not record.** Paint, event-timing and visibility entries are not
  kept. Resource Timing has no entry for an image (images are fetched by the renderer, not here), a
  `data:` URL or a fetch that failed; the connection's own phases are not observed, so an entry reports
  them where a browser reports a reused connection's, at the fetch's start; and the transport
  decompresses below what the bridge sees, so a compressed response reports its decoded size as its
  encoded size and no `contentEncoding`. Without the navigation's start from the host the time origin is
  taken when the document is attached, after the host's fetches, which are clamped to it. A frame's
  `performance.now()` and `timeOrigin` are the page's, and a frame's navigation entry reports none of its
  timings.
- **No `Referer`.** No request carries one, so a frame's `document.referrer` is empty where Chromium
  names the page that contains it -- its URL, or its origin for a frame of another origin and for
  `srcdoc`.
- **What the page keeps in a global is every frame's to read.** Every document shares the one global object, so
  a frame's script, of another origin too, sees what the page's declares, and a node among it leads to the
  page's document; `document.cookie` alone asks whose script reads it (`DomBridge/Network.cs`). What the bridge
  itself hands a frame does not lead there (`DomBridge/DocumentOwnership.cs`). Nor does a frame of another origin
  put a function or a `var` of its own in the place of the page's (`Runtime/RedeclaredGlobals.cs`), but one of the
  same origin does, and any frame with a `let`, a `const` or a `class`. A function of the page that a
  frame's script calls runs as that script: its `window`, its `document` and a bare `scrollTo()` or
  `addEventListener()` in it are the frame's. A realm for each document would close it.
- **What a `<base>` does not move.** The scripts in a page's markup, and those its script inserts, come from
  beside the page (`ScriptExtractionService`, `ScriptInsertionRunner`); the ones in a frame's markup come from
  the frame's base. A relative `<base>` is resolved anew after `pushState`, where a browser resolves it once.
  No node has a `baseURI`, a frame's document has no `URL` or `documentURI`, and `form.action` and `iframe.src`
  read as they are written, in the page too.
- **What a frame's document does not have.** `importNode`, `createDocumentFragment`, `createAttribute`,
  `createAttributeNS`, `insertBefore`, `replaceChild`, `replaceChildren`, `writeln`, `getAnimations` and
  `exitFullscreen` are on the page's document only (`SubDocumentBinding.Build`), so a frame's script that calls
  one throws; and a frame's `createElement` answers a plain element for a custom element's name, upgraded once
  it is inserted. There is no `DOMParser`, for the page either.
- **What another root element leaves behind.** When a script gives the page another root, all that is read of the
  page goes by that, and the window stays as far down as it was. A frame is at the top then, where Chromium
  leaves it as it was, too (`DomBridge/ScrolledBoxes.cs`). A root that is not an `<html>` does not scroll.
  `document.replaceChildren(next)` gives the page another root at once, where Chromium refuses a second one as
  long as the first is there.
- **Long tasks are this engine's.** A task runs as long here as this engine takes, which for script is
  far longer than a browser takes, so a page sees long tasks a browser would not have. Every document
  shares one thread, and a task that touches two documents is shared out between them by the time spent
  in each window's context; a document of another origin is told nothing of another's long tasks, as a
  browser that isolates it in a process of its own tells it nothing.
- **Handlers that are not quite Chromium's.** `<body onselectionchange>` is the body's own, and hears a
  field's `selectionchange` on its way up; Chromium makes it the document's, as
  `IsWindowReflectingBodyHandler` (`DomBridge/Events.cs`) makes `<body onscroll>` the window's.
  `<div onfullscreenchange="…">` runs, where Chromium runs the property alone
  (`DomBridgeUtils.InlineEventAttributeNames`). An element of a namespace that is not HTML's, SVG's or
  MathML's has every handler, being an `SVGElement` here (`DomBridgeUtils.InterfaceNameFor`); Chromium
  gives it Fullscreen's only.
- **Where an `on…` handler runs among its target's listeners.** A handler runs after its target's
  listeners, wherever it was set; Chromium runs it where it was first set among them, so a
  `<body onscroll>` the parser set runs before a `scroll` listener a script added to the window later.
  Removing an `on…` attribute also leaves its handler, where Chromium clears it. The first is in
  `EventDispatchBinding.FireListeners` and `FireWindowListeners`, the second in
  `AttributesBinding.RemoveAttributeLikeRemoveAttribute`.
- **What a component with a slot shows of its own.** A shadow tree with a `<slot>` in it is not drawn: the
  renderer gets the component's children in its place (`DomBridge/ShadowDom.cs`). So only those are hit, and
  a button of the component that is not around a slot cannot be clicked, though Tab reaches it. Nor does the
  renderer get the component's sheets: what they hide in a slot is drawn all the same, though it is not hit,
  as in Chromium. A `pointer-events: none` or a `display: none` around the slot does not count for what is
  in it, neither drawn nor hit. The hit test follows what is drawn (`DomBridgeUtils.DrawnContentOf`) and
  changes with it.
- **When a component is made and told.** One in the content of a `<template>`, or in a document without a
  window, is made there, and one that has been moved about outside the document is made at once; in Chromium
  they wait until they come into the page. A component is told in the middle of a call such as `append()` that
  moves it, so what it changes then can get in the call's way. With `innerHTML`, `outerHTML`, `innerText` and
  `outerText` it is told when they are done, as in Chromium (`DomBridge.ChangeChildren`).
- **A component that fills its slots itself.** A slot has no `assign()`. In a shadow tree that is attached with
  `slotAssignment: 'manual'` its `assignedNodes()` is empty, and what is hit and focused goes by the names of
  the slots all the same.
- **What a press or a Tab still does not do**, in a component or not, measured in Chromium. What is in a
  disabled button does not keep its mouse events to itself; a select or a date field pressed with the mouse,
  or its label, does not match `:focus-visible`, nor does what a script focuses after a click on something
  that takes no focus; a modal dialog in a hidden element stays hidden, where Chromium's own style sheet makes
  it visible; and Tab from an element that is no stop itself, with a negative `tabindex`, starts over at the
  top of the page.
- **What is in a scrolled box still looks different** from Chromium in places, measured with the renderer; a
  script has these right, and a press goes by where they should be. Broiler.HTML cuts off an absolutely
  positioned element at the edge of a box that it is in and not laid out in, and draws a table row by row, so a
  cell that sticks to the edge goes under the rows that come by. Broiler.Browser draws a frame over the page:
  the box around it does not cut it off, a transform does not make it smaller, and a `zoom` does not make what
  is in it bigger. Broiler.Layout knows `overflow` as one keyword alone, so a box with an `overflow-y: auto`
  cuts off nothing before it is scrolled; then the markup gives it such a keyword. And of what is anchored to
  something that is scrolled out of sight, which Chromium hides, it hides what has a `position-area` alone, where
  a press still finds it. What the user selects there by dragging past the end of a line ends in the line that was
  at that place before the box scrolled: Broiler.Layout moves the words, and not the rectangles of the lines that
  they are in (`CssLineBox.Rectangles`).
- **What a turn of the wheel still does otherwise**, measured in Chromium with a wheel turned by hand. A number
  field with the focus does not count up and down. A box that snaps does so with each turn, where Chromium waits
  until the wheel has come to rest, and then goes on by as much as the last turn did: in a section that is
  taller than the box that leaves it up to one notch further on. And on a touchpad such a box goes on to its
  next place after a small move too, where Chromium goes back.
- **What a script still does not learn of an animation**, measured in Chromium. The computed style of an element does
  not say what `animate()` draws just now, and its `transitionDuration` is empty where a rule has the shorthand
  `transition`, which the cascade of Broiler.CSS does not take apart. It has nothing of `adoptedStyleSheets` either, so
  an animation or a transition of theirs is not heard. An `@keyframes` counts inside and outside of a component alike,
  and not only where its sheet is. `@starting-style` starts no transition. An `Animation` runs as soon as it is made:
  its `startTime` is there at once, and it is never `pending`. There is no constructor for an `Animation` or a
  `KeyframeEffect`, and no time but that of the page (`animation-timeline`). A change that somebody hears of away from
  where the page has changed -- of a sibling, by `:has()` or `:checked`, or by another sheet -- is looked for in 500
  elements until the user does something again (`DomBridge/StyleAnimations.cs`): on a page with much CSS a class can
  take all styles with it, and each takes a quarter of a millisecond.
- **An animation by `Date.now()` in a capture.** The engine has that clock, and the bridge cannot move it on with the
  waits that it skips (`Runtime/PageClock.cs`). So an animation that goes by it is captured where it has got to after
  1,000 frames. In a window, where the time is the real one, it comes to its end.
- **What the user cannot scroll.** The wheel scrolls boxes and frames (`DispatchWheel`), and nothing else of the
  user's does: the keys and a finger are the host's and scroll the page, and no box is drawn with scroll bars to
  drag. The wheel does not scroll a list box, whose options are drawn where they are laid out, nor the page in an
  `object`, nor a frame in a frame that has no `srcdoc`, which is not drawn as it is
  (`ProjectScriptedFrameDocuments`); it scrolls what is around them. Text that is directly in a box does not count
  for how far that goes, for a script either, as the layout does not say where text is: a box with nothing else in
  it, such as a plain `<pre>` or a text area, does not scroll, and one that has such a text at its end goes as far
  as the element before that. Nor does anything hold in place
  what a box shows when something is put in above that, as Chromium's scroll anchoring does.
- **What is fixed in a frame whose root element is transformed**, or contains its paint, is drawn in the window of
  that, where it goes with the document in Chromium. A press goes to what is drawn, so there it can reach something
  else than `elementFromPoint()` names. The markup would have to move it, as it does others (`FindMovesIn`,
  `DomBridge/Serialization.Scrolling.cs`).
- **What is somewhere else in a scrolled box**, to a script and a press too, because the layout has it there. A
  `thead`, `tbody`, `tfoot` or `tr` that sticks is off its place, scrolled or not: they have no boxes, so that
  their `offsetHeight` is 0 as well, and neither have the options of a list box, which do not move. The margin
  of a frame's body collapses with that of the frame, scrolled or not, so the frame is that much too low and
  what is in it that much too high; both are drawn where they belong. How far such a frame scrolls is right
  (`TryGetSharedScrollExtent`), and Broiler.Layout has the fix for the rest, unreleased. The items of a flex box
  with `flex-direction: row-reverse` are in the order of a `row`, though they start at the right end and
  overflow to the left, and `wrap-reverse` is taken for `wrap`.
- **How big the window of a frame is.** `innerWidth`, `innerHeight` and `matchMedia()` answer a frame's script
  for the window of the page (`SubWindowBinding.MirroredGlobals`). The media queries of a frame's sheets go by
  that, too, in the layout that a script and a press go by, though not where the frame is drawn.
- **Where a script is told that something is still differs** from Chromium in a few places, measured, each for what
  the layout says or leaves out. A frame in a page with a `zoom` has a root as many times too wide. Of a sticky box
  in a box that scrolls, and that is stuck to the end of that when the page opens, as by a `bottom: 0`, the layout
  does not say where it is without that: it is taken to follow what is before it in its block, or to be at the end
  of that when there is text between (`StartInFlow`). A range of text has the box of the element that the text is
  in. And what is in a closed `details` has a box without a width, or none, where Chromium answers the one that it
  would have.
- **How far a box scrolls** differs in places, measured. In Chromium what is transformed counts by where it is
  drawn, what is placed absolutely and laid out outside of the box does not count, and the padding at the end of
  the box comes after its own content but not after what goes over from further in. Here the first counts by where
  it is laid out, the second counts, and the padding comes after all of it (`MeasureScrollExtent`,
  `DomBridge/LayoutMetrics.cs`). A page that got shorter answers its old `scrollY` until something on it is
  measured: it is not laid out to say that. And on a page in quirks mode Broiler.Layout has the root and the body of
  a frame's document as high as the window of the page. A frame scrolls no further for that (`FillsWindow`), unless
  there is text directly in its body, but a script that measures the two is told so.
- **What is transformed otherwise.** The renderer draws nothing for the properties `translate`, `rotate` and
  `scale`, nor for the functions that turn something out of the plane, such as `rotateX()`; and it does not zoom
  the lengths in a `transform`, so that a `translate(30px)` moves by 30 pixels on a page with `zoom: 2`, and by 60
  in Chromium. A script and a press have it where it is drawn, and would follow Broiler.HTML in
  `ParseTransformFunctions` (`Animations.cs` in Broiler.HtmlBridge.DomBridgeUtils).
- **Shapes without a place.** A `path`, a `use`, a link in a drawing and a drawing in a drawing measure nothing, or
  are at the corner of the drawing around them, where the layout engine has them, and a press on one goes to that.
  A circle is hit in its corners too, and a shape where its drawing cuts it off (`DomBridge/LayoutMetrics.Svg.cs`).
- **What else has a fixed element in it.** One with a `filter`, a `backdrop-filter`, a `perspective`, a `translate`,
  `rotate` or `scale` or a `content-visibility: auto` does in Chromium, measured, and the fixed element goes with
  the page then. Here it is placed by the window, unless a `transform`, a `contain` or a `will-change: transform` is
  around it: Broiler.CSS's `CssContainingBlock.CreatedByTransformContainOrWillChange` tells the layout engine and
  the bridge so.
- **`offsetTop` under a body that is not in the corner.** The `offsetTop` and `offsetLeft` of what has the body for
  its `offsetParent` count from the edge of that, and the body's own from the corner of the document. In Chromium
  the first count from that corner unless the body is positioned, and the body's are 0 (measured), so under the
  margin that a body has when the page says nothing they are 8 pixels off here. The rects are right. The fix would
  go into `TryGetSharedOffset` (`DomBridge/LayoutMetrics.cs`).
- **Where an event says that it is.** Its `offsetX` and `offsetY` count from the border of its target as that is
  drawn. Chromium counts from inside the border, in the target's own pixels when it is transformed, and from the
  drawing that a shape is in; and a `mouseout` from something fixed says where that is, once the page has been
  scrolled under the pointer, and not where it was. What a scroll brings under a pointer that stays where it is is
  hovered with the next move that the host delivers, and not at once. And an image or a drawing that is a block is
  hit under the blocks after it that cover it, where Chromium has its content over their backgrounds.
- **Where a scroll to the focus still differs** from Chromium's, measured. The layout does not say where text is,
  so the lines a text area wraps into do not count, the caret of an editing host is taken to be on its first line,
  and a text area does not scroll to its caret itself. A box that is turned by a `transform` is scrolled by where
  things in it are drawn on the page, and not by where they are in the box, so it goes to the wrong place.
- **What is too wide for a box or a page that runs from right to left is on the wrong side of it.** The layout
  engine puts it to the right, where Chromium has it to the left, and what is in a flex box or in a line that is
  too long it puts from left to right. The box and the page scroll to the positions they have in Chromium, and a
  script is told that what is there is where Chromium has it (`LaidOutTooFar`, `DomBridge/FocusScrolling.cs`).
  It is drawn, and pressed, there once the box or the frame is scrolled to the left (`LaidOutAstray`,
  `DomBridge/Serialization.Scrolling.cs`), but for the text of a line that is too long and for what sticks to
  the side in a row. Before that, and on the page itself, it is drawn, and pressed, where the layout has it.
- **What a file input still does not do**, measured in Chromium. The files it holds, chosen once more, are a
  `cancel` there and nothing here. A press activates the frames of the same origin in the document pressed
  as well, so a page's script can open the picker of an input in one; here it activates that document and
  those around it (`DomBridge/UserActivation.cs`). And the request does not say that an input has
  `webkitdirectory`, for which Chromium's picker chooses a folder.
- **Pages that stay in memory, on Broiler.JS.** Once a script of a page has made an iterator of an array, a `Map` or a `Set`, as
  `for…of`, `var [a, b] = …` and `Promise.all()` do, all that the page has stays until the process ends, measured: 4 MB
  for an empty page, and its nodes and data on top. The engine files the page under `JSGenerator.IteratorPrototypes`
  and never takes it out, and with `matchAll()` under `JSRegExpStringIterator.Prototypes`, both static tables of
  Broiler.JS. A spread of an array does not do that, and nor do the scripts that the bridge runs itself
  (`ClosedPageTests`).
- **A flaky worker test.** `WorkerPortTests.AWorkersOwnChannelCopiesItsMessages` failed once, as
  `waiting`, in a full Release-VM run on a busy machine, and passed in two more full runs and five on
  its own: the worker's answer can miss the load window when the machine is loaded.

The separate [Sannysoft/CreepJS compatibility checklist](fingerprinting-compatibility-roadmap.md)
records the completed practical scope, remaining API limits and deferred realm/media work. It complements the
control-surface work below.

## What "finished" would mean

A single `HtmlControl` type a host constructs, gives a surface to draw on and an
`HttpMessageInvoker` to fetch with, and then drives entirely through named members:

- `Navigate`, `NavigateToString`, `Reload`, `Stop`, `GoBack`, `GoForward`, `Source`
- `NavigationStarting` (cancellable), `NavigationCompleted`, `DocumentTitleChanged`,
  `NewWindowRequested`, `ScriptDialogOpening`
- `ExecuteScriptAsync`, `AddScriptToExecuteOnDocumentCreated`, `AddHostObjectToScript`,
  `PostWebMessageAsJson` / `WebMessageReceived`
- `Document` — the live tree, because that is the MSHTML property worth keeping
- an engine selected at construction, because that is the property neither of them has

Nothing on that list needs a new engine or a new DOM. It is a facade over what this
component already does, plus three genuinely new pieces: **host-object projection**, a
**host↔page message channel**, and a **session history**.

## The order to build it in

1. **Name what exists.** `HtmlControl` over `ScriptEngine` + `InteractiveSession`:
   `NavigateToString`, `ExecuteScriptAsync`, `Document`, `CurrentHtml`. No new behaviour,
   so no new failure modes — and every later item lands on a type that already exists.
2. **Turn polling into events.** `TakePendingNavigation` becomes `NavigationStarting` with
   a `Cancel`. Keep the taking semantics underneath; they are why a request is not served
   twice.
3. **Session history** across documents. A page's own already is one
   (`TakeHistoryChanges`, `TraverseHistory`), and `NavigationKind` carries the `Assign` /
   `Replace` distinction the rest needs.
4. **Host objects and web messages.** Both are one question — how a CLR value crosses into
   a realm — and JSEAL is where the answer belongs, so that it holds for both providers
   rather than for Broiler.JS alone.
5. **Own the paint loop**, which is what makes it a *control* rather than a document
   runner, and which is the point at which `Broiler.Browser.Core` should get smaller.

## Why the engine choice is the interesting part

Every other HTML control in existence is a control *for one engine*. JSEAL means a host
can pick: `Broiler.HtmlBridge.Scripting` runs the page on Broiler.JS,
`Broiler.HtmlBridge.Scripting.Vm` runs it on the Broiler.VM JavaScript profile, and the DOM
bindings cannot tell which — that is enforced by
[`scripts/check-engine-neutrality.sh`](../scripts/check-engine-neutrality.sh) rather than
hoped for. A control API should surface that as a construction-time choice, not hide it.

See [jseal.md](jseal.md) for how the neutrality is kept.
