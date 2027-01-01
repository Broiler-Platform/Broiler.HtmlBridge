using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A frame's document loading: its <c>readyState</c>, and the <c>readystatechange</c>,
/// <c>DOMContentLoaded</c>, <c>load</c> and <c>pageshow</c> that tell its scripts it has.
/// </summary>
/// <remarks>
/// <para>
/// <b>A frame's document never loaded.</b> It had no <c>readyState</c>, and nothing fired any of these
/// for it, so a frame's script that waited for its document or its window to load waited for ever --
/// or, listening without naming a window, heard the page's. The page's own document goes through
/// them in <see cref="FireWindowLoadEvent"/>.
/// </para>
/// <para>
/// <b>In Chromium's order, measured.</b> The frame's scripts run with the document <c>loading</c>. Then
/// it goes <c>interactive</c> and gets <c>DOMContentLoaded</c> (which bubbles to the frame's window). The
/// links and the frames in it load (DomBridge/LinkLoads.cs, NestedFrames.cs), it goes <c>complete</c>, and the frame's window gets
/// <c>load</c>, whose target is the document, and its <c>onload</c>. The page's frame element gets
/// <c>load</c> next (<see cref="FireSubDocumentOnload"/>), and the frame's window gets <c>pageshow</c>
/// last. Each runs as the frame's script.
/// </para>
/// <para>
/// <b>The <c>onload</c> of its <c>&lt;body&gt;</c> never ran.</b> It was kept as a handler of the body, and nothing fires
/// <c>load</c> there. It is the window's (<see cref="InstallFrameBodyLoadHandler"/>).
/// </para>
/// <para>
/// <b>A script can end it before that</b>, by sending the frame elsewhere or taking it out of the page while
/// the document loads. The document goes <c>complete</c> at once, and there is no more to it: its later scripts
/// do not run, and it gets none of the events it has not had, nor its element a <c>load</c>.
/// </para>
/// <para>
/// The frame's document is built and its scripts run at once, when the page first reaches the frame,
/// so it loads then; a browser loads it in a later task. A frame's module scripts run as jobs after
/// that, so they come after its <c>DOMContentLoaded</c> rather than before it.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>Where a frame's document is in its load.</summary>
    private sealed class FrameDocumentLoad
    {
        /// <summary><c>document.readyState</c>: <c>loading</c>, <c>interactive</c> or <c>complete</c>.</summary>
        public string ReadyState = "loading";

        /// <summary>Whether the frame's window is owed its <c>pageshow</c>, which follows the frame element's <c>load</c>.</summary>
        public bool PageShowPending;

        /// <summary>Whether the frame was in the page when the document began to load, and when that was last asked.</summary>
        public bool BeganInPage;

        /// <inheritdoc cref="BeganInPage"/>
        public bool InPage;

        /// <summary>Whether the load ended before the document had loaded, or there was nothing for the frame to load.</summary>
        public bool Ended;
    }

    /// <summary>Each frame document's load, weakly keyed so a document a frame navigated away from goes.</summary>
    private readonly ConditionalWeakTable<DomDocument, FrameDocumentLoad> _frameDocumentLoads = new();

    /// <summary><c>document.readyState</c> of <paramref name="document"/>: the page's, or a frame's.</summary>
    internal string ReadyStateOf(DomDocument document)
    {
        if (ReferenceEquals(document, _document))
            return _documentReadyState;

        // A document no frame loaded -- one a script made -- has nothing left to load.
        return _frameDocumentLoads.TryGetValue(document, out var load) ? load.ReadyState : "complete";
    }

    /// <summary>Starts a frame document's load, before its scripts run; a document already started keeps its state.</summary>
    /// <param name="empty">Whether the frame was left without the document it was to load, whose <c>load</c> then never comes.</param>
    private void BeginFrameDocumentLoad(DomElement container, DomDocument document, bool empty = false) =>
        _frameDocumentLoads.GetValue(document, _ =>
        {
            var inPage = IsFrameInPage(container);
            return new FrameDocumentLoad
            {
                BeganInPage = inPage,
                InPage = inPage,
                ReadyState = empty ? "complete" : "loading",
                Ended = empty,
            };
        });

    /// <summary>
    /// Whether the load of <paramref name="document"/> in <paramref name="container"/>'s frame has ended before it had
    /// loaded: the frame shows another document or was sent to one, or was taken out of the page since this was last
    /// asked, which ends the load here.
    /// </summary>
    private bool HasFrameDocumentLoadEnded(DomElement container, DomDocument document)
    {
        if (!ReferenceEquals(GetContentDocument(container), document) || !_frameDocumentLoads.TryGetValue(document, out var load) || load.Ended)
            return true;

        if (!load.InPage || IsFrameInPage(container))
            return false;

        EndFrameDocumentLoad(container, document, load);
        return true;
    }

    /// <summary>A script sends <paramref name="container"/>'s frame elsewhere: a document still loading there loads no further.</summary>
    private void EndFrameDocumentLoad(DomElement container)
    {
        if (GetContentDocument(container) is { } document &&
            _frameDocumentLoads.TryGetValue(document, out var load) && load.ReadyState != "complete")
        {
            EndFrameDocumentLoad(container, document, load);
        }
    }

    private void EndFrameDocumentLoad(DomElement container, DomDocument document, FrameDocumentLoad load)
    {
        load.Ended = true;
        if (load.ReadyState == "complete")
            return;

        load.ReadyState = "complete";
        TellFrame(container, _ => DispatchFrameDocumentEvent(document, FrameLoadEvent("readystatechange", bubbles: false)));
    }

    /// <summary>
    /// Makes the <c>onload</c> of a frame document's <c>&lt;body&gt;</c> the handler of the frame's window, when the document
    /// gets to that tag: after the scripts before it and before those in it.
    /// </summary>
    /// <remarks>
    /// In Chromium (measured) the handler takes the place of one that a script in the head set, a script in the body finds it
    /// as <c>window.onload</c> and can set another, and it runs before the listeners added after it: a page that starts from
    /// its <c>&lt;body onload&gt;</c> has started by the time they run.
    /// </remarks>
    private void InstallFrameBodyLoadHandler(DomElement container, DomDocument document)
    {
        if (document.Body is not { } body || !IsWindowReflectingBodyHandler(body, "load") ||
            !TryGetNsAttribute(body, null, "onload", out _, out var code) || string.IsNullOrEmpty(code) ||
            HasFrameDocumentLoadEnded(container, document))
        {
            return;
        }

        CompileInlineEventAttribute(body, "onload", code);
        if (!WindowReflectedHandler(body, "load").IsObject || !_browsingContexts.TryGetSubWindow(container, out var window))
            return;

        var byType = _eventTargets.TargetListenersForAdd(window);
        if (!byType.TryGetValue("load", out var listeners))
            byType["load"] = listeners = [];
        listeners.Add(new EventListenerRegistration(JsValue.Missing, capture: false) { IsHandlerPlace = true });
    }

    /// <summary>
    /// Finishes a frame document's load once its scripts have run: <c>interactive</c> and
    /// <c>DOMContentLoaded</c>, then the frames in it, then <c>complete</c> and the frame window's <c>load</c>.
    /// </summary>
    private void CompleteFrameDocumentLoad(DomElement container, DomDocument document)
    {
        if (_realm is null || !_frameDocumentLoads.TryGetValue(document, out var load) || load.ReadyState != "loading" ||
            HasFrameDocumentLoadEnded(container, document))
            return;

        // A frame that loads after the page has can still have the element that gets the focus (DomBridge/Autofocus.cs).
        AddAutofocusCandidates(document);

        load.ReadyState = "interactive";
        TellFrame(container, _ =>
        {
            DispatchFrameDocumentEvent(document, FrameLoadEvent("readystatechange", bubbles: false));
            if (!load.Ended)
                DispatchFrameDocumentEvent(document, FrameLoadEvent("DOMContentLoaded", bubbles: true));
        });
        if (HasFrameDocumentLoadEnded(container, document))
            return;

        LoadLinksOf(document);
        if (HasFrameDocumentLoadEnded(container, document))
            return;

        // One of them can take this frame out of the page, which does not keep it from having loaded (Chromium, measured).
        LoadFramesOf(document);
        load.InPage = IsFrameInPage(container);
        if (HasFrameDocumentLoadEnded(container, document))
            return;

        // Nor does it get its load in a frame that is on its way elsewhere.
        load.Ended = IsFrameAroundLeaving(container);
        load.ReadyState = "complete";
        TellFrame(container, window =>
        {
            DispatchFrameDocumentEvent(document, FrameLoadEvent("readystatechange", bubbles: false));
            if (load.Ended || !_browsingContexts.TryGetSubDocument(container, out var documentObject))
                return;

            load.PageShowPending = true;
            DispatchFrameWindowLoadEvent(window, FrameLoadEvent("load", bubbles: false), documentObject);
        });
        HasFrameDocumentLoadEnded(container, document);
    }

    /// <summary>
    /// Runs <paramref name="tell"/> as the script of <paramref name="container"/>'s frame, with its window. Not for a frame
    /// whose window nothing has built: it ran no script, so nothing listens to it.
    /// </summary>
    private void TellFrame(DomElement container, Action<JsValue> tell)
    {
        if (_browsingContexts.TryGetSubWindow(container, out var window) && window.IsObject)
            RunWithWindowContext(window, () => tell(window));
    }

    /// <summary>The frame window's <c>pageshow</c>, after the page's frame element has had its <c>load</c>.</summary>
    private void FireFramePageShow(DomElement container)
    {
        if (_realm is null ||
            GetContentDocument(container) is not { } document ||
            !_frameDocumentLoads.TryGetValue(document, out var load) || !load.PageShowPending ||
            !_browsingContexts.TryGetSubWindow(container, out var window) || !window.IsObject ||
            !_browsingContexts.TryGetSubDocument(container, out var documentObject))
        {
            return;
        }

        load.PageShowPending = false;
        var evt = FrameLoadEvent("pageshow", bubbles: false, "PageTransitionEvent");
        Realm.DefineValue(evt, "persisted", JsValue.False);
        RunWithWindowContext(window, () => DispatchFrameWindowLoadEvent(window, evt, documentObject));
    }

    private void DispatchFrameDocumentEvent(DomDocument document, JsValue evt)
    {
        try
        {
            _eventDispatch.DispatchEventOnElement(document, evt);
        }
        catch (Exception ex)
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.CompleteFrameDocumentLoad",
                $"Frame document event error: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// <c>load</c> or <c>pageshow</c> at a frame's window, with its document as the target: HTML fires
    /// both at the window with the legacy target override, so a listener's <c>e.target</c> is the
    /// document, and they reach no listener of the document.
    /// </summary>
    private void DispatchFrameWindowLoadEvent(JsValue window, JsValue evt, JsValue documentObject)
    {
        try
        {
            _eventDispatch.DispatchEventOnWindow(window, evt, documentObject);
        }
        catch (Exception ex)
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.CompleteFrameDocumentLoad",
                $"Frame window event error: {ex.Message}", ex);
        }
    }

    /// <summary>A trusted event of the load sequence: not cancelable.</summary>
    private JsValue FrameLoadEvent(string type, bool bubbles, string interfaceName = "Event") =>
        NewTrustedEvent(Realm, type, bubbles, cancelable: false, composed: false, InterfacePrototype(Realm, interfaceName));
}
