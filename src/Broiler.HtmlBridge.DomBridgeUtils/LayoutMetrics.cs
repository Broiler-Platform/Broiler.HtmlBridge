using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.Dom.Html;
using Broiler.Layout;

namespace Broiler.HtmlBridge;

public static partial class DomBridgeUtils
{
    internal static bool ShouldReportZeroOffsetMetrics(DomElement element) =>
        string.Equals(element.TagName, "map", StringComparison.OrdinalIgnoreCase);
}

public static partial class DomBridgeUtils
{
    // When true, element-geometry queries (offset*/client*/getBoundingClientRect/check-layout)
    // resolve through the renderer's real layout engine via the injected ILayoutView instead of the
    // coarse LayoutMetrics estimators.
    internal static bool UseSharedLayoutGeometry = true;

    // The preferred binding is the per-session factory supplied through DomBridgeSessionOptions,
    // which keeps simultaneous documents independent. This process-static factory remains only
    // as a source-compatibility fallback for composition roots that have not migrated yet. A bare
    // `new DomBridge()` with neither factory falls back to an empty view and does not pull in the
    // concrete renderer stack.
    internal static Func<ILayoutView>? LayoutViewFactory;

    internal static readonly IReadOnlyDictionary<DomElement, BoxGeometry> EmptySharedGeometry =
        new Dictionary<DomElement, BoxGeometry>();
}

public static partial class DomBridgeUtils
{
    internal static bool IsDocumentElement(DomElement element) =>
        string.Equals(element.TagName, "html", StringComparison.OrdinalIgnoreCase);

    internal static bool IsViewportBodyElement(DomElement element, DomElement documentElement) =>
        string.Equals(element.TagName, "body", StringComparison.OrdinalIgnoreCase) &&
        ReferenceEquals(ParentEl(element), documentElement);

    /// <summary>
    /// Picks the side named by <paramref name="longhandName"/> out of the matching
    /// <c>scroll-margin</c>/<c>scroll-padding</c> box shorthand in <paramref name="props"/>,
    /// or null when the shorthand is absent. Logical (<c>-block</c>/<c>-inline</c>) shorthands
    /// are not consulted — only the physical four-side form.
    /// </summary>
    internal static string? ResolveScrollInsetFromShorthand(
        Dictionary<string, string> props, string longhandName)
    {
        var lastDash = longhandName.LastIndexOf('-');
        if (lastDash <= 0)
            return null;

        var shorthandName = longhandName[..lastDash];
        var side = longhandName[(lastDash + 1)..];
        var shorthand = props.GetValueOrDefault(shorthandName);
        if (string.IsNullOrWhiteSpace(shorthand))
            return null;

        var parts = shorthand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var (top, right, bottom, left) = CssBoxShorthand.SelectTrbl(parts);
        return side switch
        {
            "top" => top,
            "right" => right,
            "bottom" => bottom,
            "left" => left,
            _ => null,
        };
    }
}

public static partial class DomBridgeUtils
{
    internal static string NormalizeScrollIntoViewAlignment(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        var normalized = value.Trim().ToLowerInvariant();
        return normalized is "start" or "center" or "end" or "nearest" or "start-if-needed" or "end-if-needed"
            ? normalized
            : fallback;
    }

    internal static string ResolvePhysicalAxisAlignment(string? alignment, bool startMapsToPhysicalStart)
    {
        var normalized = NormalizeScrollIntoViewAlignment(alignment, "start");
        if (normalized is "center" or "nearest" || startMapsToPhysicalStart)
            return normalized;

        return normalized switch
        {
            "start" => "end",
            "end" => "start",
            "start-if-needed" => "end-if-needed",
            "end-if-needed" => "start-if-needed",
            _ => normalized
        };
    }

    internal static string NormalizeScrollBehavior(string? behavior)
    {
        if (string.IsNullOrWhiteSpace(behavior))
            return "auto";

        var normalized = behavior.Trim().ToLowerInvariant();
        return normalized is "instant" or "smooth" ? normalized : "auto";
    }

    internal static bool AreClose(double left, double right) => Math.Abs(left - right) < 0.0001;

    internal static string? GetOverflowAxisValue(Dictionary<string, string> props, bool vertical)
    {
        var axisValue = props.GetValueOrDefault(vertical ? "overflow-y" : "overflow-x");
        if (string.IsNullOrWhiteSpace(axisValue))
            axisValue = props.GetValueOrDefault("overflow");
        return axisValue;
    }

    /// <summary>
    /// Whether a root-propagated <c>overflow</c> value makes the viewport non-scrollable.
    /// Only <c>clip</c> does: it suppresses the scroll container entirely (CSS Overflow 3
    /// §3.3), so the scrollport has no scroll offset to set.
    /// <para><c>overflow: hidden</c> does <em>not</em> belong here. It still establishes a
    /// scroll container — it only removes the <em>user-interaction</em> affordance, while
    /// programmatic scrolling (<c>scrollTop</c>/<c>scrollLeft</c>, <c>scrollTo</c>,
    /// <c>scrollIntoView</c>) keeps working. Treating it as non-scrollable pinned every such
    /// document at offset 0, which silently broke the very common WPT reftest idiom
    /// <c>:root { overflow: hidden; /* hide scrollbars for reftest analysis */ }</c> on any
    /// test that also scrolls (issue #1439: css-scroll-snap/scroll-snap-root-001 and -002
    /// both rendered their unscrolled red FAIL block).</para>
    /// </summary>
    internal static bool DisablesRootScrolling(string? overflowValue)
    {
        if (string.IsNullOrWhiteSpace(overflowValue))
            return false;

        return overflowValue.Trim().ToLowerInvariant().Contains("clip");
    }

    internal static int CountSelectOptions(DomElement element)
    {
        int count = 0;
        foreach (var child in ChildElements(element).Where(c => !IsText(c)))
        {
            if (string.Equals(child.TagName, "option", StringComparison.OrdinalIgnoreCase))
            {
                count++;
                continue;
            }

            count += CountSelectOptions(child);
        }

        return count;
    }
}

public static partial class DomBridgeUtils
{
    internal static bool IsScrollSnapAlignmentKeyword(string token) =>
        token is "none" or "start" or "end" or "center";
}

public static partial class DomBridgeUtils
{
    private static bool IsSvgViewportElement(DomElement element)
    {
        var tag = element.TagName;
        return string.Equals(tag, "svg", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "svg:svg", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSvgGroupElement(DomElement element)
    {
        var tag = element.TagName;
        return string.Equals(tag, "g", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "svg:g", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSvgTextContentElement(DomElement element)
    {
        var tag = element.TagName;
        return string.Equals(tag, "text", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "svg:text", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "tspan", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "svg:tspan", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "textpath", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "svg:textpath", StringComparison.OrdinalIgnoreCase);
    }

    internal static string GetDirectTextContent(DomElement element)
    {
        // A node's direct text is its text-node children.
        var sb = new StringBuilder();
        foreach (var child in element.ChildNodes)
        {
            if (IsText(child) && !string.IsNullOrWhiteSpace(BridgeText(child)))
                sb.Append(BridgeText(child));
        }

        return sb.ToString();
    }

    internal static bool HasOwnSvgCoordinate(DomElement element, string attributeName) =>
        TryGetAttribute(element, attributeName, out var rawValue) &&
        !string.IsNullOrWhiteSpace(rawValue);

    internal static bool IsSvgTextPathElement(DomElement element)
    {
        var tag = element.TagName;
        return string.Equals(tag, "textpath", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "svg:textpath", StringComparison.OrdinalIgnoreCase);
    }

    internal static DomElement? FindNearestSvgViewportAncestor(DomElement element)
    {
        for (var current = ParentEl(element); current != null; current = ParentEl(current))
        {
            if (IsSvgViewportElement(current))
                return current;
        }

        return null;
    }

    [GeneratedRegex(@"[Mm]\s*(?<x>[-+]?[0-9]*\.?[0-9]+)(?:[\s,]+(?<y>[-+]?[0-9]*\.?[0-9]+))", RegexOptions.CultureInvariant)]
    internal static partial System.Text.RegularExpressions.Regex TryResolveSvgTextPathStartRegex();
}

public static partial class DomBridgeUtils
{
    /// <summary>
    /// The one place a bare SVG attribute number is read: a scalar this component can hold, or no
    /// answer at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SVG geometry does not travel through the CSS box tree, so it does not travel through
    /// <c>TryEvaluateCssLengthWithViewport</c>'s finiteness exit either; an SVG attribute is a
    /// number <em>or</em> a CSS length, and the number spelling is a bare
    /// <see cref="NumberStyles.Float"/> parse. That parse accepts .NET's symbolic <c>NaN</c> and
    /// <c>Infinity</c>, and it overflows a double on an exponent — or on a long enough digit
    /// string — with no symbol in the value at all, so <c>width="1e400"</c> parsed successfully to
    /// <c>+∞</c>. What is behind these attributes multiplies and adds them without clamping, so
    /// the infinity reached <c>getBoundingClientRect</c> and hit testing.
    /// </para>
    /// <para>
    /// Refusing here rather than at each reader is what makes "cannot be represented" and "cannot
    /// be parsed" the same thing: every caller already has a defined answer for a value it cannot
    /// read — the ancestor's coordinate, the path's start point, the CSS length spelling, the SVG
    /// default — and an unrepresentable value now takes that same answer instead of a number
    /// nobody wrote.
    /// </para>
    /// </remarks>
    internal static bool TryParseFiniteScalar(string? text, out double value)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            double.IsFinite(value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>Whether this element's client rect comes from SVG geometry attributes rather than
    /// from the CSS box tree.</summary>
    internal static bool IsSvgGeometryElement(DomElement element) =>
        SvgLocalName(element) is "rect" or "image" or "foreignobject"
            or "circle" or "ellipse" or "line" or "polyline" or "polygon";

    /// <summary>The tag name without an <c>svg:</c> prefix, lowercased.</summary>
    internal static string SvgLocalName(DomElement element)
    {
        var tag = element.TagName ?? string.Empty;
        var colon = tag.LastIndexOf(':');
        if (colon >= 0)
            tag = tag[(colon + 1)..];

        return tag.ToLowerInvariant();
    }

    /// <summary>The bounding box of a <c>points</c> list.</summary>
    internal static bool TryGetSvgPointsBounds(DomElement element,
        out (double X, double Y, double Width, double Height) bounds)
    {
        bounds = default;
        if (!TryGetAttribute(element, "points", out var raw) || string.IsNullOrWhiteSpace(raw))
            return false;

        var numbers = raw
            .Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(static token => TryParseFiniteScalar(token, out var value) ? value : double.NaN)
            .ToArray();

        double minX = 0, minY = 0, maxX = 0, maxY = 0;
        var any = false;
        for (var i = 0; i + 1 < numbers.Length; i += 2)
        {
            var (x, y) = (numbers[i], numbers[i + 1]);
            if (!double.IsFinite(x) || !double.IsFinite(y))
                continue;

            if (!any)
            {
                any = true;
                (minX, minY, maxX, maxY) = (x, y, x, y);
                continue;
            }

            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
        }

        if (!any)
            return false;

        bounds = (minX, minY, maxX - minX, maxY - minY);
        return bounds.Width > 0 || bounds.Height > 0;
    }

    internal static bool TryGetSvgViewBox(DomElement viewport,
        out (double X, double Y, double Width, double Height) box)
    {
        box = default;
        if (!TryGetAttribute(viewport, "viewBox", out var raw) || string.IsNullOrWhiteSpace(raw))
            return false;

        var parts = raw
            .Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(static token => TryParseFiniteScalar(token, out var value) ? value : double.NaN)
            .ToArray();

        if (parts.Length < 4 || parts.Any(static value => !double.IsFinite(value)))
            return false;

        box = (parts[0], parts[1], parts[2], parts[3]);
        return true;
    }
}

public static partial class DomBridgeUtils
{
    // Maps the WPT check-layout-th.js data-* attributes this evaluator understands
    // to a short property label. Restricted to the box metrics the bridge computes
    // directly (offset / client box); scroll and bounding-client-rect checks are not
    // yet covered.
    internal static readonly (string Attribute, string Property)[] CheckLayoutAttributeMap =
    [
        ("data-offset-x", "offset-x"),
        ("data-offset-y", "offset-y"),
        ("data-expected-width", "width"),
        ("data-expected-height", "height"),
        ("data-expected-client-width", "client-width"),
        ("data-expected-client-height", "client-height"),
        ("data-total-x", "total-x"),
        ("data-total-y", "total-y"),
    ];

    /// <summary>Concise CSS-ish descriptor for reporting (tag + id/first-class + title).</summary>
    internal static string DescribeElement(Broiler.Dom.DomElement element)
    {
        var builder = new StringBuilder(element.TagName.ToLowerInvariant());
        if (!string.IsNullOrEmpty(element.Id))
        {
            builder.Append('#').Append(element.Id);
        }
        else if (!string.IsNullOrEmpty(element.ClassName))
        {
            var firstClass = element.ClassName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            if (firstClass is not null)
                builder.Append('.').Append(firstClass);
        }

        if (TryGetAttribute(element, "title", out var title) && !string.IsNullOrEmpty(title))
            builder.Append("[title=").Append(title).Append(']');

        return builder.ToString();
    }
}

public static partial class DomBridgeUtils
{
    internal static bool IsAreaElement(DomElement element) =>
        string.Equals(element.TagName, "area", StringComparison.OrdinalIgnoreCase);

    internal static bool IsOutsideListItemMarkerCandidate(DomElement element,
        IReadOnlyDictionary<string, string> props)
    {
        var isListItem = string.Equals(element.TagName, "li", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(props.GetValueOrDefault("display"), "list-item", StringComparison.OrdinalIgnoreCase);
        if (!isListItem)
            return false;

        if (string.Equals(props.GetValueOrDefault("list-style-position"), "inside", StringComparison.OrdinalIgnoreCase))
            return false;

        var listStyleType = props.GetValueOrDefault("list-style-type");
        var listStyleImage = props.GetValueOrDefault("list-style-image");
        return !string.Equals(listStyleType, "none", StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrWhiteSpace(listStyleImage) &&
                !string.Equals(listStyleImage, "none", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsTableStructuralHitTestOnlyElement(DomElement element)
    {
        var tag = element.TagName;
        return string.Equals(tag, "tr", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "thead", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "tbody", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "tfoot", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "colgroup", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(tag, "col", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The numbers of an area's <c>coords</c>, by HTML's rules for parsing a list of floating-point numbers:
    /// spaces, commas and semicolons separate them, what stands before a number is passed over, as is what follows
    /// it (<c>20px</c>), and what has none is 0.
    /// </summary>
    internal static List<double> ParseAreaCoords(string? rawCoords)
    {
        var coords = new List<double>();
        foreach (var item in (rawCoords ?? string.Empty).Split([' ', '\t', '\n', '\f', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            var number = AreaCoordRegex().Match(item).Groups["number"].Value;
            coords.Add(double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0);
        }

        return coords;
    }

    [GeneratedRegex(@"^[^0-9.\-]*(?<number>-?([0-9]+\.?[0-9]*|\.[0-9]+)([eE][+\-]?[0-9]+)?)")]
    private static partial Regex AreaCoordRegex();

    /// <summary>
    /// Whether (<paramref name="x"/>, <paramref name="y"/>) is in the shape that <paramref name="coords"/> give an
    /// area: a circle, a polygon, or by any other name a rectangle between two corners. The outline is in it. A shape
    /// with too few numbers is nowhere. (All measured in Chromium.)
    /// </summary>
    internal static bool IsPointInsideArea(string? shape, IReadOnlyList<double> coords, double x, double y) =>
        shape?.ToLowerInvariant() switch
        {
            "circle" or "circ" => coords is [var centerX, var centerY, > 0 and var radius, ..] &&
                                  (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY) <= radius * radius,
            "poly" or "polygon" => coords.Count >= 6 && IsPointInsidePolygon(coords, x, y),
            _ => coords is [var left, var top, var right, var bottom, ..] &&
                 IsPointInsidePolygon([left, top, right, top, right, bottom, left, bottom], x, y),
        };

    /// <summary>
    /// Whether a point is in the polygon of <paramref name="corners"/>, their numbers in turn, by the even-odd rule.
    /// One number too many is passed over.
    /// </summary>
    /// <remarks>
    /// A point on the outline is in it, too, but where the outline goes back over itself, as in Chromium (Skia,
    /// <c>SkPath::contains</c>). To count how often it goes through a point, each line has the corner that it starts
    /// from, and not the one that it ends at, which is the next line's.
    /// </remarks>
    private static bool IsPointInsidePolygon(IReadOnlyList<double> corners, double x, double y)
    {
        var inside = false;
        var onOutline = false;
        var count = corners.Count / 2;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            var (fromX, fromY) = (corners[j * 2], corners[j * 2 + 1]);
            var (toX, toY) = (corners[i * 2], corners[i * 2 + 1]);
            if (y < Math.Min(fromY, toY) || y > Math.Max(fromY, toY))
                continue;

            // 0 for a point on the line, and otherwise by its sign the side that the point is on.
            var side = (toX - fromX) * (y - fromY) - (toY - fromY) * (x - fromX);
            if (side == 0 && x >= Math.Min(fromX, toX) && x <= Math.Max(fromX, toX))
                onOutline ^= x != toX || y != toY;
            else if ((fromY > y) != (toY > y) && (side > 0) != (toY > fromY))
                inside = !inside;
        }

        return inside || onOutline;
    }
}
