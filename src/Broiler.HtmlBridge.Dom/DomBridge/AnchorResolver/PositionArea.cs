using System.Globalization;
using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.Layout;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // position-area resolution
    // -----------------------------------------------------------------

    /// <summary>
    /// Resolves <c>position-area</c> values on elements that have
    /// <c>position-anchor</c>.  Computes the 3×3 grid from the anchor
    /// element's position and the containing block, then selects the
    /// region specified by position-area and sets explicit inline styles.
    /// </summary>
    private void ResolvePositionAreaValues(DomElement element, Dictionary<string, AnchorInfo> anchorRegistry,
        HashSet<DomElement> scrollContainersNeedingRelative,
        List<(DomElement element, DomElement oldParent, DomElement newParent)> deferredDomMoves)
    {
        if (!IsText(element))
        {
            var cssProps = CollectMatchedRuleProperties(element);
            foreach (var kv in BakedInlineStyle(element))
                cssProps[kv.Key] = kv.Value;

            string? positionArea = cssProps.GetValueOrDefault("position-area");
            string? positionAnchor = cssProps.GetValueOrDefault("position-anchor");

            if (!string.IsNullOrWhiteSpace(positionArea) &&
                positionArea != "none" &&
                !string.IsNullOrWhiteSpace(positionAnchor) &&
                HasBox(ResolveRenderSource(element)) &&
                ResolveAnchorForElement(positionAnchor, element, anchorRegistry) is { } anchor)
            {
                // Find the anchor element to determine its scroll container.
                var anchorEl = anchor.SourceElement;
                var rawScrollContainer = anchorEl != null
                    ? FindNearestScrollContainer(anchorEl)
                    : null;

                // Only use the scroll container as the CB when the
                // positioned element is actually inside that scroll
                // container.  When the element is outside (e.g. the
                // anchor is in a scrollable sibling), the grid must
                // be computed against the element's own CB. A fixed
                // box is never laid out in it, wherever it is in the page.
                // Only on a page that is drawn once is it made the CB
                // of a box that something further out contains.
                var scrollContainer = rawScrollContainer != null &&
                    element.IsDescendantOf(rawScrollContainer) &&
                    !IsLaidOutAsFixed(element) &&
                    (_anchorPassAppliedToLiveTree || ReferenceEquals(rawScrollContainer, FindContainingBlockElement(element)))
                        ? rawScrollContainer
                        : null;

                // Compute the grid cell using the anchor's scroll container
                // (or the element's own CB) as the containing block.
                //
                // For the MVP subset, skip pre-baking entirely (rect stays null) so the box's
                // position-area/position-anchor CSS survives to the render and the Broiler.Layout
                // engine's placement post-pass positions it natively. The MVP-skip is
                // unconditional but for a scroll that the engine does not know of; only
                // that and the not-yet-native residue is baked below.
                var rect =
                    IsMvpNativeAnchorBox(element, positionAnchor, cssProps) && !IsScrolledPastFixedBox(anchor, element)
                        ? null
                        : ComputePositionAreaRect(
                            element, anchor, positionArea, scrollContainer);

                // A native (un-baked) box whose containing block is the anchor's scroll
                // container still needs that scroll container to establish the CB the
                // engine resolves — the baked path adds position:relative below (inside
                // the rect!=null block); do the same here so the native CB frame matches.
                if (rect == null && scrollContainer != null)
                    scrollContainersNeedingRelative.Add(scrollContainer);

                if (rect != null)
                {
                    // Preserve position:fixed when the element already has it;
                    // otherwise default to position:absolute.
                    if (!cssProps.TryGetValue("position", out var origPos) ||
                        !origPos.Equals("fixed", StringComparison.OrdinalIgnoreCase))
                    {
                        BakedInlineStyle(element)["position"] = "absolute";
                    }
                    else
                    {
                        BakedInlineStyle(element)["position"] = "fixed";
                    }

                    double cellW = rect.Value.Width;
                    double cellH = rect.Value.Height;

                    // Percentage margins and padding resolve against the *inline
                    // size* of the containing block (CSS Writing Modes §7.4 / CSS
                    // Box Model §3): the cell's width when the containing block is a
                    // horizontal writing mode, its height when it is vertical. Insets
                    // keep resolving against their own physical axis (top/bottom →
                    // height, left/right → width) below — only margin/padding follow
                    // the inline axis. The relevant writing mode is the containing
                    // block's (the position-area cell inherits it), not the anchored
                    // box's — WPT position-area-percents-001's `.vertical` cases key
                    // off the container's writing-mode, not the box's.
                    double marginPadBasis = cellW;
                    {
                        var cbForBasis = FindContainingBlockElement(element);
                        if (cbForBasis != null && CssWritingMode.IsVertical(
                                GetComputedProps(cbForBasis).GetValueOrDefault("writing-mode")))
                            marginPadBasis = cellH;
                    }

                    // The box as it is declared, by the longhand names and with its style attribute.
                    var style = GetSyncedScopedEngine(element).GetCascadedStyle(element, includeInlineStyle: true);
                    double Length(string property, double basis) =>
                        ResolvePctOrPx(style.GetValueOrDefault(property), basis);

                    var margins = new PositionAreaEdges(
                        Length("margin-top", marginPadBasis), Length("margin-right", marginPadBasis),
                        Length("margin-bottom", marginPadBasis), Length("margin-left", marginPadBasis));
                    var paddings = new PositionAreaEdges(
                        Length("padding-top", marginPadBasis), Length("padding-right", marginPadBasis),
                        Length("padding-bottom", marginPadBasis), Length("padding-left", marginPadBasis));

                    // The insets make the area smaller, or larger. Their percentages are of it.
                    double insetTop = Length("top", cellH), insetRight = Length("right", cellW);
                    double insetBottom = Length("bottom", cellH), insetLeft = Length("left", cellW);
                    var area = rect.Value with
                    {
                        Left = rect.Value.Left + insetLeft,
                        Top = rect.Value.Top + insetTop,
                        Width = Math.Max(0, cellW - insetLeft - insetRight),
                        Height = Math.Max(0, cellH - insetTop - insetBottom),
                    };

                    // How large the box is there, with its margins, and what is written of that.
                    bool isBorderBox = "border-box".Equals(
                        style.GetValueOrDefault("box-sizing")?.Trim(), StringComparison.OrdinalIgnoreCase);
                    double Edge(string side) => CssBorderWidth.Resolve(style, $"border-{side}-width", "border");
                    var (writtenW, takenW) = SizeInArea(
                        style.GetValueOrDefault("width"), IsStretchedOverArea(element, style, "width", "justify-self"),
                        () => SizeByItself(element)?.Width, cellW, area.Width, margins.Left + margins.Right,
                        isBorderBox ? 0 : Edge("left") + Edge("right") + paddings.Left + paddings.Right);
                    var (writtenH, takenH) = SizeInArea(
                        style.GetValueOrDefault("height"), IsStretchedOverArea(element, style, "height", "align-self"),
                        () => SizeByItself(element)?.Height, cellH, area.Height, margins.Top + margins.Bottom,
                        isBorderBox ? 0 : Edge("top") + Edge("bottom") + paddings.Top + paddings.Bottom);

                    // Where it goes: next to the anchor by the canonical Broiler.Layout model, unless it says itself.
                    var box = PositionAreaGrid.ResolveElementBox(
                        area, 0, 0, 0, 0,
                        takenW, percentWidth: null, takenH, percentHeight: null,
                        PositionAreaValue.Parse(positionArea),
                        autoWidthIsContent: true, autoHeightIsContent: true);
                    var seen = scrollContainer == null ? AnchorSeenFrom(element, anchor, defaultAnchor: anchor) : null;
                    double finalLeft = AlignedInArea(style, "justify-self", "left", "right", box.Left,
                        area.Left, area.Left + area.Width - takenW, (seen?.Left + seen?.Right - takenW) / 2);
                    double finalTop = AlignedInArea(style, "align-self", "top", "bottom", box.Top,
                        area.Top, area.Top + area.Height - takenH, (seen?.Top + seen?.Bottom - takenH) / 2);

                    // The renderer centers a box without an area on its anchor.
                    foreach (var alignment in new[] { "justify-self", "align-self" })
                    {
                        if (AlignmentOf(style, alignment) == "anchor-center")
                            BakedInlineStyle(element)[alignment] = "auto";
                    }

                    // Broiler's renderer cannot place absolutely positioned
                    // children inside inline elements (e.g. <span> with
                    // position:relative).  When the containing block is an
                    // inline element, promote the coordinates to the nearest
                    // block-level ancestor and ensure it has position:relative.
                    if (scrollContainer == null)
                    {
                        var inlineCB = FindContainingBlockElement(element);
                        if (inlineCB != null && IsInlineContainingBlock(inlineCB))
                        {
                            var (inlineOffX, inlineOffY, blockAncestor) =
                                ComputeInlineCBOffset(inlineCB);
                            finalLeft += inlineOffX;
                            finalTop += inlineOffY;

                            // Ensure the block ancestor has position:relative
                            // so the renderer can place the abs-pos element.
                            if (blockAncestor != null)
                            {
                                var blockProps = GetComputedProps(blockAncestor);
                                string? blockPos = blockProps.GetValueOrDefault("position");
                                if (blockPos == null || blockPos == "static")
                                    BakedInlineStyle(blockAncestor)["position"] = "relative";
                            }

                            // Defer the move to avoid collection modification
                            // during tree traversal.
                            if (blockAncestor != null && ParentEl(element) != blockAncestor
                                && ParentEl(element) != null)
                            {
                                deferredDomMoves.Add((element, ParentEl(element), blockAncestor));
                            }
                        }
                    }

                    void Write(string property, double pixels) =>
                        BakedInlineStyle(element)[property] = $"{pixels.ToString(CultureInfo.InvariantCulture)}px";

                    // The renderer would take a percentage of the containing block instead of the area.
                    if (BoxEdgeProperties.Any(property => HasPercent(style.GetValueOrDefault(property))))
                    {
                        Write("margin-top", margins.Top);
                        Write("margin-right", margins.Right);
                        Write("margin-bottom", margins.Bottom);
                        Write("margin-left", margins.Left);
                        Write("padding-top", paddings.Top);
                        Write("padding-right", paddings.Right);
                        Write("padding-bottom", paddings.Bottom);
                        Write("padding-left", paddings.Left);
                        BakedInlineStyle(element).Remove("margin");
                        BakedInlineStyle(element).Remove("padding");
                    }

                    BakedInlineStyle(element).Remove("inset");
                    Write("left", finalLeft);
                    Write("top", finalTop);
                    if (writtenW is { } width)
                        Write("width", width);
                    else
                        BakedInlineStyle(element)["right"] = "auto";
                    if (writtenH is { } height)
                        Write("height", height);
                    else
                        BakedInlineStyle(element)["bottom"] = "auto";

                    // Record the scroll container for deferred position:relative.
                    if (scrollContainer != null)
                        scrollContainersNeedingRelative.Add(scrollContainer);

                    // Store resolved offsets for JS offset property queries.
                    // Use border-box dimensions (matching offsetWidth/offsetHeight).
                    SetPositionAreaResolution(element, finalLeft + margins.Left, finalTop + margins.Top,
                        Math.Max(0, takenW - margins.Left - margins.Right), Math.Max(0, takenH - margins.Top - margins.Bottom));

                    // Non-MVP box: this box was just baked into explicit inline pixel values, so
                    // neutralize position-area on it (inline wins the cascade) to stop the engine's
                    // placement post-pass from repositioning an already-placed box.
                    BakedInlineStyle(element)["position-area"] = "none";
                    NotePlaced(element);
                }
            }
        }

        // Snapshot before the recursive descent: element.Children enumerates the
        // live ChildNodes list, and resolving a child can re-enter anchor
        // resolution through a lazy offset/box query (ComputeElementBox) or
        // surface a DOM move on a node sharing
        // this parent, mutating the list mid-walk and throwing "Collection was
        // modified" — which aborts position-area resolution for the whole
        // document (WPT issue #1147, signature
        // DomBridge.ResolvePositionAreaValues). Same defensive snapshot idiom
        // (SnapshotChildren) as BuildAnchorRegistry / ResolveAnchorCenter /
        // InlineContainingBlocks.
        foreach (var child in SnapshotChildren(element))
            ResolvePositionAreaValues(child, anchorRegistry, scrollContainersNeedingRelative,
                deferredDomMoves);
    }

    private static readonly string[] BoxEdgeProperties =
    [
        "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding-top", "padding-right", "padding-bottom", "padding-left",
    ];

    /// <summary>
    /// The size on one axis of a box in its area: what is written out, and how much it takes up with its margins.
    /// Null is written for a box that keeps the size that it is laid out with: one with a length, or as large as its
    /// content. The area decides only about a percentage and about a stretched box.
    /// </summary>
    /// <param name="declared">The declared size.</param>
    /// <param name="isStretched">Whether the box is stretched over the area.</param>
    /// <param name="laidOut">The size of its border box in the layout, when there is one to ask.</param>
    /// <param name="cell">The size of the area.</param>
    /// <param name="free">What the insets leave of that.</param>
    /// <param name="margins">The margins on both sides.</param>
    /// <param name="edges">The borders and paddings on both sides that a size does not include.</param>
    private static (double? Written, double Taken) SizeInArea(
        string? declared, bool isStretched, Func<double?> laidOut, double cell, double free, double margins, double edges)
    {
        if (TryParsePercent(declared) is { } percent)
            return (cell * percent / 100, cell * percent / 100 + edges + margins);

        if (!isStretched && laidOut() is { } own)
            return (null, own + margins);

        return TryParsePx(declared) is { } length
            ? (length, length + edges + margins)
            : (Math.Max(0, free - margins - edges), free);
    }

    /// <summary>
    /// Whether <paramref name="box"/> is stretched over its area on an axis, which only an <c>auto</c> size is. That
    /// of a dialog and of a popover is <c>fit-content</c> in the user agent's sheet (Chromium, measured).
    /// </summary>
    private static bool IsStretchedOverArea(
        DomElement box, IReadOnlyDictionary<string, string> style, string size, string alignment)
    {
        var isAuto = style.GetValueOrDefault(size)?.Trim() is { } declared
            ? declared.Equals("auto", StringComparison.OrdinalIgnoreCase)
            : !HasAttr(box, "popover") && !box.TagName.Equals("dialog", StringComparison.OrdinalIgnoreCase);

        return isAuto && AlignmentOf(style, alignment) == "stretch";
    }

    /// <summary>What a box says by itself of how it is aligned on an axis, by <c>align-self</c> or <c>justify-self</c>, or null.</summary>
    private static string? AlignmentOf(IReadOnlyDictionary<string, string> style, string alignment)
    {
        // The style engine leaves place-self in one: align-self, then justify-self where that is another.
        var both = style.GetValueOrDefault("place-self")?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var aligned = style.GetValueOrDefault(alignment)?.Trim() ??
            (alignment == "align-self" ? both?.FirstOrDefault() : both?.LastOrDefault());
        return aligned?.ToLowerInvariant();
    }

    /// <summary>
    /// Where a box is in its area on an axis: where its own alignment has it, which for a box with a size of its own is
    /// the start when that is <c>stretch</c>; else at the side that alone has an inset; else next to its anchor
    /// (Chromium, measured).
    /// </summary>
    /// <param name="nextToAnchor">Where it is next to the anchor.</param>
    /// <param name="atStart">Where it is at the start of the area.</param>
    /// <param name="atEnd">Where it is at the end of the area.</param>
    /// <param name="onAnchor">Where it is centered on the anchor, which it is as far as it stays in the area.</param>
    private static double AlignedInArea(IReadOnlyDictionary<string, string> style, string alignment, string start, string end,
        double nextToAnchor, double atStart, double atEnd, double? onAnchor) =>
        AlignmentOf(style, alignment) switch
        {
            "start" or "self-start" or "flex-start" or "stretch" => atStart,
            "end" or "self-end" or "flex-end" => atEnd,
            "center" => (atStart + atEnd) / 2,
            "anchor-center" => Math.Max(atStart, Math.Min(onAnchor ?? nextToAnchor, atEnd)),
            _ => (IsAutoInset(style.GetValueOrDefault(start)), IsAutoInset(style.GetValueOrDefault(end))) switch
            {
                (false, true) => atStart,
                (true, false) => atEnd,
                _ => nextToAnchor,
            },
        };

    /// <summary>
    /// Whether <paramref name="anchor"/> is scrolled away from where the layout engine has it, and
    /// <paramref name="box"/>, a fixed box, is not. The page's scroll position is the host's, and the engine knows
    /// nothing of it: a menu that opens on a scrolled page would be as far from its button as the page is scrolled.
    /// </summary>
    private bool IsScrolledPastFixedBox(AnchorInfo anchor, DomElement box) =>
        IsLaidOutAsFixed(box) && anchor.SourceElement is { } source && ScrolledAway(source, box) != default;

    /// <summary>
    /// Decides whether a <c>position-area</c> box belongs to the native-placement MVP
    /// subset — the boxes the Broiler.Layout engine's placement post-pass
    /// currently reproduces exactly, so the bridge can hand them off instead of
    /// pre-baking. Requires: an explicit dashed-ident <c>position-anchor</c> that names a
    /// registered anchor, and no <c>position-try</c> or <c>anchor()</c>/<c>anchor-size()</c>
    /// on the element (those entangled features stay on the bridge path until later
    /// expansions). Both block and inline containing blocks (relative or abspos/fixed) are
    /// in the subset — the engine places against the real inline-box geometry the bridge
    /// estimator could not. An intervening scroll container (the anchor's scroll container
    /// is the box's containing block) is also in the subset: the bridge's
    /// <c>ApplyScrollSimulation</c> hands the scroll offset to the engine before render,
    /// so the engine reads the already-scrolled anchor geometry. And the box goes right next
    /// to its anchor (<see cref="IsNextToAnchor"/>).
    /// </summary>
    private bool IsMvpNativeAnchorBox(
        DomElement element, string positionAnchor, Dictionary<string, string> cssProps)
    {

        // An intervening scroll container (the anchor's scroll container is this box's
        // containing block) is IN the MVP subset. The bridge's ApplyScrollSimulation
        // pre-pass hands the scroll container's offset to the engine (data-broiler-scroll-*)
        // before the final render, so the engine's box tree already carries the scrolled
        // anchor geometry; the native post-pass reads the shifted anchor border box and
        // places the target against it. The scroll container is still registered as the
        // box's containing block by the caller (scrollContainersNeedingRelative) in native
        // mode too, so the CB frame the engine resolves is identical to the baked path —
        // verified baked-vs-native pixel-identical by ScrollContainerAnchorParityTests (with
        // and without a scroll offset, positioned and static scroll containers).

        // An explicit, named anchor — a dashed-ident like `--a`, not the default `auto`.
        var anchorName = positionAnchor.Trim();
        if (!anchorName.StartsWith("--", StringComparison.Ordinal))
            return false;

        // The anchor-name must be registered. Shared names are allowed: the engine's
        // AnchorRegistry keeps every candidate and binds a query to the one in its own
        // containing-block scope (matching the bridge's ResolveAnchorForElement), so a
        // duplicate name does not force the bridge path.
        if (!_anchorsByName.ContainsKey(anchorName))
            return false;

        // An inline containing block — whether relatively or absolutely/fixed positioned —
        // is IN the MVP subset: the engine's abspos layout places a box inside an inline
        // element against the real inline-box bounding box (CssBox.GetInlineBoundingBox,
        // CSS2.1 §10.1), which the bridge's estimator could not. The box stays inside the
        // inline CB (PromoteAbsPosFromInlineCBs skips the whole inline CB in native mode —
        // see InlineCbHasNativeAnchorBox) so the engine lays out the intact anchor + target
        // subtree.
        //
        // The engine does not blockify an abspos inline element (the cascade's CSS2.1 §9.7
        // adjustment fires only for float — see DomParser.CascadeApplyStyles), so it treats
        // an abspos <span> containing block as inline and reads its inline bounding box. For
        // an out-of-flow inline whose content is a simple run that equals the block
        // shrink-to-fit extent (the css-anchor-position abs-inline-container case), that is
        // the correct containing-block rect, so the anchored boxes place identically to a
        // relative inline CB. No bridge/engine disagreement remains; both inline-CB cases go
        // native.

        // position-try and anchor()/anchor-size() are out of the MVP subset.
        if (cssProps.ContainsKey("position-try-fallbacks") || cssProps.ContainsKey("position-try"))
            return false;
        foreach (var value in cssProps.Values)
        {
            if (value.Contains("anchor(", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return IsNextToAnchor(element);
    }

    /// <summary>
    /// Whether <paramref name="box"/> goes right next to its anchor in its area, which is where the layout engine puts
    /// every box: without the gap that a margin leaves, and not to the side that has an inset, or where the box is
    /// aligned to by itself.
    /// </summary>
    private bool IsNextToAnchor(DomElement box)
    {
        var style = GetSyncedScopedEngine(box).GetCascadedStyle(box, includeInlineStyle: true);

        // One without content that has a percentage there the engine places by all of that.
        if (!ChildElements(box).Any() && string.IsNullOrWhiteSpace(box.TextContent) &&
            BoxEdgeProperties.Concat(Sides).Any(property => HasPercent(style.GetValueOrDefault(property))))
        {
            return true;
        }

        // An inset of 0 is one, unless the other side has one as well.
        bool IsFree(string start, string end) => IsAutoInset(style.GetValueOrDefault(start)) == IsAutoInset(style.GetValueOrDefault(end));
        return BoxEdgeProperties.Take(4).Concat(Sides).All(property => ResolvePctOrPx(style.GetValueOrDefault(property), 1) == 0) &&
            IsFree("left", "right") && IsFree("top", "bottom") &&
            AlignmentOf(style, "justify-self") is null or "auto" or "normal" && AlignmentOf(style, "align-self") is null or "auto" or "normal";
    }

    private static readonly string[] Sides = ["top", "right", "bottom", "left"];

    /// <summary>
    /// Whether native mode would hand this element's <c>position-area</c> off to the
    /// engine's placement post-pass instead of pre-baking it — i.e. it satisfies
    /// <see cref="IsMvpNativeAnchorBox"/> under the same computed-property and anchor
    /// resolution <see cref="ResolvePositionAreaValues"/> uses. Used by
    /// the inline-CB promotion pass to leave such a box (and its inline containing block's
    /// subtree) intact for the engine rather than DOM-moving it out. Returns
    /// <c>false</c> when the element has no resolvable <c>position-area</c>/anchor.
    /// </summary>
    private bool IsNativeMvpPositionAreaBox(DomElement element)
    {
        if (IsText(element))
            return false;

        var cssProps = CollectMatchedRuleProperties(element);
        foreach (var kv in BakedInlineStyle(element))
            cssProps[kv.Key] = kv.Value;

        string? positionArea = cssProps.GetValueOrDefault("position-area");
        string? positionAnchor = cssProps.GetValueOrDefault("position-anchor");
        if (string.IsNullOrWhiteSpace(positionArea) || positionArea == "none" ||
            string.IsNullOrWhiteSpace(positionAnchor))
            return false;

        // The registration check lives in IsMvpNativeAnchorBox (via _anchorsByName, which is
        // populated alongside the full anchor registry), so an unregistered anchor already
        // yields false there — no separate anchor lookup needed here.
        return IsMvpNativeAnchorBox(element, positionAnchor, cssProps);
    }

    /// <summary>
    /// Computes the grid cell for a given <c>position-area</c> value using
    /// the 3×3 grid defined by the anchor element and containing block.
    /// When <paramref name="scrollContainer"/> is provided, the grid is
    /// computed relative to that container (the anchor's scroll container)
    /// rather than the target element's normal containing block.
    /// </summary>
    private PositionAreaCell? ComputePositionAreaRect(DomElement element, AnchorInfo anchor, string positionArea,
        DomElement? scrollContainer = null)
    {
        double cbWidth, cbHeight;
        double anchorLeft, anchorRight, anchorTop, anchorBottom;

        if (scrollContainer != null)
        {
            // Use the scroll container's own dimensions as the CB.
            var scProps = GetComputedProps(scrollContainer);
            cbWidth = TryParsePx(scProps.GetValueOrDefault("width")) ?? _viewportWidth;
            cbHeight = TryParsePx(scProps.GetValueOrDefault("height")) ?? _viewportHeight;

            // For the position-area grid, use the scroll content dimensions
            // (the actual scrollable area) rather than the scroll port dimensions.
            // The scroll container is the CB for the target — either it already
            // establishes a CB, or ResolvePositionAreaValues will apply
            // position:relative to it via scrollContainersNeedingRelative — so
            // keying the grid off the scrollable extent is what the target sees.
            // Otherwise a target with position-area at the anchor's own edge
            // (e.g. "bottom" on an anchor at the scrollport bottom) collapses to
            // a zero-height cell — the "bottom" row spans gridBottom..anchorBottom
            // which are both the scrollport bottom (WPT #1177,
            // position-visibility-remove-anchors-visible).
            double scrollContentWidth = FindScrollContentWidth(scrollContainer, cbWidth);
            double scrollContentHeight = FindScrollContentHeight(scrollContainer, cbHeight);

            // Compute anchor position relative to the scroll container.
            var anchorRelPos = ComputeAnchorRelativeToContainer(anchor, scrollContainer);
            var pixel = PixelOf(element);
            anchorLeft = anchorRelPos.Left / pixel;
            anchorRight = (anchorRelPos.Left + anchor.Width) / pixel;
            anchorTop = anchorRelPos.Top / pixel;
            anchorBottom = (anchorRelPos.Top + anchor.Height) / pixel;

            // Use scroll content dimensions for the grid edges.
            cbWidth = scrollContentWidth;
            cbHeight = scrollContentHeight;
        }
        else
        {
            // The insets that the box gets count from its containing block, and so does the grid.
            (cbWidth, cbHeight) = ContainingBlockSizeOf(element);
            var seen = AnchorSeenFrom(element, anchor, defaultAnchor: anchor);
            anchorLeft = seen.Left;
            anchorRight = seen.Right;
            anchorTop = seen.Top;
            anchorBottom = seen.Bottom;
        }

        // The 3×3 grid geometry (edges from the CB∪anchor union, cell selection per
        // block/inline span) is the canonical Broiler.Layout.PositionAreaGrid model.
        // This method keeps the DOM-dependent resolution of the CB frame and the
        // anchor's edges above; the neutral grid math is delegated.
        return PositionAreaGrid.ComputeCell(
            0, 0, cbWidth, cbHeight,
            anchorLeft, anchorTop, anchorRight, anchorBottom,
            PositionAreaValue.Parse(positionArea));
    }

    // Scroll-container geometry helpers (FindScrollContentWidth/Height, ComputeAnchorRelativeToContainer,
    // FindNearestScrollContainer) and the resolution cache JS offset queries read live in
    // ScrollPositioning.cs.
}
