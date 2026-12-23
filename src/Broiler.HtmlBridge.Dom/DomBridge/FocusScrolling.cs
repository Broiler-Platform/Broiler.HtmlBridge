using Broiler.CSS;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The scroll that brings something into view, in every box around it that scrolls, in the frame its document is
/// in and in the page: what gets the focus, and what a script's <c>scrollIntoView()</c> or a fragment names.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing scrolled to what got the focus.</b> A Tab to a field further down the page, a click on its label or
/// a script's <c>focus()</c> left the page where it was, so the user typed into a field they could not see, and a
/// form that was not submitted did not show the field it was missing.
/// </para>
/// <para>
/// <b>As Chromium scrolls, measured.</b> Down the page, what is out of view comes to the middle, what is partly
/// in view moves by as little as shows the rest of it, and what is in view does not move at all, nor does what
/// fills the view. Across, what is partly in view stays as it is, unless it is a text field. A text area and an
/// editing host are brought into view by the line their caret is on, so one that is cut off by the bottom of the
/// window stays there as long as that line shows. The invalid control a form reports comes to the nearest edge,
/// and not to the middle (<see cref="ScrollToInvalid"/>).
/// </para>
/// <para>
/// <b>Each box that scrolls does so by the same rule</b>, from the inside out, for as much of the element as the
/// one inside it shows. <c>scroll-margin</c>, <c>scroll-padding</c> and <c>scroll-behavior</c> count, and so do
/// transforms: what a carousel has moved into its box is in view there. The page is told by its <c>scroll</c>
/// event with the next frame, and the host by <see cref="ViewportScroll"/>, as of any scroll of its own.
/// </para>
/// <para>
/// <b><see cref="ScrollElementIntoView"/> and a fragment take the same way</b>, and say where an element goes. They
/// had one of their own, by ancestors and not by containing blocks, which scrolled the page behind a modal dialog
/// to what is in it, took no notice of a transform, and counted a <c>zoom</c> between two boxes that scroll as if
/// there were none.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>A stretch of one axis of the page's layout, in the coordinates of its geometry snapshot.</summary>
    private readonly record struct Stretch(double Start, double End)
    {
        public double Length => End - Start;

        public Stretch MovedBy(double distance) => new(Start + distance, End + distance);

        /// <summary>What <paramref name="view"/> shows of it, or all of it when that is nothing.</summary>
        public Stretch SeenIn(Stretch view)
        {
            var seen = new Stretch(Math.Max(Start, view.Start), Math.Min(End, view.End));
            return seen.Length > 0 ? seen : this;
        }
    }

    /// <summary>Where a scroll puts what it scrolls to on one axis.</summary>
    private enum ScrollEdge
    {
        /// <summary>Nowhere: it stays as it is.</summary>
        None,

        /// <summary>At the edge of the view that is nearest to it.</summary>
        Nearest,

        /// <summary>In the middle of the view.</summary>
        Middle,

        /// <summary>At the left or the top of the view.</summary>
        Start,

        /// <summary>At the right or the bottom of it.</summary>
        End,
    }

    /// <summary>
    /// Where a scroll puts what it scrolls to on one axis, by how much of that is in view before: all of it, or as
    /// much as fits; a part; or nothing.
    /// </summary>
    private readonly record struct ScrollAlignment(ScrollEdge Seen, ScrollEdge PartlySeen, ScrollEdge Unseen)
    {
        /// <summary>By as little as shows it.</summary>
        public static readonly ScrollAlignment Nearest = new(ScrollEdge.None, ScrollEdge.Nearest, ScrollEdge.Nearest);

        /// <summary>To the middle when it is out of view, and by as little as shows the rest of it when a part is in view.</summary>
        public static readonly ScrollAlignment Shown = new(ScrollEdge.None, ScrollEdge.Nearest, ScrollEdge.Middle);

        /// <summary>To the middle when it is out of view. A part of it in view is enough.</summary>
        public static readonly ScrollAlignment PartlyShown = new(ScrollEdge.None, ScrollEdge.None, ScrollEdge.Middle);

        /// <summary>To <paramref name="edge"/>, in view or not.</summary>
        public static ScrollAlignment Always(ScrollEdge edge) => new(edge, edge, edge);

        /// <summary>What a script calls <paramref name="alignment"/>, once that goes by the axes of the page.</summary>
        public static ScrollAlignment For(string alignment) => alignment switch
        {
            "nearest" => Nearest,
            "center" => Always(ScrollEdge.Middle),
            "end" => Always(ScrollEdge.End),
            _ => Always(ScrollEdge.Start),
        };
    }

    /// <summary>
    /// Where a box that scrolls shows what is in it, as it is drawn before anything is scrolled, and by how much a
    /// transform scales it on each axis.
    /// </summary>
    private readonly record struct ScrollView(Stretch Across, Stretch Down, double ScaleAcross, double ScaleDown);

    /// <summary>Scrolls to <paramref name="element"/>, which gets the focus: to its image when it is an area of one (measured).</summary>
    private void ScrollToFocused(DomElement element)
    {
        if (IsAreaElement(element) && ImageOf(element) is { } image)
            element = image;

        // What shows a document of its own is not scrolled to (measured).
        if (element.TagName.ToLowerInvariant() is "iframe" or "frame" or "embed" || GetContentDocument(element) is not null)
            return;

        BringIntoView(element, across: IsTextEntry(element) ? ScrollAlignment.Shown : ScrollAlignment.PartlyShown, down: ScrollAlignment.Shown,
            byCaret: IsEditedByLines(element), insideBorder: true);
    }

    /// <summary>
    /// Scrolls to <paramref name="control"/>, the invalid control that a form's submission or
    /// <c>reportValidity()</c> shows the user, before it is focused. It is scrolled to when it has the focus
    /// already, too.
    /// </summary>
    private void ScrollToInvalid(DomElement control) =>
        BringIntoView(control, ScrollAlignment.Nearest, ScrollAlignment.Nearest, insideBorder: true);

    /// <param name="element">What is scrolled to.</param>
    /// <param name="across">Where it comes to across.</param>
    /// <param name="down">Where it comes to down the page.</param>
    /// <param name="byCaret">Whether it is the line of its caret that comes into view.</param>
    /// <param name="insideBorder">Whether a box that scrolls what is in it is scrolled to without its border.</param>
    /// <param name="behavior">How it scrolls, when a script says so.</param>
    private void BringIntoView(DomElement element, ScrollAlignment across, ScrollAlignment down,
        bool byCaret = false, bool insideBorder = false, string? behavior = null)
    {
        // Looked for first: when nothing scrolls it -- it is fixed -- the page is not laid out for it, unless the
        // visual viewport can be somewhere else in the window.
        var scrollers = ScrollersOf(element);
        var inWindow = HasActiveVisualViewport() && element.IsConnected && !scrollers.Contains(DocumentElement);
        if (scrollers.Count == 0 && !inWindow || !HasAssociatedLayoutBox(element))
            return;

        // Worked out in one geometry pass, in which no script may run, and done after it: a scroll of the page
        // runs the listeners of its visualViewport.
        var (scrolls, box) = WithLayoutGeometryCache(() =>
            (byCaret ? CaretLineOf(element) : DrawnBoxOf(element, insideBorder) ?? (inWindow ? DeclaredBoxOf(element) : null)) is { } drawn
                ? ScrollsThatShow(drawn, element, byCaret ? null : element, scrollers, across, down)
                : ([], null));
        foreach (var (scroller, left, top) in scrolls)
        {
            if (IsZoomedIn(scroller))
                ScrollVisualViewportTo(left, top, behavior);
            else
                SetElementScrollOffsetsWithBehavior(scroller, left, top, clamp: false, behavior: behavior);
        }

        if (inWindow && box is { } shown)
            ScrollFixedElementIntoVisualViewport(element, shown.Across, shown.Down, across, down);
    }

    /// <summary>
    /// What each of <paramref name="scrollers"/> that has to scroll scrolls to, for <paramref name="box"/> to be in
    /// view, and where that is then.
    /// </summary>
    /// <param name="box">Where that is drawn on the page before anything is scrolled, and before anything sticks.</param>
    /// <param name="element">The element whose box it is.</param>
    /// <param name="margins">The element whose <c>scroll-margin</c> is around the box; none for the line of a caret (measured).</param>
    private (List<(DomElement Scroller, double Left, double Top)> Scrolls, (Stretch Across, Stretch Down)? Box) ScrollsThatShow(
        (double Left, double Top, double Width, double Height) box, DomElement element, DomElement? margins, List<DomElement> scrollers,
        ScrollAlignment alignAcross, ScrollAlignment alignDown)
    {
        // What sticks is scrolled to where it sticks now (measured).
        var scrolls = new List<(DomElement, double, double)>();
        var shifts = Shifts.ForScripts(this);
        var stuck = shifts.StuckBy(element);
        Stretch across = new Stretch(box.Left, box.Left + Math.Max(box.Width, 1)).MovedBy(stuck.X);
        Stretch down = new Stretch(box.Top, box.Top + Math.Max(box.Height, 1)).MovedBy(stuck.Y);
        foreach (var scroller in scrollers)
        {
            // Out of a frame, whose document is laid out in the page as if the frame were not transformed.
            if (GetContentDocument(scroller) is not null)
            {
                var (left, top, width, height) = ApplyTransformChain(scroller, (across.Start, down.Start, across.Length, down.Length));
                stuck = shifts.StuckBy(scroller);
                (across, down) = (new Stretch(left, left + width).MovedBy(stuck.X), new Stretch(top, top + height).MovedBy(stuck.Y));
                element = scroller;
                continue;
            }

            if (ViewOf(scroller, visual: true) is not { } view)
                continue;

            stuck = shifts.StuckBy(scroller);
            view = view with { Across = view.Across.MovedBy(stuck.X), Down = view.Down.MovedBy(stuck.Y) };
            across = across.MovedBy(-LaidOutTooFar(element, scroller, vertical: false) * view.ScaleAcross);
            down = down.MovedBy(-LaidOutTooFar(element, scroller, vertical: true) * view.ScaleDown);
            var (x, y) = ResolveElementScrollOffsets(scroller,
                ScrollOffsetToShow(scroller, across, view, margins, vertical: false, alignAcross),
                ScrollOffsetToShow(scroller, down, view, margins, vertical: true, alignDown),
                clamp: false);
            if (!AreClose(x, OffsetShownBy(scroller, vertical: false)) || !AreClose(y, OffsetShownBy(scroller, vertical: true)))
                scrolls.Add((scroller, x, y));

            // What is around it shows the box where it is drawn then, and as much of it as this one shows.
            var zoom = ScrollZoomOf(scroller);
            across = across.MovedBy(-x * zoom * view.ScaleAcross).SeenIn(view.Across);
            down = down.MovedBy(-y * zoom * view.ScaleDown).SeenIn(view.Down);
            element = scroller;
        }

        return (scrolls, (across, down));
    }

    /// <summary>
    /// Where <paramref name="scroller"/> has to be scrolled to on one axis for <paramref name="target"/>, a
    /// stretch of what is in it, to be in <paramref name="view"/> where <paramref name="alignment"/> has it, as far
    /// as it can be: a whole pixel, as Chromium's are. Of a page that is zoomed in on, it is where the visual
    /// viewport has to be, and <see cref="ScrollVisualViewportTo"/> keeps that on the page.
    /// </summary>
    private double ScrollOffsetToShow(DomElement scroller, Stretch target, ScrollView view, DomElement? margins,
        bool vertical, ScrollAlignment alignment)
    {
        var offset = OffsetShownBy(scroller, vertical);
        if (!CanProgrammaticallyScroll(scroller, vertical))
            return offset;

        // From the start of the view, and in the pixels the box is laid out in: a transform scales what is in it with it.
        var (drawn, scale) = vertical ? (view.Down, view.ScaleDown) : (view.Across, view.ScaleAcross);
        var laidOut = new Stretch((target.Start - drawn.Start) / scale, (target.End - drawn.Start) / scale);
        var zoom = ScrollZoomOf(scroller);
        var shown = new Stretch(0, drawn.Length / scale).MovedBy(offset * zoom);
        var distance = DistanceIntoView(
            margins is null ? laidOut : WithScrollMargin(laidOut, margins, vertical),
            WithinScrollPadding(shown, scroller, vertical),
            alignment);
        if (distance == 0)
            return offset;

        var scrolled = Math.Round(offset * zoom + distance, MidpointRounding.AwayFromZero) / zoom;
        if (IsZoomedIn(scroller))
            return scrolled;

        var extent = vertical ? GetScrollHeightForDomElement(scroller, isRoot: false) : GetScrollWidthForDomElement(scroller, isRoot: false);
        var range = Math.Max(0, extent - shown.Length / zoom);
        return AxisUsesReversedScrollDirection(scroller, vertical) ? Math.Clamp(scrolled, -range, 0) : Math.Clamp(scrolled, 0, range);
    }

    /// <summary>Where <paramref name="scroller"/> has to be scrolled to on one axis for <paramref name="element"/>, which it scrolls, to be where <paramref name="alignment"/> has it.</summary>
    private double ScrollOffsetToAlign(DomElement scroller, DomElement element, bool vertical, ScrollAlignment alignment)
    {
        if (DrawnBoxOf(element, insideBorder: false) is not { } box || ViewOf(scroller) is not { } view)
            return double.NaN;

        var (target, scale) = vertical
            ? (new Stretch(box.Top, box.Top + box.Height), view.ScaleDown)
            : (new Stretch(box.Left, box.Left + box.Width), view.ScaleAcross);
        return ScrollOffsetToShow(scroller, target.MovedBy(-LaidOutTooFar(element, scroller, vertical) * scale), view, element, vertical, alignment);
    }

    /// <summary><paramref name="target"/> with the <c>scroll-margin</c> of <paramref name="element"/> around it.</summary>
    private Stretch WithScrollMargin(Stretch target, DomElement element, bool vertical) =>
        new(target.Start - ScrollInset(element, vertical ? "scroll-margin-top" : "scroll-margin-left"),
            target.End + ScrollInset(element, vertical ? "scroll-margin-bottom" : "scroll-margin-right"));

    /// <summary>What the <c>scroll-padding</c> of <paramref name="scroller"/> leaves of <paramref name="view"/>, whose length its percentages are of.</summary>
    private Stretch WithinScrollPadding(Stretch view, DomElement scroller, bool vertical) =>
        new(view.Start + ScrollInset(scroller, vertical ? "scroll-padding-top" : "scroll-padding-left", view.Length),
            view.End - ScrollInset(scroller, vertical ? "scroll-padding-bottom" : "scroll-padding-right", view.Length));

    private double ScrollInset(DomElement element, string property, double? length = null)
    {
        var (value, owner) = ResolveScrollIntoViewInset(element, property, length / GetUsedZoomForElement(element));
        return double.IsFinite(value) ? value * GetUsedZoomForElement(owner) : 0;
    }

    /// <summary>How far <paramref name="view"/> has to move along <paramref name="target"/>'s axis for that to be where <paramref name="alignment"/> has it: Chromium's rule, as measured.</summary>
    private static double DistanceIntoView(Stretch target, Stretch view, ScrollAlignment alignment)
    {
        var seen = Math.Min(target.End, view.End) - Math.Max(target.Start, view.Start);
        var edge = seen >= target.Length || seen >= view.Length ? alignment.Seen : seen > 0 ? alignment.PartlySeen : alignment.Unseen;

        // The nearest edge is the other one for what does not fit.
        if (edge == ScrollEdge.Nearest)
            edge = (target.End > view.End ? target.Length < view.Length : target.Length > view.Length) ? ScrollEdge.End : ScrollEdge.Start;

        return edge switch
        {
            ScrollEdge.Start => target.Start - view.Start,
            ScrollEdge.Middle => (target.Start + target.End - view.Start - view.End) / 2,
            ScrollEdge.End => target.End - view.End,
            _ => 0,
        };
    }

    /// <summary>
    /// How much further along an axis than Chromium the layout puts <paramref name="element"/> in
    /// <paramref name="scroller"/>, when that runs the other way there: from right to left, or from the bottom up.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What is too wide for a box that runs from right to left sticks out of it to the left (CSS 2.1 §10.3.3). The
    /// layout engine lays it out to the right, from the same edge as in one that runs the other way, with all that
    /// is in it: a button at the right end of 2,000 pixels in a box of 300 is in view at once in Chromium, and
    /// laid out 1,700 pixels to the right of it here. What fits is laid out where it belongs, so the distance is
    /// each block's own, and those of the blocks around it.
    /// </para>
    /// <para>
    /// What is laid out in rows -- the items of a flex box, the cells of a table, the boxes of a line that is too
    /// long -- it has from left to right, whatever the direction: each is as far from the left edge as it should be
    /// from the right one, but for its own margins, of which the wrong one is before it. Where the first of them is says
    /// so, as a grid's are where they belong. Nothing is left of any of this when the engine puts them all there.
    /// </para>
    /// </remarks>
    private double LaidOutTooFar(DomElement element, DomElement scroller, bool vertical)
    {
        if (!AxisUsesReversedScrollDirection(scroller, vertical))
            return 0;

        var distance = 0d;
        foreach (var (box, props) in BoxesAround(element))
        {
            if (DisplayOf(props) is not ("" or "inline") && TryGetLaidOutBox(box, out var around))
            {
                var own = GetComputedProps(element);
                if (vertical == CssWritingMode.IsVertical(props.GetValueOrDefault("writing-mode")) && IsRightToLeft(box) &&
                    IsInFlow(element, own) && TryGetLaidOutBox(element, out var laidOut))
                {
                    var size = vertical ? around.ContentBox.Height : around.ContentBox.Width;
                    var margin = GetScrollableOverflowEndMargin(element, vertical, reversed: false, size);
                    var (fromStart, pastEnd) = Within(around, laidOut);
                    if (!IsLaidOutInRows(props, own))
                        distance += Math.Max(0, pastEnd + margin);
                    else if (FirstLaidOutIn(box) is { } first && Within(around, first) is var (firstFromStart, firstPastEnd) && Math.Abs(firstFromStart) < Math.Abs(firstPastEnd))
                        distance += fromStart + pastEnd + margin - GetScrollableOverflowEndMargin(element, vertical, reversed: true, size);
                }

                element = box;
            }

            if (ReferenceEquals(box, scroller))
                break;
        }

        return distance;

        // How far a box is from the start of what one around it has for its content, and how far past the end of that.
        (double FromStart, double PastEnd) Within(Broiler.Layout.BoxGeometry around, Broiler.Layout.BoxGeometry inside)
        {
            var (content, box) = (around.ContentBox, inside.BorderBox);
            return vertical ? (box.Top - content.Top, box.Bottom - content.Bottom) : (box.Left - content.Left, box.Right - content.Right);
        }

        Broiler.Layout.BoxGeometry? FirstLaidOutIn(DomElement box)
        {
            foreach (var child in EnumerateRenderedChildren(box))
            {
                if (IsInFlow(child, GetComputedProps(child)) && (TryGetLaidOutBox(child, out var geometry) ? geometry : FirstLaidOutIn(child)) is { } first)
                    return first;
            }

            return null;
        }
    }

    /// <summary>Whether what is <paramref name="inside"/> a box is laid out beside others in it, and not as a block over its whole width.</summary>
    private static bool IsLaidOutInRows(Dictionary<string, string> around, Dictionary<string, string> inside) =>
        LaysOutItems(around) || DisplayOf(inside) is var display && (display is "" or "table-cell" || display.StartsWith("inline", StringComparison.Ordinal));

    /// <summary>
    /// What scrolls <paramref name="element"/>, from the inside out: the scroll containers it is laid out in and
    /// its document's root, for the viewport; then the frame that shows its document, and what scrolls that.
    /// </summary>
    private List<DomElement> ScrollersOf(DomElement element)
    {
        var scrollers = new List<DomElement>();
        for (var depth = 0; depth < MaxScrollContinuationDepth; depth++)
        {
            scrollers.AddRange(ScrollersInDocumentOf(element));
            if (GetFrameForContentDocument(GetOwningDocument(element)) is not { } frame)
                break;

            scrollers.Add(frame);
            element = frame;
        }

        return scrollers;
    }

    /// <summary>
    /// What scrolls <paramref name="element"/> in its document, from the inside out: the scroll containers it is
    /// laid out in and the root, for the viewport, which scrolls the root element itself too.
    /// </summary>
    private IEnumerable<DomElement> ScrollersInDocumentOf(DomElement element)
    {
        if (IsDocumentElement(element))
            yield return element;

        foreach (var (box, props) in BoxesAround(element))
        {
            if (IsDocumentElement(box) || IsScrollContainer(box, props))
                yield return box;
        }
    }

    /// <summary>
    /// Whether <paramref name="element"/> scrolls what is in it, as a box of its own: its <c>overflow</c> is not
    /// the viewport's, and scrolls on one axis or on both (<see cref="UsedOverflowOf"/>). A list box does by the
    /// user agent's sheet.
    /// </summary>
    private bool IsScrollContainer(DomElement element, Dictionary<string, string> props)
    {
        if (IsSelectListBox(element))
            return true;

        var (x, y) = UsedOverflowOf(element, props);
        return (Scrolls(x) || Scrolls(y)) && OverflowAppliesTo(element, props) && !IsOverflowOfViewport(element);
    }

    /// <summary>Whether <paramref name="scroller"/> is the root of a page the user has zoomed in on, whose window shows no more of it than the visual viewport does.</summary>
    private bool IsZoomedIn(DomElement scroller) => HasActiveVisualViewport() && ReferenceEquals(scroller, DocumentElement);

    /// <summary>Where <paramref name="scroller"/> is scrolled to: for a page, where the visual viewport is on it.</summary>
    private double OffsetShownBy(DomElement scroller, bool vertical) =>
        IsZoomedIn(scroller) ? GetVisualViewportPageOffset(vertical) : GetElementScrollOffset(scroller, vertical);

    /// <summary>
    /// Where <paramref name="scroller"/> shows what is in it: the viewport for the page's root, the content box of
    /// its frame for a frame's, and its own padding box for any other; null when it has no box.
    /// </summary>
    /// <param name="visual">Whether the page's viewport is what the user sees of it, and not all of the window when they have zoomed in.</param>
    private ScrollView? ViewOf(DomElement scroller, bool visual = false)
    {
        if (ReferenceEquals(scroller, DocumentElement))
        {
            var zoom = ScrollZoomOf(scroller);
            var (across, down) = visual ? (GetVisualViewportWidth(), GetVisualViewportHeight()) : (_viewportWidth, _viewportHeight);
            return new(new(0, across * zoom), new(0, down * zoom), 1, 1);
        }

        var frame = IsDocumentElement(scroller) ? GetOuterFrameElement(scroller) : null;
        if (!TryGetSharedLayoutGeometry(frame ?? scroller, out var geometry))
            return null;

        // A frame's content is laid out before the frame is transformed, and compared with it so.
        var box = frame is null ? geometry.PaddingBox : geometry.ContentBox;
        var (left, top, width, height) = frame is null
            ? ApplyTransformChain(scroller, (box.Left, box.Top, box.Width, box.Height))
            : (box.Left, box.Top, box.Width, box.Height);
        return new(new(left, left + width), new(top, top + height), ScaleOf(width, box.Width), ScaleOf(height, box.Height));

        static double ScaleOf(double drawn, double laidOut) => drawn > 0 && laidOut > 0 ? drawn / laidOut : 1;
    }

    /// <summary>
    /// The box <paramref name="element"/> is drawn in before anything is scrolled, or null when it has none. Of
    /// one that scrolls what is in it, a scroll to the focus takes what shows that, without its border, and
    /// <c>scrollIntoView()</c> all of it (measured).
    /// </summary>
    /// <remarks>
    /// A row of a table, or a link in an SVG image, has none in the layout, or an empty one at the top of the page:
    /// it is where what is in it is.
    /// </remarks>
    private (double Left, double Top, double Width, double Height)? DrawnBoxOf(DomElement element, bool insideBorder)
    {
        if (TryGetSvgClientRect(element, out var shape))
            return shape;

        if (TryGetLaidOutBox(element, out var geometry))
        {
            var box = insideBorder && IsScrollContainer(element, GetComputedProps(element)) ? geometry.PaddingBox : geometry.BorderBox;
            return ApplyTransformChain(element, (box.Left, box.Top, box.Width, box.Height));
        }

        return TryGetSvgChildrenUnionRect(element, out var union) ? union : null;
    }

    /// <summary>The box the styles of <paramref name="element"/> give it, at the top left of the window: without a layout there is no other.</summary>
    private (double Left, double Top, double Width, double Height)? DeclaredBoxOf(DomElement element)
    {
        var props = GetComputedProps(element);
        var zoom = GetUsedZoomForElement(element);
        return (0, 0, GetBorderBoxWidth(props, element) * zoom, GetBorderBoxHeight(props, element) * zoom);
    }

    /// <summary>The box the layout gave <paramref name="element"/>, unless that is the empty one at the top of the page, which says nothing.</summary>
    private bool TryGetLaidOutBox(DomElement element, out Broiler.Layout.BoxGeometry geometry) =>
        TryGetSharedLayoutGeometry(element, out geometry) && !geometry.BorderBox.Equals(default);

    /// <summary>Whether the user edits <paramref name="element"/> in lines, one of which has the caret: a text area or an editing host.</summary>
    private static bool IsEditedByLines(DomElement element) =>
        IsTextEntry(element) && !element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The line the caret of <paramref name="field"/> is on, or the lines its selection is, where the field shows
    /// them; null when it has no box.
    /// </summary>
    /// <remarks>
    /// The layout does not say where text is. The lines of a text area are those its value breaks into, not those
    /// it wraps into as well, and an editing host's caret is on its first, where a <c>focus()</c> puts it.
    /// </remarks>
    private (double Left, double Top, double Width, double Height)? CaretLineOf(DomElement field)
    {
        if (!TryGetLaidOutBox(field, out var geometry))
            return null;

        var content = geometry.ContentBox;
        var line = ResolveLineHeightForElement(field) * GetUsedZoomForElement(field);
        var caret = new Stretch(0, line);
        if (field.TagName.Equals("textarea", StringComparison.OrdinalIgnoreCase))
        {
            // The last line of a selection is the one its last character is on: one that ends where a line starts
            // does not count that line (measured).
            var value = _formState.GetEffectiveValue(field).AsSpan();
            var (start, end, _) = SelectionOf(field);
            caret = new(value[..start].Count('\n') * line, (value[..Math.Max(start, end - 1)].Count('\n') + 1) * line);

            // A text area with more lines than it shows scrolls to its caret itself, by the same rule.
            var view = new Stretch(0, content.Height);
            var range = Math.Max(0, (value.Count('\n') + 1) * line - content.Height);
            caret = caret.MovedBy(-Math.Clamp(DistanceIntoView(caret, view, ScrollAlignment.Shown), 0, range)).SeenIn(view);
        }

        return ApplyTransformChain(field, (content.Left, content.Top + caret.Start, 1, caret.Length));
    }
}
