using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Which part of the page a turn of the wheel has moved, for a host to move it on the screen
/// (<see cref="WheelInputResult.Scrolled"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>A host had to lay the page out again to show what a turn had scrolled.</b> It draws a box from markup that says where
/// that is scrolled to, so it serialized the page, parsed it and laid it out. With Broiler.Browser that took 0.16 seconds
/// for each turn on a page of 400 elements and 0.8 on one of 3,000 (measured), where the page itself scrolls in 10
/// milliseconds.
/// </para>
/// <para>
/// <b>Mostly a turn changes nothing but that</b>: what is in the box has moved, and all of it alike. That is said here, and
/// only when it is so. What sticks to an edge does not move along, nor does what is fixed in the viewport of a frame. What
/// is placed by an anchor in the box is somewhere else and does. A frame in the box is a document that a host draws by
/// itself, and so is one that the box is in, where the host would have to look for it.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// Where a host draws what <paramref name="scroller"/> scrolls, when all of that moves alike and nothing else moves with
    /// it: the padding box of a box, and the content box of a frame, in the page's layout. Null when it is not that simple.
    /// </summary>
    private (double Left, double Top, double Width, double Height)? FindPartMovedBy(DomElement scroller, PointerInput pointer)
    {
        var frame = IsDocumentElement(scroller) ? GetOuterFrameElement(scroller) : null;
        var shown = frame ?? scroller;
        if (!ReferenceEquals(GetOwningDocument(shown), _document) || _sharedGeometrySnapshot is not { } layout ||
            !layout.TryGetValue(shown, out var geometry) || IsInBoxOfAnotherSize(shown) || !MovesAlike(scroller, frame is not null))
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

        // A frame a host knows by its place alone, as no two of them are at the same one.
        if (frame is null && layout.Any(box => !ReferenceEquals(box.Key, scroller) && ReferenceEquals(GetOwningDocument(box.Key), _document) &&
                (IsMistakenFor(box.Key, box.Value) || IsPlacedByAnchorIn(scroller, box.Key, box.Value))))
        {
            return null;
        }

        return InViewport(shown, (part.Left, part.Top, part.Width, part.Height), Shifts.AsDrawn(this, pointer.ScrollX, pointer.ScrollY));

        // Another box that cuts off at the same edges, unless it is around nothing but this one.
        bool IsMistakenFor(DomElement element, Broiler.Layout.BoxGeometry box) =>
            AreClose(box.PaddingBox.Left, part.Left) && AreClose(box.PaddingBox.Top, part.Top) &&
            AreClose(box.PaddingBox.Right, part.Right) && AreClose(box.PaddingBox.Bottom, part.Bottom) &&
            !IsDocumentElement(element) && !IsOverflowOfViewport(element) &&
            OverflowClipAxes(element, GetComputedProps(element)) is not (false, false) && !IsAllThatIsIn(element, scroller);
    }

    /// <summary>
    /// Whether <paramref name="element"/>, or a box around it, is drawn in another size than the layout has: a menu that ends
    /// at the edge of the window is higher the further up its button has been scrolled, and so is the list in it.
    /// </summary>
    private bool IsInBoxOfAnotherSize(DomElement element)
    {
        for (var box = element; box is not null; box = DrawnParentOf(box))
        {
            if (_sizesAtAnchor.ContainsKey(box))
                return true;
        }

        return false;
    }

    /// <summary>Whether <paramref name="element"/> is placed by an anchor in <paramref name="scroller"/>, and goes with that.</summary>
    private bool IsPlacedByAnchorIn(DomElement scroller, DomElement element, Broiler.Layout.BoxGeometry box)
    {
        var props = GetComputedProps(element);
        return ClipEscapeOf(element, props) != ClipEscape.None && AnchorOf(element, props) is { } anchor && IsInclusiveAncestor(scroller, anchor) &&
            (box.Anchored is not null || AnchoredAxesOf(element, props) is not (false, false));
    }

    /// <summary>
    /// Whether all that is drawn in <paramref name="parent"/> moves as far as that is scrolled.
    /// </summary>
    /// <param name="isDocument">Whether it is the document of a frame, of which a host has all that is in it, frames too.</param>
    /// <param name="scrolls">Whether what sticks in it sticks to the scroller, and not to another box that scrolls in that.</param>
    private bool MovesAlike(DomElement parent, bool isDocument, bool scrolls = true)
    {
        foreach (var element in ChildElements(DrawnContentOf(parent)))
        {
            var props = GetComputedProps(element);
            if (DisplayOf(props) == "none")
                continue;

            if (scrolls && IsSticky(props) || isDocument && ClipEscapeOf(element, props) == ClipEscape.ToTransformedAncestor ||
                !isDocument && element.TagName.ToLowerInvariant() is "iframe" or "frame" or "object" or "embed" ||
                !MovesAlike(element, isDocument, scrolls && !IsScrollContainer(element, props)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether <paramref name="around"/> shows <paramref name="element"/> and nothing beside it.</summary>
    private bool IsAllThatIsIn(DomElement around, DomElement element)
    {
        for (var inside = element; !ReferenceEquals(inside, around);)
        {
            if (DrawnParentOf(inside) is not { } parent || DrawnContentOf(parent).ChildNodes.Any(IsShownBesideIt))
                return false;

            inside = parent;

            bool IsShownBesideIt(DomNode node) => !ReferenceEquals(node, inside) &&
                (node is DomText text ? !string.IsNullOrWhiteSpace(text.Data) : node is DomElement other && DisplayOf(GetComputedProps(other)) != "none");
        }

        return true;
    }
}
