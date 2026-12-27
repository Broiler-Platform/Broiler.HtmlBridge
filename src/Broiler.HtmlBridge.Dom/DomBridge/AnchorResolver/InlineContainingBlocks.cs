using System.Globalization;
using Broiler.Dom;
using Broiler.Layout;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

public sealed partial class DomBridge
{
    /// <summary>
    /// Finds the width of the nearest positioned ancestor (containing block)
    /// for an absolutely positioned element.
    /// </summary>
    private double FindContainingBlockWidth(DomElement element)
    {
        var parent = ParentEl(element);
        while (parent != null)
        {
            var parentProps = GetComputedProps(parent);

            if (EstablishesContainingBlock(parentProps))
            {
                double? explicitW = TryParsePx(parentProps.GetValueOrDefault("width"));
                // Inline elements (e.g. <span>) with position:relative
                // may not have explicit width. Estimate from content.
                explicitW ??= EstimateInlineContentWidth(parent);

                // A no-width block-level containing block (e.g. a transformed
                // wrapper with no explicit width) fills ITS own containing
                // block; resolve its used width from the nearest sized
                // ancestor up the normal-flow parent chain rather than
                // defaulting to the viewport (css-anchor-position transform-005:
                // a nested no-width anchor under a sized 100px ancestor made
                // anchor-size(width) resolve to the viewport width).
                explicitW ??= ResolveBlockUsedWidthFromAncestors(parent);

                double w = explicitW ?? _viewportWidth;
                // Subtract padding from the CB width to get content width.
                w -= TryParsePx(parentProps.GetValueOrDefault("padding-left")) ?? 0;
                w -= TryParsePx(parentProps.GetValueOrDefault("padding-right")) ?? 0;

                return w;
            }

            parent = ParentEl(parent);
        }

        // No positioned ancestor found; use viewport width minus default body
        // margin (8px each side) as the effective content width for block layout.
        return _viewportWidth - 16;
    }

    /// <summary>
    /// Resolves the used content width of a block-level element that has no
    /// explicit <c>width</c> by walking up the normal-flow parent chain to the
    /// nearest ancestor with a definite width and returning its content width.
    /// A block with no explicit width fills its containing block, so a no-width
    /// wrapper (even one that establishes a containing block, e.g. via
    /// <c>transform</c>) inherits the width of an outer sized ancestor rather
    /// than defaulting to the viewport. Returns <c>null</c> when no sized
    /// ancestor is found (caller falls back to the viewport width).
    /// </summary>
    private double? ResolveBlockUsedWidthFromAncestors(DomElement blockEl)
    {
        for (var a = ParentEl(blockEl); a != null && !IsText(a); a = ParentEl(a))
        {
            var ap = GetComputedProps(a);
            double? w = TryParsePx(ap.GetValueOrDefault("width"));
            if (w.HasValue)
            {
                double cw = w.Value;
                cw -= TryParsePx(ap.GetValueOrDefault("padding-left")) ?? 0;
                cw -= TryParsePx(ap.GetValueOrDefault("padding-right")) ?? 0;
                cw -= TryParsePx(ap.GetValueOrDefault("border-left-width")) ?? 0;
                cw -= TryParsePx(ap.GetValueOrDefault("border-right-width")) ?? 0;
                return cw < 0 ? 0 : cw;
            }
        }
        return null;
    }
    /// <summary>
    /// Finds the height of the nearest positioned ancestor (containing block)
    /// for an absolutely positioned element.
    /// </summary>
    private double FindContainingBlockHeight(DomElement element)
    {
        var parent = ParentEl(element);
        while (parent != null)
        {
            var parentProps = GetComputedProps(parent);

            if (EstablishesContainingBlock(parentProps))
            {
                double? explicitH = TryParsePx(parentProps.GetValueOrDefault("height"));
                if (explicitH == null)
                {
                    // Inline elements may not have explicit height. Estimate from content.
                    explicitH = EstimateInlineContentHeight(parent);
                }
                double h = explicitH ?? _viewportHeight;
                h -= TryParsePx(parentProps.GetValueOrDefault("padding-top")) ?? 0;
                h -= TryParsePx(parentProps.GetValueOrDefault("padding-bottom")) ?? 0;
                return h;
            }
            parent = ParentEl(parent);
        }
        return _viewportHeight;
    }
    /// <summary>
    /// Estimates the content width of an inline element (e.g. a positioned
    /// <c>&lt;span&gt;</c>) by examining its text content and child element widths.
    /// Returns <c>null</c> if the element is not an inline element.
    /// </summary>
    private double? EstimateInlineContentWidth(DomElement element)
    {
        string? display = GetComputedProps(element).GetValueOrDefault("display");
        bool isInline = IsInlineElement(element.TagName, display);
        if (!isInline) return null;

        double totalWidth = 0;
        var elProps = GetComputedProps(element);
        double fontSize = TryParsePx(elProps.GetValueOrDefault("font-size")) ?? 16;

        // Check parent font-size as well (inline elements inherit).
        if (ParentEl(element) != null)
        {
            var parentProps = GetComputedProps(ParentEl(element));
            double parentFs = TryParsePx(parentProps.GetValueOrDefault("font-size")) ?? 16;
            if (parentFs > 0) fontSize = parentFs;
        }

        // Snapshot before iterating: this estimation is reached from
        // BuildAnchorRegistry's box computation, where the live ChildNodes list
        // can be mutated mid-walk and throw "Collection was modified" (WPT issue
        // #1131) or overflow the ToList() copy ("Destination array was not long
        // enough"). SnapshotChildren tolerates both, matching the other walks here.
        foreach (var child in SnapshotChildren(element))
        {
            if (IsText(child))
            {
                // Estimate text width from font-size (Ahem font: 1ch = font-size).
                int charCount = BridgeText(child).Length;
                totalWidth += charCount * fontSize;
            }
            else
            {
                var childProps = GetComputedProps(child);
                // Skip absolutely positioned children (they don't contribute to flow width).
                string? childPos = childProps.GetValueOrDefault("position");
                if (childPos == "absolute" || childPos == "fixed") continue;

                double childW = TryParsePx(childProps.GetValueOrDefault("width")) ?? 0;
                totalWidth += childW;
            }
        }
        return totalWidth > 0 ? totalWidth : null;
    }
    /// <summary>
    /// Estimates the content height of an inline element by using its
    /// line-height or font-size.
    /// Returns <c>null</c> if the element is not an inline element.
    /// </summary>
    private double? EstimateInlineContentHeight(DomElement element)
    {
        string? display = GetComputedProps(element).GetValueOrDefault("display");
        bool isInline = IsInlineElement(element.TagName, display);
        if (!isInline) return null;

        var props = GetComputedProps(element);
        double fontSize = TryParsePx(props.GetValueOrDefault("font-size")) ?? 16;

        // Check parent for font-size and line-height (inline elements inherit).
        if (ParentEl(element) != null)
        {
            var parentProps = GetComputedProps(ParentEl(element));
            double parentFs = TryParsePx(parentProps.GetValueOrDefault("font-size")) ?? 16;
            if (parentFs > 0) fontSize = parentFs;

            string? lhVal = parentProps.GetValueOrDefault("line-height");
            if (lhVal != null)
            {
                var lhTrimmed = lhVal.Trim();
                // Check for explicit px value first (e.g. "100px").
                if (lhTrimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase))
                {
                    double? lhPx = TryParsePx(lhTrimmed);
                    if (lhPx.HasValue) return lhPx.Value;
                }
                // Unitless values are line-height multipliers (e.g. "1", "1.5").
                if (double.TryParse(lhTrimmed,
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var lhMul))
                    return parentFs * lhMul;
            }
        }

        return fontSize;
    }
}
