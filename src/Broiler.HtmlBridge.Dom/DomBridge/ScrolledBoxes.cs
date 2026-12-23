using System.Collections.Concurrent;
using System.Drawing;
using Broiler.CSS;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Where the content of a scrolled box or frame is, and what is on a page that is scrolled itself: what a script
/// measures, what the pointer hits and where the focused field is, by a layout in which nothing is scrolled.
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
/// frame's own viewport and in the pixels of its document, wherever the page has the frame, whatever that is scrolled
/// to and however it is zoomed (<see cref="ViewportOf"/>).
/// </para>
/// <para>
/// <b>A viewport moves the root element</b> of its document, and with that what is laid out in it: a page is counted
/// from the top of its window, however far it is scrolled. What is fixed stays there, a modal dialog or a popover that
/// is <c>absolute</c> does not. The root's transform draws the document before the viewport moves it, and its zoom
/// makes no difference to how far.
/// </para>
/// <para>
/// <b>The layout stays the one of a page that is not scrolled.</b> No scroll changes it, so a script that scrolls in a
/// loop has the page laid out once (<see cref="LayoutSnapshotKey"/>), and the scroll to the focus works out where a
/// box has to be scrolled to from it (<see cref="BringIntoView"/>). The offsets come off when a place is asked for.
/// The host draws from markup that says where the boxes are scrolled to (DomBridge/Serialization.Scrolling.cs).
/// </para>
/// <para>
/// <b>The page's own viewport is not one of the boxes</b> that are drawn scrolled: its host does that
/// (<see cref="ViewportScroll"/>). To the host, a place on the page is one in its layout, wherever that is scrolled to:
/// the window's and as far as the host has scrolled it (<see cref="PointerInput"/>, <see cref="FocusedTextField"/>). The
/// host keeps it in range as well, and here it is only scrolled back by what a change has made it shorter
/// (<see cref="BringPageIntoRange"/>).
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The boxes that are scrolled, and the root elements of the frames that are. That of the page is not one of them.
    private readonly ConcurrentDictionary<DomElement, byte> _scrolledBoxes = new(ReferenceEqualityComparer.Instance);

    // Where the host shows the page, while it is looked up what a pointer of its is at (WhereShown); null otherwise.
    private (double X, double Y)? _pageShownAt;

    /// <summary>
    /// Whether scroll offsets have to come off the layout. A page in which nothing is scrolled pays for nothing here, and
    /// the layout of a page that the capture path has marked has them off already (<see cref="ApplyScrollSimulation"/>).
    /// </summary>
    private bool TakesScrollsOff => _takesScrollsOffInPass ?? ((IsPageScrolled || !_scrolledBoxes.IsEmpty) && !_anchorPassAppliedToLiveTree);

    // The same for the geometry pass that goes on, in which nothing scrolls. It is asked for every element of a hit test,
    // and an empty ConcurrentDictionary takes all of its locks to say that it is: that was a third of the time.
    private bool? _takesScrollsOffInPass;

    /// <summary>Whether the page itself is scrolled, by what is stored alone.</summary>
    private bool IsPageScrolled =>
        _pageShownAt is { } at ? at != default
        : DocumentElement is { } root && _scrollRuntimeStates.TryGetValue(root, out var state) && (state.Left.Value != 0 || state.Top.Value != 0);

    // The layout that the scrolled boxes were last seen to be in range by; null once one is scrolled again.
    private object? _scrollsInRangeOf;

    // Whether something has changed since that can have left one of them further than its content goes. Markup that is
    // drawn takes a layout only then: it is asked for with every change to a page, a clock that ticks somewhere too.
    private bool _scrollsInDoubt;

    // Worked out once in a geometry pass, in which nothing scrolls.
    private readonly ConcurrentDictionary<DomElement, WayDrawn> _waysDrawn = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<DomElement, (double X, double Y)> _contentShifts = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<DomElement, (double X, double Y)> _stuckBy = new(ReferenceEqualityComparer.Instance);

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
        _pageEnd = null;
    }

    /// <summary>
    /// The offset that <paramref name="element"/> answers for its scroll position, for which Chromium lays the page out:
    /// a box can be out of range by a change that nothing was laid out for yet. Without one it is as it was, and a list
    /// that asks with every scroll is answered at once. One that is not displayed is at 0 until it is again (measured).
    /// </summary>
    private double GetScrollOffsetAfterLayout(DomElement element, bool vertical) =>
        !_scrolledBoxes.ContainsKey(element) ? GetElementScrollOffset(element, vertical)
        : !IsDisplayed(element) ? 0
        : _scrollsInDoubt ? WithLayoutGeometryCache(() => GetElementScrollOffset(element, vertical))
        : GetElementScrollOffset(element, vertical);

    /// <summary>
    /// Scrolls every box back that is further than its content goes by the layout of the geometry pass that starts --
    /// some of it went, or a frame was sent past its end -- with the <c>scroll</c> and <c>scrollend</c> of any other
    /// scroll. Chromium does so whenever it has laid the page out. A box that is not displayed keeps its offset for
    /// when it is (both measured).
    /// </summary>
    /// <remarks>
    /// Nothing did this as long as an offset was only a number a script read back. Now that the box is drawn by it, it
    /// would show nothing at all. The page itself is another matter (<see cref="BringPageIntoRange"/>).
    /// </remarks>
    private void BringScrollsIntoRange()
    {
        if (_scrolledBoxes.IsEmpty || !TakesScrollsOff || ReferenceEquals(_scrollsInRangeOf, _sharedGeometrySnapshot))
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

    // Where the page ended by the layout that was looked at last.
    private PageEnd? _pageEnd;

    /// <summary>Where a page ends by one layout: its root element, and the last of all that is on it, seen or not.</summary>
    private sealed record PageEnd(object Layout, double RootRight, double RootBottom, double Right, double Bottom);

    /// <summary>
    /// Scrolls the page back when a change has left it shorter than it is scrolled to, as Chromium does as soon as it
    /// has laid it out, with <c>scroll</c> and <c>scrollend</c> (measured).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Its host does so as well, but only when it draws the page again. A script that takes most of a page out and then
    /// measures what is left would have that as far above the window as the page had been scrolled.
    /// </para>
    /// <para>
    /// <b>Only what the change took is taken back.</b> How far the page goes the host knows best
    /// (<see cref="ScrollViewportTo"/>): it has the images, and may have it longer than the layout here does. One that
    /// is past the end by this layout alone is left there, or the user would not get to the end of it. So it has to have
    /// got shorter since the layout before: by its root element, or by all that is on it, for a page whose root is as
    /// high as the window, whatever comes out of it.
    /// </para>
    /// </remarks>
    private void BringPageIntoRange()
    {
        if (DocumentElement is not { } root || _anchorPassAppliedToLiveTree ||
            _sharedGeometrySnapshot is not { } layout || ReferenceEquals(_pageEnd?.Layout, layout))
        {
            return;
        }

        double right = 0, bottom = 0;
        foreach (var (element, geometry) in layout)
        {
            if (ReferenceEquals(element.OwnerDocument, _document))
                (right, bottom) = (Math.Max(right, geometry.BorderBox.Right), Math.Max(bottom, geometry.BorderBox.Bottom));
        }

        var before = _pageEnd;
        var now = _pageEnd = layout.TryGetValue(root, out var page)
            ? new PageEnd(layout, page.BorderBox.Right, page.BorderBox.Bottom, right, bottom)
            : null;
        if (before is null || now is null)
            return;

        var state = ScrollStateFor(root);
        var (left, top, zoom) = (state.Left.Value, state.Top.Value, ScrollZoomOf(root));
        var (pastRight, pastBottom) = (
            PastTheEnd(left, _viewportWidth, before.RootRight, now.RootRight, before.Right, now.Right),
            PastTheEnd(top, _viewportHeight, before.RootBottom, now.RootBottom, before.Bottom, now.Bottom));
        if (pastRight is null && pastBottom is null)
            return;

        var (_, maxLeft, _, maxTop) = GetScrollBounds(root);
        var back = (Left: Math.Min(left, (maxLeft + pastRight) ?? left), Top: Math.Min(top, (maxTop + pastBottom) ?? top));
        if (AreClose(back.Left, left) && AreClose(back.Top, top))
            return;

        StoreScrollOffset(root, back.Left, back.Top);
        if (ViewportScrollIsHeard())
        {
            PendScrollEvent(_pendingScrollTargets, root);
            PendScrollEvent(_pendingScrollEndTargets, root);
        }

        // How far past the end of the page the host had the window before a change that has made the page end before it;
        // null when none has.
        double? PastTheEnd(double scrolled, double size, double rootBefore, double rootNow, double allBefore, double allNow)
        {
            var end = (scrolled + size) * zoom;
            return scrolled <= 0 ? null
                : end > rootNow + 1 && end <= rootBefore + 1 ? 0
                : end > allNow + 1 && allNow < allBefore ? Math.Max(0, end - allBefore) / zoom
                : null;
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
    /// Where <paramref name="box"/>, a box that scrolls or the root element of a document, shows what is in it, by the
    /// coordinates of the layout: its padding box, the content box of the frame, or the window. Null when it is not laid
    /// out.
    /// </summary>
    private RectangleF? ScrollportOf(DomElement box)
    {
        if (IsRootOfPage(box))
        {
            var zoom = ScrollZoomOf(box);
            return new RectangleF(0, 0, (float)(_viewportWidth * zoom), (float)(_viewportHeight * zoom));
        }

        var frame = IsDocumentElement(box) ? GetOuterFrameElement(box) : null;
        return !TryGetDisplayedBox(frame ?? box, out var geometry) ? null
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
    /// viewport of the frame the element is in, or in the window.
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

        var (originX, originY, zoom) = ViewportOf(element);
        return ((box.Left - originX) / zoom, (box.Top - originY) / zoom, box.Width / zoom, box.Height / zoom);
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

        var (originX, originY, zoom) = ViewportOf(element);
        for (var i = 0; i < xs.Length; i++)
            (xs[i], ys[i]) = ((xs[i] - originX) / zoom, (ys[i] - originY) / zoom);
    }

    /// <summary>
    /// Where <paramref name="element"/> is drawn on the page, by the coordinates of the page's layout: that of an element
    /// in a frame too, and that of a fixed one where the page is scrolled to.
    /// </summary>
    private (double Left, double Top, double Width, double Height) WhereDrawnOnPage(DomElement element)
    {
        if (!TryGetLaidOutBox(element, out _))
            return default;

        var box = GetBoundingClientRectForDomElement(element, isRoot: false);
        while (GetFrameForContentDocument(element.OwnerDocument) is { } frame)
        {
            var (originX, originY, zoom) = ViewportOf(element);
            box = WhereDrawn(frame, (originX + box.Left * zoom, originY + box.Top * zoom, box.Width * zoom, box.Height * zoom));
            element = frame;
        }

        var (x, y) = TakesScrollsOff ? PageShift : default;
        return (box.Left + x, box.Top + y, box.Width, box.Height);
    }

    /// <summary>
    /// The viewport of the document that a frame shows: how big it is, in its own pixels, and what takes a point of the
    /// document that the frame is in into it.
    /// </summary>
    private readonly record struct FrameViewport(Affine Into, double Width, double Height)
    {
        public bool Has(double x, double y) => x >= 0 && y >= 0 && x < Width && y < Height;
    }

    /// <summary>The viewport that <paramref name="frame"/> shows its document in; null when it is not laid out, or drawn without a size.</summary>
    private FrameViewport? ViewportIn(DomElement frame)
    {
        if (!TryGetSharedLayoutGeometry(frame, out var geometry))
            return null;

        var (content, zoom) = (geometry.ContentBox, ScrollZoomOf(frame));
        var (width, height) = (content.Width / zoom, content.Height / zoom);
        Span<double> xs = [content.Left, content.Right, content.Left];
        Span<double> ys = [content.Top, content.Top, content.Bottom];
        MoveToWhereDrawn(frame, xs, ys);

        // The corner of the viewport and the two next to it say where a pixel of it goes across and down.
        var (acrossX, acrossY) = ((xs[1] - xs[0]) / width, (ys[1] - ys[0]) / width);
        var (downX, downY) = ((xs[2] - xs[0]) / height, (ys[2] - ys[0]) / height);
        if (AreClose(acrossX, 1) && AreClose(acrossY, 0) && AreClose(downX, 0) && AreClose(downY, 1))
            return new FrameViewport(new Affine(1, 0, 0, 1, -xs[0], -ys[0]), width, height);

        var size = acrossX * downY - acrossY * downX;
        var into = new Affine(downY / size, -acrossY / size, -downX / size, acrossX / size, 0, 0);
        into = into with { E = -(into.A * xs[0] + into.C * ys[0]), F = -(into.B * xs[0] + into.D * ys[0]) };
        return into.IsFinite ? new FrameViewport(into, width, height) : null;
    }

    /// <summary>
    /// Where the viewport of the document of <paramref name="element"/> starts in the layout, in which a frame's document
    /// is laid out in the frame, at the corner of its content box; and how many pixels of the layout one of its own is.
    /// The window starts where the layout does.
    /// </summary>
    /// <remarks>
    /// A <c>zoom</c> on a frame or around it makes all in its document bigger, the document's own pixels too: a button of
    /// 100 pixels there measures 100. That of a root element does not do so to the window's or the frame's (both measured).
    /// </remarks>
    private (double X, double Y, double Zoom) ViewportOf(DomElement element) =>
        GetFrameForContentDocument(element.OwnerDocument) is { } frame && TryGetSharedLayoutGeometry(frame, out var geometry)
            ? (geometry.ContentBox.Left, geometry.ContentBox.Top, ScrollZoomOf(frame))
            : (0, 0, 1);

    /// <summary>How <paramref name="element"/> gets to where it is drawn in its document, by itself and by all it is laid out in.</summary>
    private WayDrawn WayDrawnOf(DomElement element)
    {
        if (_waysDrawn.TryGetValue(element, out var way))
            return way;

        // For anchors that are placed by one another. Nothing in the flow is placed by one.
        var elementProps = GetComputedProps(element);
        if (ClipEscapeOf(element, elementProps) != ClipEscape.None)
            _waysDrawn[element] = default;

        // The chain of transforms ends at a <foreignObject> (TryApplyTransformChain).
        var transforms = SvgLocalName(element) != "foreignobject";
        var own = OwnMoveOf(element, elementProps);
        way = new WayDrawn(own.X, own.Y, transforms && !string.IsNullOrWhiteSpace(GetElementTransformValue(element)));
        foreach (var (box, props) in BoxesAround(element))
        {
            var (around, shift) = (WayDrawnOf(box), ShiftIn(box, props));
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
            var (x, y) = ShiftIn(box, props);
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
    /// How far <paramref name="box"/> moves what is in it besides itself. A root element does not: it goes along when its
    /// viewport is scrolled (<see cref="OwnMoveOf"/>).
    /// </summary>
    private (double X, double Y) ShiftIn(DomElement box, Dictionary<string, string> props) =>
        IsDocumentElement(box) ? default : ContentShiftOf(box, props);

    /// <summary>
    /// How far the page's viewport has moved the page, to the left and up: by what the page is scrolled to, or by where
    /// its host shows it while a pointer is looked up. The root's zoom makes no difference to that (measured).
    /// </summary>
    private (double X, double Y) PageShift
    {
        get
        {
            if (_pageShownAt is { } at)
                return at;

            // A pinched page is laid out bigger as a whole.
            var ((x, y), pinch) = (ViewportScroll, RootUsedZoomBase());
            return (x * pinch, y * pinch);
        }
    }

    /// <summary>
    /// How far <paramref name="box"/> has moved what is in it, to the left and up, by the coordinates of the layout:
    /// not at all unless it is scrolled. For a root element, that is how far its viewport has.
    /// </summary>
    private (double X, double Y) ContentShiftOf(DomElement box, Dictionary<string, string> props)
    {
        var isPage = IsRootOfPage(box);
        if (!isPage && !_scrolledBoxes.ContainsKey(box))
            return default;

        if (_contentShifts.TryGetValue(box, out var shift))
            return shift;

        if (isPage)
        {
            shift = PageShift;
        }
        else if (IsDocumentElement(box) || IsScrollContainer(box, props))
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

            // The page is drawn as it is laid out, wherever its host scrolls it to.
            if (IsRootOfPage(box))
                break;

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
        if (_anyIsScrolledBackwardsInPass is { } known)
            return known;

        var any = false;
        foreach (var (box, _) in _scrolledBoxes)
            any = any || GetElementScrollOffset(box, vertical: false) < 0 || GetElementScrollOffset(box, vertical: true) < 0;

        if (_layoutGeometryPassActive)
            _anyIsScrolledBackwardsInPass = any;
        return any;
    }

    // The same for the geometry pass that goes on. Every element of a hit test asks for it.
    private bool? _anyIsScrolledBackwardsInPass;

    // ── What does not go along with a box ────────────────────────────────────

    /// <summary>
    /// How far <paramref name="element"/> itself is from where the boxes around it move it to: what sticks to the edge
    /// of a box, what is placed by an anchor in another one, what the layout has on the wrong side of one, and the root
    /// element, which has the viewport around it.
    /// </summary>
    private (double X, double Y) OwnMoveOf(DomElement element, Dictionary<string, string> props)
    {
        if (IsDocumentElement(element))
        {
            var (x, y) = ContentShiftOf(element, props);
            return (0 - x, 0 - y);
        }

        if (IsSticky(props))
            return StuckBy(element, props);

        return ClipEscapeOf(element, props) == ClipEscape.None ? LaidOutAstray(element) : (
            AnchorOf(element, props, vertical: false) is { } across ? MovedWithAnchor(element, across).X : 0,
            AnchorOf(element, props, vertical: true) is { } down ? MovedWithAnchor(element, down).Y : 0);
    }

    /// <summary>
    /// How far a <c>position: sticky</c> element is held back by the box that scrolls it: it stays inside that by its
    /// insets, but no further than the block it is in goes (CSS Positioned Layout 3 §6.3). What sticks around it to the
    /// same box takes it along with its block, and it is only held by what is missing then (measured).
    /// </summary>
    /// <remarks>
    /// That is worked out once in a geometry pass. Each asks all that stick around it, and those do the same: every one
    /// more in another took twice as long, and a page with forty of them never got an answer.
    /// </remarks>
    private (double X, double Y) StuckBy(DomElement element, Dictionary<string, string> props)
    {
        if (_stuckBy.TryGetValue(element, out var held))
            return held;

        held = WorkOutStuckBy(element, props);
        if (_layoutGeometryPassActive)
            _stuckBy[element] = held;
        return held;
    }

    private (double X, double Y) WorkOutStuckBy(DomElement element, Dictionary<string, string> props)
    {
        if (!TryGetSharedLayoutGeometry(element, out var geometry))
            return default;

        DomElement? block = null;
        (double X, double Y) along = default;
        foreach (var (box, boxProps) in BoxesAround(element))
        {
            if (OverflowAppliesTo(box, boxProps))
                block ??= box;
            if (!IsDocumentElement(box) && !IsScrollContainer(box, boxProps))
            {
                var (x, y) = IsSticky(boxProps) ? StuckBy(box, boxProps) : default;
                along = (along.X + x, along.Y + y);
                continue;
            }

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
            var (own, room) = (geometry.BorderBox, around.ContentBox);
            if (ReferenceEquals(block, box))
            {
                var zoom = ScrollZoomOf(box);
                room.Width = Math.Max(room.Width, (float)(GetScrollWidthForDomElement(box, isRoot: false) * zoom) - (scroller.PaddingBox.Width - scroller.ContentBox.Width));
                room.Height = Math.Max(room.Height, (float)(GetScrollHeightForDomElement(box, isRoot: false) * zoom) - (scroller.PaddingBox.Height - scroller.ContentBox.Height));
            }

            return (
                HeldBack(element, props, vertical: false, (own.Left, own.Right), (room.Left, room.Right), (port.Left, port.Right), shift.X - along.X),
                HeldBack(element, props, vertical: true, (own.Top, own.Bottom), (room.Top, room.Bottom), (port.Top, port.Bottom), shift.Y - along.Y));
        }

        return default;
    }

    /// <summary><see cref="StuckBy"/> on one axis.</summary>
    /// <param name="own">Where the element is laid out.</param>
    /// <param name="room">Where the block is that it stays in.</param>
    /// <param name="port">Where the box shows what is in it.</param>
    /// <param name="shift">How far the box has moved what is in it, less what has taken the element along.</param>
    private double HeldBack(DomElement element, Dictionary<string, string> props, bool vertical,
        (double Start, double End) own, (double Start, double End) room, (double Start, double End) port, double shift)
    {
        var (start, end) = vertical ? ("top", "bottom") : ("left", "right");
        var zoom = GetUsedZoomForElement(element);
        if (shift == 0)
            return 0;

        if (Inset(start) is { } fromStart &&
            Math.Min(port.Start + fromStart - (own.Start - shift), room.End - MarginOf(element, props, end) - own.End) is > 0 and var held)
        {
            return held;
        }

        if (Inset(end) is not { } fromEnd)
            return 0;

        // One that is held at the end already with nothing scrolled comes loose where its place in the flow comes by.
        var edge = port.End - fromEnd;
        var place = own.End < edge - 0.5 ? own.End : Math.Max(own.End, EndInFlow(element, props, vertical, own, room));
        return Math.Max(Math.Min(place - shift, edge) - (own.End - shift), Math.Min(0, room.Start + MarginOf(element, props, start) - own.Start));

        double? Inset(string side) => IsAutoInset(props.GetValueOrDefault(side)) ? null
            : ParseCssLengthToPixelsWithViewport(props.GetValueOrDefault(side), element, percentageBasis: (port.End - port.Start) / zoom) * zoom;
    }

    /// <summary>
    /// Where the place of <paramref name="element"/> in the flow ends, of which the layout does not say where it is when it
    /// has the element held elsewhere, at <paramref name="own"/>. What comes first in its block is held there, for it goes
    /// no further up. Else it is before what follows it, after what comes before it, or at the end of its block,
    /// <paramref name="room"/>.
    /// </summary>
    /// <remarks>
    /// By the margins between them. A neighbour that is held at the end itself says nothing, nor one with text in between.
    /// </remarks>
    private double EndInFlow(DomElement element, Dictionary<string, string> props, bool vertical,
        (double Start, double End) own, (double Start, double End) room)
    {
        var (start, end) = vertical ? ("top", "bottom") : ("left", "right");
        var isBlock = DisplayOf(props) is "block" or "flow-root" or "list-item" or "table" or "flex" or "grid" &&
            DrawnParentOf(element) is { } parent && !DisplayOf(GetComputedProps(parent)).Contains("flex", StringComparison.Ordinal) &&
            !DisplayOf(GetComputedProps(parent)).Contains("grid", StringComparison.Ordinal);

        // A block has its block to itself across.
        if (isBlock && !vertical)
            return room.Start + MarginOf(element, props, start) + own.End - own.Start;

        var before = Neighbour(static node => node.PreviousSibling, start, end, out var isFirst);
        if (isBlock && isFirst)
            return own.End;

        if (Neighbour(static node => node.NextSibling, end, start, out _) is { } next)
            return (vertical ? next.Box.Top : next.Box.Left) - next.Gap;

        return isBlock && before is { } last ? last.Box.Bottom + last.Gap + own.End - own.Start : room.End - MarginOf(element, props, end);

        // The next element in the flow on one side, and how far their margins keep it off; whether there is none on that side.
        (RectangleF Box, double Gap)? Neighbour(Func<DomNode, DomNode?> beside, string side, string facing, out bool isNone)
        {
            isNone = false;
            for (var node = beside(element); node is not null; node = beside(node))
            {
                if (node is DomText text && !string.IsNullOrWhiteSpace(text.Data))
                    return null;

                if (node is not DomElement sibling || GetComputedProps(sibling) is not { } its ||
                    ClipEscapeOf(sibling, its) != ClipEscape.None || !TryGetLaidOutBox(sibling, out var geometry))
                {
                    continue;
                }

                if (IsSticky(its) && !IsAutoInset(its.GetValueOrDefault(end)))
                    return null;

                var (one, other) = (MarginOf(element, props, side), MarginOf(sibling, its, facing));
                var gap = !isBlock ? one + other : Math.Max(0, Math.Max(one, other)) + Math.Min(0, Math.Min(one, other));
                return (geometry.BorderBox, gap);
            }

            isNone = true;
            return null;
        }
    }

    /// <summary>The margin of <paramref name="element"/> on <paramref name="side"/>, in the pixels of the layout.</summary>
    private double MarginOf(DomElement element, Dictionary<string, string> props, string side) =>
        ParseCssLengthToPixelsWithViewport(props.GetValueOrDefault("margin-" + side), element) * GetUsedZoomForElement(element);

    /// <summary>Whether an inset with the value <paramref name="value"/> leaves it to the layout where the box is.</summary>
    private static bool IsAutoInset(string? value) =>
        value?.Trim().ToLowerInvariant() is null or "" or "auto" or "initial" or "unset" or "revert" or "revert-layer";

    /// <summary>
    /// How far <paramref name="element"/> goes besides the boxes around it, for its <paramref name="anchor"/>, which the
    /// layout has it placed by, to be where it was next to it: the anchor can be in a scrolled box that it is not in.
    /// </summary>
    /// <remarks>
    /// It is moved by what scrolls the anchor and not itself, and not kept back from what scrolls itself alone: next to
    /// an anchor that is fixed, an <c>absolute</c> element goes with the page (measured).
    /// </remarks>
    private (double X, double Y) MovedWithAnchor(DomElement element, DomElement anchor)
    {
        var goes = WayDrawnOf(anchor);
        foreach (var (box, props) in BoxesAround(element))
        {
            if (!ReferenceEquals(anchor, box) && !BoxesAround(anchor).Any(other => ReferenceEquals(other.Box, box)))
                break;

            var (around, shift) = (WayDrawnOf(box), ShiftIn(box, props));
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
