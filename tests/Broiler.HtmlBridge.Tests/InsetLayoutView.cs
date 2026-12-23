using System.Drawing;
using System.Globalization;
using Broiler.Dom;
using Broiler.Layout;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The layout of <paramref name="declared"/>, but with what is out of the flow where the markup has its insets, as the
/// engine has it, and with all that is in it. They are in the <c>style</c> attribute, and so are the margins and the size
/// of an element that has some. One without insets on an axis stays where it is declared, and one without a width is as
/// wide as the widest thing in it, but not wider than there is room to the right of it.
/// </summary>
internal sealed class InsetLayoutView(ILayoutView declared) : ILayoutView
{
    public IReadOnlyDictionary<DomElement, BoxGeometry> GetGeometry(
        DomDocument document, SizeF viewport, string baseUrl, Func<DomElement, DomDocument?>? contentDocumentResolver = null)
    {
        var geometry = new Dictionary<DomElement, BoxGeometry>(
            declared.GetGeometry(document, viewport, baseUrl, contentDocumentResolver), ReferenceEqualityComparer.Instance);
        var window = new RectangleF(default, viewport);
        Place(document, geometry, window, window, default);
        return geometry;
    }

    public void Dispose() => declared.Dispose();

    /// <param name="moved">How far what <paramref name="node"/> is in is from where it is declared.</param>
    private static void Place(DomNode node, Dictionary<DomElement, BoxGeometry> geometry, RectangleF window, RectangleF container, SizeF moved)
    {
        foreach (var element in node.ChildElements)
        {
            var (inside, further) = (container, moved);
            if (geometry.TryGetValue(element, out var box))
            {
                var style = StyleOf(element);
                var position = style.GetValueOrDefault("position", "static");
                var at = box.BorderBox;
                at.Offset(moved.Width, moved.Height);
                if (!box.BorderBox.IsEmpty && position is "absolute" or "fixed")
                {
                    var around = position == "fixed" ? window : container;
                    var (left, right, top, bottom) = (Pixels(style, "left"), Pixels(style, "right"), Pixels(style, "top"), Pixels(style, "bottom"));
                    var content = element.ChildElements.Select(static child => Pixels(StyleOf(child), "width")).Max() ?? at.Width;
                    at.Width = Pixels(style, "width") ?? (left + right is { } across ? around.Width - across : Math.Min(content, around.Width - (left ?? 0)));
                    at.Height = Pixels(style, "height") ?? (top + bottom is { } down ? around.Height - down : at.Height);
                    float Margin(string side) => Pixels(style, "margin-" + side) ?? Pixels(style, "margin") ?? 0;
                    at.X = (left is not null ? around.Left + left + Margin("left") : right is not null ? around.Right - right - Margin("right") - at.Width : null) ?? at.X;
                    at.Y = (top is not null ? around.Top + top + Margin("top") : bottom is not null ? around.Bottom - bottom - Margin("bottom") - at.Height : null) ?? at.Y;
                }

                geometry[element] = new BoxGeometry(at, at, at);
                further = new SizeF(at.X - box.BorderBox.X, at.Y - box.BorderBox.Y);
                if (position != "static")
                    inside = at;
            }

            Place(element, geometry, window, inside, further);
        }
    }

    private static Dictionary<string, string> StyleOf(DomElement element)
    {
        var style = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in (element.GetAttributeByQualifiedName("style") ?? "").Split(';'))
        {
            if (declaration.Split(':', 2, StringSplitOptions.TrimEntries) is [var property, var value])
                style[property] = value;
        }

        return style;
    }

    /// <summary>A length in pixels, or a sum of some, or of rems.</summary>
    private static float? Pixels(Dictionary<string, string> style, string property) =>
        style.TryGetValue(property, out var value) && Lengths.Matches(value) is { Count: > 0 } lengths
            ? lengths.Sum(static length =>
                float.Parse(length.Groups[1].Value.Replace(" ", ""), CultureInfo.InvariantCulture) * (length.Groups[2].Value == "rem" ? 16 : 1))
            : null;

    private static readonly System.Text.RegularExpressions.Regex Lengths = new(@"((?:(?<= )[+-] )?-?[0-9.]+)(px|rem|\b)");
}
