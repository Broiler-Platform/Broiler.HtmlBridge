using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Broiler.Dom;
using Broiler.JSeal;
using Broiler.HtmlBridge.Logging;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// <c>EventTarget.prototype</c>'s three methods, routed to whichever listener store the receiver
/// actually uses — so a node, a document and the window are the <c>EventTarget</c>s they already
/// claim to be.
/// </summary>
/// <remarks>
/// <para>
/// The realm's <c>EventTarget</c> (<c>Polyfills/event-target.js</c>) keeps the listeners of what it has constructed. A DOM
/// wrapper is an ordinary object and never
/// one of those, so borrowing the prototype method threw: <c>node instanceof EventTarget</c>
/// answered <see langword="true"/> — the interface graph says so — while
/// <c>EventTarget.prototype.addEventListener.call(node, 'x', fn)</c> was a
/// <c>TypeError</c>. The bridge's own
/// <c>addEventListener</c> was a separate function installed as an own property of every wrapper, so
/// <c>node.addEventListener === EventTarget.prototype.addEventListener</c> was
/// <see langword="false"/> where a browser says <see langword="true"/>.
/// </para>
/// <para>
/// That is not only a shape difference. Borrowing the prototype method is what a library does when
/// it cannot trust the instance's own — <c>EventTarget.prototype.addEventListener.call(el, …)</c> is
/// ordinary defensive code — and here it threw rather than registering, so the listener was silently
/// never added.
/// </para>
/// <para>
/// <b>Routing by receiver.</b> The replacement resolves
/// the receiver in three steps: the window object, then any registered node wrapper — which covers
/// elements, text, comments, fragments <em>and</em> the document, since the document's wrapper is
/// registered as its node's and its listener store is the same per-node one — and otherwise
/// delegates to the function that was there, whose receiver is <c>new EventTarget()</c> or an object of a class that
/// extends it.
/// </para>
/// <para>
/// With one function serving every receiver, the per-wrapper copies are redundant and are gone: a
/// text or comment node now carries no own properties at all, and
/// <c>node.addEventListener === EventTarget.prototype.addEventListener</c> holds. The
/// <c>length</c> of each is Web IDL's — <c>2</c>, <c>2</c>, <c>1</c>, measured against Chromium —
/// where the copies advertised <c>3</c>, <c>3</c>, <c>1</c>.
/// </para>
/// <para>
/// <b>The routing table names no engine type, and the fallback is expressible in JSEAL.</b> A JSEAL
/// call frame exposes the arguments it was supplied as a span, and <c>Invoke(function, thisValue,
/// arguments)</c> takes one, so handing the call back to the function that was there before is a
/// single line. A routed method can only be realm-minted if every body it reaches takes a JSEAL
/// frame, which the three window operations and the three node ones do.
/// </para>
/// <para>
/// The receiver resolution is JSEAL too: the registry is asked with the handle and the window test is
/// handle equality (<see cref="RouteEventTargetMethod"/>). The per-wrapper copies
/// <c>DomBridge/JsObjects.cs</c> and <c>JsObjects.NonElementNodes.cs</c> install are realm-minted
/// over the same <see cref="JsCall"/> bodies the routed methods call, so there is no twin.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// Whether <c>EventTarget.prototype</c> carries the routed methods, which is what lets a wrapper
    /// stop installing its own. A wrapper minted before the realm is up still installs them.
    /// </summary>
    private bool _eventTargetRoutingReady;

    /// <summary>
    /// Installs <c>EventTarget</c>, and replaces its prototype's <c>addEventListener</c>, <c>removeEventListener</c>
    /// and <c>dispatchEvent</c> with versions that route by receiver.
    /// </summary>
    /// <remarks>
    /// The three functions the interface came with are read out first and captured, because the very
    /// next thing this does is overwrite them; each routed method keeps its own so that a receiver
    /// this bridge does not own still reaches the one that was there.
    /// </remarks>
    internal void RegisterEventTargetRouting()
    {
        var realm = Realm;
        realm.EvaluateHostScript(PolyfillAssets.EventTarget, "polyfill:event-target");

        var proto = PrototypeHandleOfInterface("EventTarget");
        var plainAdd = realm.GetProperty(proto, "addEventListener");
        var plainRemove = realm.GetProperty(proto, "removeEventListener");
        var plainDispatch = realm.GetProperty(proto, "dispatchEvent");

        RouteEventTargetMethod(proto, "addEventListener", 2, plainAdd,
            (in JsCall call, DomNode node) => Dom.Features.EventTargetBinding.AddEventListener(this, node, in call),
            (in JsCall call) => Dom.Features.WindowEventTargetBinding.AddEventListener(this, in call));

        RouteEventTargetMethod(proto, "removeEventListener", 2, plainRemove,
            (in JsCall call, DomNode node) => Dom.Features.EventTargetBinding.RemoveEventListener(this, node, in call),
            (in JsCall call) => Dom.Features.WindowEventTargetBinding.RemoveEventListener(this, in call));

        RouteEventTargetMethod(proto, "dispatchEvent", 1, plainDispatch,
            (in JsCall call, DomNode node) => Dom.Features.EventTargetBinding.DispatchEvent(this, node, in call),
            (in JsCall call) => Dom.Features.WindowEventTargetBinding.DispatchEvent(this, in call));

        _eventTargetRoutingReady = true;
    }

    /// <summary>A prototype method's body once the receiver has been resolved to a DOM node.</summary>
    private delegate JsValue NodeEventTargetOperation(in JsCall call, DomNode node);

    /// <summary>A prototype method's body for the window receiver, which is not a node.</summary>
    private delegate JsValue WindowEventTargetOperation(in JsCall call);

    /// <summary>
    /// Installs one routed method on <c>EventTarget.prototype</c>, keeping the one that was there as the
    /// fallback for a receiver this bridge does not own.
    /// </summary>
    /// <remarks>
    /// The property is enumerable, configurable and writable — the attributes the three it replaces
    /// carry and the ones Web IDL asks for on a prototype — so only the <em>body</em> of each
    /// changes, not its descriptor. The declared <c>length</c> is Web IDL's, measured against
    /// Chromium: 2, 2, 1.
    /// </remarks>
    private void RouteEventTargetMethod(JsValue proto, string name, int length, JsValue plainMethod,
        NodeEventTargetOperation onNode, WindowEventTargetOperation onWindow)
    {
        Realm.DefineValue(proto, name, Realm.NewMethod(name, (in call) =>
        {
            // A non-object receiver is neither the window nor a node, so neither is looked for. The
            // window test is handle equality, which for an object compares the kind and then the
            // reference the handle carries. The receiver and the window root come out of the same
            // provider wrapping the same engine object, so their kinds cannot differ, and this asks
            // exactly what comparing the two underlying references asks.
            // The global object -- the receiver of a bare `addEventListener(…)`, or none at all in strict
            // code -- answers for the window whose script is running: a frame's script listens to its own
            // window, whose method keeps the frame's listeners, and not to the page's.
            if (call.This == WindowHandle || call.This.IsNullish)
            {
                return TryGetFrameWindowForGlobalCall(in call, out var frameWindow)
                    ? CallOnFrameWindow(frameWindow, name, in call)
                    : onWindow(in call);
            }

            if (call.This.IsObject)
            {
                // A frame's `parent` or `top` is the page's window, whichever script calls through it.
                if (_subWindows.IsTopView(call.This))
                    return onWindow(in call);

                if (_jsObjects.TryGetNode(call.This, out var node))
                    return onNode(in call, node);
            }

            return InvokePlainEventTargetMethod(plainMethod, in call);
        }, length));
    }
}

/// <summary>
/// DOM event dispatch — capture → target → bubble propagation and
/// element validity checks used during form-submission events.
/// </summary>
public sealed partial class DomBridge
{
    // addEventListener/removeEventListener registration semantics (option parsing, the
    // duplicate-registration check and match-by-listener+capture removal) live in the
    // EventListenerBinding feature module (Broiler.HtmlBridge.Dom.Features).

    // Constraint validation (checkValidity/reportValidity) is DomBridge/FormSubmission.cs's.

    /// <summary>
    /// Compiles all <c>on*</c> HTML attributes (e.g. <c>onclick="code"</c>) on the given
    /// element into functions stored in the bridge-owned inline event handler state.
    /// Only compiles attributes that have not already been compiled.
    /// </summary>
    private void CompileInlineEventAttributes(DomElement element)
    {
        foreach (var eventName in InlineEventAttributeNames)
        {
            // The window's handler, which is compiled once, when the page is attached (InstallWindowReflectingBodyHandlers)
            // or a frame's document gets to its body (InstallFrameBodyLoadHandler): the element's map is not where it is
            // kept, so compiling it here would replace whatever a script has since set on the window.
            if (IsWindowReflectingBodyHandler(element, eventName))
                continue;

            var attrName = $"on{eventName}";
            if (TryGetNsAttribute(element, null, attrName, out _, out var code) &&
                !string.IsNullOrEmpty(code) &&
                !GetInlineEventHandlers(element).ContainsKey(eventName))
            {
                CompileInlineEventAttribute(element, attrName, code);
            }
        }
    }

    /// <summary>
    /// Compiles a single <c>on*</c> attribute value into a function and stores it in the
    /// bridge-owned inline event handler state. An attribute that is no event handler is left alone, and a value that
    /// is not the body of a function leaves no handler.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The compile goes through the realm, and the store holds what the realm answered.</b>
    /// <see cref="IJsSource.EvaluateClassicScript"/> is the right call and not merely the available
    /// one: HTML §8.1.5.1 makes an event-handler content attribute subject to the
    /// <c>script-src</c>/<c>unsafe-inline</c> decision taken above rather than to <c>eval</c>'s, so
    /// the Content-Security-Policy check stays where it is and the evaluation here is unconditional.
    /// </para>
    /// <para>
    /// <b>Not <see cref="IJsSource.EvaluateHostScript"/>, deliberately.</b> The host member's promise
    /// is "JavaScript this repository authored", and the wrapper this builds around the page's
    /// statements — a pair of parentheses and a parameter list — does not make the program this
    /// repository's. If it did, the promise would have no content at all, since any call site could
    /// satisfy it by wrapping. The statements inside are the page's and the page can tell.
    /// </para>
    /// <para>
    /// <b>It is not a cosmetic re-labelling on every engine.</b> On a provider whose only compiler is
    /// a registered artifact provider, the host-script mark is the permission to compile and is held
    /// for the whole evaluation; the classic-script permit is spent by the one compile it authorises
    /// and suspends that mark while it runs. So this moves a page's program off the permission meant
    /// for source this repository authored, which is the distinction
    /// <see cref="IJsSource.EvaluateClassicScript"/> was added to make, and this was the only site
    /// handing that permission source text the page wrote. It is not the only way the page's code can
    /// run while the mark is held: host script that calls a function the page wrote or replaced lends
    /// it the mark, as <c>broiler:window-onload</c> does with the page's <c>onload</c>.
    /// </para>
    /// <para>
    /// The handle is stored as it is: the map in <c>DomBridge/RuntimeStates.cs</c> holds handles and
    /// the dispatch path (<c>Features/EventDispatchBinding.cs</c>) takes the handle as it is, so the
    /// function dispatch runs is the one compiled here.
    /// </para>
    /// </remarks>
    internal void CompileInlineEventAttribute(DomElement element, string attrName, string code)
    {
        if (_realm is not { } realm || string.IsNullOrEmpty(code) || attrName.Length <= 2) return;
        var eventName = AsciiToLower(attrName[2..]);
        var windowsHandler = IsWindowReflectingBodyHandler(element, eventName);
        if (!IsEventHandlerName(eventName)) return;

        // The handler that was there stays, a script's or an earlier value's (Chromium, measured).
        if (!AllowsInlineEventHandler(element, code, used: windowsHandler)) return;

        try
        {
            // SVG 1.1 §16.2.2 names the event object `evt` inside an event-handler attribute,
            // where HTML §8.1.5.1 names it `event`. Both are real: an element in SVG content is
            // reached through the SVG rule, and the SVG test suites are written to it —
            // `<svg onload="domTest(evt)">` calling a function defined in a <script> inside the
            // fragment is the entry point of every conformance-checkers/html-svg case. With only
            // `event` bound, `evt` was undefined, the handler threw before its first statement,
            // and the page kept the red "not supported" state the handler exists to clear.
            //
            // The alias is added for SVG content only. Binding `evt` on an HTML element would
            // shadow a page's own global of that name inside its handlers, which no browser does.
            var svgEventAlias = IsInSvgContent(element) ? "var evt = event; " : string.Empty;

            // One constant label rather than one per handler: it is the location a stack frame
            // reports, and a label that varied with the event name would give the engine's code
            // cache a different key for every attribute compiling the same wrapper shape.
            //
            // It lost its `broiler:` prefix with the member. This repository labels some of the source
            // it authored that way -- `broiler:window-onload`, `broiler:dataset` -- and a stack frame
            // naming a page's own onclick that way pointed a reader at the wrong author on the one line
            // they had to go on.
            //
            // The code can end in a comment, which goes on to the end of its line.
            var fn = NewHandler(
                realm, code, $"(function(event) {{ {svgEventAlias}{code}\n}})", LabelOf(element.OwnerDocument, "inline-event-handler"));
            if (fn.IsFunction && windowsHandler)
                SetWindowReflectedHandler(element, eventName, fn);
            else if (fn.IsFunction)
            {
                SetInlineEventHandler(element, eventName, fn, passive: false);
                (InlineStyleStateFor(element).UnusedEventHandlers ??= new(StringComparer.OrdinalIgnoreCase))[eventName] = code;
            }
        }
        catch (Exception ex)
        {
            // The one that was there goes too, as the attribute does not say that any more.
            ((Dom.Features.IEventHandlerReflectorHost)this).RemoveInlineEventHandler(element, eventName);
            RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.CompileInlineEventAttribute",
                $"Failed to compile on{eventName} handler: {ex.Message}", ex);
        }
    }

    // By label and source: a function that answers a new handler with that source.
    private static readonly ConditionalWeakTable<IJsRealm, Dictionary<(string Label, string Source), JsValue>> HandlerFactories = [];
    private const int MostHandlerFactories = 1_000;

    /// <summary>A new function with <paramref name="source"/>, whose body is <paramref name="code"/>.</summary>
    /// <remarks>
    /// Every element has one of its own, and it is compiled once: a table that a page draws anew has the same handlers in
    /// every row, and a realm takes its time over each script and may keep it for good.
    /// </remarks>
    private static JsValue NewHandler(IJsRealm realm, string code, string source, string label)
    {
        var factories = HandlerFactories.GetOrCreateValue(realm);
        if (!factories.TryGetValue((label, source), out var factory))
        {
            RequireFunctionBody(realm, code);
            factory = realm.EvaluateClassicScript($"(function () {{ return {source}; }})", label);

            // A page may well give every row a text of its own.
            if (factories.Count == MostHandlerFactories)
                factories.Clear();
            factories.Add((label, source), factory);
        }

        return realm.Invoke(factory, JsValue.Undefined);
    }

    /// <summary>
    /// Throws a syntax error for <paramref name="code"/> that is not the body of a function by itself, and runs nothing of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b><c>}), hit(), (function () {</c> ran at once.</b> It closes the function it is put in, and that with what comes after
    /// it is a script which calls <c>hit()</c>. HTML parses the value by itself (HTML §8.1.8.1, "getting the current value of the
    /// event handler"). The seam can only evaluate, so the text first goes where it cannot get out.
    /// </para>
    /// <para>
    /// That is a labelled block in a function that nobody calls, with a <c>break</c> to the label after the text. What closes
    /// the block leaves the <c>break</c> outside, which is an error before anything of the script runs. It cannot open
    /// another block with that label, as the label is the hash of the text.
    /// </para>
    /// <para>
    /// A block is stricter than a body in one thing: in it a name cannot be a <c>var</c> and a function. Such a handler is refused.
    /// </para>
    /// </remarks>
    private static void RequireFunctionBody(IJsRealm realm, string code)
    {
        // Nothing else closes a function, and most handlers have none.
        if (!code.Contains('}'))
            return;

        var label = "body" + Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(code.AsSpan())));
        realm.EvaluateClassicScript($"(function(event) {{ {label}: {{ {code}\nbreak {label}; }} }})", "inline-event-handler");
    }

    /// <summary>
    /// The events that an element has an <c>on…</c> attribute for in Chromium 159 besides those of HTML's GlobalEventHandlers
    /// and those that the bridge fires. Here only a script does.
    /// </summary>
    private static readonly string[] OtherEventHandlerNames =
        ["beforecopy", "beforecut", "beforepaste", "command", "contentvisibilityautostatechange", "installresult", "scrollsnapchange",
         "scrollsnapchanging", "touchcancel", "touchend", "touchmove", "touchstart", "webkitfullscreenchange", "webkitfullscreenerror"];

    /// <summary>Whether the <c>on…</c> attribute for <paramref name="eventName"/> is an event handler, on whichever element it is.</summary>
    /// <remarks>
    /// <b>Any was, when a script set it.</b> A filter lets <c>onfoo</c> or <c>onshown.bs.modal</c> pass, as neither means anything
    /// in a browser, and the code ran with the next event of that type which a script fired.
    /// </remarks>
    private static bool IsEventHandlerName(string eventName) =>
        InlineEventAttributeNames.Contains(eventName) ||
        GlobalEventHandlerNames.Contains("on" + eventName) ||
        OtherEventHandlerNames.Contains(eventName);

    /// <summary>
    /// Stores the <c>on<paramref name="eventName"/></c> handler of <paramref name="node"/>. The body has its own for the
    /// wheel, and one that is written in the markup cancels it, as the parser makes that before it is the body; one that a
    /// script sets there is passive (measured).
    /// </summary>
    private void SetInlineEventHandler(DomNode node, string eventName, JsValue handler, bool passive)
    {
        var state = InlineStyleStateFor(node);
        state.InlineEventHandlers[eventName] = handler;
        state.UnusedEventHandlers?.Remove(eventName);
        if (passive)
            (state.PassiveEventHandlers ??= new(StringComparer.OrdinalIgnoreCase)).Add(eventName);
        else
            state.PassiveEventHandlers?.Remove(eventName);
    }

    /// <summary>
    /// The <c>on<paramref name="eventName"/></c> handler of <paramref name="node"/>, which something is about to run or read, or
    /// missing. One that its attribute gave goes for good if it may not run where the node is by now.
    /// </summary>
    private JsValue InlineEventHandlerOf(DomNode node, string eventName)
    {
        var state = InlineStyleStateFor(node);
        if (!state.InlineEventHandlers.TryGetValue(eventName, out var handler))
            return JsValue.Missing;

        if (state.UnusedEventHandlers is { } unused && unused.Remove(eventName, out var code) &&
            node is DomElement element && !AllowsInlineEventHandler(element, code, used: true))
        {
            state.InlineEventHandlers.Remove(eventName);
            return JsValue.Missing;
        }

        return handler;
    }

    /// <summary>
    /// Whether <paramref name="code"/> in an <c>on…</c> attribute may be the handler of <paramref name="element"/>, by the document
    /// that it is in.
    /// </summary>
    /// <param name="element">The element with the attribute.</param>
    /// <param name="code">The attribute's value.</param>
    /// <param name="used">Whether something runs or reads the handler, rather than gives the element its attribute.</param>
    /// <remarks>
    /// <para>
    /// <b>The page's policy judged them all.</b> So the handlers of a frame ran that its own policy forbids, and those of a
    /// document from the network did not when the page's forbade them, which does not bind such a document.
    /// </para>
    /// <para>
    /// Chromium asks when the attribute is set and again when the handler is first used, and never after that (measured with
    /// elements that go from one document to another). A document without a window, which a script made,
    /// runs none, but an element keeps the attribute's handler until it is in one that does. One that its frame has replaced
    /// gives none at all.
    /// </para>
    /// </remarks>
    private bool AllowsInlineEventHandler(DomElement element, string code, bool used)
    {
        var document = GetOwningDocument(element);
        if (!ReferenceEquals(document, _document) && GetFrameForContentDocument(document) is null)
            return !used && !_replacedDocumentContexts.TryGetValue(document, out _);

        return !RunsNoScript(element) && PoliciesOf(document).Policies.All(policy => policy.AllowsInlineEventHandler(code));
    }

    /// <summary>
    /// Whether <paramref name="node"/>'s <c>on<paramref name="eventName"/></c> is the window's: a body
    /// element of the page's document reflects the window's <c>onscroll</c>, and one of a frame's document that
    /// window's <c>onload</c> (HTML, "determining the target of an event handler"), as content attribute and as property.
    /// </summary>
    /// <remarks>
    /// A viewport scroll is fired at the document and bubbles to the window, so it never reaches the body,
    /// and <c>&lt;body onscroll&gt;</c> compiled as the body's own handler never ran. Measured in Chromium:
    /// the attribute, <c>document.body.onscroll</c> and the same on a body a script created all set
    /// <c>window.onscroll</c>, and each reads it back. Only <c>onscroll</c> is taken here, the handler a
    /// viewport scroll needs; the set's other members stay the body's own, and the page's <c>&lt;body onload&gt;</c>
    /// has the load sequence's path. Of a frame's it is <c>onload</c> alone, which goes to the frame's window and
    /// never to its body (DomBridge/FrameLoad.cs). A body in another document -- a template's, or a parsed one --
    /// keeps its own too.
    /// </remarks>
    private bool IsWindowReflectingBodyHandler(DomNode node, string eventName) =>
        eventName is "scroll" or "load" &&
        node is DomElement element &&
        string.Equals(element.TagName, "body", StringComparison.OrdinalIgnoreCase) &&
        IsHtmlNamespace(element) &&
        (eventName == "scroll"
            ? ReferenceEquals(element.OwnerDocument, _document)
            : GetFrameForContentDocument(element.OwnerDocument) is not null);

    /// <summary>The window's handler that <paramref name="body"/> reflects (<see cref="IsWindowReflectingBodyHandler"/>), or <c>null</c>.</summary>
    private JsValue WindowReflectedHandler(DomNode body, string eventName)
    {
        if (GetFrameForContentDocument(body.OwnerDocument) is not { } frame)
            return PageWindowHandler("on" + eventName);

        return _browsingContexts.TryGetSubWindow(frame, out var window) ? FrameWindowHandler(window, "on" + eventName) : JsValue.Null;
    }

    /// <summary>Sets the window's handler that <paramref name="body"/> reflects; anything but an object clears it.</summary>
    private void SetWindowReflectedHandler(DomNode body, string eventName, JsValue handler)
    {
        if (GetFrameForContentDocument(body.OwnerDocument) is not { } frame)
        {
            SetPageWindowHandler("on" + eventName, handler);
            return;
        }

        var window = _subWindows.GetOrCreate(frame);
        SetFrameWindowHandler(window, "on" + eventName, handler);

        // One that is set after this is after the listeners there are by then.
        if (!handler.IsObject && _eventTargets.TryGetTargetListeners(window, out var byType) && byType.TryGetValue(eventName, out var listeners))
            listeners.RemoveAll(static registration => registration.IsHandlerPlace);
    }

    /// <summary>
    /// Compiles the page's <c>&lt;body onscroll&gt;</c> into the window's handler, once, when the page is
    /// attached (<see cref="IsWindowReflectingBodyHandler"/>).
    /// </summary>
    private void InstallWindowReflectingBodyHandlers()
    {
        if (_document.Body is { } body &&
            TryGetAttribute(body, "onscroll", out var code) &&
            !string.IsNullOrEmpty(code))
        {
            CompileInlineEventAttribute(body, "onscroll", code);
        }
    }
}
