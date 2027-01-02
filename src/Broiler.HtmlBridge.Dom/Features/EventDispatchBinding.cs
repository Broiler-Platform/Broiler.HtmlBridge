using Broiler.JSeal;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The DOM event dispatch feature binding —
/// the capture → target → bubble propagation algorithm (DOM Events Level 3) over an
/// <see cref="EventPath"/>, the event object's propagation-control methods
/// (<c>stopPropagation</c>/<c>stopImmediatePropagation</c>/
/// <c>preventDefault</c>/<c>cancelBubble</c>/<c>returnValue</c>) and <c>composedPath()</c>. It reads
/// the listener store and the inline handler through the narrow <see cref="IEventDispatchHost"/>
/// contract; listener registration and inline-handler compilation stay in the bridge, and the
/// shared <c>InvokeEventListener</c> helper (also used by window/submit/messaging firing paths)
/// stays a bridge static.
/// </summary>
/// <remarks>
/// <para>
/// The JavaScript vocabulary is JSEAL's (<see cref="IJsRealm"/>): the event object is a
/// <see cref="JsValue"/> handle, its members are installed through the realm with the property
/// attributes they always had, and its propagation-control methods are realm methods closing over
/// the same dispatch-local flags they closed over before.
/// </para>
/// <para>
/// A registered listener is an <c>EventListenerRegistration</c>, whose listener field is a
/// <see cref="JsValue"/>, and it is invoked through <c>DomBridge.InvokeEventListener</c>, which the
/// window, form-submit and messaging firing paths share and which is where a listener turn is
/// bracketed for the entry trace. That invoker calls through the realm, in the same shape
/// <see cref="FireListeners"/> uses for the inline <c>on*</c> handler.
/// </para>
/// </remarks>
internal sealed class EventDispatchBinding(IEventDispatchHost host)
{
    private readonly IEventDispatchHost _host = host;

    /// <summary>
    /// Dispatches a DOM event on the given element with full capture → target → bubble propagation
    /// (DOM Events Level 3), through the shadow trees on its way (<see cref="EventPath"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The path ends at the target's own document, and then its window</b> (DOM §2.9, "get the
    /// parent": a document's parent is its window, for every event but <c>load</c>). It ended at the
    /// top document for every node, so an event inside a frame skipped the frame's document and
    /// reached the page's, and no window ever saw an element's event: a page delegating clicks from
    /// <c>window</c>, or a frame from its <c>document</c>, heard nothing.
    /// </para>
    /// <para>
    /// <b>It went from the elements of a shadow tree straight to the document</b>, past the shadow root and
    /// the host: a component that listens at its shadow root, as most do, heard no click in it, and neither
    /// did a page that listens at the component.
    /// </para>
    /// <para>
    /// A node of the page's that is in no document still gets the page's document at the head of its path, as it
    /// always did, and no window. The path of any other ends where its tree does, as every such path does in
    /// Chromium: a frame's node in no document, or in one its script made, had the page's document on its path,
    /// for the frame to find in <c>composedPath()</c> and for the page's listeners to hear the frame by.
    /// </para>
    /// </remarks>
    internal JsValue DispatchEventOnElement(DomNode target, JsValue evt)
    {
        var realm = _host.Realm;

        var typeVal = realm.GetProperty(evt, "type");
        // Only a string type names the event; anything else — including an object with a toString —
        // is "unknown", so no coercion runs here.
        var eventType = typeVal.IsString ? typeVal.AsString! : "unknown";

        var relatedValue = realm.GetProperty(evt, "relatedTarget");
        var relatedTarget = relatedValue.IsObject ? _host.FindNode(relatedValue) : null;
        var path = new EventPath(target, relatedTarget, realm.GetProperty(evt, "composed").AsBoolean);

        // The document the path ends at, the JS object that stands for it, and the window after it. The
        // document/window globals are read once per dispatch: a wrapper that is not an object is one that
        // has not been installed yet, and the path substitutes JS null for it.
        var documentNode = _host.DocumentNode;
        var documentWrapper = _host.DocumentWrapper;
        var window = JsValue.Missing;
        var detachedWindow = JsValue.Missing;
        var stops = path.Stops;
        if (stops.Count > 0)
        {
            var top = stops[^1].Node;
            if (top is DomDocument connected &&
                _host.TryGetDocumentTargets(connected, out var connectedWrapper, out var connectedWindow))
            {
                documentNode = connected;
                documentWrapper = connectedWrapper;
                if (!string.Equals(eventType, "load", StringComparison.Ordinal))
                    window = connectedWindow;
            }
            else if (top is not DomShadowRoot && ReferenceEquals(DomBridgeUtils.GetOwningDocument(target), documentNode))
            {
                if (!stops.Any(stop => ReferenceEquals(stop.Node, documentNode)))
                    path.Append(documentNode);
                detachedWindow = _host.WindowWrapper;
            }

            if (window.IsObject)
                path.Append(null);
        }

        var documentValue = documentWrapper.IsObject ? documentWrapper : JsValue.Null;

        var stopped = false;
        var immediateStopped = false;
        var prevented = realm.GetProperty(evt, "defaultPrevented").AsBoolean;
        var currentListenerPassive = false;
        var legacyCancelBubble = false;
        var legacyType = LegacyTypeOf(eventType) is { } old && realm.GetProperty(evt, "isTrusted").AsBoolean ? old : null;

        // Where the event is on its path, and what it names there; nowhere once it is over.
        var current = -1;
        DomNode? namedTarget = null, namedRelatedTarget = relatedTarget;

        JsValue Wrap(DomNode? node) =>
            node is null ? window : node == documentNode ? documentValue : _host.WrapNode(node);

        // Set up event object properties
        realm.SetProperty(evt, "eventPhase", JsValue.Number(0));

        realm.DefineMethod(evt, "stopPropagation", (in _) => EventStopPropagation(ref legacyCancelBubble, ref stopped));

        realm.DefineMethod(evt, "stopImmediatePropagation",
            (in _) => EventStopImmediatePropagation(ref immediateStopped, ref legacyCancelBubble, ref stopped));

        realm.DefineMethod(evt, "preventDefault",
            (in _) => EventPreventDefault(realm, currentListenerPassive, evt, ref prevented));

        realm.DefineAccessor(evt, "cancelBubble",
            (in _) => JsValue.Boolean(legacyCancelBubble),
            (in setCall) => EventSetCancelBubble(ref legacyCancelBubble, ref stopped, in setCall));

        realm.DefineAccessor(evt, "returnValue",
            (in _) => JsValue.Boolean(!prevented),
            (in setCall) => EventSetReturnValue(realm, currentListenerPassive, evt, ref prevented, in setCall));

        realm.DefineMethod(evt, "composedPath", (in _) =>
        {
            if (current < 0)
                return realm.NewArray([]);

            // At a node in no document it still ends with the top window, as it did, which gets no event.
            var objects = path.VisibleFrom(current).Select(stop => Wrap(stop.Node)).ToList();
            if (detachedWindow.IsObject)
                objects.Add(detachedWindow);
            return realm.NewArray([.. objects]);
        });

        // From the outside in, with the capture listeners, and back out, with the others. The event is at its
        // target both times, at the target and at the host of each shadow tree that is in.
        for (current = stops.Count - 1; current >= 0 && !stopped; current--)
            Visit(stops[current], capturePhase: true);

        var bubbles = realm.GetProperty(evt, "bubbles").AsBoolean;
        for (current = 0; current < stops.Count && !stopped; current++)
        {
            if (stops[current].IsAtTarget || bubbles)
                Visit(stops[current], capturePhase: false);
        }

        // Who keeps the event sees of it afterwards what is seen at the end of its path, however far it came.
        current = -1;
        if (path.EndsInShadowTree)
        {
            realm.SetProperty(evt, "target", JsValue.Null);
            realm.SetProperty(evt, "srcElement", JsValue.Null);
            if (relatedTarget is not null)
                realm.SetProperty(evt, "relatedTarget", JsValue.Null);
        }
        else if (stops.Count > 0)
        {
            Name(stops[^1].Target, stops[^1].RelatedTarget);
        }

        realm.SetProperty(evt, "currentTarget", JsValue.Null);
        realm.SetProperty(evt, "eventPhase", JsValue.Number(0));

        return JsValue.Boolean(!prevented);

        void Visit(in EventPath.Stop stop, bool capturePhase)
        {
            Name(stop.Target, stop.RelatedTarget);
            realm.SetProperty(evt, "eventPhase", JsValue.Number(stop.IsAtTarget ? 2 : capturePhase ? 1 : 3));
            realm.SetProperty(evt, "currentTarget", Wrap(stop.Node));

            // What has a listener for mousewheel and none for wheel hears the user's wheel by that name (measured). So it is with
            // webkitAnimationEnd and the others that had a prefix.
            var type = legacyType is not null && !HasListenerFor(stop.Node, window, eventType) && HasListenerFor(stop.Node, window, legacyType)
                ? legacyType
                : eventType;
            if (type != eventType)
                realm.SetProperty(evt, "type", JsValue.String(type));

            if (stop.Node is { } node)
                FireListeners(node, type, evt, capturePhase, ref immediateStopped, ref currentListenerPassive, ref prevented);
            else
                FireWindowListeners(window, type, evt, capturePhase, ref immediateStopped, ref currentListenerPassive, ref prevented);

            if (type != eventType)
                realm.SetProperty(evt, "type", JsValue.String(eventType));
        }

        void Name(DomNode seen, DomNode? seenRelated)
        {
            if (!ReferenceEquals(namedTarget, seen))
            {
                namedTarget = seen;
                var value = Wrap(seen);
                realm.SetProperty(evt, "target", value);
                realm.SetProperty(evt, "srcElement", value);
            }

            if (!ReferenceEquals(namedRelatedTarget, seenRelated) && seenRelated is not null)
            {
                namedRelatedTarget = seenRelated;
                realm.SetProperty(evt, "relatedTarget", Wrap(seenRelated));
            }
        }
    }

    /// <summary>
    /// Dispatches <paramref name="evt"/> at a window itself -- its <c>focus</c> and <c>blur</c> --
    /// whose path is the window alone: its capture listeners, then the rest and its <c>on…</c>
    /// handler. Answers whether it was not cancelled.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <param name="evt">The event.</param>
    /// <param name="targetOverride">
    /// What the event names as its target in place of the window: the document, for the <c>load</c> and
    /// <c>pageshow</c> HTML fires with the legacy target override.
    /// </param>
    internal JsValue DispatchEventOnWindow(JsValue window, JsValue evt, JsValue targetOverride = default)
    {
        var realm = _host.Realm;
        var typeVal = realm.GetProperty(evt, "type");
        var eventType = typeVal.IsString ? typeVal.AsString! : "unknown";

        var stopped = false;
        var immediateStopped = false;
        var prevented = realm.GetProperty(evt, "defaultPrevented").AsBoolean;
        var currentListenerPassive = false;
        var legacyCancelBubble = false;

        var target = targetOverride.IsObject ? targetOverride : window;
        realm.SetProperty(evt, "target", target);
        realm.SetProperty(evt, "srcElement", target);
        realm.DefineMethod(evt, "stopPropagation", (in _) => EventStopPropagation(ref legacyCancelBubble, ref stopped));
        realm.DefineMethod(evt, "stopImmediatePropagation",
            (in _) => EventStopImmediatePropagation(ref immediateStopped, ref legacyCancelBubble, ref stopped));
        realm.DefineMethod(evt, "preventDefault",
            (in _) => EventPreventDefault(realm, currentListenerPassive, evt, ref prevented));
        realm.DefineMethod(evt, "composedPath", (in _) => realm.NewArray([window]));

        realm.SetProperty(evt, "eventPhase", JsValue.Number(2));
        realm.SetProperty(evt, "currentTarget", window);
        FireWindowListeners(window, eventType, evt, capturePhase: true, ref immediateStopped, ref currentListenerPassive, ref prevented);
        if (!immediateStopped)
            FireWindowListeners(window, eventType, evt, capturePhase: false, ref immediateStopped, ref currentListenerPassive, ref prevented);

        realm.SetProperty(evt, "currentTarget", JsValue.Null);
        realm.SetProperty(evt, "eventPhase", JsValue.Number(0));
        return JsValue.Boolean(!prevented);
    }

    /// <summary>What <c>wheel</c> was called before it had a standard. Chromium has it still.</summary>
    internal const string LegacyWheelType = "mousewheel";

    /// <summary>What an event of <paramref name="type"/> was called before it had a standard, if Chromium has that name still.</summary>
    internal static string? LegacyTypeOf(string type) => type switch
    {
        "wheel" => LegacyWheelType,
        "animationstart" => "webkitAnimationStart",
        "animationiteration" => "webkitAnimationIteration",
        "animationend" => "webkitAnimationEnd",
        "transitionend" => "webkitTransitionEnd",
        _ => null,
    };

    /// <summary>Whether there is a listener or a handler for <paramref name="type"/> at <paramref name="node"/>, or at <paramref name="window"/> when that is null.</summary>
    private bool HasListenerFor(DomNode? node, JsValue window, string type) => node is null
        ? _host.WindowListeners(window, type) is { Count: > 0 } || _host.WindowEventHandler(window, "on" + type).IsObject
        : _host.GetEventListeners(node).TryGetValue(type, out var listeners) && listeners.Count > 0 || _host.InlineEventHandler(node, type).IsObject;

    /// <summary>
    /// Whether anything on the path of an event of <paramref name="eventType"/> at <paramref name="target"/> hears it: a
    /// listener or an <c>on…</c> handler. An event that nothing hears need not be made.
    /// </summary>
    /// <param name="bubbles">Whether the event bubbles. What is around the target hears one that does not on its way in alone.</param>
    /// <param name="composed">Whether it leaves the shadow tree that it is in.</param>
    /// <param name="canCancel">Whether only what can cancel it counts: not what is passive.</param>
    internal bool IsHeard(DomNode target, string eventType, bool bubbles, bool composed, bool canCancel = false)
    {
        var stops = new EventPath(target, relatedTarget: null, composed).Stops;
        foreach (var stop in stops)
        {
            var node = stop.Node!;
            var isHeardBack = bubbles || stop.IsAtTarget;
            if (_host.GetEventListeners(node).TryGetValue(eventType, out var listeners) && Hears(listeners, isHeardBack) ||
                isHeardBack && _host.InlineEventHandler(node, eventType).IsObject &&
                !(canCancel && _host.IsInlineEventHandlerPassive(node, eventType)))
            {
                return true;
            }
        }

        return stops[^1].Node is DomDocument document &&
               _host.TryGetDocumentTargets(document, out _, out var window) && window.IsObject &&
               (_host.WindowListeners(window, eventType) is { } ofWindow && Hears(ofWindow, bubbles) ||
                bubbles && _host.WindowEventHandler(window, "on" + eventType).IsObject &&
                !(canCancel && EventListenerBinding.IsPassiveByDefault(eventType, target: null)));

        bool Hears(List<EventListenerRegistration> listeners, bool isHeardBack) =>
            listeners.Exists(listener => (isHeardBack || listener.Capture) && !(canCancel && listener.Passive));
    }

    /// <summary>
    /// Fires registered listeners for the given event type on a single element.
    /// When <paramref name="capturePhase"/> is <c>true</c>, only capture listeners fire.
    /// When <c>false</c>, only bubble listeners fire.
    /// </summary>
    private void FireListeners(DomNode el, string eventType, JsValue evt,
        bool capturePhase, ref bool immediateStopped, ref bool currentListenerPassive, ref bool prevented)
    {
        if (_host.GetEventListeners(el).TryGetValue(eventType, out var listeners))
        {
            EventListenerBinding.InvokeListeners(listeners,
                listener => DomBridgeUtils.InvokeEventListener(_host.Realm, listener, evt, "DomBridge.dispatchEvent"),
                ref immediateStopped, ref currentListenerPassive, capturePhase);
        }

        // Fire inline event handler (on* property) — fires after addEventListener listeners on the target,
        // and during bubble phase on ancestors (like a bubble listener).
        if (!immediateStopped && !capturePhase && _host.InlineEventHandler(el, eventType) is { IsObject: true } handler)
            FireInlineHandler(handler, evt, _host.IsInlineEventHandlerPassive(el, eventType), ref currentListenerPassive, ref prevented);
    }

    /// <summary>
    /// Fires <paramref name="window"/>'s listeners for the given event type -- its capture listeners
    /// before the path's, and the rest, and its <c>on…</c> handler, after it. The handler comes after the
    /// listeners, or where it has a place among them (<see cref="EventListenerRegistration.IsHandlerPlace"/>).
    /// </summary>
    private void FireWindowListeners(JsValue window, string eventType, JsValue evt,
        bool capturePhase, ref bool immediateStopped, ref bool currentListenerPassive, ref bool prevented)
    {
        var listeners = _host.WindowListeners(window, eventType) ?? [];
        var snapshot = listeners.ToArray();
        var place = capturePhase ? -1 : Array.FindIndex(snapshot, static registration => registration.IsHandlerPlace);
        var beforeHandler = place < 0 ? snapshot.Length : place;
        Action<JsValue> invoke = listener => DomBridgeUtils.InvokeEventListener(_host.Realm, listener, evt, "DomBridge.window.dispatchEvent");

        EventListenerBinding.InvokeListeners(
            listeners, snapshot.AsSpan(0, beforeHandler), invoke, ref immediateStopped, ref currentListenerPassive, capturePhase);

        if (!immediateStopped && !capturePhase)
        {
            var handler = _host.WindowEventHandler(window, "on" + eventType);
            FireInlineHandler(handler.IsFunction ? handler : JsValue.Missing, evt, EventListenerBinding.IsPassiveByDefault(eventType, target: null), ref currentListenerPassive, ref prevented);
        }

        EventListenerBinding.InvokeListeners(
            listeners, snapshot.AsSpan(beforeHandler), invoke, ref immediateStopped, ref currentListenerPassive, capturePhase);
    }

    /// <summary>
    /// Calls an <c>on…</c> handler, with the object it is on as <c>this</c>, and cancels the event when
    /// it returns <see langword="false"/> (HTML §8.1.8.1, "the event handler processing algorithm").
    /// </summary>
    /// <remarks>
    /// It was called with itself as <c>this</c>, and what it returned was dropped: a link whose
    /// <c>onclick</c> ends in <c>return false</c> -- the commonest way an old page says "do not follow
    /// me" -- was followed anyway.
    /// </remarks>
    /// <param name="passive">Whether the handler is passive, as a listener in its place would be, and cancels nothing.</param>
    private void FireInlineHandler(JsValue inlineHandler, JsValue evt, bool passive, ref bool currentListenerPassive, ref bool prevented)
    {
        if (!inlineHandler.IsObject)
            return;

        currentListenerPassive = passive;
        var realm = _host.Realm;
        try
        {
            var receiver = realm.GetProperty(evt, "currentTarget");
            var returned = realm.Invoke(inlineHandler, receiver.IsObject ? receiver : inlineHandler, [evt]);
            if (returned.IsBoolean && !returned.AsBoolean)
                EventPreventDefault(realm, currentListenerPassive, evt, ref prevented);
        }
        catch (Exception ex) { RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.dispatchEvent", $"Inline handler error: {ex.Message}", ex); }
        finally
        {
            currentListenerPassive = false;
            DomBridgeUtils.RunJobsAfterCallback(realm);
        }
    }

    // -------- Event object propagation-control methods --------

    private static JsValue EventStopPropagation(ref bool legacyCancelBubble, ref bool stopped)
    {
        stopped = true;
        legacyCancelBubble = true;
        return JsValue.Undefined;
    }

    private static JsValue EventStopImmediatePropagation(ref bool immediateStopped, ref bool legacyCancelBubble, ref bool stopped)
    {
        stopped = true;
        immediateStopped = true;
        legacyCancelBubble = true;
        return JsValue.Undefined;
    }

    private static JsValue EventPreventDefault(IJsRealm realm, bool currentListenerPassive, JsValue evt, ref bool prevented)
    {
        if (!currentListenerPassive && realm.GetProperty(evt, "cancelable").AsBoolean)
        {
            prevented = true;
            realm.SetProperty(evt, "defaultPrevented", JsValue.True);
        }

        return JsValue.Undefined;
    }

    private static JsValue EventSetCancelBubble(ref bool legacyCancelBubble, ref bool stopped, in JsCall setCall)
    {
        if (setCall.Length > 0 && setCall[0].AsBoolean)
        {
            legacyCancelBubble = true;
            stopped = true;
        }

        return JsValue.Undefined;
    }

    private static JsValue EventSetReturnValue(IJsRealm realm, bool currentListenerPassive, JsValue evt, ref bool prevented, in JsCall setCall)
    {
        if (setCall.Length > 0 && !setCall[0].AsBoolean && !currentListenerPassive &&
            realm.GetProperty(evt, "cancelable").AsBoolean)
        {
            prevented = true;
            realm.SetProperty(evt, "defaultPrevented", JsValue.True);
        }

        return JsValue.Undefined;
    }
}
