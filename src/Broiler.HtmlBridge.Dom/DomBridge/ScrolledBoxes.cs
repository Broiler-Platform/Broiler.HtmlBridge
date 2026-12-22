using System.Collections.Concurrent;
using System.Drawing;
using Broiler.CSS;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Where the content of a scrolled box or frame is: what a script measures, what the pointer hits and where the
/// focused field is, by a layout in which nothing is scrolled.
/// </summary>
/// <remarks>
/// <para>
/// <b>What was in a scrolled box was measured and hit as if it was not scrolled.</b> The offsets were kept, and
/// <c>scrollTop</c> answered them, but nothing took them off the boxes of the layout. A press on a button that a
/// box was scrolled to went to what had been there before.
/// </para>
/// <para>
/// <b>As Chromium has it, measured.</b> A box moves what is laid out in it, which goes by containing blocks
/// (<see cref="BoxesAround"/>): an absolutely positioned or a fixed element with its containing block outside of the
/// box stays where it is, and is not cut off by the box either, and one whose containing block is the box or in it
/// comes along. Each box moves its content before its own transform draws it. What sticks to the box stays at its
/// edge, and what is placed by an anchor goes where the anchor goes. In a frame everything is counted from the
/// frame's own viewport, wherever the page has the frame and whatever that is scrolled to.
/// </para>
/// <para>
/// <b>The layout stays the one of a page that is not scrolled.</b> No scroll changes it, so a script that scrolls in a
/// loop has the page laid out once (<see cref="LayoutSnapshotKey"/>), and the scroll to the focus works out where a
/// box has to be scrolled to from it (<see cref="BringIntoView"/>). The offsets come off when a place is asked for.
/// The host draws from markup that says where the boxes are scrolled to (DomBridge/Serialization.Scrolling.cs).
/// </para>
/// <para>
/// <b>The page's own viewport is not one of these boxes.</b> The host scrolls it (<see cref="ViewportScroll"/>), and
/// places on the page are places in its layout, as those of the pointer are (<see cref="PointerInput"/>).
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The boxes that are scrolled, and the root elements of the frames that are.
    private readonly ConcurrentDictionary<DomElement, byte> _scrolledBoxes = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether scroll offsets have to come off the layout. A page in which no box is scrolled pays for nothing here, and
    /// the layout of a page that the capture path has marked has them off already (<see cref="ApplyScrollSimulation"/>).
    /// </summary>
    private bool TakesScrollsOff => !_scrolledBoxes.IsEmpty && !_anchorPassAppliedToLiveTree;

    // The layout that the scrolled boxes were last seen to be in range by; null once one is scrolled again.
    private object? _scrollsInRangeOf;

    // Whether something has changed since that can have left one of them further than its content goes. Markup that is
    // drawn takes a layout only then: it is asked for with every change to a page, a clock that ticks somewhere too.
    private bool _scrollsInDoubt;

    // Worked out once in a geometry pass, in which nothing scrolls.
    private readonly ConcurrentDictionary<DomElement, WayDrawn> _waysDrawn = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<DomElement, (double X, double Y)> _contentShifts = new(ReferenceEqualityComparer.Instance);

    // Whether places are worked out as the page is laid out (AsLaidOut).
    private bool _measuresAsLaidOut;

    /// <summary>
    /// How an element gets from where it is laid out to where it is drawn: moved by so much, and whether a transform is
    /// on the way too.
    /// </summary>
    private readonly record struct WayDrawn(double X, double Y, bool Transformed);

    // ── What is scrolled ─────────────────────────────────────────────────────

    /// <summary>
    /// Has <paramref name="element"/> scrolled to an offset that is worked out already. For a box or a frame the host
    /// draws the page again; the page's own viewport it scrolls itself.
    /// </summary>
    private void StoreScrollOffset(DomElement element, double left, double top)
    {
        var state = ScrollStateFor(element);
        var moves = state.Left.Value != left || state.Top.Value != top;
        state.Left.Set(left);
        state.Top.Set(top);
        if (!moves || IsRootOfPage(element))
            return;

        if (left == 0 && top == 0)
            _scrolledBoxes.TryRemove(element, out _);
        else
            _scrolledBoxes[element] = 0;

        _scrollsInRangeOf = null;
        _scrollsInDoubt = true;
        NoteRenderStateChange(affectsLayout: false);
    }

    /// <summary>Whether <paramref name="element"/> is the root element of the page, whose offset is that of the page's own viewport.</summary>
    private bool IsRootOfPage(DomElement element) =>
        ReferenceEquals(element, DocumentElement) || ReferenceEquals(element.ParentNode, _document);

    /// <summary>
    /// A box that was taken out of its document, by itself or with what it is in, is at the top when it comes back. A
    /// move takes it out as well (measured).
    /// </summary>
    private void ForgetScrollsOfRemovedBoxes()
    {
        if (_scrolledBoxes.IsEmpty || _mutationDeliverySuppressionDepth > 0)
            return;

        foreach (var box in _scrolledBoxes.Keys)
        {
            if (!box.IsConnected)
                StoreScrollOffset(box, 0, 0);
        }
    }

    private void ForgetScrolledBoxes()
    {
        _scrolledBoxes.Clear();
        _scrollsInRangeOf = null;
    }

    /// <summary>
    /// The offset that <paramref name="element"/> answers for its scroll position, for which Chromium lays the page out:
    /// a box can be out of range by a change that nothing was laid out for yet. Without one it is as it was, and a list
    /// that asks with every scroll is answered at once.
    /// </summary>
    private double GetScrollOffsetAfterLayout(DomElement element, bool vertical) =>
        _scrollsInDoubt && _scrolledBoxes.ContainsKey(element)
            ? WithLayoutGeometryCache(() => GetElementScrollOffset(element, vertical))
            : GetElementScrollOffset(element, vertical);

    /// <summary>
    /// Scrolls every box back that is further than its content goes by the layout of the geometry pass that starts --
    /// some of it went, or a frame was sent past its end -- with the <c>scroll</c> and <c>scrollend</c> of any other
    /// scroll. Chromium does so whenever it has laid the page out. A box that is not displayed keeps its offset for
    /// when it is (both measured).
    /// </summary>
    /// <remarks>
    /// Nothing did this as long as an offset was only a number a script read back. Now that the box is drawn by it, it
    /// would show nothing at all.
    /// </remarks>
    private void BringScrollsIntoRange()
    {
        if (!TakesScrollsOff || ReferenceEquals(_scrollsInRangeOf, _sharedGeometrySnapshot))
            return;

        _scrollsInRangeOf = _sharedGeometrySnapshot;
        _scrollsInDoubt = false;
        foreach (var box in _scrolledBoxes.Keys)
        {
            // A frame that went on to another document, or is gone.
            if (!box.IsConnected || IsDocumentElement(box) && GetOuterFrameElement(box) is null)
            {
                _scrolledBoxes.TryRemove(box, out _);
                continue;
            }

            if (ScrollportOf(box) is null)
                continue;

            var state = ScrollStateFor(box);
            var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(box);
            var (left, top) = (Math.Clamp(state.Left.Value, minLeft, maxLeft), Math.Clamp(state.Top.Value, minTop, maxTop));
            if (AreClose(left, state.Left.Value) && AreClose(top, state.Top.Value))
                continue;

            state.Left.Set(left);
            state.Top.Set(top);
            if (left == 0 && top == 0)
                _scrolledBoxes.TryRemove(box, out _);

            NoteRenderStateChange(affectsLayout: false);
            PendScrollEvent(_pendingScrollTargets, box);
            PendScrollEvent(_pendingScrollEndTargets, box);
        }
    }

    /// <summary>
    /// Whether a change to a document can have left a scrolled box further than its content goes: one in the box or
    /// around it, or to what a rule can go by that is next to something around it. What changes elsewhere can make the
    /// box itself another size at most, which the next layout sees to.
    /// </summary>
    private void DoubtScrollsBy(DomMutationRecord record)
    {
        if (_scrollsInDoubt || _scrolledBoxes.IsEmpty)
            return;

        var changed = record.Type == DomMutationType.Attributes && record.AttributeName?.Equals("style", StringComparison.OrdinalIgnoreCase) != true
            ? record.Target.ParentNode ?? record.Target
            : record.Target;
        foreach (var scrolled in _scrolledBoxes.Keys)
        {
            // Around a box in a frame is the frame, too.
            for (DomElement? box = scrolled; box is not null; box = GetFrameForContentDocument(box.OwnerDocument))
            {
                if (ReferenceEquals(box, changed) || box.IsDescendantOf(changed) || changed.IsDescendantOf(box) ||
                    changed.GetRootNode() is DomShadowRoot || box.GetRootNode() is DomShadowRoot)
                {
                    _scrollsInDoubt = true;
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Where <paramref name="box"/>, a box that scrolls or the root element of a frame, shows what is in it, by the
    /// coordinates of the layout: its padding box, or the content box of the frame. Null when it is not laid out.
    /// </summary>
    private RectangleF? ScrollportOf(DomElement box)
    {
        var frame = IsDocumentElement(box) ? GetOuterFrameElement(box) : null;
        return !TryGetSharedLayoutGeometry(frame ?? box, out var geometry) ? null
            : frame is null ? geometry.PaddingBox
            : geometry.ContentBox;
    }

    // ── Where that puts things ───────────────────────────────────────────────

    /// <summary>
    /// What <paramref name="measure"/> answers with everything where it is laid out, with no box and no frame scrolled:
    /// what a box has to be scrolled to is worked out from there (DomBridge/FocusScrolling.cs).
    /// </summary>
    private T AsLaidOut<T>(Func<T> measure)
    {
        var before = _measuresAsLaidOut;
        _measuresAsLaidOut = true;
        try
        {
            return measure();
        }
        finally
        {
            _measuresAsLaidOut = before;
        }
    }

    /// <summary>
    /// Where <paramref name="box"/>, a box of <paramref name="element"/> by the coordinates of the layout, is drawn: in the
    /// viewport of the frame the element is in, or on the page.
    /// </summary>
    private (double Left, double Top, double Width, double Height) WhereDrawn(
        DomElement element, (double Left, double Top, double Width, double Height) box)
    {
        // What has no box is nowhere, whatever is around it.
        if (_measuresAsLaidOut || !TryGetLaidOutBox(element, out _))
            return ApplyTransformChain(element, box);

        if (!TakesScrollsOff)
        {
            box = ApplyTransformChain(element, box);
        }
        else if (WayDrawnOf(ResolveRenderSource(element)) is { Transformed: false } way)
        {
            box = (box.Left + way.X, box.Top + way.Y, box.Width, box.Height);
        }
        else
        {
            Span<double> xs = [box.Left, box.Left + box.Width, box.Left + box.Width, box.Left];
            Span<double> ys = [box.Top, box.Top, box.Top + box.Height, box.Top + box.Height];
            FollowWayDrawn(ResolveRenderSource(element), xs, ys);
            box = BoundsOf(xs, ys);
        }

        var (originX, originY) = ViewportOriginOf(element);
        return (box.Left - originX, box.Top - originY, box.Width, box.Height);
    }

    /// <summary>
    /// Moves points of <paramref name="element"/>, by the coordinates of the layout, to where they are drawn, as
    /// <see cref="WhereDrawn"/> has it.
    /// </summary>
    private void MoveToWhereDrawn(DomElement element, Span<double> xs, Span<double> ys)
    {
        if (_measuresAsLaidOut || !TakesScrollsOff)
            TryApplyTransformChain(element, xs, ys);
        else
            FollowWayDrawn(ResolveRenderSource(element), xs, ys);

        if (_measuresAsLaidOut)
            return;

        var (originX, originY) = ViewportOriginOf(element);
        Move(xs, ys, -originX, -originY);
    }

    /// <summary>
    /// Where <paramref name="element"/> is drawn on the page, by the coordinates of the page's layout: that of an element
    /// in a frame too.
    /// </summary>
    private (double Left, double Top, double Width, double Height) WhereDrawnOnPage(DomElement element)
    {
        var box = GetBoundingClientRectForDomElement(element, isRoot: false);
        while (GetFrameForContentDocument(element.OwnerDocument) is { } frame && TryGetSharedLayoutGeometry(frame, out var geometry))
        {
            box = WhereDrawn(frame, (geometry.ContentBox.Left + box.Left, geometry.ContentBox.Top + box.Top, box.Width, box.Height));
            element = frame;
        }

        return box;
    }

    /// <summary>
    /// What takes a point of the document that <paramref name="frame"/> is in into the viewport of the document it
    /// shows; null when that is drawn without a size.
    /// </summary>
    private Affine? IntoFrame(DomElement frame, RectangleF content)
    {
        Span<double> xs = [content.Left, content.Right, content.Left];
        Span<double> ys = [content.Top, content.Top, content.Bottom];
        MoveToWhereDrawn(frame, xs, ys);

        // The corner of the viewport and the two next to it say where a pixel of it goes across and down.
        var (acrossX, acrossY) = ((xs[1] - xs[0]) / content.Width, (ys[1] - ys[0]) / content.Width);
        var (downX, downY) = ((xs[2] - xs[0]) / content.Height, (ys[2] - ys[0]) / content.Height);
        if (AreClose(acrossX, 1) && AreClose(acrossY, 0) && AreClose(downX, 0) && AreClose(downY, 1))
            return new Affine(1, 0, 0, 1, -xs[0], -ys[0]);

        var size = acrossX * downY - acrossY * downX;
        var into = new Affine(downY / size, -acrossY / size, -downX / size, acrossX / size, 0, 0);
        into = into with { E = -(into.A * xs[0] + into.C * ys[0]), F = -(into.B * xs[0] + into.D * ys[0]) };
        return into.IsFinite ? into : null;
    }

    /// <summary>
    /// Where the viewport of the document of <paramref name="element"/> starts in the layout, in which a frame's document
    /// is laid out in the frame: at the corner of its content box. That of the page starts where the layout does.
    /// </summary>
    private (double X, double Y) ViewportOriginOf(DomElement element) =>
        GetFrameForContentDocument(element.OwnerDocument) is { } frame && TryGetSharedLayoutGeometry(frame, out var geometry)
            ? (geometry.ContentBox.Left, geometry.ContentBox.Top)
            : default;

    /// <summary>How <paramref name="element"/> gets to where it is drawn in its document, by itself and by all it is laid out in.</summary>
    private WayDrawn WayDrawnOf(DomElement element)
    {
        if (_waysDrawn.TryGetValue(element, out var way))
            return way;

        // For anchors that are placed by one another.
        _waysDrawn[element] = default;

        // The chain of transforms ends at a <foreignObject> (TryApplyTransformChain).
        var transforms = SvgLocalName(element) != "foreignobject";
        var own = OwnMoveOf(element, GetComputedProps(element));
        way = new WayDrawn(own.X, own.Y, transforms && !string.IsNullOrWhiteSpace(GetElementTransformValue(element)));
        foreach (var (box, props) in BoxesAround(element))
        {
            var (around, shift) = (WayDrawnOf(box), ContentShiftOf(box, props));
            way = new WayDrawn(own.X + around.X - shift.X, own.Y + around.Y - shift.Y, way.Transformed || transforms && around.Transformed);
            break;
        }

        // Outside of a pass nothing would let go of it.
        if (_layoutGeometryPassActive)
            _waysDrawn[element] = way;
        else
            _waysDrawn.TryRemove(element, out _);

        return way;
    }

    /// <summary>
    /// Moves points the way <see cref="WayDrawnOf"/> says, step by step, for the transforms on it: each box moves what
    /// is in it, and its transform then draws that where it is.
    /// </summary>
    private void FollowWayDrawn(DomElement element, Span<double> xs, Span<double> ys)
    {
        Span<double> fromXs = stackalloc double[xs.Length];
        Span<double> fromYs = stackalloc double[ys.Length];
        xs.CopyTo(fromXs);
        ys.CopyTo(fromYs);

        var transforms = true;
        Draw(element, GetComputedProps(element), xs, ys);
        foreach (var (box, props) in BoxesAround(element))
        {
            var (x, y) = ContentShiftOf(box, props);
            Move(xs, ys, -x, -y);
            Draw(box, props, xs, ys);
        }

        for (var i = 0; i < xs.Length; i++)
        {
            if (double.IsFinite(xs[i]) && double.IsFinite(ys[i]))
                continue;

            // A chain that can place no box leaves the transforms out, as TryApplyTransformChain does.
            var way = WayDrawnOf(element);
            fromXs.CopyTo(xs);
            fromYs.CopyTo(ys);
            Move(xs, ys, way.X, way.Y);
            return;
        }

        void Draw(DomElement drawn, Dictionary<string, string> props, Span<double> xs, Span<double> ys)
        {
            transforms = transforms && SvgLocalName(drawn) != "foreignobject";
            if (transforms)
                TryApplyTransform(drawn, xs, ys);

            var (x, y) = OwnMoveOf(drawn, props);
            Move(xs, ys, x, y);
        }
    }

    private static void Move(Span<double> xs, Span<double> ys, double x, double y)
    {
        for (var i = 0; i < xs.Length; i++)
        {
            xs[i] += x;
            ys[i] += y;
        }
    }

    /// <summary>
    /// How far <paramref name="box"/> has moved what is in it, to the left and up, by the coordinates of the layout:
    /// not at all unless it is scrolled.
    /// </summary>
    private (double X, double Y) ContentShiftOf(DomElement box, Dictionary<string, string> props)
    {
        if (!_scrolledBoxes.ContainsKey(box))
            return default;

        if (_contentShifts.TryGetValue(box, out var shift))
            return shift;

        if (IsDocumentElement(box) || IsScrollContainer(box, props))
        {
            var zoom = ScrollZoomOf(box);
            shift = (GetElementScrollOffset(box, vertical: false) * zoom, GetElementScrollOffset(box, vertical: true) * zoom);
        }

        if (_layoutGeometryPassActive)
            _contentShifts[box] = shift;
        return shift;
    }

    /// <summary>
    /// How far <paramref name="element"/> itself is laid out from where Chromium has it, by what is around it, in a box
    /// that is scrolled from right to left, or from the bottom up.
    /// </summary>
    /// <remarks>
    /// The layout engine has what is too wide for such a box go over on the wrong side of it, each block by as much as
    /// it is too wide (<see cref="LaidOutTooFar"/>). Before the box is scrolled that is what is drawn, and what is
    /// measured and hit goes by it. In markup with a scrolled box each block is told where it belongs
    /// (DomBridge/Serialization.Scrolling.cs), as the end of the box that it is scrolled to is empty without that.
    /// </remarks>
    private (double X, double Y) LaidOutAstray(DomElement element)
    {
        if (!AnyIsScrolledBackwards())
            return default;

        DomElement? around = null;
        foreach (var (box, props) in BoxesAround(element))
        {
            around ??= box;
            if (!IsDocumentElement(box) && !IsScrollContainer(box, props))
                continue;

            var shift = ContentShiftOf(box, props);
            return (shift.X < 0 ? Own(box, vertical: false) : 0, shift.Y < 0 ? Own(box, vertical: true) : 0);
        }

        return default;

        // What is around it is as far off itself.
        double Own(DomElement scroller, bool vertical) =>
            (ReferenceEquals(around, scroller) ? 0 : LaidOutTooFar(around!, scroller, vertical)) - LaidOutTooFar(element, scroller, vertical);
    }

    /// <summary>Whether a box is scrolled by less than nothing: what is in it starts at its right edge, or at the bottom.</summary>
    private bool AnyIsScrolledBackwards()
    {
        foreach (var (box, _) in _scrolledBoxes)
        {
            if (GetElementScrollOffset(box, vertical: false) < 0 || GetElementScrollOffset(box, vertical: true) < 0)
                return true;
        }

        return false;
    }

    // ── What does not go along with a box ────────────────────────────────────

    /// <summary>
    /// How far <paramref name="element"/> itself is from where the boxes around it move it to: what sticks to the edge
    /// of a box, what is placed by an anchor in another one, and what the layout has on the wrong side of one.
    /// </summary>
    private (double X, double Y) OwnMoveOf(DomElement element, Dictionary<string, string> props)
    {
        if (IsSticky(props))
            return StuckBy(element, props);

        return ClipEscapeOf(element, props) == ClipEscape.None ? LaidOutAstray(element) : (
            AnchorOf(element, props, vertical: false) is { } across ? MovedWithAnchor(element, across).X : 0,
            AnchorOf(element, props, vertical: true) is { } down ? MovedWithAnchor(element, down).Y : 0);
    }

    /// <summary>
    /// How far a <c>position: sticky</c> element is held back by the box that scrolls it: it stays inside that by its
    /// insets, but no further than the block it is in goes (CSS Positioned Layout 3 §6.3).
    /// </summary>
    private (double X, double Y) StuckBy(DomElement element, Dictionary<string, string> props)
    {
        if (!TryGetSharedLayoutGeometry(element, out var geometry))
            return default;

        DomElement? block = null;
        foreach (var (box, boxProps) in BoxesAround(element))
        {
            if (OverflowAppliesTo(box, boxProps))
                block ??= box;
            if (!IsDocumentElement(box) && !IsScrollContainer(box, boxProps))
                continue;

            // The layout has it stick in a box that is not scrolled.
            var shift = ContentShiftOf(box, boxProps);
            if (shift == default || block is null || ScrollportOf(box) is not { } port ||
                !TryGetSharedLayoutGeometry(block, out var around) || !TryGetSharedLayoutGeometry(box, out var scroller))
            {
                return default;
            }

            // It keeps clear of the padding of the box (measured).
            if (!IsDocumentElement(box))
                port = scroller.ContentBox;

            // Straight in the box, it goes as far as the content of that does, and not as far as the box shows.
            var (own, room, next) = (geometry.BorderBox, around.ContentBox, NextInFlow(element));
            if (ReferenceEquals(block, box))
            {
                var zoom = GetUsedZoomForElement(box);
                room.Width = Math.Max(room.Width, (float)(GetScrollWidthForDomElement(box, isRoot: false) * zoom) - (scroller.PaddingBox.Width - scroller.ContentBox.Width));
                room.Height = Math.Max(room.Height, (float)(GetScrollHeightForDomElement(box, isRoot: false) * zoom) - (scroller.PaddingBox.Height - scroller.ContentBox.Height));
            }

            return (
                HeldBack(element, props, "left", "right", (own.Left, own.Right), (room.Left, room.Right), (port.Left, port.Right), next?.Left, shift.X),
                HeldBack(element, props, "top", "bottom", (own.Top, own.Bottom), (room.Top, room.Bottom), (port.Top, port.Bottom), next?.Top, shift.Y));
        }

        return default;
    }

    /// <summary><see cref="StuckBy"/> on one axis, from <paramref name="start"/> to <paramref name="end"/>.</summary>
    /// <param name="own">Where the element is laid out.</param>
    /// <param name="room">Where the block is that it stays in.</param>
    /// <param name="port">Where the box shows what is in it.</param>
    /// <param name="next">Where what follows the element starts, if anything does.</param>
    /// <param name="shift">How far the box has moved what is in it.</param>
    private double HeldBack(DomElement element, Dictionary<string, string> props, string start, string end,
        (double Start, double End) own, (double Start, double End) room, (double Start, double End) port, double? next, double shift)
    {
        var zoom = GetUsedZoomForElement(element);
        if (shift == 0)
            return 0;

        if (Inset(start) is { } fromStart &&
            Math.Min(port.Start + fromStart - (own.Start - shift), room.End - Margin(end) - own.End) is > 0 and var held)
        {
            return held;
        }

        if (Inset(end) is not { } fromEnd)
            return 0;

        // One that is held at the end already with nothing scrolled comes loose where its place in the flow comes by,
        // and the layout does not say where that is. It is right before what follows it, or at the end of its block.
        var edge = port.End - fromEnd;
        var place = own.End < edge - 0.5 ? own.End : Math.Max(own.End, next ?? room.End - Margin(end));
        return Math.Max(Math.Min(place - shift, edge) - (own.End - shift), Math.Min(0, room.Start + Margin(start) - own.Start));

        double? Inset(string side) => IsAutoInset(props.GetValueOrDefault(side)) ? null : Length(side, (port.End - port.Start) / zoom);

        double Margin(string side) => Length("margin-" + side, percentageBasis: null);

        double Length(string property, double? percentageBasis) =>
            ParseCssLengthToPixelsWithViewport(props.GetValueOrDefault(property), element, percentageBasis: percentageBasis) * zoom;
    }

    /// <summary>Where the element that follows <paramref name="element"/> in the flow is laid out, or null.</summary>
    private RectangleF? NextInFlow(DomElement element)
    {
        for (var next = element.NextSibling; next is not null; next = next.NextSibling)
        {
            if (next is DomElement sibling && ClipEscapeOf(sibling, GetComputedProps(sibling)) == ClipEscape.None &&
                TryGetLaidOutBox(sibling, out var geometry))
            {
                return geometry.BorderBox;
            }
        }

        return null;
    }

    /// <summary>Whether an inset with the value <paramref name="value"/> leaves it to the layout where the box is.</summary>
    private static bool IsAutoInset(string? value) =>
        value?.Trim().ToLowerInvariant() is null or "" or "auto" or "initial" or "unset" or "revert" or "revert-layer";

    /// <summary>
    /// How far <paramref name="element"/> goes besides the boxes around it, for its <paramref name="anchor"/>, which the
    /// layout has it placed by, to be where it was next to it: the anchor can be in a scrolled box that it is not in.
    /// </summary>
    private (double X, double Y) MovedWithAnchor(DomElement element, DomElement anchor)
    {
        var goes = WayDrawnOf(anchor);
        foreach (var (box, props) in BoxesAround(element))
        {
            var (around, shift) = (WayDrawnOf(box), ContentShiftOf(box, props));
            return (goes.X - around.X + shift.X, goes.Y - around.Y + shift.Y);
        }

        return (goes.X, goes.Y);
    }

    /// <summary>
    /// What <paramref name="element"/> is placed by on an axis with <c>position-area</c>, <c>anchor()</c> or
    /// <c>anchor-center</c>, or null: the element that the function or else its <c>position-anchor</c> names, or the button
    /// that showed it, when it is a popover. On an axis with neither it stays where it is (measured).
    /// </summary>
    private DomElement? AnchorOf(DomElement element, Dictionary<string, string> props, bool vertical)
    {
        var name = props.GetValueOrDefault("position-anchor")?.Trim();
        var (start, end, alignment) = vertical ? ("top", "bottom", "align-self") : ("left", "right", "justify-self");
        if (props.GetValueOrDefault("position-area")?.Trim() is null or "" or "none" &&
            props.GetValueOrDefault(alignment)?.Trim().Equals("anchor-center", StringComparison.OrdinalIgnoreCase) != true)
        {
            if (!AnchorFunction.TryGetFirst(props.GetValueOrDefault(start) ?? "", out var reference) &&
                !AnchorFunction.TryGetFirst(props.GetValueOrDefault(end) ?? "", out reference))
            {
                return null;
            }

            if (!string.IsNullOrEmpty(reference.Name))
                name = reference.Name;
        }

        if (name?.StartsWith("--", StringComparison.Ordinal) != true)
            return _popoverShowings.TryGetValue(element, out var showing) ? showing.Invoker : null;

        return element.OwnerDocument.Descendants().OfType<DomElement>().LastOrDefault(candidate =>
            GetComputedProps(candidate).GetValueOrDefault("anchor-name") is { } names &&
            names.Split(',', StringSplitOptions.TrimEntries).Contains(name, StringComparer.Ordinal));
    }
}
