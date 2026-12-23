using System.Globalization;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.Layout;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // Anchor registry
    // -----------------------------------------------------------------

    // The anchors of the page by their names, in the order of the page. Rebuilt by BuildAnchorRegistry.
    private Dictionary<string, List<AnchorInfo>> _anchorsByName = new(StringComparer.Ordinal);

    // Where they have scrolled to, for the boxes of one pass over the page.
    private Shifts? _anchorShifts;

    /// <summary>
    /// Registers every anchor of the page, those of the style sheets and those of <c>style</c> attributes, in the
    /// order of the page: of several with one name the last counts, for a box that can use them all. One that is not
    /// displayed is none: the button for a phone does not take the menu from the one that is shown (Chromium, measured).
    /// </summary>
    private void BuildAnchorRegistry(Dictionary<string, AnchorInfo> registry)
    {
        _anchorsByName = new(StringComparer.Ordinal);
        _anchorShifts = null;
        foreach (var el in AnchorPassElements)
        {
            if (IsText(el))
                continue;

            var anchorName = BakedInlineStyle(el).GetValueOrDefault("anchor-name") ??
                             CollectMatchedRuleProperties(el).GetValueOrDefault("anchor-name");
            if (string.IsNullOrWhiteSpace(anchorName) || !HasBox(ResolveRenderSource(el)))
                continue;

            var info = new AnchorInfo(el, () => ComputeElementBox(el));
            registry[anchorName] = info;
            if (!_anchorsByName.TryGetValue(anchorName, out var anchors))
                _anchorsByName[anchorName] = anchors = [];
            anchors.Add(info);
        }
    }

    /// <summary>
    /// Resolves the anchor a positioned element binds to for a given <c>anchor-name</c>: of
    /// several with that name, the last that is in the element's containing block, and in the
    /// same <c>anchor-scope</c>. Each card of a list can have a button by one name, and its own
    /// menu at that. With none there it is the last on the page. Only one that is laid out before the element is
    /// any: of boxes that all have the name, each can be at the one before it.
    /// </summary>
    private AnchorInfo? ResolveAnchorForElement(string? name, DomElement queryEl, Dictionary<string, AnchorInfo> registry)
    {
        if (string.IsNullOrWhiteSpace(name) || !registry.ContainsKey(name))
            return null;

        var anchors = _anchorsByName[name];
        if (anchors.Count > 1)
        {
            var cb = FindContainingBlockElement(queryEl);
            var anchorScope = AnchorScopeOf(DrawnParentOf(queryEl), name);
            for (int i = anchors.Count - 1; i >= 0; i--)
            {
                if (anchors[i].SourceElement is { } el && (cb == null || el.IsDescendantOf(cb)) &&
                    ReferenceEquals(AnchorScopeOf(el, name), anchorScope) && IsLaidOutBefore(el, queryEl))
                    return anchors[i];
            }
        }

        return anchors.FindLast(anchor => IsLaidOutBefore(anchor.SourceElement, queryEl));
    }

    /// <summary>
    /// Whether <paramref name="anchor"/> is laid out before <paramref name="box"/>: it is not that, nor in it, and where
    /// it is out of the flow in the same container, or in something that is, that comes first on the page (Chromium,
    /// measured).
    /// </summary>
    private bool IsLaidOutBefore(DomElement anchor, DomElement box)
    {
        if (ReferenceEquals(anchor, box) || anchor.IsDescendantOf(box))
            return false;

        if (!box.CompareDocumentPosition(anchor).HasFlag(DomDocumentPosition.Following))
            return true;

        var container = FindContainingBlockElement(box);
        foreach (var around in BoxesAround(anchor).Select(static around => around.Box).Prepend(anchor))
        {
            if (ReferenceEquals(around, container))
                break;

            if (ClipEscapeOf(around, GetComputedProps(around)) != ClipEscape.None && ReferenceEquals(FindContainingBlockElement(around), container))
                return !box.CompareDocumentPosition(around).HasFlag(DomDocumentPosition.Following);
        }

        return true;
    }

    /// <summary>
    /// The nearest element, from <paramref name="element"/> up, whose <c>anchor-scope</c> keeps
    /// <paramref name="name"/> to what is in it, or null.
    /// </summary>
    private DomElement? AnchorScopeOf(DomElement? element, string name)
    {
        for (; element != null; element = DrawnParentOf(element))
        {
            if (GetComputedProps(element).GetValueOrDefault("anchor-scope") is { } scope &&
                scope.Split(',').Any(part => part.Trim() is var kept && (kept == name || kept.Equals("all", StringComparison.OrdinalIgnoreCase))))
                return element;
        }

        return null;
    }

    private (double Top, double Left, double Width, double Height) ComputeElementBox(DomElement element)
    {
        var props = GetComputedProps(element);

        string? position = props.GetValueOrDefault("position");
        bool isPositioned = position == "absolute" || position == "fixed";

        // Prefer the renderer's real layout for the anchor rect when the shared
        // geometry path is active. The CSS-property estimator below
        // cannot model inline flow — an inline anchor after an inline-block, or with
        // real font metrics, is mis-sized/mis-placed (see AnchorScroll* / the
        // css-anchor-position anchor-scroll cluster). Real layout gets the inline
        // border box exactly; convert its document coords to the anchor's
        // containing-block-relative frame (the estimator's convention) so downstream
        // anchor() resolution is unchanged. Falls through to the estimator whenever
        // the geometry is unavailable (flag off, detached, no box) — so this is a
        // no-op unless UseSharedLayoutGeometry is enabled.
        //
        // An abspos anchor whose containing block is an inline box needs no bypass: the
        // layout engine places it at its inset position, so its shared box is correct —
        // verified by the css-anchor-position position-area-inline-container cluster.
        if (TryGetAnchorLayoutBox(element, out var layoutBox))
            return layoutBox;

        double width = TryParsePx(props.GetValueOrDefault("width")) ?? 0;
        double height = TryParsePx(props.GetValueOrDefault("height")) ?? 0;

        // For absolutely positioned elements, use their explicit insets.
        if (isPositioned)
        {
            double? topPx = TryParsePx(props.GetValueOrDefault("top"));
            double? leftPx = TryParsePx(props.GetValueOrDefault("left"));
            double? rightPx = TryParsePx(props.GetValueOrDefault("right"));
            double? bottomPx = TryParsePx(props.GetValueOrDefault("bottom"));

            double top = topPx ?? 0;
            double left = leftPx ?? 0;

            // When both left and right are specified without explicit width,
            // derive width from the containing block dimensions.
            if (width == 0 && leftPx.HasValue && rightPx.HasValue)
            {
                double cbW = FindContainingBlockWidth(element);
                width = cbW - leftPx.Value - rightPx.Value;
                if (width < 0) width = 0;
            }

            // When both top and bottom are specified without explicit height,
            // derive height from the containing block dimensions.
            if (height == 0 && topPx.HasValue && bottomPx.HasValue)
            {
                double cbH = FindContainingBlockHeight(element);
                height = cbH - topPx.Value - bottomPx.Value;
                if (height < 0) height = 0;
            }

            // When only right/bottom are specified, compute left/top from
            // the containing block dimensions.
            if (leftPx == null && rightPx.HasValue)
            {
                double cbW = FindContainingBlockWidth(element);
                left = cbW - rightPx.Value - width;
            }
            if (topPx == null && bottomPx.HasValue)
            {
                double cbH = FindContainingBlockHeight(element);
                top = cbH - bottomPx.Value - height;
            }

            return (top, left, width, height);
        }

        // For normal-flow elements, accumulate offsets from margins, padding,
        // borders, and preceding sibling heights up the ancestor chain.
        double marginLeft = TryParsePx(props.GetValueOrDefault("margin-left")) ?? 0;
        double marginTop = TryParsePx(props.GetValueOrDefault("margin-top")) ?? 0;
        double marginRight = TryParsePx(props.GetValueOrDefault("margin-right")) ?? 0;
        ParseMarginShorthand(props, ref marginLeft, ref marginTop, ref marginRight);

        double accLeft = marginLeft;
        double accTop = marginTop;

        // Add height of preceding siblings (vertical stacking in normal flow).
        accTop += ComputePrecedingSiblingHeights(element);

        // Walk up ancestors to accumulate margins, padding, and borders.
        var ancestor = ParentEl(element);
        while (ancestor != null)
        {
            var ancProps = GetComputedProps(ancestor);

            // Check if ancestor establishes a CB — if so, stop here.
            if (EstablishesContainingBlock(ancProps))
            {
                accLeft += TryParsePx(ancProps.GetValueOrDefault("padding-left")) ?? 0;
                accTop += TryParsePx(ancProps.GetValueOrDefault("padding-top")) ?? 0;
                accLeft += TryParsePx(ancProps.GetValueOrDefault("border-left-width")) ?? 0;
                accTop += TryParsePx(ancProps.GetValueOrDefault("border-top-width")) ?? 0;
                break;
            }

            // Accumulate ancestor margin + padding + border.
            double ancML = TryParsePx(ancProps.GetValueOrDefault("margin-left")) ?? 0;
            double ancMT = TryParsePx(ancProps.GetValueOrDefault("margin-top")) ?? 0;
            double ancMR = 0;
            ParseMarginShorthand(ancProps, ref ancML, ref ancMT, ref ancMR);

            // Apply UA default body margin (8px) if body has no explicit margin.
            if (string.Equals(ancestor.TagName, "body", StringComparison.OrdinalIgnoreCase) &&
                ancML == 0 && ancMT == 0 &&
                !ancProps.ContainsKey("margin") &&
                !ancProps.ContainsKey("margin-left") &&
                !ancProps.ContainsKey("margin-top"))
            {
                ancML = 8;
                ancMT = 8;
                ancMR = 8;
            }

            accLeft += ancML;
            accTop += ancMT;
            accLeft += TryParsePx(ancProps.GetValueOrDefault("padding-left")) ?? 0;
            accTop += TryParsePx(ancProps.GetValueOrDefault("padding-top")) ?? 0;
            accLeft += TryParsePx(ancProps.GetValueOrDefault("border-left-width")) ?? 0;
            accTop += TryParsePx(ancProps.GetValueOrDefault("border-top-width")) ?? 0;
            accTop += ComputePrecedingSiblingHeights(ancestor);

            ancestor = ParentEl(ancestor);
        }

        // For block-level elements without explicit width, compute width
        // from the containing block content width minus horizontal margins.
        if (width == 0)
        {
            string? display = props.GetValueOrDefault("display");
            bool isInline = display != null &&
                (display.Contains("inline", StringComparison.OrdinalIgnoreCase) &&
                 !display.Contains("inline-block", StringComparison.OrdinalIgnoreCase));

            if (!isInline)
            {
                double cbWidth = FindContainingBlockWidth(element);
                width = cbWidth - marginLeft - marginRight;
                if (width < 0) width = 0;
            }
        }

        return (accTop, accLeft, width, height);
    }

    /// <summary>
    /// Tries to source the anchor's box from the renderer's real layout,
    /// returning it in the same containing-block-relative frame the
    /// CSS-property estimator uses. This is the accurate path for inline anchors
    /// (inline flow + font metrics), which the estimator cannot model. Returns
    /// <c>false</c> — so the caller falls back to the CSS-property estimator — when
    /// the element produced no usable box, or in the event
    /// <see cref="DomBridgeUtils.UseSharedLayoutGeometry"/> is turned off; it defaults to on, so the
    /// real-layout path is what normally answers.
    /// </summary>
    private bool TryGetAnchorLayoutBox(DomElement element, out (double Top, double Left, double Width, double Height) box)
    {
        box = default;
        if (!TryGetBoxToPlaceBy(element, out var geometry))
            return false;

        var border = geometry.BorderBox;
        if (border.Width <= 0 && border.Height <= 0)
            return false;

        // Express the box relative to the CB's PADDING-box origin — the containing
        // block for absolutely-positioned content is the CB's padding box (CSS2.1
        // §10.1), which is also the frame ComputePositionAreaRect's grid uses (its
        // cbWidth/cbHeight are the padding-box dimensions at origin 0) and the frame
        // the abspos-inset estimator produces (`cbW − right − width` off the padding
        // box). Subtracting only the border-box origin left the anchor shifted by the
        // CB's border width, which is invisible for a borderless CB (border = 0, the
        // common case) but places the position-area grid one border-width off for a
        // bordered CB (css-anchor-position position-area-anchor-partially-outside).
        var (originX, originY) = PaddingBoxOriginOf(FindGeometryContainingBlockAncestor(element));
        box = (border.Top - originY, border.Left - originX, border.Width, border.Height);
        return true;
    }
    /// <summary>
    /// Walks up from <paramref name="element"/> to the nearest ancestor that
    /// establishes a containing block (the frame the estimator measures against).
    /// </summary>
    private DomElement? FindGeometryContainingBlockAncestor(DomElement element)
    {
        for (var ancestor = ParentEl(element); ancestor != null; ancestor = ParentEl(ancestor))
            if (EstablishesContainingBlock(GetComputedProps(ancestor)))
                return ancestor;
        return null;
    }
    /// <summary>
    /// Gets computed CSS properties for an element (CSS rules + inline styles).
    /// </summary>
    private Dictionary<string, string> GetComputedProps(DomElement element)
    {
        if (_styleContext.TryGetComputedProps(element, out var cached))
            return cached;

        if (_styleContext.TryGetComputedPropsInProgress(element, out var inProgress))
            return inProgress;

        // Route the whole computed-style pipeline — cascade + inline, custom-property/
        // var() and CSS-wide-keyword resolution, shorthand expansion (incl. inset →
        // top/right/bottom/left), attr() length substitution, relative font-weight,
        // form-control size synthesis, and logical-size aliases — through the canonical
        // engine's sparse projection. The engine reads inline style from the bridge's live
        // InlineStyleRuntimeState map (SetInlineStyleSource in GetSyncedScopedEngine), so it
        // sees JS-set and anchor-resolver-written inline that never reaches the DOM style
        // attribute. `sparseInheritance: true` reproduces the bridge's inheritance model:
        // inherited properties propagate only from explicitly-declared ancestor values, so
        // a nowhere-declared inherited property stays absent — the null-for-undeclared
        // contract the ~90 layout/anchor/serialization/scroll consumers of this map depend on.
        var props = new Dictionary<string, string>(
            GetSyncedScopedEngine(element).GetSparseComputedStyle(element, sparseInheritance: true),
            StringComparer.OrdinalIgnoreCase);
        _styleContext.SetComputedPropsInProgress(element, props);
        try
        {
            // Two reconciliations the engine's sparse projection deliberately does not do:
            // fold the explicit `inherit` keyword to the parent's value (ComputeStyle keeps
            // it raw), and seed the user-agent `display` default (a renderer policy). Both
            // are non-clobbering, so applying them after the projection preserves the prior
            // seed-first ordering (an author `display` still wins).
            ResolveExplicitInheritedValues(props, element);
            var declaresDisplay = props.ContainsKey("display");
            ApplyUserAgentDisplayDefaults(props, element);
            // HTML Rendering: `[popover]:not(:popover-open):not(dialog[open]) { display: none }`, a user-agent
            // rule an author's display still beats. Without it a closed popover was laid out in the flow.
            if (!declaresDisplay && IsClosedPopover(element))
                props["display"] = "none";
            ApplyUserAgentPropertyDefaults(props, element);

            _styleContext.SetComputedProps(element, props);
            return props;
        }
        finally
        {
            _styleContext.RemoveComputedPropsInProgress(element);
        }
    }

    private void ResolveExplicitInheritedValues(Dictionary<string, string> props, DomElement element)
    {
        Dictionary<string, string>? parentProps = null;
        foreach (var key in props.Keys.ToList())
        {
            var value = props[key];
            if (!string.Equals(value?.Trim(), "inherit", StringComparison.OrdinalIgnoreCase))
                continue;

            if (FlatParentOf(element) is { } parent)
            {
                parentProps ??= GetComputedProps(parent);
                var parentValue = InheritedOverflow(parent, parentProps, key) ?? parentProps.GetValueOrDefault(key);
                if (!string.IsNullOrWhiteSpace(parentValue))
                {
                    props[key] = parentValue;
                    continue;
                }
            }

            if (CSS.Dom.CssComputedDefaults.InitialValues.TryGetValue(key, out var initialValue))
                props[key] = initialValue;
            else
                props.Remove(key);
        }
    }

    /// <summary>
    /// What an <c>inherit</c> for <paramref name="property"/> takes from <paramref name="parent"/> if that is one of
    /// the names of <c>overflow</c>, and null for any other property. It is what the parent computes to, of which its
    /// own styles may say nothing: the <c>auto</c> beside its <c>overflow-x: hidden</c>, or that of a dialog.
    /// </summary>
    private string? InheritedOverflow(DomElement parent, Dictionary<string, string> parentProps, string property)
    {
        if (!property.StartsWith("overflow", StringComparison.OrdinalIgnoreCase))
            return null;

        var (x, y) = UsedOverflowOf(parent, parentProps);
        return property.ToLowerInvariant() switch
        {
            "overflow" => OverflowOfBoth(x, y),
            "overflow-x" => x,
            "overflow-y" => y,
            _ => null,
        };
    }

    /// <summary>
    /// Computes the total height of preceding siblings in normal flow.
    /// </summary>
    private double ComputePrecedingSiblingHeights(DomElement element)
    {
        if (ParentEl(element) == null) return 0;

        double totalHeight = 0;
        // Snapshot the sibling list before walking it: ParentEl(element).Children
        // enumerates the live ChildNodes list, so any mutation of it during the
        // walk (e.g. an anchor-driven DOM move on a node sharing this parent, or
        // a lazy offset query that re-enters anchor resolution) throws
        // "Collection was modified" mid-traversal and aborts the registry build
        // for the whole document (WPT issue #1131, signature
        // DomBridge.BuildAnchorRegistry). Same defensive snapshot (SnapshotChildren)
        // idiom as ResolveAnchorCenter and InlineContainingBlocks.
        foreach (var sibling in SnapshotChildren(ParentEl(element)))
        {
            if (sibling == element) break;
            if (IsText(sibling)) continue;

            var sibProps = GetComputedProps(sibling);
            string? sibPos = sibProps.GetValueOrDefault("position");
            if (sibPos == "absolute" || sibPos == "fixed") continue;

            double sibHeight = TryParsePx(sibProps.GetValueOrDefault("height")) ?? 0;
            double sibMT = TryParsePx(sibProps.GetValueOrDefault("margin-top")) ?? 0;
            double sibMB = TryParsePx(sibProps.GetValueOrDefault("margin-bottom")) ?? 0;
            double sibMR = 0;
            ParseMarginShorthand(sibProps, ref sibMT, ref sibMB, ref sibMR);

            totalHeight += sibHeight + sibMT + sibMB;
        }
        return totalHeight;
    }
}

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // @position-try parsing and fallback resolution
    // -----------------------------------------------------------------

    /// <summary>
    /// Parses all <c>@position-try</c> at-rules from <c>&lt;style&gt;</c>
    /// elements, returning a dictionary mapping rule name to its property
    /// declarations.
    /// </summary>
    private Dictionary<string, IReadOnlyDictionary<string, string>> ParsePositionTryRules()
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        CollectPositionTryRulesFromTree(AnchorPassRoot, result);
        return result;
    }

    private void CollectPositionTryRulesFromTree(DomElement el, Dictionary<string, IReadOnlyDictionary<string, string>> result)
    {
        if (string.Equals(el.TagName, "style", StringComparison.OrdinalIgnoreCase))
        {
            // Read the <style> source through the canonical GetStyleElementSourceText accessor
            // (the same source the cascade reads) rather than hand-walking child text nodes, so
            // @position-try rules are collected consistently in the resolve-only and full-render
            // paths. Use the raw source (not the serialized rule model): the CSS rule serializer
            // does not round-trip the @position-try at-rule.
            var raw = GetStyleElementSourceText(el);
            if (!string.IsNullOrEmpty(raw))
            {
                // The @position-try at-rule grammar (comment stripping + rule and
                // declaration parsing) is the canonical Broiler.CSS.PositionTryRule
                // model. Merge each <style>'s rules into the
                // document-wide accumulator (later duplicates win, in document order).
                foreach (var rule in PositionTryRule.Parse(raw))
                    result[rule.Key] = rule.Value;
            }
        }

        foreach (var child in SnapshotChildren(el))
            CollectPositionTryRulesFromTree(child, result);
    }
    /// <summary>
    /// For elements with <c>position-try-fallbacks</c>, checks whether
    /// the base style overflows the containing block and applies the first
    /// non-overflowing fallback from the <c>@position-try</c> rules.
    /// </summary>
    private void ResolvePositionTryFallbacks(DomElement root, Dictionary<string, AnchorInfo> anchorRegistry, Dictionary<string, IReadOnlyDictionary<string, string>> positionTryRules) =>
        ResolvePositionTryFallbacksTree(root, anchorRegistry, positionTryRules);

    private void ResolvePositionTryFallbacksTree(DomElement element, Dictionary<string, AnchorInfo> anchorRegistry, Dictionary<string, IReadOnlyDictionary<string, string>> positionTryRules)
    {
        if (!IsText(element) && !IsComment(element))
        {
            // Collect all CSS + inline properties to find position-try-fallbacks.
            var cssProps = CollectMatchedRuleProperties(element);
            foreach (var kv in BakedInlineStyle(element))
                cssProps[kv.Key] = kv.Value;

            string? fallbacks = cssProps.GetValueOrDefault("position-try-fallbacks") ??
                                cssProps.GetValueOrDefault("position-try");

            if (!string.IsNullOrWhiteSpace(fallbacks) && positionTryRules.Count > 0 && HasBox(ResolveRenderSource(element)))
            {
                ResolveBoxProperties(element, cssProps);
                DropFlowRelativeInsets(cssProps);

                // A box in the anchor()-inset position-try handoff subset had its base left
                // un-baked in ResolveAnchorFunctions (same IsMvpNativeAnchorInsetBox predicate);
                // the engine's post-pass applies the fallback from the PositionTryRules channel,
                // so skip baking and leave the position-try + anchor() CSS intact. Every other
                // position-try box is baked here and has its position-try neutralized inline so
                // the engine's fallback pass skips the already-baked box. The neutralizer is
                // stamped unconditionally.
                if (IsMvpNativeAnchorInsetBox(element, cssProps, anchorRegistry, positionTryRules))
                {
                    // handed off to the engine — the bridge does not touch this box
                }
                else
                {
                    TryApplyFallback(element, cssProps, anchorRegistry, positionTryRules, fallbacks!);
                    BakedInlineStyle(element)["position-try-fallbacks"] = "none";
                    BakedInlineStyle(element)["position-try"] = "normal";
                }
            }
        }

        // Snapshot: TryApplyFallback resolves anchor geometry, which can lazily
        // reflect style into the DOM and mutate a Children collection an enclosing
        // recursion frame is still walking ("Collection was modified", issue #1143).
        foreach (var child in SnapshotChildren(element))
            ResolvePositionTryFallbacksTree(child, anchorRegistry, positionTryRules);
    }

    private void TryApplyFallback(DomElement element, Dictionary<string, string> baseProps, Dictionary<string, AnchorInfo> anchorRegistry,
        Dictionary<string, IReadOnlyDictionary<string, string>> positionTryRules, string fallbackList)
    {
        // Get the containing block dimensions.
        var (cbWidth, cbHeight) = ContainingBlockSizeOf(element);

        // Check if the base style overflows the IMCB. The base insets are already baked
        // to inline px here.
        double baseLeft = TryCalculatePx(BakedInlineStyle(element).GetValueOrDefault("left")) ?? 0;
        double baseTop = TryCalculatePx(BakedInlineStyle(element).GetValueOrDefault("top")) ?? 0;
        double baseRight = TryCalculatePx(BakedInlineStyle(element).GetValueOrDefault("right")) ??
                           TryCalculatePx(baseProps.GetValueOrDefault("right")) ?? 0;
        double baseBottom = TryCalculatePx(BakedInlineStyle(element).GetValueOrDefault("bottom")) ??
                            TryCalculatePx(baseProps.GetValueOrDefault("bottom")) ?? 0;
        double? declaredWidth = TryCalculatePx(BakedInlineStyle(element).GetValueOrDefault("width")) ??
                                TryCalculatePx(baseProps.GetValueOrDefault("width"));
        double? declaredHeight = TryCalculatePx(BakedInlineStyle(element).GetValueOrDefault("height")) ??
                                 TryCalculatePx(baseProps.GetValueOrDefault("height"));

        // One without a length is as large as its content, but between two insets as large as they leave it.
        double Own(bool vertical) => SizeByItself(element) is { } own && !IsStretchedInLayout(element, vertical) ? vertical ? own.Height : own.Width : 0;
        double baseWidth = declaredWidth ?? (HasInset(baseProps, "left") && HasInset(baseProps, "right") ? 0 : Own(vertical: false));
        double baseHeight = declaredHeight ?? (HasInset(baseProps, "top") && HasInset(baseProps, "bottom") ? 0 : Own(vertical: true));

        // Estimate content width for min-content/max-content.
        string? widthVal = baseProps.GetValueOrDefault("width");
        bool hasAutoWidth = widthVal == "min-content" || widthVal == "max-content" ||
                            widthVal == "auto" || widthVal == "fit-content";
        double estimatedWidth = hasAutoWidth && baseWidth == 0 ? EstimateMinContentWidth(element) : 0;
        baseWidth = baseWidth == 0 ? estimatedWidth : baseWidth;

        // An area has been written as insets by now. A fallback starts from what the box declares.
        var defaultAnchor = ResolveAnchorForElement(baseProps.GetValueOrDefault("position-anchor"), element, anchorRegistry);
        var style = GetSyncedScopedEngine(element).GetCascadedStyle(element, includeInlineStyle: true);
        var inArea = AreaOf(style) is { } area && defaultAnchor is not null
            ? FindPlaceInArea(element, defaultAnchor, area, ScrollContainerAround(element, defaultAnchor), style)
            : null;
        double Taken(double size, bool vertical, bool isLength)
        {
            // One that is not known takes no room.
            var (margins, edges) = AroundSize(style, vertical, cbWidth);
            return size == 0 ? 0 : size + margins + (isLength ? edges : 0);
        }

        if (inArea?.Fits ?? !AnchorGeometry.Overflows(
                baseLeft, baseTop, Taken(baseWidth, vertical: false, declaredWidth is not null), Taken(baseHeight, vertical: true, declaredHeight is not null),
                cbWidth, cbHeight, cbWidth - baseLeft - baseRight, cbHeight - baseTop - baseBottom))
        {
            return;
        }

        foreach (var name in PositionTryRule.ParseFallbackList(fallbackList))
        {
            if (!positionTryRules.TryGetValue(name, out var declared))
                continue;

            var anchorName = declared.GetValueOrDefault("position-anchor") ?? baseProps.GetValueOrDefault("position-anchor");
            var anchor = ResolveAnchorForElement(anchorName, element, anchorRegistry);
            var rule = DeclaredByFallback(element, declared, anchorName, anchorRegistry);
            var with = new Dictionary<string, string>(style, StringComparer.OrdinalIgnoreCase);
            foreach (var (property, value) in rule)
                with[property] = value;

            if (AreaOf(with) is { } tried)
            {
                // An anchor() counts from the area then, in which it has no room but by chance.
                if (Sides.Any(side => with.GetValueOrDefault(side)?.Contains("anchor(", StringComparison.OrdinalIgnoreCase) == true) ||
                    anchor is null || FindPlaceInArea(element, anchor, tried, ScrollContainerAround(element, anchor), with, rule) is not { Fits: true } place)
                {
                    continue;
                }

                WriteRestOf(with, rule);
                WriteInArea(element, place, with);
                return;
            }

            if (PlaceOn(vertical: false, declaredWidth, estimatedWidth) is { } across && PlaceOn(vertical: true, declaredHeight, 0) is { } down)
            {
                WriteRestOf(with, rule);
                WriteByInsets(across, "width", "left", "right", "justify-self");
                WriteByInsets(down, "height", "top", "bottom", "align-self");
                BakedInlineStyle(element).Remove("inset");
                NotePlaced(element);
                return;
            }

            PlaceByInsets? PlaceOn(bool vertical, double? declaredLength, double estimated)
            {
                // A size of the fallback goes before that of the box, and what it says of its limits holds for that by its content.
                var (size, available) = vertical ? ("height", cbHeight) : ("width", cbWidth);
                var length = !rule.TryGetValue(size, out var given) ? declaredLength
                    : TryEvaluateCssLengthWithViewport(given, element, forLineHeight: false, available, out var evaluated) ? evaluated : (double?)null;
                double Content() => Own(vertical) is > 0 and var own
                    ? WithinLimits(element, rule.GetValueOrDefault, size, own, AroundSize(with, vertical, cbWidth).Edges, available) ?? own
                    : estimated;
                return FindPlaceByInsets(element, with, vertical, anchor, anchorName, anchorRegistry, length, Content, (cbWidth, cbHeight));
            }
        }

        // What else a fallback declares, and the size of the box where its area had given it another.
        void WriteRestOf(IReadOnlyDictionary<string, string> with, IReadOnlyDictionary<string, string> rule)
        {
            foreach (var (size, inBase) in new[] { ("width", inArea?.Width), ("height", inArea?.Height) })
            {
                if (inBase is not null || rule.ContainsKey(size))
                    BakedInlineStyle(element)[size] = with.GetValueOrDefault(size) ?? "auto";
                foreach (var limit in new[] { "max-" + size, "min-" + size }.Where(rule.ContainsKey))
                    BakedInlineStyle(element)[limit] = rule[limit];
                if (rule.ContainsKey(size) || rule.ContainsKey("max-" + size) || rule.ContainsKey("min-" + size))
                    _placing?.Resized.Add(ResolveRenderSource(element));
            }

            if (!BoxEdgeProperties.Take(4).Any(rule.ContainsKey))
                return;

            BakedInlineStyle(element).Remove("margin");
            foreach (var margin in BoxEdgeProperties.Take(4))
                BakedInlineStyle(element)[margin] = with.GetValueOrDefault(margin) ?? "0px";
        }

        // The other side is free, whatever the rules have for it.
        void WriteByInsets(PlaceByInsets place, string size, string start, string end, string alignment)
        {
            Write(start, place.FromEnd is null ? place.At : null);
            Write(end, place.FromEnd);
            if (place.Length is { } length)
            {
                Write(size, length);
                _placing?.Resized.Add(ResolveRenderSource(element));
            }

            // The renderer centers a box on its anchor by itself, wherever its insets have it.
            if (place.IsCentered)
                BakedInlineStyle(element)[alignment] = "auto";
        }

        void Write(string property, double? pixels) =>
            BakedInlineStyle(element)[property] = pixels is { } value ? $"{value.ToString(CultureInfo.InvariantCulture)}px" : "auto";
    }

    /// <summary>The <c>position-area</c> of a box with <paramref name="style"/>, or null when it has none.</summary>
    private static string? AreaOf(IReadOnlyDictionary<string, string> style) =>
        style.GetValueOrDefault("position-area")?.Trim() is { Length: > 0 } area && !area.Equals("none", StringComparison.OrdinalIgnoreCase) ? area : null;

    /// <summary>
    /// What a <c>@position-try</c> rule declares for <paramref name="box"/>, by the longhand names and with its lengths in
    /// pixels. An <c>anchor()</c> and a percentage are left, as they count from where the box goes.
    /// </summary>
    private Dictionary<string, string> DeclaredByFallback(
        DomElement box, IReadOnlyDictionary<string, string> rule, string? positionAnchor, Dictionary<string, AnchorInfo> anchorRegistry)
    {
        var declared = new Dictionary<string, string>(rule, StringComparer.OrdinalIgnoreCase);
        ExpandCssShorthands(declared);
        foreach (var alignment in new[] { "align-self", "justify-self" })
        {
            if (AlignmentOf(declared, alignment) is { } aligned)
                declared[alignment] = aligned;
        }

        foreach (var (property, value) in declared.ToArray())
        {
            var text = ResolveAnchorSizes(value, box, positionAnchor, anchorRegistry);
            declared[property] = !HasPercent(text) && TryEvaluateCssLengthWithViewport(text, box, forLineHeight: false, percentageBasis: null, out var pixels)
                ? $"{pixels.ToString(CultureInfo.InvariantCulture)}px"
                : text;
        }

        return declared;
    }

    /// <summary>
    /// How much a box with <paramref name="style"/> has around it on an axis: its margins, and the paddings and borders that
    /// a length for its size does not include.
    /// </summary>
    private static (double Margins, double Edges) AroundSize(IReadOnlyDictionary<string, string> style, bool vertical, double basis)
    {
        var (start, end) = vertical ? ("top", "bottom") : ("left", "right");
        double Length(string property) => ResolvePctOrPx(style.GetValueOrDefault(property), basis);
        double Edge(string side) => CssBorderWidth.Resolve(style, $"border-{side}-width", "border") + Length("padding-" + side);

        var isBorderBox = "border-box".Equals(style.GetValueOrDefault("box-sizing")?.Trim(), StringComparison.OrdinalIgnoreCase);
        return (Length("margin-" + start) + Length("margin-" + end), isBorderBox ? 0 : Edge(start) + Edge(end));
    }

    /// <summary>
    /// <paramref name="size"/>, that of the border box of <paramref name="box"/>, within what is <paramref name="declared"/>
    /// as its <c>max-</c> and <c>min-</c>, or null when one of them cannot be told.
    /// </summary>
    private double? WithinLimits(DomElement box, Func<string, string?> declared, string property, double size, double edges, double available)
    {
        foreach (var limit in new[] { "max-", "min-" })
        {
            if (declared(limit + property)?.Trim() is not { } text || text is "" or "none" or "auto")
                continue;
            if (!TryEvaluateCssLengthWithViewport(text, box, forLineHeight: false, available, out var length))
                return null;
            size = limit == "max-" ? Math.Min(size, length + edges) : Math.Max(size, length + edges);
        }

        return size;
    }

    /// <summary>Where a box goes on one axis by its insets, in its own pixels.</summary>
    /// <param name="At">The inset that has it there at its start.</param>
    /// <param name="FromEnd">The inset of its end, when it is there however large its content is, or null.</param>
    /// <param name="Length">The length that it gets between two insets, or null when it has one of its own.</param>
    /// <param name="IsCentered">Whether it is centered on its anchor.</param>
    private readonly record struct PlaceByInsets(double At, double? FromEnd, double? Length, bool IsCentered);

    /// <summary>Finds where <paramref name="element"/> goes on one axis by its insets, or null when there is no room for it.</summary>
    /// <param name="element">The box.</param>
    /// <param name="style">What it is with a fallback, by the longhand names.</param>
    /// <param name="vertical">The axis.</param>
    /// <param name="anchor">Its anchor.</param>
    /// <param name="anchorName">The name of that, which an <c>anchor()</c> without one is of.</param>
    /// <param name="anchorRegistry">The anchors of the page.</param>
    /// <param name="length">The length that it has, or null for one that goes by its content.</param>
    /// <param name="content">How long it is by its content.</param>
    /// <param name="container">The size of what contains it.</param>
    private PlaceByInsets? FindPlaceByInsets(
        DomElement element, IReadOnlyDictionary<string, string> style, bool vertical, AnchorInfo? anchor, string? anchorName,
        Dictionary<string, AnchorInfo> anchorRegistry, double? length, Func<double> content, (double Width, double Height) container)
    {
        var (size, start, end, alignment) = vertical ? ("height", "top", "bottom", "align-self") : ("width", "left", "right", "justify-self");
        var available = vertical ? container.Height : container.Width;
        if (!TryInset(start, out var from) || !TryInset(end, out var to))
            return null;

        var room = available - (from ?? 0) - (to ?? 0);
        var (margins, edges) = AroundSize(style, vertical, container.Width);
        var aligned = AlignmentOf(style, alignment);
        var isBetween = from is not null && to is not null;
        if (length is null && isBetween && aligned is null or "auto" or "normal" or "stretch" && IsAutoSize(element, style, size))
            return room >= margins ? new PlaceByInsets(from!.Value, FromEnd: null, Math.Max(0, room - margins - edges), IsCentered: false) : null;

        var taken = margins + (length + edges ?? content());
        if (taken >= room + 0.5 || from < 0 || to < 0)
            return null;

        var (atStart, atEnd) = (from ?? 0, available - (to ?? 0) - taken);
        double? onAnchor = null;
        if (aligned == "anchor-center" && anchor is not null)
        {
            var seen = AnchorSeenFrom(element, anchor, defaultAnchor: anchor);
            onAnchor = (vertical ? seen.Top + seen.Bottom - taken : seen.Left + seen.Right - taken) / 2;
        }

        if (onAnchor is null && from is null && to is not null)
            return new PlaceByInsets(atEnd, length is null ? to : null, Length: null, IsCentered: false);

        // An alignment counts between two insets, and that to the anchor in any case.
        var at = onAnchor is not null || isBetween ? AlignedInArea(style, alignment, start, end, atStart, atStart, atEnd, onAnchor) : atStart;
        return new PlaceByInsets(at, FromEnd: null, Length: null, IsCentered: onAnchor is not null);

        // One that is not known has the box nowhere.
        bool TryInset(string side, out double? inset)
        {
            inset = null;
            if (style.GetValueOrDefault(side) is not { } declared || IsAutoInset(declared))
                return true;

            var text = AnchorFunction.Rewrite(declared, reference => ResolveAnchorEdge(reference, AnchorNamed, side, container.Width, container.Height, anchorName));
            if (!TryEvaluateCssLengthWithViewport(text, element, forLineHeight: false, available, out var pixels))
                return false;
            inset = pixels;
            return true;
        }

        AnchorInfo? AnchorNamed(string name) =>
            ResolveAnchorForElement(name, element, anchorRegistry) is { } named ? AnchorSeenFrom(element, named, defaultAnchor: anchor) : null;
    }

    /// <summary>
    /// Estimates the min-content width of an element by examining its
    /// children's explicit widths. This is a heuristic for elements
    /// with <c>width: min-content</c>.
    /// </summary>
    private double EstimateMinContentWidth(DomElement element)
    {
        double maxWidth = 0;
        foreach (var child in SnapshotChildren(element))
        {
            if (IsText(child)) continue;
            var childProps = CollectMatchedRuleProperties(child);
            foreach (var kv in BakedInlineStyle(child))
                childProps[kv.Key] = kv.Value;

            double childWidth = TryParsePx(childProps.GetValueOrDefault("width")) ?? 0;
            if (childWidth > maxWidth)
                maxWidth = childWidth;
        }
        return maxWidth;
    }
}
