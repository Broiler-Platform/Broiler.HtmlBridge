using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;
using Broiler.HtmlBridge.Logging;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Sibling partial peeled out of <c>LayoutMetrics.cs</c> to keep it
/// under the 750-line guideline: the scrolling behaviour surface — <c>scrollIntoView</c> option/argument
/// parsing, element scroll-offset get/set with behaviour, scroll-event dispatch, visual-viewport
/// scroll/scale, and programmatic-scrollability / overflow analysis. Pure partial-class relocation —
/// no signature, accessibility, or logic change.
/// </summary>
public sealed partial class DomBridge
{
    // The per-element JS-visible scroll offset was
    // the Scroll slot of the process-static ElementRuntimeState table; it is now a per-bridge
    // instance table, so the scroll memo is owned by the session's bridge rather than the process.
    // Still an element-keyed ConditionalWeakTable, so a detached element's offset GCs with it, and
    // the cloneNode copy (see CloneDomElement) is preserved. All scroll-offset access is on the
    // bridge instance, so this needed no static-helper cascade (unlike the remaining concerns).
    private readonly ConditionalWeakTable<DomElement, ScrollRuntimeState> _scrollRuntimeStates = [];

    // Where the window is on the page. It is not the root element's: a script that gives the page another root leaves the
    // window where it is, and the old root is at the top (measured).
    private readonly ScrollRuntimeState _pageScroll = new();

    private ScrollRuntimeState ScrollStateFor(DomElement element) =>
        IsRootOfPage(element) ? _pageScroll : _scrollRuntimeStates.GetValue(element, static _ => new ScrollRuntimeState());

    /// <summary>
    /// A script's <c>scrollIntoView()</c>: puts <paramref name="element"/> where <paramref name="block"/> and
    /// <paramref name="inline"/> say, in every box and frame around it that scrolls and in the page
    /// (<see cref="BringIntoView"/>). They go by the writing mode and direction of the element itself, not of
    /// what it is in. Nothing scrolls to one that has no box (measured).
    /// </summary>
    private void ScrollElementIntoView(DomElement element, string block, string inline, string? behavior = null)
    {
        var (across, down) = ResolvePhysicalScrollIntoViewAlignments(element, block, inline);
        BringIntoView(element, ScrollAlignment.For(across), ScrollAlignment.For(down), behavior: behavior);
    }

    // -------- the scroll-option readers, and who actually calls them --------
    //
    // These answer one member of a ScrollToOptions/ScrollIntoViewOptions dictionary. The reads are the
    // realm's: a missing, null or undefined member means "leave this alone", and a member that is
    // present goes through the realm's own ToNumber and ToString, because that is the coercion a page
    // observes when it writes `scrollTo({ left: "100" })`. The handle's own rendering deliberately does
    // not run a page's toString, so it cannot be used here.
    //
    // NOTE: these are NOT shared with the other scrolling entry points. DomBridge/Hosts.Elements.cs is
    // the only caller in the tree; the window and sub-window contracts read their own options through
    // ScrollCoordinateOption/ScrollBehaviorOption in DomBridge/Hosts.Documents.cs, which is a second
    // copy of this reading rather than a use of it. DomBridge/Hosts.Window.cs forwards to that copy.
    // These members are instance rather than static by preference, not by constraint -- the pair in
    // Hosts.Documents.cs is static and takes the realm as a parameter.

    private double? ReadScrollCoordinateOption(JsValue options, string propertyName)
    {
        var value = Realm.GetProperty(options, propertyName);
        return value.IsNullish ? null : Realm.ToNumber(value);
    }

    private string? ReadScrollBehaviorOption(JsValue options) => ReadScrollStringOption(options, "behavior");

    private string? ReadScrollStringOption(JsValue options, string propertyName)
    {
        var value = Realm.GetProperty(options, propertyName);
        if (value.IsNullish)
            return null;

        var text = Realm.ToJsString(value);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>What <paramref name="block"/> and <paramref name="inline"/> are across and down, by the writing mode and direction of <paramref name="element"/>.</summary>
    private (string Horizontal, string Vertical) ResolvePhysicalScrollIntoViewAlignments(
        DomElement element, string? block, string? inline)
    {
        var props = GetComputedProps(element);
        var writingMode = props.GetValueOrDefault("writing-mode")?.Trim().ToLowerInvariant();
        bool isVerticalWritingMode = CssWritingMode.IsVertical(writingMode);
        bool isRtl = IsRightToLeft(element);

        var horizontal = ResolvePhysicalAxisAlignment(
            alignment: isVerticalWritingMode ? block : inline,
            startMapsToPhysicalStart: !isVerticalWritingMode
                ? !isRtl
                : writingMode?.EndsWith("-rl", StringComparison.Ordinal) != true);
        var vertical = ResolvePhysicalAxisAlignment(
            alignment: isVerticalWritingMode ? inline : block,
            startMapsToPhysicalStart: !isVerticalWritingMode || !isRtl);
        return (horizontal, vertical);
    }

    private double GetElementScrollOffset(DomElement element, bool vertical)
    {
        if (!CanProgrammaticallyScroll(element, vertical))
            return 0;

        return TryGetStoredScrollOffset(element, vertical, out var scrollOffset)
            ? scrollOffset
            : 0;
    }

    private (double Left, double Top) ResolveElementScrollOffsets(DomElement element, double? left = null, double? top = null, bool relative = false, bool clamp = true)
    {
        var currentLeft = GetElementScrollOffset(element, vertical: false);
        var currentTop = GetElementScrollOffset(element, vertical: true);

        // What is no number counts as 0, and so does an infinite one (CSSOM View, "normalize non-finite values").
        left = left is { } x && !double.IsFinite(x) ? 0 : left;
        top = top is { } y && !double.IsFinite(y) ? 0 : top;

        var nextLeft = left.HasValue ? (relative ? currentLeft + left.Value : left.Value) : currentLeft;
        var nextTop = top.HasValue ? (relative ? currentTop + top.Value : top.Value) : currentTop;

        if (!CanProgrammaticallyScroll(element, vertical: false))
            nextLeft = 0;
        if (!CanProgrammaticallyScroll(element, vertical: true))
            nextTop = 0;

        if (clamp)
        {
            var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(element);
            nextLeft = Math.Clamp(nextLeft, minLeft, maxLeft);
            nextTop = Math.Clamp(nextTop, minTop, maxTop);
        }

        // A mandatory snap container must come to rest on a snap position after any scroll,
        // so this is applied to the result of every scrolling entry point rather than to any
        // one of them (CSS Scroll Snap 1 §2). A non-snapping container is unchanged.
        //
        // This runs even under `clamp: false`, which is deliberate: snapping is a property of the
        // container, not of the API used to reach it, and a snap position is by definition inside the
        // scrollable range. Only the sub-window scroll contract (DomBridge/Hosts.Documents.cs) passes it:
        // the page window's and every element's scroll/scrollTo/scrollBy clamp. A caller that opts out
        // still gets no clamping on an ordinary scroll container — only on one that asked to snap.
        nextLeft = ResolveScrollSnapPosition(element, vertical: false, nextLeft);
        nextTop = ResolveScrollSnapPosition(element, vertical: true, nextTop);

        return (nextLeft, nextTop);
    }

    private void SetElementScrollOffsetsWithBehavior(DomElement element,
        double? left = null, double? top = null,
        bool relative = false, bool clamp = true,
        string? behavior = null)
    {
        if (!HasBoxToScroll(element))
            return;

        var trackVisualViewport = IsRootOfPage(element);
        var previousVisualPageLeft = trackVisualViewport ? GetVisualViewportPageOffset(vertical: false) : 0;
        var previousVisualPageTop = trackVisualViewport ? GetVisualViewportPageOffset(vertical: true) : 0;
        var previousLeft = GetElementScrollOffset(element, vertical: false);
        var previousTop = GetElementScrollOffset(element, vertical: true);
        var (targetLeft, targetTop) = ResolveElementScrollOffsets(element, left, top, relative, clamp);
        var target = ScrollTargetOf(element);
        var hadActiveSmoothScroll = _smoothScrollTokens.ContainsKey(target);
        var effectiveBehavior = ResolveScrollBehavior(element, behavior);
        if (hadActiveSmoothScroll && NormalizeScrollBehavior(behavior) != "smooth")
            effectiveBehavior = "instant";
        CancelSmoothScroll(element);

        if (string.Equals(effectiveBehavior, "smooth", StringComparison.OrdinalIgnoreCase))
        {
            var token = Interlocked.Increment(ref _smoothScrollTokenCounter);
            _smoothScrollTokens[target] = token;
            QueueFrameAction(() =>
            {
                if (_smoothScrollTokens.TryGetValue(target, out var activeToken) && activeToken == token)
                {
                    // The window goes on to where it was sent when its document has got another root element since (measured).
                    if ((target is DomDocument document ? document.DocumentElement : element) is { } scroller)
                    {
                        var queuedPreviousLeft = GetElementScrollOffset(scroller, vertical: false);
                        var queuedPreviousTop = GetElementScrollOffset(scroller, vertical: true);
                        var queuedPreviousVisualPageLeft = trackVisualViewport ? GetVisualViewportPageOffset(vertical: false) : 0;
                        var queuedPreviousVisualPageTop = trackVisualViewport ? GetVisualViewportPageOffset(vertical: true) : 0;
                        StoreScrollOffset(scroller, targetLeft, targetTop);
                        NotifyVisualViewportScrollIfNeeded(queuedPreviousVisualPageLeft, queuedPreviousVisualPageTop, trackVisualViewport);
                        PendScrollEventIfMoved(scroller, queuedPreviousLeft, queuedPreviousTop);
                        PendScrollEndEventIfMoved(scroller, queuedPreviousLeft, queuedPreviousTop);
                    }

                    _smoothScrollTokens.TryRemove(target, out _);
                }
            });

            // Approximate smooth scrolling with a visible intermediate frame before
            // finishing on the next queued frame.
            StoreScrollOffset(element, previousLeft + ((targetLeft - previousLeft) / 2.0), previousTop + ((targetTop - previousTop) / 2.0));
            NotifyVisualViewportScrollIfNeeded(previousVisualPageLeft, previousVisualPageTop, trackVisualViewport);
            PendScrollEventIfMoved(element, previousLeft, previousTop);
            return;
        }

        StoreScrollOffset(element, targetLeft, targetTop);
        NotifyVisualViewportScrollIfNeeded(previousVisualPageLeft, previousVisualPageTop, trackVisualViewport);
        PendScrollEventIfMoved(element, previousLeft, previousTop);
        PendScrollEndEventIfMoved(element, previousLeft, previousTop);
    }

    private void QueueFrameAction(Action callback) => _eventLoop.QueueFrameAction(callback);

    /// <summary>
    /// Where the page's viewport is scrolled to, as its <c>window.scrollX</c> and <c>scrollY</c> say: what a
    /// host follows when the page scrolls itself -- <c>scrollTo</c>, <c>scrollIntoView</c>, a fragment
    /// navigation, a change of focus.
    /// </summary>
    internal (double X, double Y) ViewportScroll => (PageScrollOffset(vertical: false), PageScrollOffset(vertical: true));

    /// <summary>Where the page is scrolled to on an axis: at its start when it has no root element.</summary>
    private double PageScrollOffset(bool vertical) => DocumentElement is { } root ? GetElementScrollOffset(root, vertical) : 0;

    /// <summary>
    /// The user scrolled the host's view of the page to (<paramref name="x"/>, <paramref name="y"/>): the
    /// page's viewport goes where the host shows it, and the page hears <c>scroll</c> and <c>scrollend</c>
    /// in the next frame -- one pair however many moves come before it, as a browser fires a user's scroll.
    /// Nothing of the page's runs in the call, which a host makes as it draws. Answers whether the page
    /// will hear it: nothing is queued for a page that does not listen.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The host's position is taken as it is.</b> The host lays the page out to show it and keeps its
    /// view inside what the page can scroll. The position used to be clamped here again, and the clamp read
    /// the page's scroll extents: a layout of the whole document whenever anything had changed since the
    /// last one, which a serialization always has. On a large page (html5test.com) that was seconds a
    /// wheel notch, on the thread the host draws on, to arrive where the host already was.
    /// </para>
    /// <para>
    /// <b>A scroll nobody listens to is no event.</b> Its frame was a step of the page, and a step ends
    /// in a serialization of the whole document -- on the same page, another second a notch, for events
    /// nothing heard.
    /// </para>
    /// </remarks>
    internal bool ScrollViewportTo(double x, double y)
    {
        if (_realm is null || DocumentElement is not { } root)
            return false;

        NoteDrawn(x, y);
        CancelSmoothScroll(root);
        if (AreClose(x, GetElementScrollOffset(root, vertical: false)) && AreClose(y, GetElementScrollOffset(root, vertical: true)))
            return false;

        StoreScrollOffset(root, x, y);
        if (!ScrollIsHeard(root))
            return false;

        PendScrollEvent(_pendingScrollTargets, root);
        PendScrollEvent(_pendingScrollEndTargets, root);
        return true;
    }

    // What a scroll fires in its frame (RunScrollSteps).
    private static readonly string[] ScrollEventTypes = ["scroll", "scrollend"];

    /// <summary>
    /// Whether anything hears a scroll of <paramref name="scroller"/>: a <c>scroll</c> or <c>scrollend</c> listener or
    /// <c>on…</c> handler on the event's path (<see cref="DispatchScrollEvent"/>), which for a viewport is the document and
    /// the window. <c>&lt;body onscroll&gt;</c> is the window's handler. Answering yes for nothing costs a step, answering
    /// no for a listener loses its event.
    /// </summary>
    private bool ScrollIsHeard(DomNode scroller)
    {
        var target = ScrollTargetOf(scroller);
        return ScrollEventTypes.Any(type => _eventDispatch.IsHeard(target, type, bubbles: target is DomDocument, composed: false));
    }

    /// <summary>
    /// What a scroll of <paramref name="scroller"/> is fired at: the element, or, when it is its document's root and so the
    /// viewport is what scrolled, its document. That is what scrolled also when the document has another root by the time.
    /// </summary>
    private static DomNode ScrollTargetOf(DomNode scroller) => scroller.ParentNode as DomDocument ?? scroller;

    // What changed its scroll position, and what ended scrolling, since the last frame, by what its events are
    // fired at, each once and in the order it first did: HTML's "pending scroll event targets" and CSSOM View's
    // scrollend targets. The next frame fires scroll at the one and then scrollend at the other ("run the scroll
    // steps"), as Chromium does in its rendering update -- not in the call that scrolled.
    private readonly List<DomNode> _pendingScrollTargets = [];
    private readonly List<DomNode> _pendingScrollEndTargets = [];
    private bool _scrollStepsQueued;

    private void PendScrollEvent(List<DomNode> targets, DomNode scroller)
    {
        var target = ScrollTargetOf(scroller);
        if (!targets.Contains(target))
            targets.Add(target);

        if (_scrollStepsQueued)
            return;

        _scrollStepsQueued = true;
        QueueFrameAction(RunScrollSteps);
    }

    private void ResetScrollSteps()
    {
        _pendingScrollTargets.Clear();
        _pendingScrollEndTargets.Clear();
        _scrollStepsQueued = false;
    }

    private void RunScrollSteps()
    {
        // The page is laid out before, and what that scrolls back is no scroll of its own.
        if (_realm is not null)
            GetPageScrollAfterLayout(vertical: true);

        _scrollStepsQueued = false;
        var scrolled = _pendingScrollTargets.ToArray();
        var ended = _pendingScrollEndTargets.ToArray();
        _pendingScrollTargets.Clear();
        _pendingScrollEndTargets.Clear();
        if (_realm is null)
            return;

        foreach (var target in scrolled)
            DispatchScrollEvent(target, "scroll");

        foreach (var target in ended)
            DispatchScrollEvent(target, "scrollend");
    }

    private void CancelSmoothScroll(DomElement element) => _smoothScrollTokens.TryRemove(ScrollTargetOf(element), out _);

    private void PendScrollEventIfMoved(DomElement element, double previousLeft, double previousTop)
    {
        if (AreClose(previousLeft, GetElementScrollOffset(element, vertical: false)) &&
            AreClose(previousTop, GetElementScrollOffset(element, vertical: true)))
            return;

        PendScrollEvent(_pendingScrollTargets, element);
    }

    private void PendScrollEndEventIfMoved(DomElement element, double previousLeft, double previousTop)
    {
        if (AreClose(previousLeft, GetElementScrollOffset(element, vertical: false)) &&
            AreClose(previousTop, GetElementScrollOffset(element, vertical: true)))
            return;

        PendScrollEvent(_pendingScrollEndTargets, element);
    }

    /// <summary>
    /// Fires <paramref name="eventType"/> for a scroll at <paramref name="target"/> (<see cref="ScrollTargetOf"/>):
    /// an element, without bubbling, or a document, whose viewport is what scrolled,
    /// bubbling to the window (CSSOM View, "run the scroll steps").
    /// </summary>
    /// <remarks>
    /// <para>
    /// A viewport's scroll was fired at the document element without bubbling and then at the window's
    /// listeners alone. So a bubbling listener on the document heard nothing, one on the document
    /// element heard what no browser gives it, and <c>&lt;body onscroll&gt;</c>, which HTML makes the
    /// window's handler, heard nothing either.
    /// </para>
    /// <para>
    /// Measured in Chromium with a wheel over the viewport: the window's capture listeners, the
    /// document's listeners and its <c>onscroll</c> at the target, then the window's other listeners and
    /// its <c>onscroll</c> -- which <c>&lt;body onscroll&gt;</c> sets -- with the document as the target
    /// and <c>bubbles</c> true throughout. Nothing on the document element or the body hears it.
    /// <c>scrollend</c> takes the same path.
    /// </para>
    /// <para>
    /// The bridge fires it in the page's context, so a listener in an iframe ran as the page's script. It runs as
    /// its own document's.
    /// </para>
    /// </remarks>
    private void DispatchScrollEvent(DomNode target, string eventType) =>
        DispatchAsScriptOfTarget(target, NewTrustedEvent(Realm, eventType, bubbles: target is DomDocument, cancelable: false,
            composed: false, InterfacePrototype(Realm, "Event")));

    private string ResolveScrollBehavior(DomElement element, string? requestedBehavior)
    {
        var normalizedRequested = NormalizeScrollBehavior(requestedBehavior);
        if (normalizedRequested == "instant" || normalizedRequested == "smooth")
            return normalizedRequested;

        var props = GetComputedProps(element);
        return NormalizeScrollBehavior(props.GetValueOrDefault("scroll-behavior")) == "smooth"
            ? "smooth"
            : "instant";
    }

    private bool HasActiveVisualViewport() => GetVisualViewportScale() > 1.0001;

    private double GetVisualViewportScale() => _visualViewportScale > 1 ? _visualViewportScale : 1;

    private double GetVisualViewportWidth() => _viewportWidth / GetVisualViewportScale();

    private double GetVisualViewportHeight() => _viewportHeight / GetVisualViewportScale();

    private double GetVisualViewportPageOffset(bool vertical)
    {
        var layoutOffset = PageScrollOffset(vertical);
        return layoutOffset + GetVisualViewportExtraOffset(vertical);
    }

    private void SetVisualViewportScale(double scale)
    {
        _visualViewportScale = double.IsFinite(scale) && scale > 1 ? scale : 1;
        ClampVisualViewportOffsets();
    }

    /// <summary>
    /// Moves the visual viewport to <paramref name="element"/>, which is fixed in the window and so nothing scrolls
    /// to it: while the visual viewport shows a part of the window alone, it can be in another one.
    /// </summary>
    /// <param name="across">Where it is across the window, when what is fixed has scrolled to it.</param>
    /// <param name="down">Where it is down the window.</param>
    private void ScrollFixedElementIntoVisualViewport(DomElement element, Stretch across, Stretch down,
        ScrollAlignment alignAcross, ScrollAlignment alignDown)
    {
        SetVisualViewportPageOffsets(
            left: PageOffsetToShow(across, GetVisualViewportWidth(), vertical: false, alignAcross),
            top: PageOffsetToShow(down, GetVisualViewportHeight(), vertical: true, alignDown));

        double PageOffsetToShow(Stretch target, double size, bool vertical, ScrollAlignment alignment)
        {
            // In the pixels of the layout, which has the zoom of the visual viewport in it. The scroll-padding of
            // the root does not count (measured).
            var zoom = RootUsedZoomBase();
            var start = GetVisualViewportExtraOffset(vertical);
            var view = new Stretch(start * zoom, (start + size) * zoom);
            return GetVisualViewportPageOffset(vertical) + DistanceIntoView(WithScrollMargin(target, element, vertical), view, alignment) / zoom;
        }
    }

    /// <summary>
    /// Scrolls until the visual viewport is at a place on the page: it moves in the window as far as that goes, and
    /// the page scrolls by what is left of the way (measured).
    /// </summary>
    private void ScrollVisualViewportTo(double left, double top, string? behavior)
    {
        SetVisualViewportPageOffsets(left, top);
        if (DocumentElement is not { } root)
            return;

        SetElementScrollOffsetsWithBehavior(root,
            left - GetVisualViewportExtraOffset(vertical: false), top - GetVisualViewportExtraOffset(vertical: true), behavior: behavior);
    }

    private void SetVisualViewportPageOffsets(double? left = null, double? top = null)
    {
        var oldPageLeft = GetVisualViewportPageOffset(vertical: false);
        var oldPageTop = GetVisualViewportPageOffset(vertical: true);
        var layoutLeft = PageScrollOffset(vertical: false);
        var layoutTop = PageScrollOffset(vertical: true);

        if (left.HasValue)
        {
            _visualViewportPageLeftOffset = Math.Clamp(
                left.Value - layoutLeft,
                0,
                GetVisualViewportMaxExtraOffset(vertical: false));
        }

        if (top.HasValue)
        {
            _visualViewportPageTopOffset = Math.Clamp(
                top.Value - layoutTop,
                0,
                GetVisualViewportMaxExtraOffset(vertical: true));
        }

        if (!AreClose(oldPageLeft, GetVisualViewportPageOffset(vertical: false)) ||
            !AreClose(oldPageTop, GetVisualViewportPageOffset(vertical: true)))
        {
            DispatchVisualViewportScrollEvent();
        }
    }

    private void ClampVisualViewportOffsets()
    {
        _visualViewportPageLeftOffset = Math.Clamp(_visualViewportPageLeftOffset, 0, GetVisualViewportMaxExtraOffset(vertical: false));
        _visualViewportPageTopOffset = Math.Clamp(_visualViewportPageTopOffset, 0, GetVisualViewportMaxExtraOffset(vertical: true));
    }

    private double GetVisualViewportExtraOffset(bool vertical) =>
        vertical ? _visualViewportPageTopOffset : _visualViewportPageLeftOffset;

    private double GetVisualViewportMaxExtraOffset(bool vertical)
    {
        if (!HasActiveVisualViewport())
            return 0;

        var layoutSize = vertical ? _viewportHeight : _viewportWidth;
        var visualSize = vertical ? GetVisualViewportHeight() : GetVisualViewportWidth();
        return Math.Max(0, layoutSize - visualSize);
    }

    private void DispatchVisualViewportScrollEvent()
    {
        var target = VisualViewportHandle;
        if (target.IsMissing || _eventTargets.VisualViewportScrollListeners.Count == 0)
            return;

        // The target is the visualViewport root (DomBridge.cs), the handle the registration hub minted,
        // so the object the listeners see is the one they registered on with no conversion. The listener
        // list holds handles too, so no listener crosses below. IsMissing rather than a null test:
        // against a handle a null test compiles, is false forever, and runs the listeners against an
        // absent target.
        var evt = Realm.NewObject();
        Realm.DefineValue(evt, "type", JsValue.String("scroll"));
        Realm.DefineValue(evt, "target", target);
        Realm.DefineValue(evt, "currentTarget", target);

        foreach (var (listener, document) in _eventTargets.VisualViewportScrollListeners.ToList())
        {
            try
            {
                // `this` is the listener itself, as it has been since this dispatch was written. A frame's
                // listener runs as the frame's script, though the viewport is the page's.
                RunAsScriptOf(document, () => Realm.Invoke(listener, listener, [evt]));
            }
            catch (Exception ex)
            {
                RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.visualViewport", $"Visual viewport listener error: {ex.Message}", ex);
            }
            finally
            {
                RunJobsAfterCallback(Realm);
            }
        }
    }

    private void NotifyVisualViewportScrollIfNeeded(double previousPageLeft, double previousPageTop, bool trackVisualViewport)
    {
        if (!trackVisualViewport)
            return;

        if (!AreClose(previousPageLeft, GetVisualViewportPageOffset(vertical: false)) ||
            !AreClose(previousPageTop, GetVisualViewportPageOffset(vertical: true)))
        {
            DispatchVisualViewportScrollEvent();
        }
    }

    /// <summary>
    /// Whether a script can scroll <paramref name="element"/> on one axis: a box that scrolls what is in it there
    /// (<see cref="UsedOverflowOf"/>), and for the root element the viewport.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The viewport scrolls whatever <c>overflow</c> the page gives its root and its body: <c>hidden</c> takes it
    /// from the user alone, and <c>clip</c> goes to the viewport as <c>hidden</c> (CSS Overflow 3 §3.3; measured).
    /// </para>
    /// <para>
    /// The body is a box like any other. Its <c>overflow</c> is most often the viewport's, and then it does not
    /// scroll: <c>document.body.scrollTop = 700</c> beside <c>document.documentElement.scrollTop = 700</c>, as
    /// scripts write it for browsers of old, counted here for another 700 pixels.
    /// </para>
    /// </remarks>
    private bool CanProgrammaticallyScroll(DomElement element, bool vertical)
    {
        if (IsDocumentElement(element))
            return true;

        if (IsSelectListBox(element))
            return CanProgrammaticallyScrollSelectListBox(element, vertical);

        var props = GetComputedProps(element);
        var (x, y) = UsedOverflowOf(element, props);
        return Scrolls(vertical ? y : x) && IsScrollContainer(element, props);
    }

    private (double MinLeft, double MaxLeft, double MinTop, double MaxTop) GetScrollBounds(DomElement element)
    {
        var isRoot = IsViewportElementForMetrics(element);
        var maxLeft = Math.Max(0, GetScrollWidthForDomElement(element, isRoot) - GetClientWidthForDomElement(element, isRoot));
        var maxTop = Math.Max(0, GetScrollHeightForDomElement(element, isRoot) - GetClientHeightForDomElement(element, isRoot));

        // Shared with the overflow-extent measurement, which has to agree with this about which way
        // each axis grows — see AxisUsesReversedScrollDirection.
        var usesNegativeLeft = AxisUsesReversedScrollDirection(element, vertical: false);
        var usesNegativeTop = AxisUsesReversedScrollDirection(element, vertical: true);

        var minLeft = usesNegativeLeft ? -maxLeft : 0;
        var boundedMaxLeft = usesNegativeLeft ? 0 : maxLeft;
        var minTop = usesNegativeTop ? -maxTop : 0;
        var boundedMaxTop = usesNegativeTop ? 0 : maxTop;
        return (minLeft, boundedMaxLeft, minTop, boundedMaxTop);
    }

    private bool CanProgrammaticallyScrollSelectListBox(DomElement element, bool vertical)
    {
        var props = GetComputedProps(element);
        bool verticalWritingMode = CssWritingMode.IsVertical(props.GetValueOrDefault("writing-mode"));
        bool blockAxisIsVertical = !verticalWritingMode;
        if (vertical != blockAxisIsVertical)
            return false;

        double clientExtent = vertical ? GetClientHeightForDomElement(element, isRoot: false) : GetClientWidthForDomElement(element, isRoot: false);
        double scrollExtent = vertical ? GetScrollHeightForDomElement(element, isRoot: false) : GetScrollWidthForDomElement(element, isRoot: false);
        return scrollExtent > clientExtent + 0.5;
    }

    private bool TryGetSelectListBoxScrollExtent(DomElement element, bool verticalAxis, out double extent)
    {
        if (!IsSelectListBox(element))
        {
            extent = 0;
            return false;
        }

        var props = GetComputedProps(element);
        bool verticalWritingMode = CssWritingMode.IsVertical(props.GetValueOrDefault("writing-mode"));
        int optionCount = Math.Max(1, CountSelectOptions(element));
        double rowExtent = Math.Max(16, ResolveLineHeightForElement(element));
        double clientInlineExtent = verticalWritingMode
            ? GetClientHeightForDomElement(element, isRoot: false)
            : GetClientWidthForDomElement(element, isRoot: false);
        double clientBlockExtent = verticalWritingMode
            ? GetClientWidthForDomElement(element, isRoot: false)
            : GetClientHeightForDomElement(element, isRoot: false);
        // The rows' extent is a product, so two numbers this component can represent need not have
        // a representable product: a `line-height: 1e307` resolves to a row extent a double holds
        // and six of them do not. A scrolling area that cannot be measured is one that does not
        // reach past the box — the client extent, which is already the answer a list box with room
        // for all its rows gives, rather than a number invented by clamping.
        double rowsBlockExtent = optionCount * rowExtent;
        double totalBlockExtent = double.IsFinite(rowsBlockExtent)
            ? Math.Max(clientBlockExtent, rowsBlockExtent)
            : clientBlockExtent;

        extent = verticalAxis
            ? (verticalWritingMode ? clientInlineExtent : totalBlockExtent)
            : (verticalWritingMode ? totalBlockExtent : clientInlineExtent);
        return true;
    }

}

/// <summary>
/// CSS Scroll Snap (Level 1) snap-position resolution for programmatic scrolls.
///
/// <para>A scroll container whose <c>scroll-snap-type</c> names an axis with the
/// <c>mandatory</c> strictness must come to rest on a snap position on that axis after
/// <em>any</em> scroll — including <c>scrollIntoView</c>, <c>scrollTo</c>/<c>scroll</c>,
/// <c>scrollBy</c>, and a plain <c>scrollTop</c>/<c>scrollLeft</c> assignment (CSS Scroll
/// Snap 1 §2, §6.1). Snapping is therefore applied at the single choke point where a
/// requested offset becomes the stored one (<c>ResolveElementScrollOffsets</c>), rather than
/// in any individual scrolling entry point.</para>
///
/// <para>Only <c>mandatory</c> snapping is implemented. <c>proximity</c> leaves the choice of
/// whether a candidate is "close enough" up to the UA, so declining to snap is a conforming
/// outcome and matches what the engine did before.</para>
///
/// <para>Root propagation falls out of the existing container model: for the viewport the
/// scroll container element is <c>&lt;html&gt;</c>, so <c>scroll-snap-type</c> and
/// <c>scroll-padding</c> are read from the root element and <c>&lt;body&gt;</c> is never
/// consulted — which is exactly the distinction css-scroll-snap/scroll-snap-root-002 asserts
/// (issue #1439).</para>
/// </summary>
public sealed partial class DomBridge
{
    /// <summary>
    /// Returns the snap position closest to <paramref name="proposedOffset"/> on
    /// <paramref name="vertical"/>'s axis, or <paramref name="proposedOffset"/> unchanged when
    /// <paramref name="scrollContainer"/> is not a mandatory snap container on that axis or
    /// has no snap areas.
    /// </summary>
    /// <remarks>
    /// A snap area that is bigger than the view can rest wherever it fills that, as in Chromium (measured): its end could
    /// not be scrolled to when it was always put back to where it is aligned.
    /// </remarks>
    /// <param name="proposedOffset">The already-clamped offset the scroll would land on.</param>
    /// <param name="towards">
    /// Which way the user turned the wheel, less or more than 0: the scroll goes on to the closest position that way, when
    /// there is one. So it does in Chromium with a wheel that turns (measured), and a turn that is less than half of the way
    /// does not go back to where it came from. 0 is for a script's scroll, which goes to the closest one either way.
    /// </param>
    private double ResolveScrollSnapPosition(DomElement scrollContainer, bool vertical, double proposedOffset, int towards = 0)
    {
        if (!double.IsFinite(proposedOffset) || !HasMandatoryScrollSnapOnAxis(scrollContainer, vertical))
            return proposedOffset;

        var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(scrollContainer);
        var min = vertical ? minTop : minLeft;
        var max = vertical ? maxTop : maxLeft;

        var best = proposedOffset;
        var (bestIsBehind, bestDistance) = (true, double.PositiveInfinity);

        foreach (var descendant in EnumerateRenderedDescendants(scrollContainer))
        {
            var alignment = GetScrollSnapAlignmentForAxis(descendant, scrollContainer, vertical);
            if (alignment == null)
                continue;

            // A box only snaps in its own nearest scroll container, so a snap area inside a
            // nested scroller must not pull this container's offset around.
            if (!ReferenceEquals(ScrollersInDocumentOf(descendant).FirstOrDefault(), scrollContainer))
                continue;

            var (fillsFrom, fillsTo) = (OffsetFor("start"), OffsetFor("end"));
            if (fillsFrom < fillsTo)
            {
                if (proposedOffset >= fillsFrom && proposedOffset <= fillsTo)
                    return proposedOffset;

                Consider(fillsFrom);
                Consider(fillsTo);
            }

            Consider(OffsetFor(alignment));

            double OffsetFor(string edge) => ScrollOffsetToAlign(scrollContainer, descendant, vertical, ScrollAlignment.For(edge));
        }

        return best;

        void Consider(double candidate)
        {
            if (!double.IsFinite(candidate))
                return;

            candidate = Math.Clamp(candidate, min, max);
            var isBehind = (candidate - proposedOffset) * towards < 0;
            var distance = Math.Abs(candidate - proposedOffset);
            if (isBehind ? bestIsBehind && distance < bestDistance : bestIsBehind || distance < bestDistance)
                (best, bestIsBehind, bestDistance) = (candidate, isBehind, distance);
        }
    }

    /// <summary>
    /// Whether <paramref name="scrollContainer"/> declares <c>scroll-snap-type</c> with
    /// <c>mandatory</c> strictness covering <paramref name="vertical"/>'s axis. The axis
    /// keyword may be physical (<c>x</c>/<c>y</c>), logical (<c>block</c>/<c>inline</c>, which
    /// resolve through the container's <c>writing-mode</c>), or <c>both</c>.
    /// </summary>
    private bool HasMandatoryScrollSnapOnAxis(DomElement scrollContainer, bool vertical)
    {
        var props = GetComputedProps(scrollContainer);
        var declared = props.GetValueOrDefault("scroll-snap-type");
        if (string.IsNullOrWhiteSpace(declared))
            return false;

        var tokens = declared.Trim().ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0 || tokens[0] == "none")
            return false;

        // Strictness is optional and defaults to `proximity`, which this implementation
        // deliberately leaves un-snapped (see the type remarks).
        if (!tokens.Contains("mandatory"))
            return false;

        var blockAxisIsVertical = !CssWritingMode.IsVertical(props.GetValueOrDefault("writing-mode"));
        return tokens[0] switch
        {
            "both" => true,
            "x" => !vertical,
            "y" => vertical,
            "block" => vertical == blockAxisIsVertical,
            "inline" => vertical != blockAxisIsVertical,
            _ => false,
        };
    }

    /// <summary>
    /// The physical <c>start</c>/<c>end</c>/<c>center</c> alignment <paramref name="element"/>
    /// requests on <paramref name="vertical"/>'s axis, or null when it declares no
    /// <c>scroll-snap-align</c> or opts that axis out with <c>none</c>.
    ///
    /// <para><c>scroll-snap-align</c> takes one or two logical keywords in block-then-inline
    /// order, so they are mapped to physical axes through the same writing-mode/direction
    /// resolution <c>scrollIntoView</c>'s <c>block</c>/<c>inline</c> options use.</para>
    /// </summary>
    private string? GetScrollSnapAlignmentForAxis(DomElement element, DomElement scrollContainer, bool vertical)
    {
        var declared = GetComputedProps(element).GetValueOrDefault("scroll-snap-align");
        if (string.IsNullOrWhiteSpace(declared))
            return null;

        var tokens = declared.Trim().ToLowerInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return null;

        var block = tokens[0];
        var inline = tokens.Length > 1 ? tokens[1] : tokens[0];
        if (!IsScrollSnapAlignmentKeyword(block) || !IsScrollSnapAlignmentKeyword(inline))
            return null;

        // Map through the container's writing mode by asking for the physical alignments of
        // this logical pair, then keep only the axis being snapped. "none" is checked on the
        // logical value first, because the physical resolution normalises it away.
        var blockAxisIsVertical = !CssWritingMode.IsVertical(
            GetComputedProps(scrollContainer).GetValueOrDefault("writing-mode"));
        var logicalForAxis = vertical == blockAxisIsVertical ? block : inline;
        if (logicalForAxis == "none")
            return null;

        var (horizontal, verticalAlignment) =
            ResolvePhysicalScrollIntoViewAlignments(scrollContainer, block, inline);
        return vertical ? verticalAlignment : horizontal;
    }
}
