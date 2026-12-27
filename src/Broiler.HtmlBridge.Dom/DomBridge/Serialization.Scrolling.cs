using System.Globalization;
using Broiler.CSS;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// What the markup a host draws from says of scrolled boxes and frames: how far each has moved what is in it, for the
/// layout engine to move it there.
/// </summary>
/// <remarks>
/// <para>
/// <b>The markup said nothing of it.</b> It was the same whatever was scrolled, so a window showed the top of every
/// box and frame, also when what the user was typing into had been scrolled to. Only the capture path said it
/// (<see cref="ApplyScrollSimulation"/>), of a page that would not run again.
/// </para>
/// <para>
/// <b>The engine moves all that is in a box</b> marked with <c>data-broiler-scroll-top</c> and
/// <c>data-broiler-scroll-left</c>, by that many pixels of its layout, and leaves out what is <c>position: fixed</c>
/// (Broiler.Layout's <c>CssBox.RunScrollSimulation</c>). In a browser it is the containing block that counts
/// (<see cref="BoxesAround"/>), so an absolutely positioned element that is laid out in something around the box went
/// along, and was cut off by the box: it was gone from the window. Its insets are given back here what the engine
/// takes from them. A fixed one in a transformed element has to move, and is moved by its insets. This goes when the
/// engine does it by containing blocks.
/// </para>
/// <para>
/// <b>What a box has moved out of it is cut off</b>, but the engine knows <c>overflow</c> as one keyword alone. It cuts
/// off nothing by an <c>overflow-y: auto</c>, and drew what a box had been scrolled past over what is above the box. So a
/// scrolled box says it with that keyword as well. This goes when the engine knows the axes.
/// </para>
/// <para>
/// <b>What sticks to the edge of a box is drawn over what comes by there</b>: a sticky element is a stacking context,
/// whatever its <c>z-index</c>. The renderer does not take it for one, and drew the header of a list under its rows. So
/// the markup says that it is one, with an <c>isolation: isolate</c>, which makes no other difference.
/// </para>
/// <para>
/// The page's own viewport is not marked: the host scrolls that, and would scroll it twice. Neither is the markup a
/// geometry snapshot is laid out from, which stays the one of a page that is not scrolled.
/// </para>
/// <para>
/// <b>What is too wide for a box that runs from right to left</b> the engine has on the wrong side of it, and the cells
/// of a table and the items of a flex box in the wrong order, so the end that such a box is scrolled to was empty. Each
/// of them is moved to where it belongs (<see cref="LaidOutAstray"/>).
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    private const string ScrollTopAttr = "data-broiler-scroll-top";
    private const string ScrollLeftAttr = "data-broiler-scroll-left";

    /// <summary>What the markup says of scrolled boxes, by the page's own elements and those of its frames.</summary>
    /// <param name="Offsets">How far each scrolled box has moved what is in it, to the left and up.</param>
    /// <param name="Moves">
    /// How far each element is to be moved that the engine would leave somewhere else, to the right and down. What sticks
    /// is in it as well, also with nothing: it has to be drawn over what comes by.
    /// </param>
    private sealed record DrawnScrolls(
        Dictionary<DomElement, (double X, double Y)> Offsets, Dictionary<DomElement, (double X, double Y)> Moves);

    // Of the projection that is built or serialized; null for one that is not drawn, and when nothing is scrolled.
    private DrawnScrolls? _drawnScrolls;

    /// <summary>
    /// What is scrolled on the page and in its frames, for markup that is drawn; null when nothing is. The page is laid
    /// out for it only when a box can be out of range by now, or is scrolled from right to left.
    /// </summary>
    private DrawnScrolls? FindDrawnScrolls()
    {
        if (!HasScrolledBoxes)
            return null;

        var backwards = AnyIsScrolledBackwards();
        return _scrollsInDoubt || backwards ? WithLayoutGeometryCache(Find) : Find();

        DrawnScrolls? Find()
        {
            var offsets = new Dictionary<DomElement, (double X, double Y)>(ReferenceEqualityComparer.Instance);
            foreach (var box in _scrolledBoxes.Keys)
            {
                // The renderer has the options of a list box in one line, and would move that out of sight.
                if (!IsSelectListBox(box) && ScrolledBy(box) is var offset && offset != default)
                    offsets[box] = offset;
            }

            if (offsets.Count == 0)
                return null;

            var scrolls = new DrawnScrolls(offsets, new(ReferenceEqualityComparer.Instance));
            var seen = new HashSet<DomElement>(ReferenceEqualityComparer.Instance);
            foreach (var box in offsets.Keys)
                FindMovesIn(box, scrolls, backwards, seen);

            return scrolls;
        }
    }

    /// <summary>
    /// Finds what in <paramref name="parent"/> the engine moves otherwise than the boxes around it do, and what sticks to
    /// them.
    /// </summary>
    /// <param name="backwards">Whether any box is scrolled by less than nothing.</param>
    private void FindMovesIn(DomElement parent, DrawnScrolls scrolls, bool backwards, HashSet<DomElement> seen)
    {
        foreach (var element in ChildElements(DrawnContentOf(parent)))
        {
            if (!seen.Add(element))
                continue;

            var props = GetComputedProps(element);
            if (ClipEscapeOf(element, props) != ClipEscape.None)
            {
                // What has moved its containing block has it move along, be it moved by the engine or from here.
                var (off, around) = (LeftOffBy(element, scrolls.Offsets), (X: 0d, Y: 0d));
                foreach (var (box, _) in BoxesAround(element))
                {
                    around = LeftOffBy(box, scrolls.Offsets);
                    break;
                }

                var x = AreClose(off.X, around.X) ? 0 : off.X - around.X;
                var y = AreClose(off.Y, around.Y) ? 0 : off.Y - around.Y;
                if (x != 0 || y != 0)
                    scrolls.Moves[element] = (x, y);
            }
            else if ((backwards ? LaidOutAstray(element) : default) is var astray && (astray != default || IsSticky(props)))
            {
                // What sticks to an edge the engine puts there from wherever it has it.
                scrolls.Moves[element] = !IsSticky(props) ? astray : (
                    IsAutoInset(props.GetValueOrDefault("left")) && IsAutoInset(props.GetValueOrDefault("right")) ? astray.X : 0,
                    IsAutoInset(props.GetValueOrDefault("top")) && IsAutoInset(props.GetValueOrDefault("bottom")) ? astray.Y : 0);
            }

            FindMovesIn(element, scrolls, backwards, seen);
        }
    }

    /// <summary>
    /// Whether the engine places <paramref name="element"/> on an axis once it has moved everything: by an anchor, and
    /// by any inset when there is an <c>anchor()</c> in one. A box that is placed by its anchor from here moves with the rest.
    /// </summary>
    private bool IsPlacedAfterMoving(DomElement element, Dictionary<string, string> props, bool vertical) =>
        (HasPositionArea(props) || IsAnchorCenter(props, vertical ? "align-self" : "justify-self")) && AnchorOf(element, props) is not null ||
        InsetSides.Any(side => AnchorFunction.TryGetFirst(props.GetValueOrDefault(side) ?? "", out _)) &&
        !(IsAutoInset(props.GetValueOrDefault(vertical ? "top" : "left")) && IsAutoInset(props.GetValueOrDefault(vertical ? "bottom" : "right")));

    private static readonly string[] InsetSides = ["top", "right", "bottom", "left"];

    /// <summary>Whether an inset with the value <paramref name="value"/> leaves it to the layout where the box is.</summary>
    private static bool IsAutoInset(string? value) =>
        value?.Trim().ToLowerInvariant() is null or "" or "auto" or "initial" or "unset" or "revert" or "revert-layer";

    /// <summary>
    /// How far <paramref name="box"/> has moved what is in it, to the left and up, in the pixels that is drawn in: not at
    /// all once it is no box that scrolls.
    /// </summary>
    private (double X, double Y) ScrolledBy(DomElement box)
    {
        if (!IsDocumentElement(box) && !IsScrollContainer(box, GetComputedProps(box)))
            return default;

        var zoom = ScrollZoomOf(box) / ZoomNotDrawnOf(box);
        return (GetElementScrollOffset(box, vertical: false) * zoom, GetElementScrollOffset(box, vertical: true) * zoom);
    }

    /// <summary>
    /// How many times as large as it is drawn the layout has what is in <paramref name="element"/>: the markup of a frame
    /// says nothing of a <c>zoom</c>, on the frame, around it or in it, and that of a page has it in the lengths.
    /// </summary>
    private double ZoomNotDrawnOf(DomElement element) =>
        GetFrameForContentDocument(GetOwningDocument(element)) is not null && GetUsedZoomForElement(element) is > 0.0001 and var zoom ? zoom : 1;

    /// <summary>
    /// How far <paramref name="element"/> itself is drawn from where Chromium has it, by what is around it, in a box that
    /// is scrolled from right to left, or from the bottom up.
    /// </summary>
    /// <remarks>
    /// The layout engine has what is too wide for such a box go over on the wrong side of it, each block by as much as
    /// it is too wide (<see cref="LaidOutTooFar"/>). It is drawn so until the box is scrolled, as the end of the box that
    /// it is scrolled to is empty without this.
    /// </remarks>
    private (double X, double Y) LaidOutAstray(DomElement element)
    {
        DomElement? around = null;
        foreach (var (box, props) in BoxesAround(element))
        {
            around ??= box;
            if (IsDocumentElement(box) || IsScrollContainer(box, props))
                return IsRootOfPage(box) ? default : (Own(box, vertical: false), Own(box, vertical: true));
        }

        return default;

        // What is around it is as far off itself.
        double Own(DomElement scroller, bool vertical) =>
            GetElementScrollOffset(scroller, vertical) >= 0 ? 0
            : ((ReferenceEquals(around, scroller) ? 0 : LaidOutTooFar(around!, scroller, vertical)) - LaidOutTooFar(element, scroller, vertical)) / ZoomNotDrawnOf(element);
    }

    /// <summary>Whether a box is scrolled by less than nothing: what is in it starts at its right edge, or at the bottom.</summary>
    private bool AnyIsScrolledBackwards()
    {
        foreach (var box in _scrolledBoxes.Keys)
        {
            if (GetElementScrollOffset(box, vertical: false) < 0 || GetElementScrollOffset(box, vertical: true) < 0)
                return true;
        }

        return false;
    }

    /// <summary>Whether <paramref name="element"/>, which is in the flow, is a block with nothing beside it: no float, no table, and no item of a flex or grid box.</summary>
    private bool IsPlainBlock(DomElement element, Dictionary<string, string> props) =>
        DisplayOf(props) is "block" or "flow-root" or "list-item" or "flex" or "grid" &&
        props.GetValueOrDefault("float")?.Trim().ToLowerInvariant() is null or "" or "none" &&
        !(DrawnParentOf(element) is { } parent && LaysOutItems(GetComputedProps(parent)));

    /// <summary>How far from where the boxes around <paramref name="element"/> move it to the engine leaves it.</summary>
    private (double X, double Y) LeftOffBy(DomElement element, Dictionary<DomElement, (double X, double Y)> offsets)
    {
        double x = 0, y = 0;
        foreach (var (box, _) in BoxesAround(element))
        {
            var offset = offsets.GetValueOrDefault(box);
            (x, y) = (x - offset.X, y - offset.Y);
        }

        // The engine goes by what it is in, up to one that is fixed, which it leaves with all that is in it.
        for (var current = element; ClipEscapeOf(current, GetComputedProps(current)) != ClipEscape.ToTransformedAncestor; current = DrawnParentOf(current)!)
        {
            if (DrawnParentOf(current) is not { } parent)
                break;

            var offset = offsets.GetValueOrDefault(parent);
            (x, y) = (x + offset.X, y + offset.Y);
        }

        return (x, y);
    }

    /// <summary>Says on the projection's elements what <see cref="_drawnScrolls"/> has of the page's.</summary>
    private void StampDrawnScrolls(Dictionary<DomElement, DomElement> projected)
    {
        if (_drawnScrolls is not { } scrolls)
            return;

        // One that is scrolled can be moved as well, and is so once.
        foreach (var element in new HashSet<DomElement>(scrolls.Offsets.Keys.Concat(scrolls.Moves.Keys), ReferenceEqualityComparer.Instance))
        {
            if (!projected.TryGetValue(element, out var target))
                continue;

            foreach (var (name, value) in ScrollMarksOf(element))
                SetAttr(target, name, value);

            // By the insets it has in the projection, which its zoom can have scaled.
            var style = BakedInlineStyle(target);
            foreach (var (name, value) in DrawnDeclarationsOf(element, name => style.GetValueOrDefault(name)).ToList())
                style[name] = value;
        }
    }

    /// <summary>The attributes that say how far <paramref name="box"/> is scrolled, in markup that is drawn.</summary>
    private IEnumerable<KeyValuePair<string, string>> ScrollMarksOf(DomElement box)
    {
        if (_drawnScrolls?.Offsets.TryGetValue(box, out var offset) != true)
            yield break;

        if (offset.Y != 0)
            yield return new(ScrollTopAttr, offset.Y.ToString(CultureInfo.InvariantCulture));
        if (offset.X != 0)
            yield return new(ScrollLeftAttr, offset.X.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// What <paramref name="element"/> is drawn with for the scrolled boxes, in markup that is drawn, over what its style
    /// says: what cuts off what is in it when it is one, and what puts it where it belongs in one.
    /// </summary>
    /// <param name="inlineStyle">What its <c>style</c> has for a property, over what its style sheets have.</param>
    private IEnumerable<KeyValuePair<string, string>> DrawnDeclarationsOf(DomElement element, Func<string, string?> inlineStyle)
    {
        if (_drawnScrolls?.Offsets.ContainsKey(element) == true && !IsDocumentElement(element) &&
            CssPriority.Strip(inlineStyle("overflow") ?? GetComputedProps(element).GetValueOrDefault("overflow") ?? "") is not ("hidden" or "auto" or "scroll"))
        {
            yield return new("overflow", "hidden !important");
        }

        foreach (var declaration in DeclarationsToPlace(element, inlineStyle))
            yield return declaration;
    }

    /// <summary>
    /// What puts <paramref name="element"/> where it belongs, in markup that is drawn, when the engine leaves it somewhere
    /// else: each inset that it has, by as much more or less, or its margins, where it is placed by the flow. What sticks
    /// to a box has to be over what comes by, too.
    /// </summary>
    /// <remarks>
    /// What is in the flow has margins too, when it is a block. Those next to each other in a row would move each other by
    /// theirs, and the engine lets the cells of a table move the next ones by an offset as well: they get a transform,
    /// before their own. A block does not, since that would be what an absolutely positioned element in it is placed in.
    /// </remarks>
    /// <param name="inlineStyle">What its <c>style</c> has for a property, over what its style sheets have.</param>
    private IEnumerable<KeyValuePair<string, string>> DeclarationsToPlace(DomElement element, Func<string, string?> inlineStyle)
    {
        if (_drawnScrolls?.Moves.TryGetValue(element, out var move) != true)
            return [];

        var props = GetComputedProps(element);
        KeyValuePair<string, string>[] over = IsSticky(props) ? [new("isolation", "isolate !important")] : [];
        if (move == default)
            return over;

        var inFlow = ClipEscapeOf(element, props) == ClipEscape.None;
        if (!inFlow && !_placedByAnchor.ContainsKey(element))
        {
            move = (IsPlacedAfterMoving(element, props, vertical: false) ? 0 : move.X,
                IsPlacedAfterMoving(element, props, vertical: true) ? 0 : move.Y);
        }

        if (inFlow && !IsPlainBlock(element, props))
        {
            var own = Of("transform")?.Trim();
            return [.. over, new("transform", FormattableString.Invariant($"translate({move.X}px, {move.Y}px){(own is null or "" or "none" ? "" : " " + own)} !important"))];
        }

        return [.. over, .. OnAxis("left", "right", move.X), .. OnAxis("top", "bottom", move.Y)];

        IEnumerable<KeyValuePair<string, string>> OnAxis(string start, string end, double distance)
        {
            if (distance == 0)
                yield break;

            var (fromStart, fromEnd) = (Of(start), Of(end));
            if (inFlow || IsAutoInset(fromStart) && IsAutoInset(fromEnd))
            {
                (start, end) = ("margin-" + start, "margin-" + end);
                (fromStart, fromEnd) = (Length(start), Length(end));
            }

            if (!IsAutoInset(fromStart))
                yield return new(start, By(fromStart, distance));
            if (!IsAutoInset(fromEnd))
                yield return new(end, By(fromEnd, -distance));
        }

        string? Of(string property) => (inlineStyle(property) ?? props.GetValueOrDefault(property)) is { } value ? CssPriority.Strip(value) : null;

        // An auto margin is none, of what the flow places.
        string Length(string margin) => Of(margin) is { } value && !IsAutoInset(value) ? value : "0px";

        // A 0 needs no unit where it is written, but in a calc() it is no length without one.
        static string By(string? value, double distance) =>
            FormattableString.Invariant($"calc({value}{(TryParseFiniteScalar(value, out _) ? "px" : "")} + {distance}px) !important");
    }
}
