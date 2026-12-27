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
/// <b>The user sees the same.</b> A host scrolls the page without another layout, and draws what is fixed in the window,
/// sticks to it or goes with an anchor where a script is told that it is. A press goes by that. Only does a host say where
/// a press is on the page, and not in the window, so for the user everything counts from the top of that. The boxes and
/// the frames on the page are drawn as they are scrolled, which the markup says (DomBridge/Serialization.Scrolling.cs).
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
    /// How far each element is from where the layout has it: as a script is told, in the viewport of its document, or as a
    /// host draws it on the page, which the user has scrolled. It holds as long as nothing scrolls and nothing is laid out
    /// anew.
    /// </summary>
    private sealed class Shifts
    {
        private readonly DomBridge _bridge;

        // Where the user has scrolled the page to, or null for a script.
        private readonly Shift? _scrolledByUser;

        // Asked once: a hit test wants to know them for every element of a page.
        private readonly bool _boxesAreScrolled, _allIsWhereLaidOut;

        // How far the boxes that the bridge places are drawn from where the layout has them. Few differ: most go with the page.
        private readonly Shift[] _withAnchors;

        private readonly Dictionary<DomElement, Content> _contents = new(ReferenceEqualityComparer.Instance);

        // What is being placed next to its anchor: two can be the anchors of each other.
        private HashSet<DomElement>? _placed;

        /// <summary>What a box does to what is laid out in it.</summary>
        /// <param name="Shift">How far that is from where the layout has it, in the viewport of its document.</param>
        /// <param name="Stuck">How much of this is for what sticks, or goes with an anchor: the box, or one around it.</param>
        /// <param name="TakenAlong">The same for those inside of <paramref name="Scroller"/>, before any transform.</param>
        /// <param name="Scroller">The box that scrolls it: the box itself, or the next one around it that scrolls.</param>
        /// <param name="RunsBackwards">Whether that one runs from right to left, or from the bottom up.</param>
        /// <param name="IsOnPage">Whether it goes with the page when that is scrolled. What is fixed in the window does not.</param>
        private readonly record struct Content(
            Shift Shift, Shift Stuck = default, Shift TakenAlong = default, DomElement? Scroller = null, bool RunsBackwards = false, bool IsOnPage = false);

        private Shifts(DomBridge bridge, Shift? scrolledByUser)
        {
            _bridge = bridge;
            _scrolledByUser = scrolledByUser;
            _boxesAreScrolled = !bridge._scrolledBoxes.IsEmpty;
            _withAnchors = Drawn ? [.. bridge._placedByAnchor.Values.Where(static shift => shift != default).Distinct()] : [];
            _allIsWhereLaidOut = scrolledByUser == default(Shift) && !_boxesAreScrolled && bridge._anchoredPlaces.Count == 0 && _withAnchors.Length == 0;
        }

        /// <summary>As a script is told.</summary>
        public static Shifts ForScripts(DomBridge bridge)
        {
            bridge.FollowDrawnPlaces();
            return new(bridge, null);
        }

        /// <summary>As a host draws a page that the user has scrolled to (<paramref name="scrollX"/>, <paramref name="scrollY"/>).</summary>
        public static Shifts AsDrawn(DomBridge bridge, double scrollX, double scrollY)
        {
            bridge.NoteDrawn(scrollX, scrollY);
            bridge.FollowDrawnPlaces();
            return new(bridge, new Shift(scrollX, scrollY));
        }

        /// <summary>The same, for boxes whose places are not known yet for this position (<see cref="DomBridge.FollowDrawnPlaces"/>).</summary>
        public static Shifts AsDrawnAt(DomBridge bridge, Shift scrolledTo) => new(bridge, scrolledTo);

        /// <summary>Whether it is for a page that the user has scrolled, as a host draws it.</summary>
        private bool Drawn => _scrolledByUser is not null;

        public Shift Of(DomElement element)
        {
            if (_allIsWhereLaidOut)
                return default;

            var shift = InViewport(element);
            return _scrolledByUser is { } scrolled && _bridge.GetFrameForContentDocument(GetOwningDocument(element)) is null
                ? shift + scrolled
                : shift;
        }

        private Shift InViewport(DomElement element)
        {
            if (IsDocumentElement(element))
                return ScrollShiftIn(element);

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
            // Nearly every element does neither, and needs nothing of what it is in.
            var props = _bridge.GetComputedProps(element);
            if (!IsSticky(props) && _bridge.ClipEscapeOf(element, props) == ClipEscape.None)
                return default;

            OwnShiftOf(element, Around(element), out var before);
            return before;
        }

        private Shift StickyShiftOf(DomElement element, Content around)
        {
            if (!IsSticky(_bridge.GetComputedProps(element)) || _bridge.IsInTopLayer(element))
                return default;

            // The layout says how a box sticks to the window, and a host that draws it asks the same.
            if (_bridge.HowItSticksToWindow(element) is { } position && _bridge.DocumentElement is { } page &&
                (around.Scroller is null || ReferenceEquals(around.Scroller, page) && !RunsBackwards(page)))
            {
                var (scrolled, view) = (around.IsOnPage ? ScrolledTo(page) : default, _bridge.ViewportOf(page));
                var shift = position.ShiftIn(new System.Drawing.RectangleF(
                    (float)(scrolled.X - around.TakenAlong.X), (float)(scrolled.Y - around.TakenAlong.Y),
                    (float)view.Width, (float)view.Height)) - position.LaidOutBy;
                return new Shift(shift.Width, shift.Height);
            }

            return around.Scroller is { } scroller
                ? _bridge.StickyShiftOf(element, scroller, around.TakenAlong, ScrolledTo(scroller), Drawn)
                : default;
        }

        /// <summary>How far <paramref name="element"/> itself is from where what is around it moves it: it sticks, or it goes with an anchor.</summary>
        /// <param name="before">The same before any transform.</param>
        private Shift OwnShiftOf(DomElement element, Content around, out Shift before)
        {
            // What it sticks by comes out through the transforms around it, and not its own.
            before = StickyShiftOf(element, around);
            return before == default ? before = WithAnchor(element, around) : _bridge.ThroughTransforms(DrawnParentOf(element), before);
        }

        /// <summary>
        /// How far <paramref name="element"/> goes besides, on each axis that an anchor places it on, for where the anchor
        /// went: that can be in a box that is scrolled and does not scroll the element, or on the page, for one that is
        /// fixed in the window.
        /// </summary>
        private Shift WithAnchor(DomElement element, Content around)
        {
            var props = _bridge.GetComputedProps(element);
            if (_bridge.ClipEscapeOf(element, props) == ClipEscape.None)
                return default;

            var across = _bridge.FollowedAnchorOf(element, props, vertical: false);
            var down = _bridge.FollowedAnchorOf(element, props, vertical: true);
            if (Drawn && _bridge._placedByAnchor.TryGetValue(element, out var drawn))
                return drawn;

            var anchored = _bridge.TryGetSharedLayoutGeometry(element, out var geometry) ? geometry.Anchored : null;
            if ((across is null && down is null && anchored is null) ||
                !(_placed ??= new(ReferenceEqualityComparer.Instance)).Add(element))
                return default;

            var with = anchored is null
                ? new Shift(across is null ? 0 : ShiftWith(across).X, down is null ? 0 : ShiftWith(down).Y)
                : _bridge.DefaultAnchorOf(element, props) is { } anchor && !(around.IsOnPage && !Around(anchor).IsOnPage)
                    ? InViewport(anchor) + -MovedBy(around, element)
                    : default;
            _placed.Remove(element);
            if (anchored is null)
                return with;

            Shift ShiftWith(DomElement anchor) =>
                around.IsOnPage && !Around(anchor).IsOnPage ? default
                : InViewport(anchor) + (_bridge.IsMovedWithout(element, anchor) ? default : -MovedBy(around, element));

            int? place = _bridge.AnchoredPlaceOf(element);
            var shift = anchored.ShiftWith(new System.Drawing.SizeF((float)with.X, (float)with.Y), ref place);
            if (_newPlaces is { } places)
                places[element] = place!.Value;
            return new Shift(shift.Width, shift.Height);
        }

        private Dictionary<DomElement, int>? _newPlaces;

        /// <summary>Which of its places by its anchor each of <paramref name="elements"/> has.</summary>
        public Dictionary<DomElement, int> PlacesOf(IEnumerable<DomElement> elements)
        {
            var places = _newPlaces = new(ReferenceEqualityComparer.Instance);
            foreach (var element in elements)
            {
                if (!places.ContainsKey(element))
                    InViewport(element);
            }

            _newPlaces = null;
            return places;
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
        /// Whether <paramref name="element"/> may go anywhere by itself, with all that is in it, while the page is scrolled:
        /// it sticks, or has an anchor.
        /// </summary>
        public bool MayGoByItself(DomElement element) =>
            Drawn && _bridge.GetComputedProps(element) is var props &&
            (IsSticky(props) || props.ContainsKey("position-anchor") || _bridge._popoverShowings.ContainsKey(element));

        /// <summary>
        /// Whether a box can be at a point that the layout has at <paramref name="rect"/>. While the page alone is
        /// scrolled, for the user it is drawn there, or as much further on, which rules out nearly all of a page before
        /// <see cref="Of"/>. It does not hold for what is in a box that goes somewhere by itself (<see cref="MayGoByItself"/>).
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
        /// Where <paramref name="scroller"/>, a box or the root element of a document, is scrolled to, in the pixels of the
        /// layout. For the user the page is where the host shows it.
        /// </summary>
        private Shift ScrolledTo(DomElement scroller)
        {
            if (_scrolledByUser is { } scrolled && _bridge.IsRootOfPage(scroller))
                return scrolled;

            var zoom = _bridge.ScrollZoomOf(scroller);
            return new Shift(
                _bridge.GetElementScrollOffset(scroller, vertical: false) * zoom,
                _bridge.GetElementScrollOffset(scroller, vertical: true) * zoom);
        }

        /// <summary>
        /// How far what is in <paramref name="scroller"/> is shifted by where that is scrolled to. A viewport scrolls its
        /// document once the root's own transform has drawn it (measured), but a host draws it the other way round in a frame.
        /// </summary>
        private Shift ScrollShiftIn(DomElement scroller) =>
            IsDocumentElement(scroller) && (!Drawn || _bridge.IsRootOfPage(scroller))
                ? -ScrolledTo(scroller)
                : _bridge.ThroughTransforms(scroller, -ScrolledTo(scroller));

        /// <summary>What the box that <paramref name="element"/> is laid out in does to it. One that is fixed in the window is in none.</summary>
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

            // It is fixed in the root element when that is transformed or contains its paint, and goes with the page then
            // (measured). In a frame a host draws it in the window of that all the same.
            if (unknown is null && !_bridge.IsInTopLayer(element) && _bridge.GetOwningDocumentElement(element) is var root &&
                (!Drawn || _bridge.IsRootOfPage(root)) && _bridge.GetComputedProps(root) is var props && ContainsFixedBoxes(props))
            {
                return ContentOf(root, props);
            }

            // From the outside in, so that each box finds the one around it: a page can nest them as deep as it likes.
            Content content = default;
            while (unknown?.TryPop(out var next) == true)
                _contents[next.Box] = content = ContentOf(next.Box, next.Props);
            return content;
        }

        private Content ContentOf(DomElement box, Dictionary<string, string> props)
        {
            if (IsDocumentElement(box))
                return new Content(ScrollShiftIn(box), Scroller: box, RunsBackwards: RunsBackwards(box), IsOnPage: true);

            var around = Around(box);
            var own = OwnShiftOf(box, around, out var before);
            var stuck = around.Stuck + own;

            // A host draws the options of a list box as if that were not scrolled.
            return _bridge.IsScrollContainer(box, props) && !(Drawn && IsSelectListBox(box))
                ? new Content(MovedBy(around, box) + own + ScrollShiftIn(box), stuck, Scroller: box, RunsBackwards: RunsBackwards(box), IsOnPage: around.IsOnPage)
                : around with { Shift = around.Shift + own, Stuck = stuck, TakenAlong = around.TakenAlong + before };
        }

        private bool RunsBackwards(DomElement scroller) =>
            RunsBackwards(scroller, vertical: false) || RunsBackwards(scroller, vertical: true);

        // What a host draws has what is on the wrong side put right only in a box that is scrolled that way.
        private bool RunsBackwards(DomElement scroller, bool vertical) =>
            !Drawn ? _bridge.AxisUsesReversedScrollDirection(scroller, vertical)
            : !_bridge.IsRootOfPage(scroller) && _bridge.GetElementScrollOffset(scroller, vertical) < 0;
    }

    // ── Which of its places a box has by its anchor ──────────────────────────

    // As far back as one can matter: a box keeps the place that it has had last, as long as it fits there.
    private const int MostDrawnPositions = 256;

    /// <summary>
    /// Which of its places each box with <c>position-try-fallbacks</c> has had last as a host has drawn it
    /// (<see cref="Broiler.Layout.IR.AnchoredPosition.ShiftWith"/>). A host keeps the same of what it draws. It is
    /// written into the markup, so that both start from there.
    /// </summary>
    private Dictionary<DomElement, int> _anchoredPlaces = new(ReferenceEqualityComparer.Instance);

    /// <summary>The markup's word for the place that a box has had last (Broiler.Layout, <c>CssBox.AnchoredPlaces.cs</c>).</summary>
    private const string AnchoredPlaceAttr = "data-broiler-position-try";

    // Where the page was scrolled to as a host has drawn it: when the places were found out last, and since then.
    private readonly List<Shift> _drawnAt = [];

    // The layout that they were found out in.
    private IReadOnlyDictionary<DomElement, Broiler.Layout.BoxGeometry>? _followedIn;

    private int? AnchoredPlaceOf(DomElement element) => _anchoredPlaces.TryGetValue(element, out var place) ? place : null;

    /// <summary>
    /// Notes that a host has drawn the page scrolled to (<paramref name="scrollX"/>, <paramref name="scrollY"/>). That is all
    /// it does: a host may say so with every frame, and must not wait for a layout then.
    /// </summary>
    private void NoteDrawn(double scrollX, double scrollY)
    {
        var at = new Shift(scrollX, scrollY);
        if (_drawnAt.Count > 0 && _drawnAt[^1] == at)
            return;

        if (_drawnAt.Count == MostDrawnPositions)
            _drawnAt.RemoveAt(0);
        _drawnAt.Add(at);
    }

    /// <summary>
    /// Finds out which of its places each box has after all that a host has drawn. One that is new was in none of the frames
    /// before the last.
    /// </summary>
    private void FollowDrawnPlaces()
    {
        // Scripts ask for one rectangle after the other. All but the first find nothing new here.
        if (_drawnAt.Count == 0 || _drawnAt.Count == 1 && _followedIn is not null && ReferenceEquals(_followedIn, _sharedGeometrySnapshot))
            return;

        WithLayoutGeometryCache(() =>
        {
            var boxes = BoxesWithFallbacks();
            for (var i = 0; i < _drawnAt.Count && (boxes.Count > 0 || _anchoredPlaces.Count > 0); i++)
            {
                var shown = i == _drawnAt.Count - 1 ? boxes : boxes.FindAll(_anchoredPlaces.ContainsKey);
                _anchoredPlaces = Shifts.AsDrawnAt(this, _drawnAt[i]).PlacesOf(shown);
            }

            _drawnAt.RemoveRange(0, _drawnAt.Count - 1);
            _followedIn = _sharedGeometrySnapshot;
            return true;
        });
    }

    /// <summary>
    /// Has the markup that a host is about to draw say which of its places each box has. What the host draws it from starts
    /// anew, and would not know.
    /// </summary>
    private void StampAnchoredPlaces()
    {
        var (x, y) = ViewportScroll;
        NoteDrawn(x, y);
        FollowDrawnPlaces();
        foreach (var (element, place) in _anchoredPlaces)
        {
            if (_renderProjectionTargets?.TryGetValue(element, out var projected) == true)
                SetAttr(projected, AnchoredPlaceAttr, place.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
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
    /// <param name="scrolledTo">Where that box is scrolled to, in the pixels of the layout.</param>
    /// <param name="drawn">Whether it is for the user, for whom nothing is put right in a box before that is scrolled.</param>
    private Shift StickyShiftOf(DomElement element, DomElement scroller, Shift takenAlong, Shift scrolledTo, bool drawn)
    {
        if (!TryGetBox(element, out var own) || ShownBy(scroller) is not { } shown || BlockAround(element, scroller) is not { } block)
            return default;

        return new Shift(OnAxis(vertical: false), OnAxis(vertical: true));

        double OnAxis(bool vertical)
        {
            var axis = new Axis(vertical, AxisUsesReversedScrollDirection(scroller, vertical));
            var offset = axis.Turned(vertical ? scrolledTo.Y : scrolledTo.X);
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
                kept = kept with { End = kept.End + ScrollRangeOf(scroller, vertical) * ScrollZoomOf(scroller) };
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

    /// <summary>What the layout says of how <paramref name="element"/> sticks to the window, or null if it does not, or if the layout does not say.</summary>
    private Broiler.Layout.IR.StickyPosition? HowItSticksToWindow(DomElement element) =>
        TryGetSharedLayoutGeometry(element, out var geometry) ? geometry.Sticky : null;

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
    /// The anchor that takes <paramref name="element"/> along: the one that its <c>position-anchor</c> names, or the button
    /// that showed it, when it is a popover. Another one that an <c>anchor()</c> names does not (measured).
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

    private DomElement? AnchorOf(DomElement element, Dictionary<string, string> props) => DefaultAnchorOf(element, props);

    private (bool Across, bool Down) AnchoredAxesOf(DomElement element, Dictionary<string, string> props) =>
        (FollowedAnchorOf(element, props, vertical: false) is not null,
         FollowedAnchorOf(element, props, vertical: true) is not null);

    private static bool HasPositionArea(Dictionary<string, string> props) =>
        props.GetValueOrDefault("position-area")?.Trim() is not (null or "" or "none");

    private static bool IsAnchorCenter(Dictionary<string, string> props, string alignment) =>
        props.GetValueOrDefault(alignment)?.Trim().Equals("anchor-center", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The boxes that the layout has more than one place for by their anchor (<c>position-try-fallbacks</c>).</summary>
    private List<DomElement> BoxesWithFallbacks()
    {
        // Any element will do to have the page laid out.
        if (DocumentElement is not { } root || !TryGetSharedLayoutGeometry(root, out _) || _sharedGeometrySnapshot is not { } layout)
            return [];

        return [.. layout.Where(static box => box.Value.Anchored?.HasFallbacks == true).Select(static box => box.Key)];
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
