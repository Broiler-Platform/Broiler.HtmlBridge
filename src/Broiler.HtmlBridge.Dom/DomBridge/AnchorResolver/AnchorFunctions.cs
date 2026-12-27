using System.Globalization;
using System.Linq;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.Layout;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // anchor() resolution
    // -----------------------------------------------------------------

    // The anchor()/anchor-size() grammar (token matching + typed extraction) is the
    // canonical Broiler.CSS.AnchorFunction model. These callbacks
    // keep only the used-value geometry; AnchorFunction.Rewrite/RewriteSize supply
    // the parsed AnchorFunctionRef/AnchorSizeFunctionRef.
    private void ResolveAnchorFunctions(DomElement element, Dictionary<string, AnchorInfo> anchorRegistry,
        Dictionary<string, IReadOnlyDictionary<string, string>>? positionTryRules = null)
    {
        // What the box is declared with: its style attribute over the rules of the page. A menu that a script made has all
        // of it there. That was left to the layout engine, which places no box with a gap, and none on a scrolled page.
        var cssProps = CollectMatchedRuleProperties(element);
        foreach (var kv in BakedInlineStyle(element))
            cssProps[kv.Key] = kv.Value;

        bool Uses(string function) => cssProps.Values.Any(value => value.Contains(function, StringComparison.OrdinalIgnoreCase));
        var (hasAnchorRef, hasAnchorSizeRef) = (Uses("anchor("), Uses("anchor-size("));
        if ((hasAnchorRef || hasAnchorSizeRef) && !HasBox(ResolveRenderSource(element)))
        {
            // A closed menu goes nowhere, and to ask where its button is takes a layout.
            (hasAnchorRef, hasAnchorSizeRef) = (false, false);
        }
        else if (hasAnchorRef || hasAnchorSizeRef)
        {
            ResolveBoxProperties(element, cssProps);
            DropFlowRelativeInsets(cssProps);

            // An inset in the style attribute can have replaced the one with the anchor.
            (hasAnchorRef, hasAnchorSizeRef) = (Uses("anchor("), Uses("anchor-size("));
        }

        // A box that uses both anchor-size() and anchor() insets is handed off as a unit — the
        // engine sizes then places it in one post-pass. Neither pure gate admits it (each excludes
        // the other function), so this single flag drives both the inset-skip below and the
        // size-skip further down, keeping the two halves' bake/handoff decision in lockstep.
        bool combinedMvp = hasAnchorRef && hasAnchorSizeRef &&
            IsMvpNativeAnchorCombinedBox(element, cssProps, anchorRegistry);

        // For the MVP subset, skip baking the anchor() insets entirely so the box's
        // `left/right/top/bottom: anchor(...)` CSS survives to the render and the Broiler.Layout
        // engine's placement post-pass resolves it natively (see CssBox.PlaceByAnchor).
        // Every other anchor() box is baked below.
        if (hasAnchorRef &&
            (combinedMvp ||
             IsMvpNativeAnchorInsetBox(element, cssProps, anchorRegistry, positionTryRules)))
            hasAnchorRef = false;

        if (hasAnchorRef)
        {
            // Need CB dimensions for resolving anchor positions in right/bottom contexts.
            var (cbW, cbH) = ContainingBlockSizeOf(element);

            // Get the implicit anchor name from position-anchor.
            string? implicitAnchor = cssProps.GetValueOrDefault("position-anchor");
            var defaultAnchor = ResolveAnchorForElement(implicitAnchor, element, anchorRegistry);

            foreach (var kv in cssProps)
            {
                var propName = kv.Key.ToLowerInvariant();
                var hasValue = true;
                var resolved = AnchorFunction.Rewrite(kv.Value, r =>
                {
                    var anchorName = string.IsNullOrEmpty(r.Name)
                        ? (implicitAnchor ?? string.Empty)
                        : r.Name!;

                    if (ResolveAnchorForElement(anchorName, element, anchorRegistry) is not { } anchor ||
                        !IsAnchorAccessible(anchor.SourceElement, element))
                    {
                        // Anchor not found or not accessible: without a fallback, the inset has no value.
                        hasValue &= r.Fallback is not null;
                        return r.Fallback ?? "0px";
                    }

                    // Edge coordinate math (the right/bottom opposite-edge flip) is the
                    // canonical Broiler.Layout.AnchorGeometry model. What is scrolled is
                    // in the anchor's box already.
                    var seen = AnchorSeenFrom(element, anchor, defaultAnchor);
                    double value = AnchorGeometry.ResolveEdge(
                        seen.Left, seen.Top, seen.Right, seen.Bottom,
                        r.Side, 0, 0, MapAnchorInsetProperty(propName), cbW, cbH);

                    return $"{value.ToString(CultureInfo.InvariantCulture)}px";
                });

                if (resolved != kv.Value)
                    BakedInlineStyle(element)[kv.Key] = hasValue ? resolved : "auto";
            }

            // Apply non-anchor CSS properties (e.g. position, margin).
            foreach (var kv in cssProps)
            {
                if (!kv.Value.Contains("anchor(", StringComparison.OrdinalIgnoreCase) &&
                    !kv.Value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase) &&
                    !BakedInlineStyle(element).ContainsKey(kv.Key) &&
                    IsLayoutProperty(kv.Key))
                {
                    BakedInlineStyle(element)[kv.Key] = kv.Value;
                }
            }

            // The sides have it all now, by their own names.
            BakedInlineStyle(element).Remove("inset");
            foreach (var name in FlowRelativeInsets)
                BakedInlineStyle(element).Remove(name);
            NotePlaced(element);
        }

        // Resolve anchor-size() function calls in both CSS and inline styles.
        // Skip baking for the MVP subset so the box's `width/height: anchor-size(...)` survives to
        // the engine's sizing pass (CssBox.TryApplyNativeAnchorSizing). The combined-box flag skips
        // the size bake too, so a box that also has anchor() insets keeps both halves un-baked for
        // the engine.
        if (hasAnchorSizeRef &&
            !(combinedMvp || IsMvpNativeAnchorSizeBox(element, cssProps, anchorRegistry)))
        {
            ResolveAnchorSizeFunctions(element, cssProps, anchorRegistry);
            NoteSized(element);
        }

        CenterOnScrolledAnchor(element, cssProps, anchorRegistry);

        // Snapshot the child list: resolving anchor functions on a descendant can
        // mutate the live DOM (e.g. anchor-driven style/structure changes under
        // content-visibility), and iterating the live collection while it changes
        // throws "Collection was modified" (WPT content-visibility-anchor-positioning)
        // or overflows the ToList() copy. SnapshotChildren tolerates both.
        foreach (var child in SnapshotChildren(element))
            ResolveAnchorFunctions(child, anchorRegistry, positionTryRules);
    }

    /// <summary>
    /// Centers a fixed box with an <c>anchor-center</c> on its anchor, on an axis on which that has been scrolled away
    /// from where the layout engine has it, which centers any other (<see cref="IsScrolledPastFixedBox"/>).
    /// </summary>
    /// <remarks>
    /// Chromium (measured): the box is centered with its margins, and is moved as far as it takes to stay within its
    /// insets. A wide tooltip of a button at the edge of the window is all in that.
    /// </remarks>
    private void CenterOnScrolledAnchor(DomElement element, Dictionary<string, string> cssProps, Dictionary<string, AnchorInfo> anchorRegistry)
    {
        bool IsCentered(string property) =>
            cssProps.GetValueOrDefault(property) is { } value && value.Trim().Equals("anchor-center", StringComparison.OrdinalIgnoreCase);

        var (across, down) = (IsCentered("justify-self"), IsCentered("align-self"));
        if (!across && !down || cssProps.GetValueOrDefault("position-area")?.Trim() is not (null or "" or "none") ||
            !HasBox(ResolveRenderSource(element)) || !NeedsFixedAnchorProjection(element) ||
            ResolveAnchorForElement(cssProps.GetValueOrDefault("position-anchor"), element, anchorRegistry) is not { SourceElement: { } source } anchor)
        {
            return;
        }

        var away = ScrolledAway(source, element);
        (across, down) = (across && away.X != 0, down && away.Y != 0);
        if (!across && !down || SizeByItself(element) is not { } laidOut)
            return;

        var seen = AnchorSeenFrom(element, anchor, defaultAnchor: anchor);
        var style = GetSyncedScopedEngine(element).GetCascadedStyle(element, includeInlineStyle: true);
        var (width, height) = ContainingBlockSizeOf(element);
        if (across)
            Center("justify-self", "left", "right", (seen.Left + seen.Right) / 2, laidOut.Width, width);
        if (down)
            Center("align-self", "top", "bottom", (seen.Top + seen.Bottom) / 2, laidOut.Height, height);
        NotePlaced(element);

        void Center(string alignment, string start, string end, double center, double size, double available)
        {
            double Length(string property, double basis) => ResolvePctOrPx(style.GetValueOrDefault(property), basis);
            var taken = size + Length("margin-" + start, width) + Length("margin-" + end, width);
            var at = Math.Max(Length(start, available), Math.Min(center - taken / 2, available - Length(end, available) - taken));

            BakedInlineStyle(element)[start] = $"{at.ToString(CultureInfo.InvariantCulture)}px";
            BakedInlineStyle(element)[end] = "auto";
            BakedInlineStyle(element)[alignment] = "auto";
        }
    }

    private static readonly string[] FlowRelativeInsets =
        ["inset-inline", "inset-inline-start", "inset-inline-end", "inset-block", "inset-block-start", "inset-block-end"];

    /// <summary>
    /// Takes the flow-relative insets out of <paramref name="declared"/>. The style engine has each of them by its
    /// physical name as well, an <c>inset-inline-end</c> mostly by <c>right</c>, and the passes go by that. By the
    /// other name, an <c>anchor()</c> was taken for the distance from the left or the top on every side; and as
    /// the two are one property, that was written over the distance from the right.
    /// </summary>
    private static void DropFlowRelativeInsets(Dictionary<string, string> declared)
    {
        foreach (var name in FlowRelativeInsets)
            declared.Remove(name);
    }

    // The box properties the anchor passes read, as lengths or to tell which sides are free.
    private static readonly string[] AnchoredBoxProperties =
    [
        "width", "height",
        "inset", "top", "right", "bottom", "left",
        "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
    ];

    /// <summary>
    /// Puts into <paramref name="declared"/>, which has what the rules and the <c>style</c> attribute declare for
    /// <paramref name="element"/>, what its box properties come to: by the longhand names, and without the
    /// <c>var()</c>s. A declared value is as the page has written it: there, <c>width: var(--w)</c> is no length, and
    /// <c>inset: var(--gap)</c> is there without the four sides it sets, as what each gets shows only after the
    /// substitution. A box that is stretched between its anchor and <c>bottom</c> then seemed to have that side free,
    /// and was left to the layout engine, which does not stretch a box with content.
    /// </summary>
    /// <remarks>
    /// A value without a <c>var()</c> is left as it is written, but for a side that an <c>inset</c> in the
    /// <c>style</c> attribute sets. What that has by the name of the side itself is not asked of the style engine
    /// again: an earlier pass can have placed the box there, which the engine does not know yet.
    /// </remarks>
    private void ResolveBoxProperties(DomElement element, Dictionary<string, string> declared)
    {
        var engine = GetSyncedScopedEngine(element);
        var fromRules = engine.GetCascadedStyle(element);
        var cascaded = engine.GetCascadedStyle(element, includeInlineStyle: true);
        var inline = BakedInlineStyle(element);
        foreach (var property in AnchoredBoxProperties)
        {
            if (!cascaded.TryGetValue(property, out var value))
                continue;

            if (!declared.TryGetValue(property, out var text) || text.Contains("var(", StringComparison.OrdinalIgnoreCase) ||
                !inline.ContainsKey(property) && fromRules.GetValueOrDefault(property) != value)
            {
                declared[property] = value;
            }
        }
    }

    /// <summary>
    /// Accumulates the scroll offset of scroll containers that lie between the
    /// anchor and the target — i.e. that are ancestors of <paramref name="anchorEl"/>
    /// but do not also contain <paramref name="targetEl"/>. Such a scroller moves the
    /// anchor (and its edges) but not the target, so an anchored element positioned
    /// against it must subtract this offset to stay pinned to the anchor's scrolled
    /// position. The walk stops at the first scroller that also contains the target
    /// (that scroller scrolls both, or is the target's containing block). The offset
    /// is scaled to match <c>ApplyScrollSimulation</c> under an active visual viewport.
    /// </summary>
    private void ComputeInterveningScrollOffset(DomElement anchorEl, DomElement targetEl, out double offX, out double offY)
    {
        offX = 0;
        offY = 0;
        var scale = GetScrollSimulationScaleFactor();

        // A position:sticky element stays pinned to its nearest scroll
        // container's edge instead of translating with that scroller's scroll.
        // When the anchor (or a box between it and its scroller) is sticky, the
        // anchor's scrolled position does NOT shift by the full scroll offset,
        // so a target outside the scroller must not subtract it — doing so drives
        // the anchored box off-screen (css-anchor-position anchor-scroll-to-sticky-004).
        bool stickyToNextScroller = IsSticky(GetComputedProps(anchorEl));

        for (var el = ParentEl(anchorEl); el != null; el = ParentEl(el))
        {
            var props = GetComputedProps(el);
            if (!CssOverflow.ClipsOverflow(props))
            {
                // A sticky box below the next scroller pins the anchor to it;
                // remember that until we reach the scroller itself.
                if (IsSticky(props))
                    stickyToNextScroller = true;
                continue;
            }

            // The target lives inside this scroller too → they scroll together
            // (or this scroller is the target's containing block); no separation.
            if (ReferenceEquals(targetEl, el) || targetEl.IsDescendantOf(el))
                break;

            // Skip scrollers the anchor is sticky-pinned to: the anchor resists
            // this scroller's scroll, so its edges don't move by that offset.
            if (!stickyToNextScroller)
            {
                if (ScrollStateFor(el).Left.TryGet(out var sl) && sl is double slv)
                    offX += slv * scale;
                if (ScrollStateFor(el).Top.TryGet(out var st) && st is double stv)
                    offY += stv * scale;
            }

            // Past this scroller, sticky pinning resets: a sticky box higher up
            // pins to the next scroll container, not this one.
            stickyToNextScroller = false;
        }
    }

    /// <summary>
    /// Resolves <c>anchor-size()</c> function calls in CSS properties and inline
    /// styles, replacing them with computed pixel values from the anchor element's
    /// dimensions.
    /// </summary>
    private void ResolveAnchorSizeFunctions(
        DomElement element,
        Dictionary<string, string> cssProps,
        Dictionary<string, AnchorInfo> anchorRegistry)
    {
        // Get implicit anchor name from position-anchor.
        string? implicitAnchor = cssProps.GetValueOrDefault("position-anchor");

        string ResolveValue(string value) => ResolveAnchorSizes(value, element, implicitAnchor, anchorRegistry);

        // Resolve in CSS properties and apply as inline styles.
        foreach (var kv in cssProps)
        {
            if (kv.Value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
            {
                BakedInlineStyle(element)[kv.Key] = ResolveValue(kv.Value);
            }
        }

        // Resolve in existing inline styles.
        var inlineKeys = new List<string>(BakedInlineStyle(element).Keys);
        foreach (var key in inlineKeys)
        {
            if (BakedInlineStyle(element)[key].Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
            {
                BakedInlineStyle(element)[key] = ResolveValue(BakedInlineStyle(element)[key]);
            }
        }
    }

    /// <summary><paramref name="value"/>, one of <paramref name="element"/>, with each <c>anchor-size()</c> in it in pixels.</summary>
    private string ResolveAnchorSizes(string value, DomElement element, string? implicitAnchor, Dictionary<string, AnchorInfo> anchorRegistry)
    {
        // The anchor's registered geometry is in used (already-zoomed) pixels when it comes from the
        // real layout box (TryGetAnchorLayoutBox / shared geometry). The resolved anchor-size() length
        // is written as an author length on this positioned element, which is then re-scaled by the
        // element's own used zoom (the DOM `zoom` bake). Divide the used size by that zoom so the value
        // lands in the element's pre-zoom (CSS-px) frame and is not zoom-counted twice — matching the
        // reference where a zoom:2 anchor's 200px width covers a zoom:2 positioned box. A no-op for the
        // common unzoomed case (used zoom == 1). See css-anchor-position/anchor-size-css-zoom.
        double usedZoom = GetUsedZoomForElement(element);
        if (usedZoom <= 0) usedZoom = 1;

        return AnchorFunction.RewriteSize(value, r =>
        {
            var anchorName = string.IsNullOrEmpty(r.Name)
                ? (implicitAnchor ?? string.Empty)
                : r.Name!;

            if (ResolveAnchorForElement(anchorName, element, anchorRegistry) is not { } anchor)
                return "0px";

            double result = AnchorGeometry.ResolveSize(r.Dimension, anchor.Width, anchor.Height) / usedZoom;

            return $"{result.ToString(CultureInfo.InvariantCulture)}px";
        });
    }

}

// Native anchor()/anchor-size() handoff gating. These predicates
// decide whether an anchored box is the MVP subset the layout engine reproduces
// natively (so the bridge skips pre-baking).
public sealed partial class DomBridge
{
    /// <summary>
    /// Whether an element's <c>anchor()</c> insets are the MVP subset the engine's native
    /// placement post-pass reproduces, so the bridge can hand them off instead of
    /// pre-baking (see <see cref="Broiler.Layout.Engine.CssBox.PlaceByAnchor"/>).
    /// Requires: every <c>anchor()</c> reference is in a physical inset (<c>left</c>/<c>right</c>/
    /// <c>top</c>/<c>bottom</c>), alone and in no <c>calc()</c>, and names a registered, accessible anchor; no
    /// <c>anchor-size()</c>;
    /// opposing insets on an axis only over a childless <c>auto</c> or an intrinsic-keyword length;
    /// not a non-modal <c>fixed</c> box; no intervening scroll offset (the engine uses none); and
    /// <c>position-try</c> only as <see cref="NativePositionTryHandoffSupported"/> admits. The last three do not hold for
    /// what is drawn in the window (<see cref="ResolveTopLayerAndAnchorsForRender"/>).
    /// </summary>
    /// <param name="element">The box.</param>
    /// <param name="merged">What rules and its <c>style</c> attribute declare for it (<see cref="ResolveBoxProperties"/>).</param>
    /// <param name="anchorRegistry">The anchors of the page.</param>
    /// <param name="positionTryRules">The <c>@position-try</c> rules of the page.</param>
    private bool IsMvpNativeAnchorInsetBox(
        DomElement element, Dictionary<string, string> merged,
        Dictionary<string, AnchorInfo> anchorRegistry,
        Dictionary<string, IReadOnlyDictionary<string, string>>? positionTryRules = null)
    {
        // Whether the box has no in-flow content — the engine's opposing-inset sizing and the
        // position-try fallback resize are childless-only (a childful box would need a re-flow).
        bool childless = !ChildElements(element).Any()
            && string.IsNullOrWhiteSpace(element.TextContent);

        // position-try is admitted only for the subset the engine's native fallback pass
        // reproduces: the @position-try rule bodies must be
        // available to the engine (the channel) and the box's base must be a size the engine can
        // reproduce for its overflow test — a definite-size single-inset reposition, or a
        // childless opposing-inset auto base.
        // Otherwise the box (base + fallback) stays fully baked on the bridge path.
        // In the window the engine tries all of them, but for one that gives a box with content another size.
        var forWindow = _placedByBridge is not null;
        if (HasCalculatedAnchorFallback(merged, positionTryRules))
            return false;

        if ((merged.ContainsKey("position-try-fallbacks") || merged.ContainsKey("position-try"))
            && (GoesOnWhereItScrolls(element) || !(forWindow
                ? childless || !TriesAnotherSize(merged, positionTryRules)
                : NativePositionTryHandoffSupported(merged, positionTryRules, childless))))
            return false;

        // A NON-modal fixed target gets a document-scroll adjustment the engine MVP does not
        // apply — keep it baked. A MODAL dialog (top-layer, UA position:fixed) IS handed off,
        // unless something scrolls its anchor (the check of every anchor below).
        // The engine has no top-layer accessibility model, but it does not need one:
        // the registered+`IsAnchorAccessible` check below keeps a modal target whose anchor is
        // inaccessible (a succeeding top-layer anchor, or a non-modal target seeing a top-layer
        // anchor) baked, so the engine only ever places a modal target against an accessible
        // registered anchor.
        // In the window that adjustment is the renderer's: it scrolls the page without another layout.
        var position = merged.GetValueOrDefault("position");
        bool isModalDialog = DialogStateFor(element).Modal.TryGet(out var modal) && modal is true;
        if (position == "fixed" && !isModalDialog && !forWindow)
            return false;

        // Every anchor()/anchor-size() must be an anchor() in a physical inset; any
        // anchor-size(), or an anchor() outside left/right/top/bottom, stays baked. In the
        // window a size by an anchor is written into the markup by itself.
        bool anyAnchorInset = false;
        foreach (var (key, value) in merged)
        {
            if (value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase) &&
                (!forWindow || !IsAnchorFunctionAlone(value)))
                return false;
            if (!value.Contains("anchor(", StringComparison.OrdinalIgnoreCase))
                continue;
            if (key is not ("left" or "right" or "top" or "bottom"))
                return false;
            anyAnchorInset = true;
        }
        if (!anyAnchorInset)
            return false;

        // Opposing insets on an axis size the box. The engine resolves that size (border box
        // fills the inset-modified CB minus margins) for a childless box with an auto length on
        // that axis; OR, for a `min-content` length, the engine sizes the box from its real
        // laid-out intrinsic width (so a childful box is fine — the size comes from layout, not
        // the inset-sizing path). An explicit length combined with opposing insets is
        // over-constrained and stays baked; in the window the engine has such a box keep it.
        bool OpposingAxisSizable(bool childless, string? length) =>
            (childless && IsAutoLength(length))
            || IsEngineSizedIntrinsic(length)
            || (forWindow && !IsAutoLength(length));
        if (HasInset(merged, "left") && HasInset(merged, "right")
            && !OpposingAxisSizable(childless, merged.GetValueOrDefault("width")))
            return false;
        if (HasInset(merged, "top") && HasInset(merged, "bottom")
            && !OpposingAxisSizable(childless, merged.GetValueOrDefault("height")))
            return false;

        // Every referenced anchor must be registered, accessible, and moved by no scroll
        // relative to the target (the engine resolves with a zero scroll adjustment).
        string? implicitAnchor = merged.GetValueOrDefault("position-anchor");
        foreach (var key in new[] { "left", "right", "top", "bottom" })
        {
            if (!merged.TryGetValue(key, out var value) ||
                !value.Contains("anchor(", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!AnchorFunction.TryGetFirst(value, out var reference) || !IsAnchorFunctionAlone(value))
                return false;
            var name = string.IsNullOrEmpty(reference.Name)
                ? (implicitAnchor ?? string.Empty)
                : reference.Name!;
            if (string.IsNullOrEmpty(name) || name == "auto")
                return false;
            if (ResolveAnchorForElement(name, element, anchorRegistry) is not { } anchor ||
                !IsAnchorAccessible(anchor.SourceElement, element))
                return false;
            if (forWindow && NeedsFixedAnchorProjection(element) &&
                anchor.SourceElement is { } fixedSource &&
                (IsScrolledPast(fixedSource, element) ||
                    !IsInTopLayer(element) && FindContainingBlockElement(fixedSource) is not null))
                return false;
            if (!forWindow && anchor.SourceElement is { } source && IsScrolledPast(source, element))
                return false;
        }

        return true;
    }

    /// <summary>Whether one of the <c>@position-try</c> rules that a box falls back to gives it another size.</summary>
    private static bool TriesAnotherSize(
        Dictionary<string, string> merged, Dictionary<string, IReadOnlyDictionary<string, string>>? positionTryRules) =>
        positionTryRules is not null &&
        PositionTryRule.ParseFallbackList(merged.GetValueOrDefault("position-try-fallbacks") ?? merged.GetValueOrDefault("position-try") ?? "")
            .SelectMany(static fallback => fallback.Split(' '))
            .Any(name => positionTryRules.TryGetValue(name, out var rule) && rule.Keys.Any(static property =>
                property.EndsWith("width", StringComparison.OrdinalIgnoreCase) || property.EndsWith("height", StringComparison.OrdinalIgnoreCase) ||
                property.EndsWith("-size", StringComparison.OrdinalIgnoreCase)));

    private static bool HasCalculatedAnchorFallback(
        Dictionary<string, string> properties, Dictionary<string, IReadOnlyDictionary<string, string>>? rules) =>
        rules is not null &&
        PositionTryRule.ParseFallbackList(properties.GetValueOrDefault("position-try-fallbacks") ?? properties.GetValueOrDefault("position-try") ?? "")
            .SelectMany(static fallback => fallback.Split(' '))
            .Any(name => rules.TryGetValue(name, out var rule) && rule.Values.Any(static value =>
                (value.Contains("anchor(", StringComparison.OrdinalIgnoreCase) ||
                 value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase)) && !IsAnchorFunctionAlone(value)));

    /// <summary>
    /// Whether an anchor()-inset box's <c>position-try</c> is the subset the engine's native
    /// fallback pass (<c>CssBox.PlaceByAnchor</c>) reproduces exactly, so the
    /// bridge can hand off the box (base + fallback) instead of pre-baking it. Requires: the
    /// parsed <c>@position-try</c> rules are available to the engine and every referenced
    /// fallback name resolves to one; and a base size the engine can reproduce for its overflow
    /// test on each axis (<see cref="DomBridgeUtils.AxisSizeHandoffSupported"/>) — a definite pixel length with
    /// a single inset (a reposition base), or a childless opposing-inset <c>auto</c> length the
    /// engine sizes from the two insets. A <c>min-content</c>/free-<c>auto</c> base still needs
    /// the bridge's min-content estimator the engine has no equivalent for and stays baked.
    /// Every other position-try box stays baked.
    /// </summary>
    private bool NativePositionTryHandoffSupported(
        Dictionary<string, string> merged,
        Dictionary<string, IReadOnlyDictionary<string, string>>? positionTryRules,
        bool childless)
    {
        if (positionTryRules == null || positionTryRules.Count == 0)
            return false;

        string? fallbacks = merged.GetValueOrDefault("position-try-fallbacks")
            ?? merged.GetValueOrDefault("position-try");
        if (string.IsNullOrWhiteSpace(fallbacks))
            return false;
        var names = PositionTryRule.ParseFallbackList(fallbacks);
        if (names.Length == 0)
            return false;
        foreach (var name in names)
        {
            // The engine takes an inset and a size from a rule, and nothing else.
            if (!positionTryRules.TryGetValue(name, out var rule) ||
                rule.Keys.Any(static property => property is not ("inset" or "top" or "right" or "bottom" or "left" or "width" or "height")))
                return false;
        }

        // The base size on each axis must be one the engine can reproduce for its overflow
        // test (it reads the box's laid-out size). See AxisSizeHandoffSupported.
        if (!AxisSizeHandoffSupported(merged, "width", "left", "right", childless))
            return false;
        if (!AxisSizeHandoffSupported(merged, "height", "top", "bottom", childless))
            return false;

        return true;
    }

    /// <summary>
    /// Whether an element's <c>anchor-size()</c> sizing is the MVP subset the engine's native
    /// sizing pass reproduces, so the bridge can hand it off instead of pre-baking
    /// (see <see cref="Broiler.Layout.Engine.CssBox.TryApplyNativeAnchorSizing"/>). Requires: an absolutely
    /// positioned, <b>childless</b> box (the engine only sizes childless boxes without a
    /// re-flow); <c>anchor-size()</c> only in <c>width</c>/<c>height</c>, each alone in its value and naming a
    /// registered accessible anchor; no <c>anchor()</c> inset (the combined case stays baked);
    /// no <c>position-area</c>; no right/bottom inset (the engine grows the box from its
    /// laid-out origin); no CSS <c>zoom</c>; not a modal dialog; and no <c>position-try</c>.
    /// </summary>
    private bool IsMvpNativeAnchorSizeBox(
        DomElement element, Dictionary<string, string> merged,
        Dictionary<string, AnchorInfo> anchorRegistry)
    {
        // Absolutely positioned only (fixed gets a scroll adjustment the engine MVP omits).
        if (merged.GetValueOrDefault("position") != "absolute")
            return false;
        if (merged.ContainsKey("position-try-fallbacks") || merged.ContainsKey("position-try"))
            return false;
        // position-area boxes are placed+sized by the position-area path, not here.
        var area = merged.GetValueOrDefault("position-area");
        if (!string.IsNullOrWhiteSpace(area) && area != "none")
            return false;
        if (DialogStateFor(element).Modal.TryGet(out var modal) && modal is true)
            return false;
        // The engine sizes already-laid-out (already-zoomed) box geometry; a CSS zoom scale
        // would double-count, so keep zoomed boxes baked.
        if (Math.Abs(GetUsedZoomForElement(element) - 1.0) > 0.0001)
            return false;
        // Childless: the engine only resizes a box with no in-flow children/words.
        if (ChildElements(element).Any())
            return false;
        if (!string.IsNullOrWhiteSpace(element.TextContent))
            return false;
        // The engine grows the box from its laid-out left/top origin, so a right/bottom inset
        // (which the baked path resolves via a re-layout) stays baked.
        if (HasInset(merged, "right") || HasInset(merged, "bottom"))
            return false;

        // anchor-size() only in width/height; any anchor() inset means the combined case,
        // which stays baked (the anchor()-inset gate already excludes anchor-size boxes).
        bool anySize = false;
        foreach (var (key, value) in merged)
        {
            if (value.Contains("anchor(", StringComparison.OrdinalIgnoreCase) &&
                !value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
                continue;
            if (key is not ("width" or "height"))
                return false;
            anySize = true;
        }
        if (!anySize)
            return false;

        // Every referenced anchor must be registered and accessible.
        string? implicitAnchor = merged.GetValueOrDefault("position-anchor");
        foreach (var key in new[] { "width", "height" })
        {
            if (!merged.TryGetValue(key, out var value) ||
                !value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
                continue;
            bool ok = IsAnchorFunctionAlone(value);
            AnchorFunction.RewriteSize(value, r =>
            {
                var name = string.IsNullOrEmpty(r.Name)
                    ? (implicitAnchor ?? string.Empty)
                    : r.Name!;
                if (string.IsNullOrEmpty(name) || name == "auto" ||
                    ResolveAnchorForElement(name, element, anchorRegistry) is not { } anchor ||
                    !IsAnchorAccessible(anchor.SourceElement, element))
                    ok = false;
                return "0px";
            });
            if (!ok)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether a box that uses <b>both</b> <c>anchor-size()</c> (in <c>width</c>/<c>height</c>)
    /// and <c>anchor()</c> (in a physical inset) is the MVP subset the engine reproduces exactly.
    /// The engine's post-pass sizes the box
    /// (<c>TryApplyNativeAnchorSizing</c>) <em>before</em> it places it
    /// (<c>PlaceByAnchor</c>), so a right/bottom inset repositions against the
    /// resolved size — the two pure passes compose with no engine change. Neither pure gate
    /// admits the combined box (each excludes the other function), so this is the single seam
    /// that hands both halves off together. Requires the intersection of both pure MVP subsets:
    /// an absolutely-positioned, <b>childless</b>, non-modal, non-zoomed box with no
    /// <c>position-area</c>/<c>position-try</c>; <c>anchor-size()</c> only in <c>width</c>/
    /// <c>height</c> and <c>anchor()</c> only in <c>left</c>/<c>right</c>/<c>top</c>/<c>bottom</c>, each alone;
    /// at most one inset per axis (an opposing pair plus a definite <c>anchor-size()</c> is
    /// over-constrained and stays baked); and every referenced anchor registered, accessible and
    /// moved by no intervening scroll (the engine resolves with a zero scroll adjustment).
    /// </summary>
    private bool IsMvpNativeAnchorCombinedBox(
        DomElement element, Dictionary<string, string> merged,
        Dictionary<string, AnchorInfo> anchorRegistry)
    {
        // Absolutely positioned only (fixed/modal targets get a document-scroll adjustment the
        // engine MVP does not apply — both pure gates exclude them for the same reason).
        if (merged.GetValueOrDefault("position") != "absolute")
            return false;
        if (DialogStateFor(element).Modal.TryGet(out var modal) && modal is true)
            return false;
        // A CSS zoom scale would double-count (the engine sizes already-zoomed geometry).
        if (Math.Abs(GetUsedZoomForElement(element) - 1.0) > 0.0001)
            return false;
        // Childless: the engine only sizes/repositions a box with no in-flow children/words.
        if (ChildElements(element).Any())
            return false;
        if (!string.IsNullOrWhiteSpace(element.TextContent))
            return false;
        // position-try and position-area are handled by their own paths, not this one.
        if (merged.ContainsKey("position-try-fallbacks") || merged.ContainsKey("position-try"))
            return false;
        var area = merged.GetValueOrDefault("position-area");
        if (!string.IsNullOrWhiteSpace(area) && area != "none")
            return false;

        // Classify every reference: anchor-size() only in width/height, anchor() (that is not an
        // anchor-size) only in a physical inset. Any function elsewhere keeps the box baked.
        bool anyInset = false, anySize = false;
        foreach (var (key, value) in merged)
        {
            bool hasSize = value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase);
            bool hasInset = !hasSize && value.Contains("anchor(", StringComparison.OrdinalIgnoreCase);
            if (hasSize)
            {
                if (key is not ("width" or "height"))
                    return false;
                anySize = true;
            }
            if (hasInset)
            {
                if (key is not ("left" or "right" or "top" or "bottom"))
                    return false;
                anyInset = true;
            }
        }
        // Both halves must be present — otherwise the pure inset/size gates already handle it.
        if (!anyInset || !anySize)
            return false;

        // At most one inset per axis: opposing insets plus a definite anchor-size() width/height
        // is over-constrained (the engine's opposing-inset sizing only fires for an auto length),
        // so keep that case on the bridge path.
        if (HasInset(merged, "left") && HasInset(merged, "right"))
            return false;
        if (HasInset(merged, "top") && HasInset(merged, "bottom"))
            return false;

        string? implicitAnchor = merged.GetValueOrDefault("position-anchor");

        // Each inset's anchor must be registered, accessible and unmoved by intervening scroll.
        foreach (var key in new[] { "left", "right", "top", "bottom" })
        {
            if (!merged.TryGetValue(key, out var value) ||
                value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase) ||
                !value.Contains("anchor(", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!AnchorFunction.TryGetFirst(value, out var reference) || !IsAnchorFunctionAlone(value) ||
                !IsCombinedAnchorRefNative(element, reference.Name, implicitAnchor, anchorRegistry))
                return false;
        }
        // Each anchor-size()'s anchor must be registered and accessible (dimensions are
        // scroll-independent, but the shared no-scroll check below is harmless and consistent).
        foreach (var key in new[] { "width", "height" })
        {
            if (!merged.TryGetValue(key, out var value) ||
                !value.Contains("anchor-size(", StringComparison.OrdinalIgnoreCase))
                continue;
            bool ok = IsAnchorFunctionAlone(value);
            AnchorFunction.RewriteSize(value, r =>
            {
                if (!IsCombinedAnchorRefNative(element, r.Name, implicitAnchor, anchorRegistry))
                    ok = false;
                return "0px";
            });
            if (!ok)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Whether an <c>anchor()</c>/<c>anchor-size()</c> reference in a combined box names an
    /// anchor the engine can resolve to the same value the bridge would bake: registered,
    /// accessible to <paramref name="element"/>, and separated from it by no
    /// intervening scroll offset (the engine's placement uses a zero scroll adjustment).
    /// </summary>
    private bool IsCombinedAnchorRefNative(
        DomElement element, string? refName, string? implicitAnchor,
        Dictionary<string, AnchorInfo> anchorRegistry)
    {
        var name = string.IsNullOrEmpty(refName) ? (implicitAnchor ?? string.Empty) : refName!;
        if (string.IsNullOrEmpty(name) || name == "auto")
            return false;
        if (ResolveAnchorForElement(name, element, anchorRegistry) is not { } anchor ||
            !IsAnchorAccessible(anchor.SourceElement, element))
            return false;
        return anchor.SourceElement == null || !IsScrolledPast(anchor.SourceElement, element);
    }
}
