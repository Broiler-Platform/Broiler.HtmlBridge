using Broiler.Dom;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The user's wheel: what hears a turn of it, and what scrolls for it. That is the innermost box or frame under the
/// pointer that can still go that way, and the page, which its host scrolls, when there is none.
/// </summary>
/// <remarks>
/// <para>
/// <b>The user could scroll nothing but the page.</b> A host scrolled that for every turn, whatever was under the
/// pointer. A list, a chat or a frame showed what a script or the focus had it scrolled to, and the rest of it was out of
/// the user's reach.
/// </para>
/// <para>
/// <b>As Chromium scrolls, measured.</b> The first box that has room on an axis that the user scrolls takes the whole
/// turn, and what it has no room for goes nowhere. One with <c>overscroll-behavior</c> keeps a turn from what is around
/// it, also when it has nothing to scroll itself. What is around something is what it is laid out in, so what is fixed
/// leads to the viewport, and what is over the border of a box is not in it. <c>overflow: hidden</c> keeps the user from
/// scrolling: on the root or the body the page, as many do while a dialog is open.
/// </para>
/// <para>
/// <b>A run of turns stays with what it began with</b> (<see cref="WheelInput.Continues"/>): what scrolls, and the element
/// that hears it, though something else comes under the pointer meanwhile. Only the first turn can be cancelled, unless it
/// was: then each of them can be, for a page that takes the wheel for something of its own until it is done with that.
/// </para>
/// <para>
/// <b>What is not modelled:</b> the turn over a number field with the focus, which changes the number in Chromium; the
/// text of a single line that is too long for its field; and a list box, whose options the host draws and scrolls. A text
/// area has no room to scroll until the layout says how high its text is.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>A run of turns: the element that hears them, and what scrolls.</summary>
    private sealed class WheelRun(InputHit hit, DomElement scroller)
    {
        public InputHit Hit { get; set; } = hit;

        public DomElement Scroller { get; } = scroller;

        /// <summary>How far the turns have come so far, to a fraction of a pixel and without snapping to anything.</summary>
        public (double Left, double Top) Goal { get; set; }

        /// <summary>Where the last turn left the scroller. When it is somewhere else, a script has scrolled it since.</summary>
        public (double Left, double Top)? Left { get; set; }

        /// <summary>
        /// Where the page shows what the scroller moves, when all of that moves alike (<see cref="FindPartMovedBy"/>),
        /// and the <see cref="RenderVersion"/> that this is of.
        /// </summary>
        public ((double Left, double Top, double Width, double Height)? Place, long Version)? Part { get; set; }
    }

    // The run that the last turn was one of; null when that was cancelled or had nothing to scroll.
    private WheelRun? _wheelRun;

    // Whether a turn was cancelled since the wheel was at rest.
    private bool _wheelWasKept;

    /// <summary>
    /// Delivers <paramref name="input"/> to the page: its scripts hear it, and a box or a frame scrolls for it, unless
    /// one of them cancels that. Answers how far the host is to scroll the page.
    /// </summary>
    /// <param name="heard">Whether a script of the page hears it, or the scroll that comes of it.</param>
    internal WheelInputResult DispatchWheelInput(WheelInput input, out bool heard)
    {
        ThrowIfDisposed();
        heard = false;
        if (_realm is null || DocumentElement is null)
            return WheelInputResult.NotDelivered(input);

        var (across, down) = input.Distance;
        var version = RenderVersion;
        var run = input.Continues ? _wheelRun : null;
        var wasKept = input.Continues && _wheelWasKept;
        (_wheelRun, _wheelWasKept) = (null, true);
        if (run is null)
        {
            // Looked for in one geometry pass with the element under the pointer: a listener that takes that out of the
            // page does not keep the box around it from scrolling (measured).
            var (hit, scrollers) = WithLayoutGeometryCache(() =>
            {
                var found = HitTestLevels(input.Pointer)[^1];
                return (found, ScrollersUnder(found, input.Pointer));
            });
            hit = InWindowOf(hit);
            if (!FireWheelEvent(hit, input, canBeCancelled: true, ref heard))
                return new WheelInputResult(true, true);

            _wheelWasKept = wasKept;
            if (WithLayoutGeometryCache(() => FirstToScroll(scrollers, across, down)) is not { } scroller)
                return new WheelInputResult(true, false);

            run = new WheelRun(hit, scroller);
        }
        else
        {
            if (!run.Hit.Target.IsConnected)
                run.Hit = InWindowOf(WithLayoutGeometryCache(() => HitTestLevels(input.Pointer)[^1]));
            if (!FireWheelEvent(run.Hit, input, canBeCancelled: wasKept, ref heard))
                return new WheelInputResult(true, true);

            _wheelWasKept = wasKept;
        }

        _wheelRun = run;
        if (IsRootOfPage(run.Scroller))
        {
            var (scrollsAcross, scrollsDown) = AxesTheUserScrolls(run.Scroller);
            return new WheelInputResult(true, false)
            {
                PageDeltaX = scrollsAcross ? across : 0,
                PageDeltaY = scrollsDown ? down : 0,
            };
        }

        // A listener of the turn has changed the page: it takes more than a shift to show that.
        var isAllThatChanges = RenderVersion == version;
        if (isAllThatChanges && run.Part?.Version != version)
            run.Part = (WithLayoutGeometryCache(() => FindPartMovedBy(run.Scroller, input.Pointer)), version);

        var (x, y) = ScrollFor(run, across, down, ref heard);
        if (run.Part is { } part)
            run.Part = part with { Version = isAllThatChanges ? RenderVersion : -1 };
        return new WheelInputResult(true, false)
        {
            Scrolled = isAllThatChanges && (x != 0 || y != 0) && run.Part?.Place is { } place
                ? new ScrolledPart(place.Left, place.Top, place.Width, place.Height, -x, -y, IsDocumentElement(run.Scroller))
                : null,
        };

        // Building the window of a frame can run the frame's scripts, which no geometry pass may do.
        InputHit InWindowOf(InputHit hit) =>
            hit with { Window = hit.Frame is { } frame ? _subWindows.GetOrCreate(frame) : WindowHandle };
    }

    /// <summary>
    /// What can scroll for a turn at <paramref name="hit"/>, from the inside out: the element itself, when it is a box that
    /// scrolls and the pointer is not over its border, what it is laid out in, and the viewport; then the same for the
    /// frame that shows its document.
    /// </summary>
    private List<DomElement> ScrollersUnder(InputHit hit, PointerInput pointer)
    {
        // An area of an image map has no box: what is under the pointer is the image.
        var element = IsAreaElement(hit.Target) && ImageOf(hit.Target) is { } image ? image : hit.Target;
        var scrollers = new List<DomElement>();
        if (!IsDocumentElement(element) && IsScrollContainer(element, GetComputedProps(element)) && IsOverPadding(element, hit, pointer))
            scrollers.Add(element);

        for (var depth = 0; depth < MaxScrollContinuationDepth; depth++)
        {
            scrollers.AddRange(ScrollersInDocumentOf(element));

            // What is fixed in the viewport is not scrolled by that, and has it scroll for the wheel all the same.
            var root = GetOwningDocumentElement(element);
            if (!scrollers.Contains(root))
                scrollers.Add(root);

            if (GetFrameForContentDocument(GetOwningDocument(element)) is not { } frame)
                break;

            element = frame;
        }

        return scrollers;
    }

    /// <summary>Whether <paramref name="pointer"/> is over what <paramref name="box"/> shows of its content, and not over its border.</summary>
    private bool IsOverPadding(DomElement box, InputHit hit, PointerInput pointer)
    {
        if (!TryGetSharedLayoutGeometry(box, out var geometry))
            return true;

        var padding = geometry.PaddingBox;
        var (left, top, width, height) = InViewport(box,
            ApplyTransformChain(box, (padding.Left, padding.Top, padding.Width, padding.Height)),
            Shifts.AsDrawn(this, pointer.ScrollX, pointer.ScrollY));
        var (x, y) = hit.PointOf(pointer);
        return x >= left && x < left + width && y >= top && y < top + height;
    }

    /// <summary>
    /// The first of <paramref name="scrollers"/> that a turn scrolls, which is the page at last; null when one that has no
    /// room for it does not pass it on.
    /// </summary>
    private DomElement? FirstToScroll(List<DomElement> scrollers, double across, double down)
    {
        foreach (var scroller in scrollers)
        {
            if (IsRootOfPage(scroller))
                return scroller;

            // The host draws the options of a list box, and scrolls them.
            if (!scroller.IsConnected || IsSelectListBox(scroller))
                continue;

            var (scrollsAcross, scrollsDown) = AxesTheUserScrolls(scroller);
            if (scrollsAcross && HasRoom(scroller, vertical: false, across) || scrollsDown && HasRoom(scroller, vertical: true, down))
                return scroller;

            if (across != 0 && KeepsOverscroll(scroller, vertical: false) || down != 0 && KeepsOverscroll(scroller, vertical: true))
                return null;
        }

        return null;
    }

    /// <summary>Whether <paramref name="scroller"/> can be scrolled further in the direction of <paramref name="distance"/>, by a pixel that would be seen.</summary>
    private bool HasRoom(DomElement scroller, bool vertical, double distance)
    {
        if (distance == 0)
            return false;

        var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(scroller);
        var offset = GetElementScrollOffset(scroller, vertical);
        return (distance < 0 ? offset - (vertical ? minTop : minLeft) : (vertical ? maxTop : maxLeft) - offset) >= 0.5;
    }

    /// <summary>
    /// On which axes the user can scroll <paramref name="scroller"/>, a box or the root element of a document for its
    /// viewport: those whose <c>overflow</c> is <c>auto</c> or <c>scroll</c>, and with <c>hidden</c> a script alone can.
    /// The viewport has that of the root, or of the body when the root has none, and scrolls when neither says anything,
    /// but for a frame with <c>scrolling="no"</c>.
    /// </summary>
    private (bool Across, bool Down) AxesTheUserScrolls(DomElement scroller)
    {
        var isViewport = IsDocumentElement(scroller);
        if (isViewport)
        {
            if (GetOuterFrameElement(scroller) is { } frame && TryGetAttribute(frame, "scrolling", out var scrolling) &&
                scrolling.Trim().ToLowerInvariant() is "no" or "noscroll" or "off")
            {
                return (false, false);
            }

            if (DomBridgeUtils.FindBodyElement(scroller) is { } body && IsOverflowOfViewport(body))
                scroller = body;
        }

        var (x, y) = UsedOverflowOf(scroller, GetComputedProps(scroller));
        return (IsTheUsers(x), IsTheUsers(y));

        bool IsTheUsers(string overflow) => overflow is "auto" or "scroll" || isViewport && overflow == "visible";
    }

    /// <summary>Whether <paramref name="scroller"/> keeps a turn on an axis from what is around it: its <c>overscroll-behavior</c> is not <c>auto</c>.</summary>
    private bool KeepsOverscroll(DomElement scroller, bool vertical)
    {
        var props = GetComputedProps(scroller);
        var declared = props.GetValueOrDefault(vertical ? "overscroll-behavior-y" : "overscroll-behavior-x");
        if (string.IsNullOrWhiteSpace(declared))
        {
            var both = props.GetValueOrDefault("overscroll-behavior")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            declared = both is not { Length: > 0 } ? null : vertical ? both[^1] : both[0];
        }

        return declared?.Trim().ToLowerInvariant() is "contain" or "none";
    }

    /// <summary>
    /// Scrolls the box or the frame of <paramref name="run"/> by a turn, as far as that goes. Answers how far that was, in
    /// the pixels of the page's layout.
    /// </summary>
    /// <param name="heard">Set when a script hears that it scrolled.</param>
    private (double X, double Y) ScrollFor(WheelRun run, double across, double down, ref bool heard)
    {
        // What is gone, or not shown any more, scrolls no more, and nothing does instead of it until the run ends (measured).
        var scroller = run.Scroller;
        if (!scroller.IsConnected || !HasBoxToScroll(scroller))
            return default;

        CancelSmoothScroll(scroller);
        var (was, left, top, pixels) = WithLayoutGeometryCache(() =>
        {
            var zoom = ScrollZoomOf(scroller);
            var (scrollsAcross, scrollsDown) = AxesTheUserScrolls(scroller);
            var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(scroller);
            var now = (Left: GetElementScrollOffset(scroller, vertical: false), Top: GetElementScrollOffset(scroller, vertical: true));
            var goal = run.Left == now ? run.Goal : now;
            if (scrollsAcross && across != 0)
                goal.Left = Math.Clamp(goal.Left + across / zoom, minLeft, maxLeft);
            if (scrollsDown && down != 0)
                goal.Top = Math.Clamp(goal.Top + down / zoom, minTop, maxTop);

            run.Goal = goal;
            return (now,
                scrollsAcross && across != 0 ? StopFor(vertical: false, goal.Left, across) : now.Left,
                scrollsDown && down != 0 ? StopFor(vertical: true, goal.Top, down) : now.Top,
                zoom);

            // On a whole pixel of the page, or where the box snaps to: as far as the turn goes, or further (measured).
            double StopFor(bool vertical, double offset, double distance) =>
                HasMandatoryScrollSnapOnAxis(scroller, vertical)
                    ? ResolveScrollSnapPosition(scroller, vertical, offset, Math.Sign(distance))
                    : Math.Round(offset * zoom, MidpointRounding.AwayFromZero) / zoom;
        });

        run.Left = (left, top);
        if (was == (left, top))
            return default;

        StoreScrollOffset(scroller, left, top);
        if (IsScrollHeard(scroller))
        {
            heard = true;
            PendScrollEvent(_pendingScrollTargets, scroller);
            PendScrollEvent(_pendingScrollEndTargets, scroller);
        }

        return ((left - was.Left) * pixels, (top - was.Top) * pixels);
    }

    /// <summary>
    /// Where a host draws what <paramref name="scroller"/> scrolls, when all of that moves alike and nothing else moves
    /// with it, so that the host can shift it (<see cref="WheelInputResult.Scrolled"/>); null when it is not that simple.
    /// </summary>
    private (double Left, double Top, double Width, double Height)? FindPartMovedBy(DomElement scroller, PointerInput pointer)
    {
        // A box in a frame would have to be found in that.
        var frame = IsDocumentElement(scroller) ? GetOuterFrameElement(scroller) : null;
        var shown = frame ?? scroller;
        if (!ReferenceEquals(GetOwningDocument(shown), _document) || _sharedGeometrySnapshot is not { } layout ||
            !layout.TryGetValue(shown, out var geometry) || !MovesAlike(scroller))
        {
            return null;
        }

        var part = frame is null ? geometry.PaddingBox : geometry.ContentBox;
        Span<double> xs = [part.Left, part.Right, part.Left], ys = [part.Top, part.Top, part.Bottom];
        if (TryApplyTransformChain(shown, xs, ys) &&
            !(AreClose(xs[0], part.Left) && AreClose(xs[1], part.Right) && AreClose(ys[0], part.Top) && AreClose(ys[2], part.Bottom)))
        {
            return null;
        }

        foreach (var (element, box) in layout)
        {
            if (ReferenceEquals(element, shown) || !ReferenceEquals(GetOwningDocument(element), _document))
                continue;

            // Another box that cuts off at the same edges, which the host could not tell from this one, unless it is
            // around nothing but this.
            var props = GetComputedProps(element);
            if (frame is null && AreClose(box.PaddingBox.Left, part.Left) && AreClose(box.PaddingBox.Top, part.Top) &&
                AreClose(box.PaddingBox.Right, part.Right) && AreClose(box.PaddingBox.Bottom, part.Bottom) &&
                OverflowClipAxes(element, props) is not (false, false) &&
                !IsDocumentElement(element) && !IsOverflowOfViewport(element) && !IsAloneIn(element))
            {
                return null;
            }

            // What is somewhere else goes with an anchor in here.
            if (frame is null && ClipEscapeOf(element, props) != ClipEscape.None &&
                (IsMovedAnchor(AnchorOf(element, props, vertical: false)) || IsMovedAnchor(AnchorOf(element, props, vertical: true))))
            {
                return null;
            }
        }

        return InViewport(shown, (part.Left, part.Top, part.Width, part.Height), Shifts.AsDrawn(this, pointer.ScrollX, pointer.ScrollY));

        bool IsMovedAnchor(DomElement? anchor) => anchor is not null && IsInclusiveAncestor(scroller, anchor);

        bool IsAloneIn(DomElement around)
        {
            DomElement? inside = scroller;
            while (inside is not null && !ReferenceEquals(inside, around))
            {
                var parent = DrawnParentOf(inside);
                if (parent is null || DrawnContentOf(parent).ChildNodes.Any(node => !ReferenceEquals(node, inside) &&
                        (node is DomText text ? !string.IsNullOrWhiteSpace(text.Data) : node is DomElement other && DisplayOf(GetComputedProps(other)) != "none")))
                {
                    return false;
                }

                inside = parent;
            }

            return inside is not null;
        }

        // What sticks does not, nor what is fixed in the viewport of a frame, and a host draws a frame by itself.
        bool MovesAlike(DomElement parent, bool scrolls = true)
        {
            foreach (var element in ChildElements(DrawnContentOf(parent)))
            {
                var props = GetComputedProps(element);
                if (DisplayOf(props) == "none")
                    continue;

                if (scrolls && IsSticky(props) || frame is not null && ClipEscapeOf(element, props) == ClipEscape.ToTransformedAncestor ||
                    frame is null && element.TagName.ToLowerInvariant() is "iframe" or "frame" or "object" or "embed" ||
                    !MovesAlike(element, scrolls && !IsScrollContainer(element, props)))
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Whether a script hears the <c>scroll</c> or <c>scrollend</c> of <paramref name="scroller"/>
    /// (<see cref="DispatchScrollEvent"/>). A scroll that none hears is no step of the page, which ends in a
    /// serialization of all of it.
    /// </summary>
    private bool IsScrollHeard(DomElement scroller) =>
        scroller.ParentNode is DomDocument document
            ? _eventDispatch.WhoHears(document, bubbles: true, composed: false, ViewportScrollEventTypes).Heard
            : _eventDispatch.WhoHears(scroller, bubbles: false, composed: false, ViewportScrollEventTypes).Heard;

    // The wheel, and what Chromium still calls it where only a listener for that is.
    private static readonly string[] WheelEventTypes = ["wheel", Dom.Features.EventDispatchBinding.LegacyWheelType];

    /// <summary>
    /// Fires the trusted <c>wheel</c> of a turn at <paramref name="hit"/>, when a script hears it. Answers whether that was
    /// not cancelled.
    /// </summary>
    /// <param name="canBeCancelled">Whether a listener that is not passive may cancel it.</param>
    private bool FireWheelEvent(InputHit hit, WheelInput input, bool canBeCancelled, ref bool heard)
    {
        var (isHeard, isAsked) = _eventDispatch.WhoHears(hit.Target, bubbles: true, composed: true, WheelEventTypes);
        if (!isHeard)
            return true;

        heard = true;
        var realm = Realm;
        var evt = NewTrustedEvent(realm, "wheel", bubbles: true, cancelable: canBeCancelled && isAsked, composed: true,
            InterfacePrototype(realm, "WheelEvent"));
        DefineMouseEventMembers(evt, hit, input.Pointer);
        Define(realm, evt, "deltaX", JsValue.Number(input.DeltaX));
        Define(realm, evt, "deltaY", JsValue.Number(input.DeltaY));
        Define(realm, evt, "deltaZ", JsValue.Number(0));
        Define(realm, evt, "deltaMode", JsValue.Number(0));

        // The other way round, and 120 for a notch, as Windows says it.
        var (wheelDeltaX, wheelDeltaY) = (WheelDelta(input.DeltaX), WheelDelta(input.DeltaY));
        Define(realm, evt, "wheelDeltaX", JsValue.Number(wheelDeltaX));
        Define(realm, evt, "wheelDeltaY", JsValue.Number(wheelDeltaY));
        Define(realm, evt, "wheelDelta", JsValue.Number(wheelDeltaY != 0 ? wheelDeltaY : wheelDeltaX));
        return DispatchTrusted(hit, evt);

        double WheelDelta(double distance) =>
            distance == 0 ? 0 : -Math.Round(distance / (input.PixelsPerNotch > 0 ? input.PixelsPerNotch : 100) * 120, MidpointRounding.AwayFromZero);
    }
}
