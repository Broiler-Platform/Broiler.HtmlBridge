using Broiler.CSS;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Where the elements of a page are once something in it has scrolled: as a script is told, by
/// <c>getBoundingClientRect()</c> and <c>elementFromPoint()</c>, and as the user sees them, for a press.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing ever scrolled, by what a script was told.</b> The layout is of a page that is not scrolled, so that a
/// scroll takes no other one, and a script was given its boxes as they are. After <c>scrollTo(0, 400)</c> a button 500
/// pixels down the page was still at 500, and <c>elementFromPoint()</c> found there what the user saw at 100. A script
/// in a frame was even told where things are on the page around it.
/// </para>
/// <para>
/// <b>Each element is shifted from where the layout has it</b> (<see cref="Shifts"/>): by as much as the boxes that it
/// is laid out in are scrolled, through their transforms, and by as much as it sticks, or one of them does. What is
/// placed by an anchor goes where that goes. All of it was measured in Chromium, and so was that a script counts from
/// the viewport of its own document.
/// </para>
/// <para>
/// <b>The user sees the page itself scrolled another way.</b> A host scrolls it as a whole: it lets nothing stick to the
/// window, and leaves what is fixed in that where it is. The boxes and the frames in it are drawn as they are scrolled,
/// which the markup says (DomBridge/Serialization.Scrolling.cs). A press goes by that. Once a page was scrolled, no
/// fixed button on it could be pressed: what is behind it was.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>How far something is from where the layout has it, in the pixels of that.</summary>
    private readonly record struct Shift(double X, double Y)
    {
        public static Shift operator +(Shift one, Shift other) => new(one.X + other.X, one.Y + other.Y);

        public static Shift operator -(Shift shift) => new(-shift.X, -shift.Y);
    }

    /// <summary>
    /// How far each element is from where the layout has it, in the viewport of its document: as a script is told, or as
    /// a host draws it, which has the page itself scrolled by the user. What is on that counts from the top of the page
    /// then. It holds as long as nothing scrolls and nothing is laid out anew.
    /// </summary>
    private sealed class Shifts
    {
        private readonly DomBridge _bridge;

        // How far the user has scrolled the page, or null for a script.
        private readonly Shift? _scrolledByUser;

        // Whether a box or a frame is scrolled. Asked once: a hit test wants to know it for every element of a page.
        private readonly bool _boxesAreScrolled;

        // How far the boxes that the bridge places are drawn from where the layout has them. Few differ: most go with the page.
        private readonly Shift[] _withAnchors;

        private readonly Dictionary<DomElement, Content> _contents = new(ReferenceEqualityComparer.Instance);

        // What is being placed next to its anchor: two can be the anchors of each other.
        private HashSet<DomElement>? _placed;

        /// <summary>What a box does to what is laid out in it.</summary>
        /// <param name="Shift">How far that is from where the layout has it.</param>
        /// <param name="InWindow">How much of this is for what is fixed in the window, on a page that the user has scrolled.</param>
        /// <param name="Stuck">How much of this is for what sticks, or goes with an anchor: the box, or one around it.</param>
        /// <param name="TakenAlong">How far what sticks inside of <paramref name="Scroller"/> takes it along, before any transform.</param>
        /// <param name="Scroller">The box that scrolls it: the box itself, or the next one around it that scrolls.</param>
        /// <param name="RunsBackwards">Whether that one runs from right to left, or from the bottom up.</param>
        private readonly record struct Content(
            Shift Shift, Shift InWindow = default, Shift Stuck = default, Shift TakenAlong = default, DomElement? Scroller = null, bool RunsBackwards = false);

        private Shifts(DomBridge bridge, Shift? scrolledByUser)
        {
            _bridge = bridge;
            _scrolledByUser = scrolledByUser;
            _boxesAreScrolled = !bridge._scrolledBoxes.IsEmpty;
            _withAnchors = Drawn ? [.. bridge._placedByAnchor.Values.Where(static shift => shift != default).Distinct()] : [];
        }

        /// <summary>As a script is told.</summary>
        public static Shifts ForScripts(DomBridge bridge) => new(bridge, null);

        /// <summary>As a host draws a page that the user has scrolled to (<paramref name="scrollX"/>, <paramref name="scrollY"/>).</summary>
        public static Shifts AsDrawn(DomBridge bridge, double scrollX, double scrollY) => new(bridge, new Shift(scrollX, scrollY));

        /// <summary>Whether it is for a page that the user has scrolled, as a host draws it.</summary>
        private bool Drawn => _scrolledByUser is not null;

        public Shift Of(DomElement element)
        {
            // While nothing is scrolled, all of it is drawn where the layout has it.
            if (_scrolledByUser == default(Shift) && !_boxesAreScrolled && _withAnchors.Length == 0)
                return default;

            if (IsDocumentElement(element))
                return OfRoot(element);

            var around = Around(element);
            return MovedBy(around, element) + OwnShiftOf(element, around, out _);
        }

        /// <summary>How far what <paramref name="element"/> is laid out in moves it along.</summary>
        public Shift ByWhatIsAround(DomElement element) => Around(element).Shift;

        /// <summary>How far what is around <paramref name="element"/> moves it.</summary>
        private Shift MovedBy(Content around, DomElement element)
        {
            // The layout has what overflows a box that runs from right to left on the wrong side of it.
            if (around is not { RunsBackwards: true, Scroller: { } scroller })
                return around.Shift;

            return around.Shift + _bridge.ThroughTransforms(scroller, new Shift(
                RunsBackwards(scroller, vertical: false) ? -_bridge.LaidOutTooFar(element, scroller, vertical: false) : 0,
                RunsBackwards(scroller, vertical: true) ? -_bridge.LaidOutTooFar(element, scroller, vertical: true) : 0));
        }

        /// <summary>How much of that is for what sticks, or goes with an anchor: <paramref name="element"/> itself, or what it is in.</summary>
        public Shift StuckBy(DomElement element)
        {
            var around = Around(element);
            return around.Stuck + OwnShiftOf(element, around, out _);
        }

        /// <summary>
        /// How far <paramref name="element"/> itself is from where the layout has it in what it is in: it sticks, by as much
        /// before any transform, or it goes with an anchor.
        /// </summary>
        public Shift OwnShiftOf(DomElement element)
        {
            var props = _bridge.GetComputedProps(element);
            return IsSticky(props) ? StickyShiftOf(element, Around(element))
                : _boxesAreScrolled && _bridge.ClipEscapeOf(element, props) != ClipEscape.None ? WithAnchor(element, Around(element))
                : default;
        }

        private Shift StickyShiftOf(DomElement element, Content around) =>
            around.Scroller is { } scroller ? _bridge.StickyShiftOf(element, scroller, around.TakenAlong, Drawn) : default;

        /// <summary>How far <paramref name="element"/> itself is from where what is around it moves it: it sticks, or it goes with an anchor.</summary>
        /// <param name="sticky">How far it sticks, before any transform.</param>
        private Shift OwnShiftOf(DomElement element, Content around, out Shift sticky)
        {
            // What it sticks by comes out through the transforms around it, and not its own.
            sticky = StickyShiftOf(element, around);
            return sticky == default ? WithAnchor(element, around) : _bridge.ThroughTransforms(DrawnParentOf(element), sticky);
        }

        /// <summary>
        /// How far <paramref name="element"/> goes besides, on each axis that an anchor places it on, for where the anchor
        /// went: that can be in a box that is scrolled and does not scroll the element.
        /// </summary>
        private Shift WithAnchor(DomElement element, Content around)
        {
            var props = _bridge.GetComputedProps(element);
            if (_bridge.ClipEscapeOf(element, props) == ClipEscape.None)
                return default;

            // A host draws it where its anchor was when the page was drawn. What is fixed in the window stays there while
            // the user scrolls.
            if (Drawn && _bridge._placedByAnchor.TryGetValue(element, out var drawn))
                return drawn;

            var (across, down) = (_bridge.FollowedAnchorOf(element, props, vertical: false), _bridge.FollowedAnchorOf(element, props, vertical: true));
            if (across is null && down is null)
                return default;

            if (!(_placed ??= new(ReferenceEqualityComparer.Instance)).Add(element))
                return default;

            var moved = MovedBy(around, element);
            var shift = new Shift(
                across is null ? 0 : Besides(across).X,
                down is null ? 0 : Besides(down).Y);
            _placed.Remove(element);
            return shift;

            // Any other that is fixed in the window has not been moved, whatever it is anchored to on the page. What moves the
            // element alone is not taken back.
            Shift Besides(DomElement anchor)
            {
                var goes = Of(anchor) + -Around(anchor).InWindow + around.InWindow;
                return _bridge.IsMovedWithout(element, anchor) ? goes : goes + -moved;
            }
        }

        /// <summary>
        /// <paramref name="rect"/>, a box of <paramref name="element"/>, as large as that is shown: a host draws one that
        /// ends at the edge of the window up to there, however far up its anchor has been scrolled (<see cref="SizeAtAnchor"/>).
        /// </summary>
        public (double Left, double Top, double Width, double Height) AsLargeAsShown(DomElement element, (double Left, double Top, double Width, double Height) rect) =>
            Drawn && _bridge._sizesAtAnchor.TryGetValue(element, out var drawn)
                ? (rect.Left, rect.Top, drawn.Width ?? rect.Width, drawn.Height ?? rect.Height)
                : rect;

        /// <summary>
        /// Whether a box can be at a point that the layout has at <paramref name="rect"/>. While the page alone is
        /// scrolled, for the user it is drawn there, or as much further on, or as far from there as a box is that the bridge
        /// places, which rules out nearly all of a page before <see cref="Of"/>.
        /// </summary>
        public bool CanCover((double Left, double Top, double Width, double Height) rect, double x, double y)
        {
            if (_scrolledByUser is not { } scrolled || _boxesAreScrolled ||
                Covers(rect, x, y) || Covers(rect, x - scrolled.X, y - scrolled.Y))
            {
                return true;
            }

            foreach (var moved in _withAnchors)
            {
                if (Covers(rect, x - moved.X, y - moved.Y) || Covers(rect, x - scrolled.X - moved.X, y - scrolled.Y - moved.Y))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The root element of a document, which its viewport scrolls once the root's own transform has drawn it (measured);
        /// but for the page's own, which the user has scrolled with all that is on it.
        /// </summary>
        private Shift OfRoot(DomElement root) =>
            !Drawn ? _bridge.OffsetShiftIn(root) : _bridge.IsRootOfPage(root) ? default : _bridge.ScrollShiftIn(root);

        /// <summary>
        /// What the box that <paramref name="element"/> is laid out in does to it. One that is fixed in the window is in
        /// none: it is where the layout has it, and on the page as far down as the user has scrolled that.
        /// </summary>
        private Content Around(DomElement element)
        {
            Stack<(DomElement Box, Dictionary<string, string> Props)>? unknown = null;
            foreach (var around in _bridge.BoxesAround(element))
            {
                if (_contents.TryGetValue(around.Box, out var known))
                {
                    if (unknown is null)
                        return known;
                    break;
                }

                (unknown ??= new()).Push(around);
            }

            if (unknown is null)
            {
                // Chromium has it in the root element when that is transformed or contains its paint, and it goes with the page
                // then (measured). A host draws it in the window all the same.
                if (!Drawn && !_bridge.IsInTopLayer(element) && _bridge.GetOwningDocumentElement(element) is var root &&
                    ContainsFixedBoxes(_bridge.GetComputedProps(root)))
                {
                    return new Content(OfRoot(root), Scroller: root, RunsBackwards: RunsBackwards(root));
                }

                var inWindow = _scrolledByUser is { } scrolled && _bridge.GetFrameForContentDocument(GetOwningDocument(element)) is null ? scrolled : default;
                return new Content(inWindow, InWindow: inWindow);
            }

            // From the outside in, so that each box finds the one around it: a page can nest them as deep as it likes.
            Content content = default;
            while (unknown.TryPop(out var next))
                _contents[next.Box] = content = ContentOf(next.Box, next.Props);
            return content;
        }

        private Content ContentOf(DomElement box, Dictionary<string, string> props)
        {
            // Nothing sticks to the window of a page that the user has scrolled, as a host draws it.
            if (IsDocumentElement(box))
                return Drawn && _bridge.IsRootOfPage(box) ? default : new Content(OfRoot(box), Scroller: box, RunsBackwards: RunsBackwards(box));

            var around = Around(box);
            var own = OwnShiftOf(box, around, out var sticky);
            var stuck = around.Stuck + own;

            // A host draws the options of a list box as if that were not scrolled.
            return _bridge.IsScrollContainer(box, props) && !(Drawn && IsSelectListBox(box))
                ? new Content(MovedBy(around, box) + own + _bridge.ScrollShiftIn(box), around.InWindow, stuck, Scroller: box, RunsBackwards: RunsBackwards(box))
                : around with { Shift = around.Shift + own, Stuck = stuck, TakenAlong = around.TakenAlong + sticky };
        }

        private bool RunsBackwards(DomElement scroller) =>
            RunsBackwards(scroller, vertical: false) || RunsBackwards(scroller, vertical: true);

        // What a host draws has what is on the wrong side put right only in a box that is scrolled that way.
        private bool RunsBackwards(DomElement scroller, bool vertical) =>
            Drawn ? _bridge.GetElementScrollOffset(scroller, vertical) < 0 : _bridge.AxisUsesReversedScrollDirection(scroller, vertical);
    }

    /// <summary>
    /// What <c>getBoundingClientRect()</c> answers for <paramref name="element"/>: where its box is in the viewport of
    /// its document, in the pixels of that. One without a box is at 0,0 and has no size, however the page is scrolled.
    /// </summary>
    private (double Left, double Top, double Width, double Height) ClientRectOf(DomElement element) =>
        WithLayoutGeometryCache(() => InViewport(element) ?? RectWithoutBox(element));

    /// <summary>What <c>getClientRects()</c> answers: the one rectangle of <paramref name="element"/>, or none when it is not displayed.</summary>
    private IReadOnlyList<(double Left, double Top, double Width, double Height)> ClientRectsOf(DomElement element) =>
        WithLayoutGeometryCache<IReadOnlyList<(double, double, double, double)>>(() =>
            InViewport(element) is { } rect ? [rect]
            : element.IsConnected && HasAssociatedLayoutBox(element) && IsDisplayed(element) ? [RectWithoutBox(element)]
            : []);

    /// <summary>Where <paramref name="element"/> is in the viewport of its document, or null when the layout does not say.</summary>
    private (double Left, double Top, double Width, double Height)? InViewport(DomElement element)
    {
        (double Left, double Top, double Width, double Height) rect;
        if (TryGetSvgClientRect(element, out var shape))
            rect = shape;
        else if (HasBox(element) && TryGetBox(element, out var box))
            rect = ApplyTransformChain(element, (box.BorderBox.Left, box.BorderBox.Top, box.BorderBox.Width, box.BorderBox.Height));
        else
            return null;

        return InViewport(element, rect, Shifts.ForScripts(this));
    }

    /// <summary>
    /// Where <paramref name="rect"/>, a box of <paramref name="element"/> by the coordinates of the layout, is in the
    /// viewport of its document, in the pixels of that. On a page that the user has scrolled it is where that is drawn.
    /// </summary>
    private (double Left, double Top, double Width, double Height) InViewport(
        DomElement element, (double Left, double Top, double Width, double Height) rect, Shifts shifts)
    {
        var shift = shifts.Of(element);
        var viewport = ViewportOf(GetOwningDocumentElement(element));
        return (
            (rect.Left + shift.X - viewport.Left) / viewport.Zoom,
            (rect.Top + shift.Y - viewport.Top) / viewport.Zoom,
            rect.Width / viewport.Zoom,
            rect.Height / viewport.Zoom);
    }

    /// <summary>Where a host draws <paramref name="element"/> on the page: one that is in a frame, too.</summary>
    private (double Left, double Top, double Width, double Height) WhereDrawnOnPage(DomElement element, Shifts shifts)
    {
        var rect = InViewport(element, DocumentRectOf(element), shifts);
        while (GetOuterFrameElement(GetOwningDocumentElement(element)) is { } frame && TryGetSharedLayoutGeometry(frame, out _))
        {
            Span<double> xs = [rect.Left, rect.Left + rect.Width, rect.Left + rect.Width, rect.Left];
            Span<double> ys = [rect.Top, rect.Top, rect.Top + rect.Height, rect.Top + rect.Height];
            OutOfFrame(frame, GetOwningDocumentElement(element), shifts, xs, ys);
            rect = BoundsOf(xs, ys);
            element = frame;
        }

        return rect;
    }

    /// <summary>
    /// Moves points of the viewport that <paramref name="frame"/> shows the document of <paramref name="root"/> in to
    /// where that has them in the document that the frame is in, with what transforms it.
    /// </summary>
    private void OutOfFrame(DomElement frame, DomElement root, Shifts shifts, Span<double> xs, Span<double> ys)
    {
        var (inner, outer) = (ViewportOf(root), ViewportOf(GetOwningDocumentElement(frame)));
        for (var i = 0; i < xs.Length; i++)
            (xs[i], ys[i]) = (inner.Left + xs[i] * inner.Zoom, inner.Top + ys[i] * inner.Zoom);

        TryApplyTransformChain(frame, xs, ys);
        var shift = shifts.Of(frame);
        for (var i = 0; i < xs.Length; i++)
            (xs[i], ys[i]) = ((xs[i] + shift.X - outer.Left) / outer.Zoom, (ys[i] + shift.Y - outer.Top) / outer.Zoom);
    }

    /// <summary>
    /// What takes a point of the document that <paramref name="frame"/> is in into the viewport that it shows the one of
    /// <paramref name="root"/> in; null when the layout has no such frame, or one without a size.
    /// </summary>
    private Affine? IntoFrame(DomElement frame, DomElement root, Shifts shifts)
    {
        if (!TryGetSharedLayoutGeometry(frame, out _))
            return null;

        // The corner of the viewport and the points next to it say where a pixel of it goes across and down.
        Span<double> xs = [0, 1, 0], ys = [0, 0, 1];
        OutOfFrame(frame, root, shifts, xs, ys);
        var (acrossX, acrossY, downX, downY) = (xs[1] - xs[0], ys[1] - ys[0], xs[2] - xs[0], ys[2] - ys[0]);
        if (AreClose(acrossX, 1) && AreClose(acrossY, 0) && AreClose(downX, 0) && AreClose(downY, 1))
            return new Affine(1, 0, 0, 1, -xs[0], -ys[0]);

        var size = acrossX * downY - acrossY * downX;
        var into = new Affine(downY / size, -acrossY / size, -downX / size, acrossX / size, 0, 0);
        into = into with { E = -(into.A * xs[0] + into.C * ys[0]), F = -(into.B * xs[0] + into.D * ys[0]) };
        return into.IsFinite ? into : null;
    }

    /// <summary>The rectangle of an element the layout has no box for: the viewport for the root and the body, as long as nothing is laid out at all.</summary>
    private (double Left, double Top, double Width, double Height) RectWithoutBox(DomElement element) =>
        HasAssociatedLayoutBox(element) && IsViewportElementForMetrics(element) ? ViewportRectOf(element) : default;

    /// <summary>
    /// The box of <paramref name="element"/> in the layout. That of a row of a table, or of a group of rows, is the one
    /// around its cells. The layout has an empty box at the top of the page for these, and for what is not displayed
    /// because of something around it, which has none.
    /// </summary>
    private bool TryGetBox(DomElement element, out Broiler.Layout.BoxGeometry geometry)
    {
        if (!TryGetSharedLayoutGeometry(element, out geometry) || geometry.BorderBox.Equals(default))
        {
            if (IsTableTrackDisplay(DisplayOf(GetComputedProps(element))))
                return TryGetBoxAroundCells(element, out geometry);

            return TryGetSharedLayoutGeometry(element, out geometry) && IsDisplayed(element);
        }

        return true;
    }

    private bool TryGetBoxAroundCells(DomElement track, out Broiler.Layout.BoxGeometry geometry)
    {
        System.Drawing.RectangleF? around = null;
        foreach (var child in EnumerateRenderedChildren(track))
        {
            if (HasAssociatedLayoutBox(child) && TryGetBox(child, out var box))
                around = around is { } others ? System.Drawing.RectangleF.Union(others, box.BorderBox) : box.BorderBox;
        }

        geometry = around is { } cells ? new(cells, cells, cells) : default;
        return around is not null;
    }

    /// <summary>Whether neither <paramref name="element"/> nor anything it is drawn in is <c>display: none</c>, or in a closed details.</summary>
    private bool IsDisplayed(DomElement element)
    {
        for (DomElement? current = element; current is not null; current = DrawnParentOf(current))
        {
            if (ShownIn(Shown.Visible, current) == Shown.No)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Where the viewport of the document of <paramref name="root"/> is in the layout: for a frame, the content box of
    /// that. <c>Zoom</c> is how many pixels of the layout one of the document's is: a frame is zoomed with the page it
    /// is in, and what is in it does not know (measured).
    /// </summary>
    private (double Left, double Top, double Width, double Height, double Zoom) ViewportOf(DomElement root)
    {
        if (GetOuterFrameElement(root) is not { } frame || !TryGetSharedLayoutGeometry(frame, out var geometry))
            return (0, 0, GetViewportReferenceLength(root, vertical: false), GetViewportReferenceLength(root, vertical: true), 1);

        var box = geometry.ContentBox;
        var zoom = ZoomOfFrame(frame);
        return (box.Left, box.Top, box.Width / zoom, box.Height / zoom, zoom);
    }

    /// <summary>How many pixels of the layout one is of the document that <paramref name="frame"/> shows.</summary>
    private double ZoomOfFrame(DomElement frame) =>
        GetUsedZoomForElement(frame) / RootUsedZoomBase() is > 0.0001 and var zoom ? zoom : 1;

    /// <summary>How far what is in <paramref name="scroller"/> is shifted by where that is scrolled to.</summary>
    private Shift ScrollShiftIn(DomElement scroller) => ThroughTransforms(scroller, OffsetShiftIn(scroller));

    /// <summary>The same before any transform.</summary>
    private Shift OffsetShiftIn(DomElement scroller)
    {
        var zoom = ScrollZoomOf(scroller);
        return new Shift(
            -GetElementScrollOffset(scroller, vertical: false) * zoom,
            -GetElementScrollOffset(scroller, vertical: true) * zoom);
    }

    /// <summary>What a shift of the content of <paramref name="box"/> comes to on the page: its transforms, and those around it, scale and turn it.</summary>
    private Shift ThroughTransforms(DomElement? box, Shift shift)
    {
        if (box is null || shift == default)
            return shift;

        Span<double> xs = [0, shift.X], ys = [0, shift.Y];
        return TryApplyTransformChain(box, xs, ys) ? new Shift(xs[1] - xs[0], ys[1] - ys[0]) : shift;
    }

    // ── What sticks ──────────────────────────────────────────────────────────

    /// <summary>The longest length that Chromium has, in pixels. One that is longer is that long, so that no sum of them is infinite.</summary>
    private const double LongestLength = 1 << 25;

    /// <summary>An axis of the layout, counted from the side that a box is scrolled from: a box that runs backwards is one like any other, then.</summary>
    private readonly record struct Axis(bool Vertical, bool Backwards)
    {
        /// <summary>The side that it is counted from.</summary>
        public string Near => Vertical ? Backwards ? "bottom" : "top" : Backwards ? "right" : "left";

        /// <summary>The other side.</summary>
        public string Far => (this with { Backwards = !Backwards }).Near;

        /// <summary>Where <paramref name="stretch"/> of the layout is on it.</summary>
        public Stretch Of(Stretch stretch) => Backwards ? new Stretch(-stretch.End, -stretch.Start) : stretch;

        /// <summary>Where <paramref name="box"/> is on it.</summary>
        public Stretch Of(System.Drawing.RectangleF box) =>
            Of(Vertical ? new Stretch(box.Top, box.Bottom) : new Stretch(box.Left, box.Right));

        /// <summary>A distance on it, as one in the layout; and the other way round.</summary>
        public double Turned(double distance) => Backwards ? -distance : distance;
    }

    /// <summary>
    /// How far <paramref name="element"/> sticks from where the layout has it, before any transform. The layout has it
    /// where it sticks while nothing is scrolled, so this is nothing until something is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// As Chromium has it, measured: an inset keeps the box that far inside of what its scroll container shows, without
    /// the padding of that. A percentage is one of that. The box does not leave its containing block, less its own
    /// margins. The side that is scrolled from wins where the insets of both sides want the box.
    /// </para>
    /// <para>
    /// The box is where the flow has it as soon as it does not stick. The layout says where that is, unless it shows the
    /// box stuck to the end that a scroll moves away from: at the bottom of the window, further down the page.
    /// <see cref="StartInFlow"/> finds it then.
    /// </para>
    /// </remarks>
    /// <param name="scroller">What it sticks in: the nearest box around it that scrolls.</param>
    /// <param name="takenAlong">How far it is moved, with the block that it is in, by what sticks between the two.</param>
    /// <param name="drawn">Whether it is for the user, for whom nothing is put right in a box before that is scrolled.</param>
    private Shift StickyShiftOf(DomElement element, DomElement scroller, Shift takenAlong, bool drawn)
    {
        if (!IsSticky(GetComputedProps(element)) || IsInTopLayer(element) || !TryGetBox(element, out var own) ||
            ShownBy(scroller) is not { } shown || BlockAround(element, scroller) is not { } block)
        {
            return default;
        }

        return new Shift(OnAxis(vertical: false), OnAxis(vertical: true));

        double OnAxis(bool vertical)
        {
            var axis = new Axis(vertical, AxisUsesReversedScrollDirection(scroller, vertical));
            var zoom = ScrollZoomOf(scroller);
            var offset = axis.Turned(GetElementScrollOffset(scroller, vertical) * zoom);
            var moved = axis.Turned(vertical ? takenAlong.Y : takenAlong.X);
            if (offset == 0 && moved == 0 && (drawn || !axis.Backwards))
                return 0;

            var view = axis.Of(vertical ? shown.Down : shown.Across);
            var (insetNear, insetFar) = (SideOf(element, axis.Near, "inset-" + axis.Near, view.Length), SideOf(element, axis.Far, "inset-" + axis.Far, view.Length));
            if (insetNear is null && insetFar is null)
                return 0;

            var width = block.Geometry.ContentBox.Width;
            var (marginNear, marginFar) = (MarginOf(element, axis.Near, width), MarginOf(element, axis.Far, width));
            var laidOut = axis.Of(own.BorderBox);
            var tooFar = LaidOutTooFar(element, scroller, vertical);
            var box = laidOut.MovedBy(tooFar);
            var kept = axis.Of(block.Geometry.ContentBox);
            var atFarEnd = insetFar is { } fromFar && laidOut.End >= view.End - fromFar - 0.5;

            // A box that scrolls has its content in all that it scrolls over. How far that goes is worked out only when
            // it can matter: a box that fits into the view does not stick beyond it.
            if (!ReferenceEquals(block.Box, scroller))
                kept = kept.MovedBy(LaidOutTooFar(block.Box, scroller, vertical));
            else if (box.Length + marginNear + marginFar + (insetNear ?? 0) + (insetFar ?? 0) <= view.Length && !atFarEnd)
                kept = kept with { End = double.PositiveInfinity };
            else
                kept = kept with { End = kept.End + ScrollRangeOf(scroller, vertical) * zoom };
            kept = new Stretch(kept.Start + marginNear, kept.End - marginFar);

            // Where the flow has it. What the layout has on the wrong side it shows stuck to that.
            var flow = box;
            if (atFarEnd)
                flow = box.MovedBy(StartInFlow(element, box, kept, axis, width) - box.Start);
            else if (tooFar != 0 && insetNear is { } fromNear && laidOut.Start <= view.Start + fromNear + 0.5)
                flow = box.MovedBy(kept.Start - box.Start);

            var stuck = flow.MovedBy(moved);
            (view, kept) = (view.MovedBy(offset), kept.MovedBy(moved));
            if (insetFar is { } atFar)
                stuck = stuck.MovedBy(Math.Max(Math.Min(0, view.End - atFar - stuck.End), Math.Min(0, kept.Start - stuck.Start)));
            if (insetNear is { } atNear)
                stuck = stuck.MovedBy(Math.Min(Math.Max(0, view.Start + atNear - stuck.Start), Math.Max(0, kept.End - stuck.End)));
            return axis.Turned(stuck.Start - moved - box.Start);
        }
    }

    /// <summary>The block that <paramref name="element"/> is laid out in, which it does not leave by sticking. For the cells of a table, and what is around them, that is the table.</summary>
    private (DomElement Box, Broiler.Layout.BoxGeometry Geometry)? BlockAround(DomElement element, DomElement scroller)
    {
        foreach (var (box, props) in BoxesAround(element))
        {
            if (DisplayOf(props) is var display && display is not ("" or "inline") && !IsTableTrackDisplay(display) && TryGetLaidOutBox(box, out var geometry))
                return (box, geometry);
            if (ReferenceEquals(box, scroller))
                break;
        }

        return null;
    }

    /// <summary>What <paramref name="scroller"/> shows of its content while it is not scrolled, in the layout and without its padding; null when it has no box.</summary>
    private (Stretch Across, Stretch Down)? ShownBy(DomElement scroller)
    {
        if (IsDocumentElement(scroller))
            return ViewOf(scroller) is { } view ? (view.Across, view.Down) : null;

        return TryGetLaidOutBox(scroller, out var geometry) && geometry.ContentBox is var box
            ? (new Stretch(box.Left, box.Right), new Stretch(box.Top, box.Bottom))
            : null;
    }

    /// <summary>How far <paramref name="scroller"/> can be scrolled on an axis, in its own pixels.</summary>
    private double ScrollRangeOf(DomElement scroller, bool vertical)
    {
        var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(scroller);
        return vertical ? maxTop - minTop : maxLeft - minLeft;
    }

    /// <summary>
    /// Where on <paramref name="axis"/> the flow has <paramref name="element"/>, which the layout shows stuck to the far
    /// end of the view: after the box before it, at the start of its block when nothing is before it, or else, as after
    /// text, at the end of that.
    /// </summary>
    /// <param name="box">Where it sticks.</param>
    /// <param name="block">What it can be moved in.</param>
    /// <param name="width">What a percentage of a margin is one of.</param>
    private double StartInFlow(DomElement element, Stretch box, Stretch block, Axis axis, double width)
    {
        if (DrawnParentOf(element) is not { } parent)
            return box.Start;

        // Across the way that things follow each other a block starts where its container does, and what is beside others
        // is at the end of that, or it would not be shown there.
        var around = GetComputedProps(parent);
        var items = LaysOutItems(around);
        var inColumn = items && (around.GetValueOrDefault("flex-direction") ?? around.GetValueOrDefault("flex-flow"))?.Contains("column", StringComparison.OrdinalIgnoreCase) == true;
        var beside = !inColumn && IsLaidOutInRows(around, GetComputedProps(element));
        if (beside == axis.Vertical)
            return axis.Vertical ? block.End - box.Length : block.Start;

        DomElement? before = null;
        var first = true;
        foreach (var node in DrawnContentOf(parent).ChildNodes)
        {
            if (ReferenceEquals(node, element))
                break;

            var takesRoom = node switch
            {
                DomText text => !string.IsNullOrWhiteSpace(text.Data),
                DomElement sibling => IsInFlow(sibling, GetComputedProps(sibling)) && TryGetBox(sibling, out _),
                _ => false,
            };
            if (takesRoom)
                (before, first) = (node as DomElement, false);
        }

        if (first)
            return block.Start;

        if (before is not null && TryGetBox(before, out var geometry))
        {
            // Two margins between blocks are as wide as the wider one, and between the items of a flex box as both and its gap.
            var (after, own) = (MarginOf(before, axis.Far, width), MarginOf(element, axis.Near, width));
            var start = axis.Of(geometry.BorderBox).End + (items ? after + own + GapIn(parent, axis.Vertical) : Math.Max(after, own));
            if (start + box.Length <= block.End + 0.5)
                return start;
        }

        return block.End - box.Length;
    }

    private double GapIn(DomElement parent, bool vertical)
    {
        var props = GetComputedProps(parent);
        var value = props.GetValueOrDefault(vertical ? "row-gap" : "column-gap");
        if (string.IsNullOrWhiteSpace(value) && props.GetValueOrDefault("gap")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } gaps)
            value = gaps[vertical ? 0 : ^1];

        var size = TryGetLaidOutBox(parent, out var geometry) ? vertical ? geometry.ContentBox.Height : geometry.ContentBox.Width : 0;
        return LengthInLayout(parent, value, size);
    }

    private double MarginOf(DomElement element, string side, double width) =>
        SideOf(element, "margin-" + side, "margin-" + side, width) ?? 0;

    /// <summary>What <paramref name="element"/> has on one side, by a longhand or else by the shorthand; null for nothing and for <c>auto</c>.</summary>
    /// <param name="size">What a percentage is one of.</param>
    private double? SideOf(DomElement element, string longhand, string sideOfShorthand, double size)
    {
        var props = GetComputedProps(element);
        var value = props.GetValueOrDefault(longhand);
        if (string.IsNullOrWhiteSpace(value))
            value = ResolveSideFromShorthand(props, sideOfShorthand);
        return string.IsNullOrWhiteSpace(value) || value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? null
            : LengthInLayout(element, value, size);
    }

    /// <summary>A length that <paramref name="element"/> has, in the pixels of the layout, as <paramref name="size"/> is.</summary>
    private double LengthInLayout(DomElement element, string? value, double size)
    {
        var zoom = GetUsedZoomForElement(element);
        return Math.Clamp(ParseCssLengthToPixelsWithViewport(value, element, percentageBasis: size / zoom) * zoom, -LongestLength, LongestLength);
    }

    // ── What goes with an anchor ─────────────────────────────────────────────

    // The boxes that the bridge places at their anchors on the page that a host draws, and not the layout engine, with how
    // far each is drawn from where the layout for scripts has it (NotePlaced).
    private readonly Dictionary<DomElement, Shift> _placedByAnchor = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether <paramref name="element"/> is laid out in something that does not have <paramref name="anchor"/> in it: next
    /// to an anchor that is fixed, one that is absolute goes with the page (measured).
    /// </summary>
    private bool IsMovedWithout(DomElement element, DomElement anchor) =>
        BoxesAround(element).Select(static box => box.Box).FirstOrDefault() is { } box &&
        !ReferenceEquals(box, anchor) && !BoxesAround(anchor).Any(other => ReferenceEquals(other.Box, box));

    /// <summary>
    /// What <paramref name="element"/> goes along with on an axis, or null: the anchor that places it there, when that is
    /// its default anchor or is scrolled by the same box as that is. Any other it leaves behind (measured).
    /// </summary>
    private DomElement? FollowedAnchorOf(DomElement element, Dictionary<string, string> props, bool vertical)
    {
        if (AnchorNameOn(props, vertical) is not { } name || DefaultAnchorOf(element, props) is not { } followed)
            return null;

        if (name.Length == 0 || name == props.GetValueOrDefault("position-anchor")?.Trim())
            return followed;

        return AnchorNamed(element, name) is { } other && ReferenceEquals(ScrollerOf(other), ScrollerOf(followed)) ? other : null;
    }

    /// <summary>
    /// What <paramref name="element"/> is placed by on an axis with <c>position-area</c>, <c>anchor()</c> or
    /// <c>anchor-center</c>, or null: the element that the function or else its <c>position-anchor</c> names, or the button
    /// that showed it, when it is a popover. On an axis with neither it stays where it is (measured).
    /// </summary>
    private DomElement? AnchorOf(DomElement element, Dictionary<string, string> props, bool vertical) =>
        AnchorNameOn(props, vertical) is not { } name ? null
        : name.Length == 0 ? DefaultAnchorOf(element, props)
        : AnchorNamed(element, name);

    /// <summary>The name of the anchor that places a box on an axis: empty for its default anchor, and null when none does.</summary>
    private static string? AnchorNameOn(Dictionary<string, string> props, bool vertical)
    {
        var (start, end, alignment) = vertical ? ("top", "bottom", "align-self") : ("left", "right", "justify-self");
        if (props.GetValueOrDefault("position-area")?.Trim() is not (null or "" or "none") ||
            props.GetValueOrDefault(alignment)?.Trim().Equals("anchor-center", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "";
        }

        return AnchorFunction.TryGetFirst(props.GetValueOrDefault(start) ?? "", out var reference) ||
               AnchorFunction.TryGetFirst(props.GetValueOrDefault(end) ?? "", out reference)
            ? reference.Name ?? ""
            : null;
    }

    /// <summary>The element that <c>position-anchor</c> names, or the button that showed <paramref name="element"/>, when it is a popover.</summary>
    private DomElement? DefaultAnchorOf(DomElement element, Dictionary<string, string> props) =>
        props.GetValueOrDefault("position-anchor")?.Trim() is { } name && name.StartsWith("--", StringComparison.Ordinal) ? AnchorNamed(element, name)
        : _popoverShowings.TryGetValue(element, out var showing) ? showing.Invoker : null;

    private DomElement? AnchorNamed(DomElement element, string name) =>
        element.OwnerDocument.Descendants().OfType<DomElement>().LastOrDefault(candidate =>
            GetComputedProps(candidate).GetValueOrDefault("anchor-name") is { } names &&
            names.Split(',', StringSplitOptions.TrimEntries).Contains(name, StringComparer.Ordinal) && HasBox(candidate));
}
