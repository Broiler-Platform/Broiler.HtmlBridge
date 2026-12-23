using System.Drawing;
using System.Globalization;
using Broiler.Dom;
using Broiler.Layout;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The layout of <paramref name="declared"/>, but with what is out of the flow where the markup has its insets, as the
/// engine has it, and with all that is in it. They are in the <c>style</c> attribute, and so are the margins and the size
/// of an element that has some. One without insets on an axis stays where it is declared, and one without a width is as
/// wide as the widest thing in it, but not wider than there is room to the right of it. A <c>zoom</c> makes them all larger.
/// One in the flow is as high as it says, and what comes after it stays where it is.
/// </summary>
internal sealed class InsetLayoutView(ILayoutView declared) : ILayoutView
{
    public IReadOnlyDictionary<DomElement, BoxGeometry> GetGeometry(
        DomDocument document, SizeF viewport, string baseUrl, Func<DomElement, DomDocument?>? contentDocumentResolver = null)
    {
        var geometry = new Dictionary<DomElement, BoxGeometry>(
            declared.GetGeometry(document, viewport, baseUrl, contentDocumentResolver), ReferenceEqualityComparer.Instance);
        var window = new RectangleF(default, viewport);
        Place(document, geometry, window, window, default, zoom: 1);
        return geometry;
    }

    public void Dispose() => declared.Dispose();

    /// <param name="moved">How far what <paramref name="node"/> is in is from where it is declared.</param>
    private static void Place(DomNode node, Dictionary<DomElement, BoxGeometry> geometry, RectangleF window, RectangleF container, SizeF moved, float zoom)
    {
        foreach (var element in node.ChildElements)
        {
            var (inside, further, style) = (container, moved, StyleOf(element));
            var pixel = zoom * (Pixels(style, "zoom") ?? 1);
            if (geometry.TryGetValue(element, out var box))
            {
                var position = style.GetValueOrDefault("position", "static");
                var around = position == "fixed" ? window : container;
                float? Length(string property) =>
                    style.GetValueOrDefault(property) is { } value && value.EndsWith('%') && float.TryParse(value.TrimEnd('%'), CultureInfo.InvariantCulture, out var percent)
                        ? percent / 100 * (property is "height" or "top" or "bottom" ? around.Height : around.Width)
                        : Pixels(style, property) * pixel;
                var at = box.BorderBox;
                at.Offset(moved.Width, moved.Height);
                if (!box.BorderBox.IsEmpty && position is "absolute" or "fixed")
                {
                    // The user agent's sheet has an inset of 0 on every side of a popover.
                    float? Inset(string side) => element.GetAttributeByQualifiedName("popover") is not null && !style.ContainsKey(side) ? 0 : Length(side);
                    var (left, right, top, bottom) = (Inset("left"), Inset("right"), Inset("top"), Inset("bottom"));
                    var padding = style.GetValueOrDefault("box-sizing") == "content-box" ? 2 * Length("padding") ?? 0 : 0;
                    var content = element.ChildElements.Select(static child => Pixels(StyleOf(child), "width")).Max() * pixel + padding ?? at.Width;
                    at.Width = Length("width") + padding ?? (left + right is { } across ? Math.Max(0, around.Width - across) : Math.Min(content, around.Width - (left ?? 0)));
                    at.Height = Length("height") + padding ?? (top + bottom is { } down ? Math.Max(0, around.Height - down) : at.Height);
                    at.Height = Math.Min(at.Height, Length("max-height") + padding ?? at.Height);
                    float Margin(string side) => Length("margin-" + side) ?? Length("margin") ?? 0;
                    at.X = (left is not null ? around.Left + left + Margin("left") : right is not null ? around.Right - right - Margin("right") - at.Width : null) ?? at.X;
                    at.Y = (top is not null ? around.Top + top + Margin("top") : bottom is not null ? around.Bottom - bottom - Margin("bottom") - at.Height : null) ?? at.Y;
                }
                else if (position == "static")
                {
                    at.Height = Length("height") ?? at.Height;
                }

                geometry[element] = new BoxGeometry(at, at, at);
                further = new SizeF(at.X - box.BorderBox.X, at.Y - box.BorderBox.Y);
                if (position != "static")
                    inside = at;
            }

            Place(element, geometry, window, inside, further, pixel);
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
