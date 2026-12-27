using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

// position-area resolution — scroll-container geometry helpers for PositionArea.cs. These compute the scrollable
// content extents and locate the anchor's nearest scroll container so ComputePositionAreaRect can clamp a
// position-area cell to the scrollport.
public sealed partial class DomBridge
{
    /// <summary>
    /// Computes the total width of the scrollable content inside a scroll
    /// container by examining its children's widths and margins.
    /// Falls back to the container's own width if no explicit child widths
    /// are found.
    /// </summary>
    private double FindScrollContentWidth(DomElement scrollContainer, double containerWidth)
    {
        double maxWidth = containerWidth;
        foreach (var child in SnapshotChildren(scrollContainer))
        {
            if (IsText(child)) continue;
            var childProps = GetComputedProps(child);
            double? childW = TryParsePx(childProps.GetValueOrDefault("width"));
            if (childW.HasValue)
            {
                double ml = TryParsePx(childProps.GetValueOrDefault("margin-left")) ?? 0;
                double mr = TryParsePx(childProps.GetValueOrDefault("margin-right")) ?? 0;
                double totalW = childW.Value + ml + mr;
                if (totalW > maxWidth) maxWidth = totalW;
            }
        }
        return maxWidth;
    }

    /// <summary>
    /// Computes the total height of the scrollable content inside a scroll
    /// container.  In-flow block children stack vertically, so the scrollable
    /// extent is the <em>sum</em> of their heights and margins (not the tallest
    /// single child, which is what the inline/horizontal axis uses).  Absolutely
    /// and fixed positioned children are out of flow and do not contribute to
    /// the block-axis scroll extent.  The result is clamped to at least the
    /// container's own height (scrollHeight ≥ clientHeight).
    /// </summary>
    private double FindScrollContentHeight(DomElement scrollContainer, double containerHeight)
    {
        double stackedHeight = 0;
        foreach (var child in SnapshotChildren(scrollContainer))
        {
            if (IsText(child)) continue;
            var childProps = GetComputedProps(child);
            var pos = childProps.GetValueOrDefault("position");
            if (pos == "absolute" || pos == "fixed")
                continue;
            double childH = TryParsePx(childProps.GetValueOrDefault("height")) ?? 0;
            double mt = TryParsePx(childProps.GetValueOrDefault("margin-top")) ?? 0;
            double mb = TryParsePx(childProps.GetValueOrDefault("margin-bottom")) ?? 0;
            stackedHeight += childH + mt + mb;
        }
        return Math.Max(containerHeight, stackedHeight);
    }

    /// <summary>
    /// Computes the anchor's position relative to the specified container.
    /// When the anchor's containing block IS the container (e.g. the
    /// scroll container itself has position:relative), the anchor's
    /// coordinates from ComputeElementBox are already container-relative.
    /// Otherwise, both are in document coordinates and we subtract.
    /// </summary>
    private (double Left, double Top) ComputeAnchorRelativeToContainer(
        AnchorInfo anchor, DomElement container)
    {
        // Check if the container establishes a CB. If it does, the anchor's
        // ComputeElementBox walk will have stopped at the container, and
        // the returned coordinates are already container-relative.
        var containerProps = GetComputedProps(container);
        if (EstablishesContainingBlock(containerProps))
            return (anchor.Left, anchor.Top);

        var containerBox = ComputeElementBox(container);
        return (anchor.Left - containerBox.Left, anchor.Top - containerBox.Top);
    }

    /// <summary>
    /// Finds the nearest ancestor of <paramref name="el"/> that is a scroll
    /// container (has <c>overflow: hidden/scroll/auto/clip</c>).
    /// </summary>
    private DomElement? FindNearestScrollContainer(DomElement el)
    {
        var parent = ParentEl(el);
        while (parent != null)
        {
            if (!IsText(parent))
            {
                var props = GetComputedProps(parent);
                if (CssOverflow.ClipsOverflow(props))
                    return parent;
            }
            parent = ParentEl(parent);
        }
        return null;
    }
}

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // Scroll simulation
    // -----------------------------------------------------------------

    /// <summary>
    /// Simulates scroll positions set via JavaScript (<c>element.scrollTop</c>,
    /// <c>element.scrollLeft</c>) by shifting children of scroll containers
    /// with negative margins.  Combined with <c>overflow: hidden</c>, this
    /// produces the same visual output as a real browser scroll.
    /// </summary>
    private void ApplyScrollSimulation(DomElement root) =>
        ApplyScrollSimulationTree(root, GetScrollSimulationScaleFactor(), MeasureLaidOutTooFar(root));

    /// <summary>
    /// The same pass for every nested browsing context this session has materialised.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A frame's document is severed from the main tree, so walking
    /// <see cref="DocumentElement"/> never reaches it: a frame whose script had scrolled something
    /// serialized with none of that state, and the capture showed the frame at its initial scroll
    /// position. The scroll offset was recorded correctly — <c>scrollTop</c> read back the value
    /// <c>scrollIntoView</c> had set — it simply never reached the markup.
    /// </para>
    /// <para>
    /// Sound to re-run per frame for the reason the top-layer passes are
    /// (<see cref="ApplySubDocumentTopLayer"/>): everything this reads is already per-element or
    /// per-document — the recorded scroll state, and a computed <c>overflow</c> resolved by that
    /// document's own style scope — and it needs no geometry, which is the thing this bridge only
    /// measures for the main frame.
    /// </para>
    /// <para>
    /// The visual-viewport scale is deliberately not applied inside a frame. Pinch zoom scales the
    /// frame's box as a whole, so scaling the offset the frame scrolled *within* itself would count
    /// the same zoom twice.
    /// </para>
    /// </remarks>
    private void ApplySubDocumentScrollSimulation()
    {
        // Snapshot: reading a computed style can materialise a further frame, which would otherwise
        // mutate the map mid-iteration.
        foreach (var contentDocument in _browsingContexts.ContentDocuments.ToList())
        {
            if (GetDocumentElement(contentDocument) is { } subRoot)
                ApplyScrollSimulationTree(subRoot, scrollScale: 1, MeasureLaidOutTooFar(subRoot));
        }
    }

    /// <summary>
    /// How far the engine has what is too wide for a right-to-left box on the wrong side (<see cref="LaidOutTooFar"/>), for
    /// every box in <paramref name="root"/> that is scrolled to the left of where it begins.
    /// </summary>
    /// <remarks>
    /// All of them are measured before the first box is marked. A mark is an attribute, which gives up the layout: box by
    /// box, each of them had the whole page laid out again.
    /// </remarks>
    private Dictionary<DomElement, double> MeasureLaidOutTooFar(DomElement root)
    {
        var tooFar = new Dictionary<DomElement, double>(ReferenceEqualityComparer.Instance);
        Find(root);
        if (tooFar.Count == 0)
            return tooFar;

        return WithLayoutGeometryCache(() =>
        {
            foreach (var box in tooFar.Keys.ToList())
            {
                tooFar[box] = EnumerateScrollableOverflowDescendants(box, vertical: false)
                    .Max(inside => (double?)LaidOutTooFar(inside.Element, box, vertical: false)) ?? 0;
            }

            return tooFar;
        });

        void Find(DomElement element)
        {
            if (!IsText(element) && ScrollStateFor(element).Left.TryGet(out var left) && left is double and < 0)
                tooFar[element] = 0;

            for (int i = 0; i < element.ChildNodes.Count; i++)
                if (ChildAt(element, i) is DomElement child)
                    Find(child);
        }
    }

    private void ApplyScrollSimulationTree(DomElement el, double scrollScale, Dictionary<DomElement, double> laidOutTooFar)
    {
        if (!IsText(el))
        {
            double scrollTop = 0;
            double scrollLeft = 0;
            if (ScrollStateFor(el).Top.TryGet(out var st) && st is double stv)
                scrollTop = stv;
            if (ScrollStateFor(el).Left.TryGet(out var sl) && sl is double slv)
                scrollLeft = slv;

            if (!AreClose(scrollScale, 1))
            {
                scrollTop *= scrollScale;
                scrollLeft *= scrollScale;
            }

            if (scrollTop != 0 || scrollLeft != 0)
            {
                // Only apply to elements that scroll what is in them, or to the
                // document scrolling element (<html>) which is implicitly
                // clipped by the viewport.
                bool isDocScrollingElement =
                    string.Equals(el.TagName, "html", StringComparison.OrdinalIgnoreCase);

                if ((isDocScrollingElement || IsScrollContainer(el, GetComputedProps(el))) && el.ChildNodes.Count > 0)
                {
                    // The engine moves all that is in the box by one distance, from where it laid it out. What is
                    // too wide for a right-to-left box it has on the wrong side (LaidOutTooFar), so the widest
                    // of it says how far that is.
                    if (scrollLeft < 0)
                    {
                        scrollLeft += scrollScale * laidOutTooFar.GetValueOrDefault(el);
                    }

                    // Hand the scroll offset to the Broiler.Layout engine via data attributes
                    // instead of DOM-shifting the content. The engine's scroll post-pass
                    // (CssBox.RunScrollSimulation) translates the container's content and its
                    // overflow box (or the viewport, for the document scrolling element) clips it —
                    // no wrapper div, no inline position/top/left/visibility writes, and no
                    // fixed-descendant reparenting (OffsetTop/OffsetLeft skip position:fixed at every
                    // depth, CSS2.1 §9.6.1). The document scrolling element (<html>) is included:
                    // with a scrollable root (tall content) documentElement.scrollTop resolves
                    // normally and the engine translation matches. The handoff is unconditional.
                    if (scrollTop != 0)
                        SetAttr(el, ScrollTopAttr, scrollTop.ToString(CultureInfo.InvariantCulture));
                    if (scrollLeft != 0)
                        SetAttr(el, ScrollLeftAttr, scrollLeft.ToString(CultureInfo.InvariantCulture));

                    // Recurse into children (nested scroll containers) and skip the DOM-shift.
                    for (int i = 0; i < el.ChildNodes.Count; i++)
                        if (ChildAt(el, i) is DomElement scrolledChild)
                            ApplyScrollSimulationTree(scrolledChild, scrollScale, laidOutTooFar);
                    return;
                }
            }
        }

        // Use index-based loop because the list may grow during iteration
        // (wrapper insertion above).
        for (int i = 0; i < el.ChildNodes.Count; i++)
            if (ChildAt(el, i) is DomElement child)
                ApplyScrollSimulationTree(child, scrollScale, laidOutTooFar);
    }

    private double GetScrollSimulationScaleFactor() => HasActiveVisualViewport() ? GetVisualViewportScale() : 1;

}

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // position-area resolution for JS offset queries
    // -----------------------------------------------------------------

    // The resolved position-area rect is memoized here: a perf cache that avoids rebuilding
    // the anchor registry on every offset query. The table is a per-bridge-instance CWT keyed
    // by element identity, so a detached element's memo is collected with it. It is invalidated
    // on a position-area / position-anchor mutation and copied on clone.
    private readonly ConditionalWeakTable<DomElement, PositionAreaResolution>
        _positionAreaResolutions = [];

    private sealed class PositionAreaResolution
    {
        public double Left;
        public double Top;
        public double Width;
        public double Height;
    }

    private bool TryGetPositionAreaResolution(
        DomElement element, out (double left, double top, double width, double height) rect)
    {
        if (_positionAreaResolutions.TryGetValue(element, out var r))
        {
            rect = (r.Left, r.Top, r.Width, r.Height);
            return true;
        }

        rect = default;
        return false;
    }

    private void SetPositionAreaResolution(
        DomElement element, double left, double top, double width, double height) =>
        _positionAreaResolutions.AddOrUpdate(element, new PositionAreaResolution
        {
            Left = left,
            Top = top,
            Width = width,
            Height = height,
        });

    internal void ClearPositionAreaResolution(DomElement element) =>
        _positionAreaResolutions.Remove(element);

    private void CopyPositionAreaResolution(DomElement source, DomElement target)
    {
        if (_positionAreaResolutions.TryGetValue(source, out var r))
            _positionAreaResolutions.AddOrUpdate(target, new PositionAreaResolution
            {
                Left = r.Left,
                Top = r.Top,
                Width = r.Width,
                Height = r.Height,
            });
    }

}

public sealed partial class DomBridge
{
    // -----------------------------------------------------------------
    // Shared anchor-lookup helpers
    // -----------------------------------------------------------------
    //
    // The Broiler.Layout engine resolves position-visibility natively
    // (CssBox.ResolvePositionVisibility), so the bridge pre-bakes no display:none onto
    // anchor-positioned elements whose anchor is scrolled out / invalid. The anchor-lookup
    // helpers below are still used by PositionArea / AnchorRegistry to bind targets to their
    // anchor and containing block.

    /// <summary>
    /// The element whose padding box the insets of <paramref name="box"/>, an anchored box, count from. Which one
    /// that is goes by the box's <c>position</c>, as in a hit test (<see cref="BoxesAround"/>): the nearest
    /// positioned ancestor contains an absolute box, but not a fixed one. Null stands for the viewport, for an
    /// absolute box the initial containing block, which is as large.
    /// </summary>
    private DomElement? FindContainingBlockElement(DomElement box)
    {
        if (IsInTopLayer(box))
            return null;

        foreach (var (container, props) in BoxesAround(box))
            return IsDocumentElement(container) && !EstablishesContainingBlock(props) ? null : container;

        return null;
    }

    /// <summary>
    /// Whether <paramref name="box"/> is laid out past the positioned and scrolled boxes that it is in: a fixed box,
    /// and any in the top layer.
    /// </summary>
    private bool IsLaidOutAsFixed(DomElement box) =>
        IsInTopLayer(box) || ClipEscapeOf(box, GetComputedProps(box)) == ClipEscape.ToTransformedAncestor;

    // A measured fixed box without a native anchor placement snapshot needs the bridge's
    // viewport-relative insets. A native snapshot can follow the anchor during host scrolling.
    private bool NeedsFixedAnchorProjection(DomElement box) =>
        IsLaidOutAsFixed(box) && UseSharedLayoutGeometry &&
        TryGetSharedLayoutGeometry(ResolveRenderSource(box), out var layout) && layout.Anchored is null;

    /// <summary>
    /// The size of what contains <paramref name="box"/>, an anchored box: what <c>right</c> and <c>bottom</c> count
    /// from, and what the box has to fit in. It is in the pixels of the box (<see cref="PixelOf"/>).
    /// </summary>
    private (double Width, double Height) ContainingBlockSizeOf(DomElement box)
    {
        var pixel = PixelOf(box);
        if (FindContainingBlockElement(box) is not { } container)
            return (WindowInLayout.Width / pixel, WindowInLayout.Height / pixel);

        return TryGetBoxToPlaceBy(container, out var geometry)
            ? (geometry.PaddingBox.Width / pixel, geometry.PaddingBox.Height / pixel)
            : (FindContainingBlockWidth(box), FindContainingBlockHeight(box));
    }

    /// <summary>
    /// How much room <paramref name="box"/>, an anchored box, has in its own pixels: what contains it, and where that scrolls,
    /// as far as that goes (<see cref="RoomIn"/>). A menu at the lower edge of the window has room below its button when the
    /// page goes on there, unless it is fixed.
    /// </summary>
    private (double Width, double Height) RoomOf(DomElement box) =>
        GoesOnWhereItScrolls(box) && TryGetRoomToPlaceIn(FindContainingBlockElement(box) ?? AnchorPassRoot, out var room)
            ? (room.Width / PixelOf(box), room.Height / PixelOf(box))
            : ContainingBlockSizeOf(box);

    /// <summary>Whether what contains <paramref name="box"/> scrolls, the page or a box, and the box with it.</summary>
    private bool GoesOnWhereItScrolls(DomElement box) =>
        !IsLaidOutAsFixed(box) && (FindContainingBlockElement(box) is not { } container || IsScrollContainer(container, GetComputedProps(container)));

    /// <summary>
    /// How large <paramref name="scroller"/> is in <paramref name="layout"/> with all that it scrolls, from the corner of its
    /// padding box: the window for the root element. Only what is in the flow of the box itself counts, with its margins, and
    /// not what is placed further out, or sticks out of that (Chromium, measured).
    /// </summary>
    private System.Drawing.SizeF? RoomIn(DomElement scroller, IReadOnlyDictionary<DomElement, Broiler.Layout.BoxGeometry> layout)
    {
        if (!layout.TryGetValue(scroller, out var geometry))
            return null;

        var isPage = IsDocumentElement(scroller);
        var shown = isPage ? new System.Drawing.RectangleF(default, WindowInLayout) : geometry.PaddingBox;
        var padding = isPage ? default : new System.Drawing.SizeF(shown.Right - geometry.ContentBox.Right, shown.Bottom - geometry.ContentBox.Bottom);
        var (right, bottom) = (shown.Right, shown.Bottom);
        foreach (var inside in isPage ? [scroller] : ChildElements(DrawnContentOf(scroller)))
        {
            var props = GetComputedProps(inside);
            if (ClipEscapeOf(inside, props) != ClipEscape.None && !isPage || !layout.TryGetValue(inside, out var box))
                continue;

            float Margin(string side) => (float)(ResolvePctOrPx(props.GetValueOrDefault("margin-" + side), 0) * PixelOf(inside));
            right = Math.Max(right, box.BorderBox.Right + Margin("right") + padding.Width);
            bottom = Math.Max(bottom, box.BorderBox.Bottom + Margin("bottom") + padding.Height);
        }

        return new System.Drawing.SizeF(right - shown.Left, bottom - shown.Top);
    }

    /// <summary>How large the window is in the layout, which has all of the page larger while the user has pinched it so.</summary>
    private System.Drawing.SizeF WindowInLayout => new System.Drawing.SizeF(_viewportWidth, _viewportHeight) * (float)RootUsedZoomBase();

    /// <summary>
    /// How large a pixel of <paramref name="box"/> is in the layout: a <c>zoom</c> makes it larger. An anchored box is
    /// placed in its own, as its lengths are in these, and what is written for it is zoomed like those.
    /// </summary>
    private double PixelOf(DomElement box) => GetUsedZoomForElement(box) is > 0.0001 and var zoom ? zoom : 1;

    /// <summary>
    /// <paramref name="anchor"/> as <paramref name="box"/> has to count it: from the box's containing block, and in
    /// the pixels of the box. The registry has it from the positioned ancestor of the anchor, which is something else for
    /// a fixed box, and for a box further out. Such a box was off by as much as the one is from the other.
    /// </summary>
    /// <param name="box">The anchored box.</param>
    /// <param name="anchor">The anchor, as the registry has it.</param>
    /// <param name="defaultAnchor">
    /// The anchor of the box's <c>position-anchor</c>. That one counts where it is scrolled to, and so does any other
    /// that is scrolled by the same box. The rest count where they are laid out (Chromium, measured).
    /// </param>
    private AnchorInfo AnchorSeenFrom(DomElement box, AnchorInfo anchor, AnchorInfo? defaultAnchor)
    {
        var source = anchor.SourceElement;
        if (defaultAnchor?.SourceElement is { } followed && ReferenceEquals(ScrollerOf(followed), ScrollerOf(source)))
        {
            var (x, y) = ScrolledAway(source, box);
            anchor = anchor.MovedBy(-x, -y);
        }

        var measuredFrom = FindGeometryContainingBlockAncestor(source);
        var containingBlock = FindContainingBlockElement(box);
        if (ReferenceEquals(measuredFrom, containingBlock))
            return anchor.InPixelsOf(PixelOf(box));

        var from = PaddingBoxOriginOf(measuredFrom);
        var to = PaddingBoxOriginOf(containingBlock);
        return anchor.MovedBy(from.Left - to.Left, from.Top - to.Top).InPixelsOf(PixelOf(box));
    }

    /// <summary>The box that scrolls <paramref name="element"/>, the root element for the page, or null for one that is fixed in the window.</summary>
    private DomElement? ScrollerOf(DomElement element)
    {
        foreach (var (around, props) in BoxesAround(element))
        {
            if (IsDocumentElement(around) || IsScrollContainer(around, props))
                return around;
        }

        return null;
    }

    /// <summary>
    /// How far <paramref name="anchor"/> has been scrolled away from where it is laid out, to the left and up, as
    /// <paramref name="box"/> sees it: what moves both does not count.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The anchor is where a script is told that it is (<see cref="Shifts"/>), and the box goes along with what it is laid
    /// out in, when the anchor is in that as well (<see cref="IsMovedWithout"/>).
    /// </para>
    /// <para>
    /// On the page of a host that draws it once, the layout engine moves a box with all that it is in, laid out there or
    /// not, and a fixed one with nothing. Nothing makes that good there.
    /// </para>
    /// </remarks>
    private (double X, double Y) ScrolledAway(DomElement anchor, DomElement box)
    {
        // The layout for scripts is of a page on which nothing is scrolled.
        if (_placing is not null)
            return default;

        if (_anchorPassAppliedToLiveTree && !IsLaidOutAsFixed(box))
        {
            ComputeInterveningScrollOffset(anchor, box, out var x, out var y);
            return (x, y);
        }

        (anchor, box) = (ResolveRenderSource(anchor), ResolveRenderSource(box));
        _anchorShifts ??= Shifts.ForScripts(this);

        // A host draws what is fixed in the window there, also when the root element is transformed.
        var goesAlong = !_anchorPassAppliedToLiveTree && BoxesAround(box).Any() && !IsMovedWithout(box, anchor);
        var away = (goesAlong ? _anchorShifts.ByWhatIsAround(box) : default) + -_anchorShifts.Of(anchor);
        return (away.X, away.Y);
    }

    /// <summary>
    /// Whether <paramref name="anchor"/> is scrolled by something that does not scroll <paramref name="box"/> as well, so
    /// that the layout engine, which places a box by where it has its anchor, is not left to place it.
    /// </summary>
    private bool IsScrolledPast(DomElement anchor, DomElement box)
    {
        if (_placing is not null || IsLaidOutAsFixed(box))
            return ScrolledAway(anchor, box) != default;

        ComputeInterveningScrollOffset(anchor, box, out var x, out var y);
        return x != 0 || y != 0;
    }

    /// <summary>Where the padding box of <paramref name="container"/> is in the page. Null stands for the viewport.</summary>
    private (double Left, double Top) PaddingBoxOriginOf(DomElement? container)
    {
        if (container is null)
            return (0, 0);

        if (TryGetBoxToPlaceBy(container, out var geometry))
            return (geometry.PaddingBox.Left, geometry.PaddingBox.Top);

        var box = ComputeElementBox(container);
        var props = GetComputedProps(container);
        var (left, top) = PaddingBoxOriginOf(FindGeometryContainingBlockAncestor(container));
        return (left + box.Left + (TryParsePx(props.GetValueOrDefault("border-left-width")) ?? 0),
            top + box.Top + (TryParsePx(props.GetValueOrDefault("border-top-width")) ?? 0));
    }
}
