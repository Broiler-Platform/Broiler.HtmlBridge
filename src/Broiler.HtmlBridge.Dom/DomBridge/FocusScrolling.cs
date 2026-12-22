using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The scroll that comes with the focus: what gets it is brought into view, in every box around it that
/// scrolls, in the frame its document is in and in the page.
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
/// This is not <see cref="ScrollElementIntoView"/>, which a page's <c>scrollIntoView()</c> and a fragment take:
/// that one puts an element where it is told to, in view or not, and goes by ancestors rather than by containing
/// blocks, so it scrolls a box that an absolutely positioned element in it is not laid out in.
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

    /// <summary>Scrolls to <paramref name="element"/>, which gets the focus: to its image when it is an area of one (measured).</summary>
    private void ScrollToFocused(DomElement element)
    {
        if (IsAreaElement(element) && ImageOf(element) is { } image)
            element = image;

        // What shows a document of its own is not scrolled to (measured).
        if (element.TagName.ToLowerInvariant() is "iframe" or "frame" or "embed" || GetContentDocument(element) is not null)
            return;

        BringIntoView(element, toMiddle: true, acrossWhenPartlyInView: IsTextEntry(element), byCaret: IsEditedByLines(element));
    }

    /// <summary>
    /// Scrolls to <paramref name="control"/>, the invalid control that a form's submission or
    /// <c>reportValidity()</c> shows the user, before it is focused. It is scrolled to when it has the focus
    /// already, too.
    /// </summary>
    private void ScrollToInvalid(DomElement control) =>
        BringIntoView(control, toMiddle: false, acrossWhenPartlyInView: true, byCaret: false);

    /// <param name="element">What is scrolled to.</param>
    /// <param name="toMiddle">Whether it comes to the middle when it is out of view, and not to the nearest edge.</param>
    /// <param name="acrossWhenPartlyInView">Whether it is scrolled to across when it is partly in view.</param>
    /// <param name="byCaret">Whether it is the line of its caret that comes into view.</param>
    private void BringIntoView(DomElement element, bool toMiddle, bool acrossWhenPartlyInView, bool byCaret)
    {
        // Looked for first: when nothing scrolls it -- it is fixed -- the page is not laid out for it.
        var scrollers = ScrollersOf(element);
        if (scrollers.Count == 0)
            return;

        // Worked out in one geometry pass, in which no script may run, and done after it: a scroll of the page
        // runs the listeners of its visualViewport. From where things are with nothing scrolled: what each box has
        // to be scrolled to does not depend on what it is scrolled to but for the rule.
        var scrolls = WithLayoutGeometryCache(() =>
        {
            _measuresAsLaidOut = true;
            try
            {
                return (byCaret ? CaretLineOf(element) : DrawnBoxOf(element)) is { } box
                    ? ScrollsThatShow(box, byCaret ? null : element, scrollers, toMiddle, acrossWhenPartlyInView)
                    : [];
            }
            finally
            {
                _measuresAsLaidOut = false;
            }
        });
        foreach (var (scroller, left, top) in scrolls)
            SetElementScrollOffsetsWithBehavior(scroller, left, top, clamp: false);
    }

    /// <summary>What each of <paramref name="scrollers"/> that has to scroll scrolls to, for <paramref name="box"/> to be in view.</summary>
    /// <param name="margins">The element whose <c>scroll-margin</c> is around the box; none for the line of a caret (measured).</param>
    private List<(DomElement Scroller, double Left, double Top)> ScrollsThatShow(
        (double Left, double Top, double Width, double Height) box, DomElement? margins, List<DomElement> scrollers,
        bool toMiddle, bool acrossWhenPartlyInView)
    {
        var scrolls = new List<(DomElement, double, double)>();
        Stretch across = new(box.Left, box.Left + Math.Max(box.Width, 1)), down = new(box.Top, box.Top + Math.Max(box.Height, 1));
        foreach (var scroller in scrollers)
        {
            // Out of a frame, whose document is laid out in the page as if the frame were not transformed.
            if (GetContentDocument(scroller) is not null)
            {
                var (left, top, width, height) = ApplyTransformChain(scroller, (across.Start, down.Start, across.Length, down.Length));
                (across, down) = (new(left, left + width), new(top, top + height));
                continue;
            }

            if (ViewOf(scroller) is not { } view)
                continue;

            var (x, y) = ResolveElementScrollOffsets(scroller,
                ScrollOffsetToShow(scroller, across, view.Across, margins, vertical: false, toMiddle, acrossWhenPartlyInView),
                ScrollOffsetToShow(scroller, down, view.Down, margins, vertical: true, toMiddle, whenPartlyInView: true),
                clamp: false);
            if (!AreClose(x, GetElementScrollOffset(scroller, vertical: false)) || !AreClose(y, GetElementScrollOffset(scroller, vertical: true)))
                scrolls.Add((scroller, x, y));

            // What is around it shows the box where it is drawn then, and as much of it as this one shows.
            var zoom = GetUsedZoomForElement(scroller);
            across = across.MovedBy(-x * zoom - LaidOutPastTheStartOf(scroller, GetComputedProps(scroller))).SeenIn(view.Across);
            down = down.MovedBy(-y * zoom).SeenIn(view.Down);
        }

        return scrolls;
    }

    /// <summary>
    /// Where <paramref name="scroller"/> has to be scrolled to on one axis for <paramref name="target"/>, a
    /// stretch of what is in it, to be in <paramref name="view"/> as far as it can be: a whole pixel, as
    /// Chromium's are.
    /// </summary>
    private double ScrollOffsetToShow(DomElement scroller, Stretch target, Stretch view, DomElement? margins,
        bool vertical, bool toMiddle, bool whenPartlyInView)
    {
        var offset = GetElementScrollOffset(scroller, vertical);
        if (!CanProgrammaticallyScroll(scroller, vertical))
            return offset;

        var zoom = GetUsedZoomForElement(scroller);
        var (start, end) = vertical ? ("top", "bottom") : ("left", "right");
        if (margins is not null)
            target = new(target.Start - Inset(margins, "scroll-margin-" + start), target.End + Inset(margins, "scroll-margin-" + end));

        var shown = view.MovedBy(offset * zoom + (vertical ? 0 : LaidOutPastTheStartOf(scroller, GetComputedProps(scroller))));
        shown = new(shown.Start + Inset(scroller, "scroll-padding-" + start), shown.End - Inset(scroller, "scroll-padding-" + end));
        var distance = DistanceIntoView(target, shown, toMiddle, whenPartlyInView);
        if (distance == 0)
            return offset;

        var extent = vertical ? GetScrollHeightForDomElement(scroller, isRoot: false) : GetScrollWidthForDomElement(scroller, isRoot: false);
        var range = Math.Max(0, extent - view.Length / zoom);
        var scrolled = Math.Round(offset * zoom + distance, MidpointRounding.AwayFromZero) / zoom;
        return AxisUsesReversedScrollDirection(scroller, vertical) ? Math.Clamp(scrolled, -range, 0) : Math.Clamp(scrolled, 0, range);

        double Inset(DomElement of, string property)
        {
            var (value, owner) = ResolveScrollIntoViewInset(of, property, ReferenceEquals(of, scroller) ? view.Length / zoom : null);
            return double.IsFinite(value) ? value * GetUsedZoomForElement(owner) : 0;
        }
    }

    /// <summary>How far <paramref name="view"/> has to move along <paramref name="target"/>'s axis to show it: Chromium's rule, as measured.</summary>
    private static double DistanceIntoView(Stretch target, Stretch view, bool toMiddle, bool whenPartlyInView)
    {
        var seen = Math.Min(target.End, view.End) - Math.Max(target.Start, view.Start);
        if (seen >= target.Length || seen >= view.Length || seen > 0 && !whenPartlyInView)
            return 0;

        if (seen <= 0 && toMiddle)
            return (target.Start + target.End - view.Start - view.End) / 2;

        // To the nearest edge, which for one that does not fit is the other one.
        var toEnd = target.End > view.End ? target.Length < view.Length : target.Length > view.Length;
        return toEnd ? target.End - view.End : target.Start - view.Start;
    }

    /// <summary>
    /// What scrolls <paramref name="element"/>, from the inside out: the scroll containers it is laid out in and
    /// its document's root, for the viewport; then the frame that shows its document, and what scrolls that.
    /// </summary>
    private List<DomElement> ScrollersOf(DomElement element)
    {
        var scrollers = new List<DomElement>();
        for (var depth = 0; depth < MaxScrollContinuationDepth; depth++)
        {
            foreach (var (box, props) in BoxesAround(element))
            {
                if (IsDocumentElement(box) || IsScrollContainer(box, props))
                    scrollers.Add(box);
            }

            if (GetFrameForContentDocument(GetOwningDocument(element)) is not { } frame)
                break;

            scrollers.Add(frame);
            element = frame;
        }

        return scrollers;
    }

    /// <summary>
    /// Whether <paramref name="element"/> scrolls what is in it, as a box of its own: its <c>overflow</c> is not
    /// the viewport's, and is <c>hidden</c>, <c>scroll</c> or <c>auto</c> on one axis, which makes the other
    /// scroll too (CSS Overflow 3 §3.1). A text area and a list box do by the user agent's sheet.
    /// </summary>
    private bool IsScrollContainer(DomElement element, Dictionary<string, string> props)
    {
        if (element.TagName.Equals("textarea", StringComparison.OrdinalIgnoreCase) || IsSelectListBox(element))
            return true;

        return (Scrolls(vertical: false) || Scrolls(vertical: true)) && OverflowAppliesTo(props) && !IsOverflowOfViewport(element);

        bool Scrolls(bool vertical) =>
            GetOverflowAxisValue(props, vertical)?.Trim().ToLowerInvariant() is not (null or "" or "visible" or "clip");
    }

    /// <summary>
    /// Where <paramref name="scroller"/> shows what is in it: the viewport for the page's root, the content box of
    /// its frame for a frame's, and its own padding box for any other; null when it has no box.
    /// </summary>
    private (Stretch Across, Stretch Down)? ViewOf(DomElement scroller)
    {
        if (ReferenceEquals(scroller, DocumentElement))
            return (new(0, _viewportWidth), new(0, _viewportHeight));

        if (ScrollportOf(scroller) is not { } box)
            return null;

        // A frame's content is laid out before the frame is transformed, and compared with it so.
        var (left, top, width, height) = IsDocumentElement(scroller)
            ? (box.Left, box.Top, box.Width, box.Height)
            : ApplyTransformChain(scroller, (box.Left, box.Top, box.Width, box.Height));
        return (new(left, left + width), new(top, top + height));
    }

    /// <summary>
    /// The box <paramref name="element"/> is drawn in before anything is scrolled, or null when it has none. Of
    /// one that scrolls what is in it, it is what shows that, without its border (measured).
    /// </summary>
    /// <remarks>
    /// A row of a table, or a link in an SVG image, has none in the layout, or an empty one at the top of the page:
    /// it is where what is in it is.
    /// </remarks>
    private (double Left, double Top, double Width, double Height)? DrawnBoxOf(DomElement element)
    {
        if (TryGetSvgClientRect(element, out var shape))
            return shape;

        if (TryGetLaidOutBox(element, out var geometry))
        {
            var box = IsScrollContainer(element, GetComputedProps(element)) ? geometry.PaddingBox : geometry.BorderBox;
            return ApplyTransformChain(element, (box.Left, box.Top, box.Width, box.Height));
        }

        return TryGetSvgChildrenUnionRect(element, out var union) ? union : null;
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
            caret = caret.MovedBy(-Math.Clamp(DistanceIntoView(caret, view, toMiddle: true, whenPartlyInView: true), 0, range)).SeenIn(view);
        }

        return ApplyTransformChain(field, (content.Left, content.Top + caret.Start, 1, caret.Length));
    }
}
