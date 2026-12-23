using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Image maps: the <c>area</c> that a point on an image is in. A press there goes to it, it is hovered there, and
/// <c>elementFromPoint</c> answers it, each in the place of the image.
/// </summary>
/// <remarks>
/// <para>
/// <b>No click came to an area.</b> The hit test looked for the areas at a point as it did for the boxes. But an
/// area has no box, and so no place in the painting order, and came last there, after its own image. And it was
/// found where the image was not: covered, clipped away, hidden, or letting the pointer through.
/// </para>
/// <para>
/// <b>As Chromium has it, measured.</b> The image is hit, as any other element is, and its map then says which
/// area that is. So there is no area where the image is not hit, and it makes no difference what style the area
/// and its map have, where they are, or whether they are inert. <c>elementsFromPoint</c> lists what covers the
/// point: the image, and no area.
/// </para>
/// <para>
/// The way of an event is that of the area, through its map and what that is in, and not that of the image. So a
/// link around the image is not followed from an area, and one around the map is. The host follows the links it
/// finds by their boxes, so what a click on an area follows is followed here (<see cref="DispatchPointerInput"/>).
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// What an event at a point goes to where <paramref name="hit"/> is the topmost element: the area that the
    /// point is in, when that is an image with a map, or else <paramref name="hit"/> itself.
    /// </summary>
    /// <param name="shifts">How far everything is from where the layout has it.</param>
    private DomElement TargetAt(DomElement hit, double x, double y, Shifts shifts)
    {
        if (MapOf(hit) is not { } map)
            return hit;

        var shift = shifts.Of(hit);
        return PointInBorderBox(hit, x - shift.X, y - shift.Y) is { } point && AreaAt(map, point.X, point.Y) is { } area ? area : hit;
    }

    /// <summary>
    /// The area of <paramref name="map"/> at a point of an image, counted from the corner of its border box in its
    /// own CSS pixels: the first whose shape the point is in, or else the first with <c>shape="default"</c>.
    /// </summary>
    /// <remarks>
    /// The <c>width</c> and <c>height</c> of the image do not scale the coordinates, whatever size it is drawn at.
    /// Its transforms and its zoom do. A second default area waits for no other: it is all of the image, and hides
    /// the areas after it. (All measured.)
    /// </remarks>
    private static DomElement? AreaAt(DomElement map, double x, double y)
    {
        DomElement? byDefault = null;
        foreach (var area in map.Descendants().OfType<DomElement>().Where(IsAreaElement))
        {
            var shape = GetAttr(area, "shape");
            var isDefault = string.Equals(shape, "default", StringComparison.OrdinalIgnoreCase);
            if (isDefault && byDefault is null)
                byDefault = area;
            else if (isDefault || IsPointInsideArea(shape, ParseAreaCoords(GetAttr(area, "coords")), x, y))
                return area;
        }

        return byDefault;
    }

    /// <summary>
    /// The map that <paramref name="element"/> has when it is an image: the first one that its <c>usemap</c> names
    /// in the tree it is in, its document or a shadow tree, even one without areas; or null.
    /// </summary>
    private static DomElement? MapOf(DomElement element) =>
        MapNameOf(element) is { } name
            ? element.GetRootNode().Descendants().OfType<DomElement>().FirstOrDefault(candidate => IsMapNamed(candidate, name))
            : null;

    /// <summary>What the <c>usemap</c> of an image names: all that comes after its first <c>#</c>, or null when nothing does.</summary>
    private static string? MapNameOf(DomElement element)
    {
        if (!element.TagName.Equals("img", StringComparison.OrdinalIgnoreCase) || GetAttr(element, "usemap") is not { } useMap)
            return null;

        var hash = useMap.IndexOf('#');
        return hash >= 0 && hash + 1 < useMap.Length ? useMap[(hash + 1)..] : null;
    }

    /// <summary>
    /// Whether <paramref name="element"/> is a map with the id or the name <paramref name="name"/>, to the letter.
    /// Chromium leaves out a <c>#</c> that the <c>name</c> attribute starts with.
    /// </summary>
    private static bool IsMapNamed(DomElement element, string name) =>
        element.TagName.Equals("map", StringComparison.OrdinalIgnoreCase) &&
        (GetAttr(element, "id") == name ||
         GetAttr(element, "name") is { } own && (own.StartsWith('#') ? own[1..] : own) == name);

    /// <summary>
    /// Whether <paramref name="area"/> can have focus: one that is a link or has a <c>tabindex</c>, on an image that
    /// can be seen.
    /// </summary>
    /// <remarks>
    /// An area has no box to tell by: its image has to be drawn, visible and not inert, and it makes no difference
    /// what the area and the map are (measured). A negative <c>tabindex</c> keeps focus from an area altogether.
    /// </remarks>
    private bool IsFocusableArea(DomElement area) =>
        TabIndexOf(area) is >= 0 && ImageOf(area) is { } image &&
        IsElementRenderedForHitTesting(image) && !IsReplacedByShadowTree(image) && !IsInert(image);

    /// <summary>
    /// The image that stands for <paramref name="area"/> where the focus is concerned: whether it can have it, and
    /// what is scrolled to when it gets it (DomBridge/FocusScrolling.cs). Chromium takes the first in the document
    /// that names its map (measured), so there is none for an area in a shadow tree.
    /// </summary>
    private static DomElement? ImageOf(DomElement area) =>
        area.GetRootNode() is DomDocument document && NearestAncestor(area, "map") is { } map
            ? document.Descendants().OfType<DomElement>().FirstOrDefault(element => MapNameOf(element) is { } name && IsMapNamed(map, name))
            : null;
}
