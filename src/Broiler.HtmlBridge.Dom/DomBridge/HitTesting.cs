using System.Globalization;
using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

public sealed partial class DomBridge
{
    // The per-document-root "has an explicit viewport
    // meta" flag was the Document slot of the process-static ElementRuntimeState table; it is now a
    // per-bridge instance table, owned by the session's bridge. Still an element-keyed
    // ConditionalWeakTable, so it GCs with the document root and the cloneNode copy (see
    // CloneDomElement) is preserved. Both access sites are on the bridge instance — no cascade.
    // Keyed by DomNode (not DomElement): the "has viewport" flag is recorded against the document
    // node (a DomDocument) as well as document-root elements, matching the former DomNode-keyed table.
    private readonly ConditionalWeakTable<DomNode, DocumentRuntimeState> _documentRuntimeStates = [];

    private DocumentRuntimeState DocumentStateFor(DomNode node) =>
        _documentRuntimeStates.GetValue(node, static _ => new DocumentRuntimeState());

    /// <summary>
    /// What <paramref name="hitTest"/> answers for a point that a script names in the viewport of the document that
    /// <paramref name="scope"/> is, or is in, or null where that has no such point. It is given the root element, the
    /// point in the coordinates of the layout, and how far everything is from where the layout has it.
    /// </summary>
    private T? HitTestDocumentPoint<T>(DomNode scope, double x, double y, Func<DomElement, double, double, Shifts, T?> hitTest)
        where T : class
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
            return null;

        var docRoot = scope is DomShadowRoot ? GetOwningDocument(scope) : scope;

        // docRoot may be a canonical DomDocument (regime-B) — resolve the
        // documentElement from its element children; only an element docRoot can itself be one.
        var documentElement = docRoot is DomElement docRootElement && IsDocumentElement(docRootElement)
            ? docRootElement
            : ChildElements(docRoot).FirstOrDefault(c => !c.TagName.StartsWith('#'));

        if (documentElement == null)
            return null;

        if (!DocumentHasViewport(documentElement))
            return null;

        // One geometry pass for the whole walk, not one per element. CollectHitTestMatches asks
        // every element in the tree for its border box, and each of those reads went through
        // WithLayoutGeometryCache with no pass open — so each one built a full shared-geometry
        // snapshot (a deep document clone, a full cascade and a full layout) and tore it down
        // again, and each teardown also dropped the computed-props memo that the very next
        // element's ancestor walk needed. One elementFromPoint therefore cost O(elements)
        // document layouts instead of one.
        //
        // This is the third instance of the same bug class — WPT #1113 (the check-layout
        // evaluator) and #1115 (the live geometry getters) were the first two, guarded by
        // MulticolCheckLayoutTimeoutTests and LiveGeometryQueryTimeoutTests. Hit testing was the
        // remaining tree-walking geometry consumer that never opened a pass of its own.
        //
        // Sound for the same reason those are: elementFromPoint/elementsFromPoint is a single
        // synchronous DOM query, so no script runs and layout cannot change while the walk is in
        // flight — exactly the static-snapshot precondition WithLayoutGeometryCache documents.
        // Nested calls already share the outermost pass, so every inner read now reuses this one
        // snapshot. Wrapping the private method covers both public entries (ISubDocumentHost and
        // IHitTestHost), which delegate here.
        return WithLayoutGeometryCache(() =>
        {
            var viewport = ViewportOf(documentElement);
            return x < 0 || y < 0 || x >= viewport.Width || y >= viewport.Height
                ? null
                : hitTest(documentElement, viewport.Left + x * viewport.Zoom, viewport.Top + y * viewport.Zoom, Shifts.ForScripts(this));
        });
    }

    /// <summary>
    /// What <c>elementsFromPoint</c> of <paramref name="scope"/>, a document or a shadow root, answers: the
    /// elements at the point as they are seen from there, topmost first.
    /// </summary>
    private IReadOnlyList<DomElement> ElementsAt(DomNode scope, double x, double y) =>
    [
        .. (HitTestDocumentPoint(scope, x, y, HitTest) ?? [])
            .Select(hit => Retarget(hit, scope)).OfType<DomElement>().Distinct(),
    ];

    /// <summary>
    /// What <c>elementFromPoint</c> of <paramref name="scope"/> answers: the element that a press at the point goes
    /// to, as it is seen from there. It is the topmost one, or an area of its map (DomBridge/ImageMaps.cs).
    /// </summary>
    private DomElement? ElementAt(DomNode scope, double x, double y) =>
        HitTestDocumentPoint(scope, x, y, (root, atX, atY, shifts) => TargetAt(HitTest(root, atX, atY, shifts)[0], atX, atY, shifts)) is { } target
            ? Retarget(target, scope) as DomElement
            : null;

    /// <summary>
    /// The elements under <paramref name="root"/> that cover a point, topmost first, those in shadow trees
    /// included.
    /// </summary>
    /// <remarks>
    /// <b>It went by the children of each element</b>, and so stopped at the host of a shadow tree: whatever of a
    /// component was pressed, its host was hit, and no button in one could be clicked. It goes by what is drawn
    /// now. Where the renderer draws the text of a host in place of the slot that shows it, the slot is hit.
    /// </remarks>
    /// <param name="shifts">How far everything is from where the layout has it, for whoever asks.</param>
    private List<DomElement> HitTest(DomElement root, double x, double y, Shifts shifts)
    {
        var hits = new List<DomElement>();
        CollectHitTestMatches(root, Shown.Visible, goesByItself: false, x, y, shifts, hits);

        // The root is hit where nothing else is, also when it is hidden or takes no pointer events (measured).
        if (!hits.Contains(root))
            hits.Add(root);

        hits = InPaintOrder(root, hits);
        if (SlotOfTextIn(hits[0]) is { } slot && IsElementRenderedForHitTesting(slot) && TakesPointerEvents(slot))
            hits.Insert(0, slot);

        return hits;
    }

    /// <param name="around">How the element that <paramref name="element"/> is drawn in is shown.</param>
    /// <param name="goesByItself">Whether that is in anything that goes somewhere by itself (<see cref="Shifts.MayGoByItself"/>).</param>
    private void CollectHitTestMatches(DomElement element, Shown around, bool goesByItself, double x, double y, Shifts shifts, List<DomElement> hits)
    {
        var shown = ShownIn(around, element);
        goesByItself |= shifts.MayGoByItself(element);
        var content = DrawnContentOf(element);
        for (var i = content.ChildNodes.Count - 1; i >= 0; i--)
        {
            // Only element children are hit-test candidates (skip text/comment).
            if (ChildAt(content, i) is DomElement child && !child.TagName.StartsWith('#'))
                CollectHitTestMatches(child, shown, goesByItself, x, y, shifts, hits);
        }

        if (IsElementHitTestCandidate(element, shown, goesByItself, x, y, shifts))
            hits.Add(element);
    }

    private bool IsElementHitTestCandidate(DomElement element, Shown shown, bool goesByItself, double x, double y, Shifts shifts)
    {
        if (shown != Shown.Visible)
            return false;

        // A group draws nothing itself: what is in it is hit, and between that what is behind it (measured).
        if (IsTableStructuralHitTestOnlyElement(element) || IsSvgGroupElement(element))
            return false;

        if (OwnPointerEvents(element) == false)
            return false;

        // Every element of the page comes this far with every move of the pointer, and few of them can be at the point.
        var rect = shifts.AsLargeAsShown(element, GetHitTestRectForElement(element));
        if (rect.Width <= 0 || rect.Height <= 0 || !goesByItself && !shifts.CanCover(rect, x, y))
            return false;

        // The two that climb come last, for those that are.
        var shift = shifts.Of(element);
        rect = (rect.Left + shift.X, rect.Top + shift.Y, rect.Width, rect.Height);
        return Covers(rect, x, y) &&
               IsPointInsideRoundedHitRect(element, rect, x, y) &&
               !IsClippedAwayAt(element, x, y, shifts) &&
               TakesPointerEvents(element);
    }

    private static bool Covers((double Left, double Top, double Width, double Height) rect, double x, double y) =>
        x >= rect.Left && x < rect.Left + rect.Width && y >= rect.Top && y < rect.Top + rect.Height;

    /// <summary>How a box's containing block is found, which decides the ancestors whose clips it escapes.</summary>
    private enum ClipEscape
    {
        /// <summary>An in-flow, floated or relatively positioned box: every ancestor clips it.</summary>
        None,

        /// <summary>An absolutely positioned box: the ancestors below its positioned containing block do not.</summary>
        ToPositionedAncestor,

        /// <summary>A fixed box: only a transformed or contained ancestor, its containing block, and those that clip that.</summary>
        ToTransformedAncestor,
    }

    /// <summary>
    /// Whether an ancestor's overflow clip hides <paramref name="element"/> at (<paramref name="x"/>,
    /// <paramref name="y"/>): the point is outside the clip of an ancestor that clips the element.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The hit test took an element's whole box</b>, however much of it an ancestor clipped away.
    /// reCAPTCHA's image challenge shows one picture across its tiles: each tile's image is the whole
    /// picture, three or four times the tile's size, shifted so that the tile's <c>overflow: hidden</c>
    /// wrapper shows its part. Every one of those images covered the whole grid, and the last tile's,
    /// painted last, took every press: a click on any tile selected the last one. Chromium hits the image
    /// of the tile clicked (measured).
    /// </para>
    /// <para>
    /// <b>Which ancestors clip a box</b> (CSS Overflow 3 §3; CSS Containment 2 §3.3): those whose
    /// <c>overflow</c> is not <c>visible</c> on an axis, or that contain their paint, on the box's chain
    /// of containing blocks. An absolutely positioned box's containing block is its nearest positioned,
    /// transformed or contained ancestor, so it escapes the clips of the ancestors below that; a fixed
    /// box's is its nearest transformed or contained ancestor, or the viewport. <c>overflow</c> applies to
    /// neither a non-atomic inline box (measured: it clips nothing) nor a table's rows, columns and their
    /// groups, which are no block containers; a <c>display: contents</c> element has no box. A table and
    /// a table cell clip (measured).
    /// </para>
    /// <para>
    /// <b>The clip</b> is the ancestor's padding box, after its own transforms and its ancestors': a
    /// selected reCAPTCHA tile's wrapper is scaled down, and clips to the box it is drawn in. The root
    /// element's overflow is the viewport's, and so is the body's while the root's is visible
    /// (CSS Overflow 3 §3.3), so neither clips as a box. Rounded corners are not followed: the clip is
    /// the padding box's rectangle.
    /// </para>
    /// </remarks>
    private bool IsClippedAwayAt(DomElement element, double x, double y, Shifts shifts)
    {
        foreach (var (box, props) in BoxesAround(element))
        {
            if (IsDocumentElement(box) || !OverflowAppliesTo(box, props))
                continue;

            var shift = shifts.Of(box);
            if (!IsInsideOverflowClip(box, props, x - shift.X, y - shift.Y, shifts))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The boxes <paramref name="element"/> is laid out in, from the inside out, with their styles: those on its
    /// chain of containing blocks, whose <c>overflow</c> clips and scrolls it. The root element is the last, and
    /// stands for the viewport -- unless a fixed box is on the way, which the viewport does not scroll.
    /// </summary>
    /// <remarks>
    /// What is in the top layer is laid out in the viewport, whatever is around it: its ancestors neither clip nor
    /// scroll it (measured).
    /// </remarks>
    private IEnumerable<(DomElement Box, Dictionary<string, string> Props)> BoxesAround(DomElement element)
    {
        var inTopLayer = IsInTopLayer(element);
        var escape = ClipEscapeOf(element, GetComputedProps(element));
        for (var ancestor = DrawnParentOf(element); ancestor is not null; ancestor = DrawnParentOf(ancestor))
        {
            var props = GetComputedProps(ancestor);
            if (IsDocumentElement(ancestor))
            {
                if (escape != ClipEscape.ToTransformedAncestor)
                    yield return (ancestor, props);
                yield break;
            }

            var display = DisplayOf(props);
            if (inTopLayer || display == "contents")
                continue;

            var inline = display is "" or "inline";
            var containsBox = escape switch
            {
                ClipEscape.ToPositionedAncestor => EstablishesContainingBlock(props) || ClipEscapeOf(ancestor, props) != ClipEscape.None,
                ClipEscape.ToTransformedAncestor => !inline && ContainsFixedBoxes(props),
                _ => true,
            };
            if (!containsBox)
                continue;

            yield return (ancestor, props);

            inTopLayer = IsInTopLayer(ancestor);
            escape = ClipEscapeOf(ancestor, props);
        }
    }

    /// <summary>Whether what is fixed is so in an element with <paramref name="props"/>, and not in the window.</summary>
    private static bool ContainsFixedBoxes(Dictionary<string, string> props) => CssContainingBlock.CreatedByTransformContainOrWillChange(
        props.GetValueOrDefault("transform"),
        props.GetValueOrDefault("contain"),
        props.GetValueOrDefault("will-change"));

    /// <summary>
    /// What <paramref name="element"/> escapes by its <c>position</c>. The bridge's styles leave out what the user
    /// agent's sheet gives it: a dialog is absolute, and what is in the top layer fixed, where nothing is in the
    /// flow whatever <c>position</c> it asks for (CSS Position 4 §3.1).
    /// </summary>
    private ClipEscape ClipEscapeOf(DomElement element, Dictionary<string, string> props) =>
        props.GetValueOrDefault("position")?.Trim().ToLowerInvariant() switch
        {
            "absolute" => ClipEscape.ToPositionedAncestor,
            "fixed" => ClipEscape.ToTransformedAncestor,
            null or "" when IsInTopLayer(element) => ClipEscape.ToTransformedAncestor,
            null or "" when element.TagName.Equals("dialog", StringComparison.OrdinalIgnoreCase) => ClipEscape.ToPositionedAncestor,
            _ => IsInTopLayer(element) ? ClipEscape.ToPositionedAncestor : ClipEscape.None,
        };

    /// <summary>The <c>display</c> of <paramref name="props"/>. <c>GetComputedProps</c> has seeded the user agent's, so an absent one is the initial <c>inline</c>.</summary>
    private static string DisplayOf(Dictionary<string, string> props) =>
        props.GetValueOrDefault("display")?.Trim().ToLowerInvariant() ?? "inline";

    /// <summary>Whether <paramref name="element"/> is a box that <c>overflow</c> applies to: no inline box, and no row or column of a table.</summary>
    private bool OverflowAppliesTo(DomElement element, Dictionary<string, string> props) =>
        DisplayOf(props) is var display && !IsTableTrackDisplay(display) &&
        (display is not ("" or "inline") || IsMadeABlock(element, props));

    /// <summary>
    /// Whether where <paramref name="element"/> is laid out makes a block of it, whatever its <c>display</c>: out of
    /// the flow, floated, or as an item of a flex or grid box (CSS Display 3 §2.7).
    /// </summary>
    private bool IsMadeABlock(DomElement element, Dictionary<string, string> props) =>
        ClipEscapeOf(element, props) != ClipEscape.None ||
        props.GetValueOrDefault("float")?.Trim().ToLowerInvariant() is "left" or "right" ||
        DrawnParentOf(element) is { } parent && LaysOutItems(GetComputedProps(parent));

    /// <summary>Whether a box with <paramref name="props"/> lays out its children as the items of a flex or grid box.</summary>
    private static bool LaysOutItems(Dictionary<string, string> props) =>
        DisplayOf(props) is "flex" or "inline-flex" or "grid" or "inline-grid";

    private static bool IsTableTrackDisplay(string display) =>
        display is "table-row" or "table-row-group" or "table-header-group" or "table-footer-group" or "table-column" or "table-column-group";

    /// <summary>
    /// Whether (<paramref name="x"/>, <paramref name="y"/>) is inside what <paramref name="ancestor"/> shows of
    /// its content: on each axis its overflow clips, inside its padding box as it is drawn.
    /// </summary>
    private bool IsInsideOverflowClip(DomElement ancestor, Dictionary<string, string> props, double x, double y, Shifts shifts)
    {
        var (clipsX, clipsY) = OverflowClipAxes(ancestor, props);
        if (!clipsX && !clipsY)
            return true;

        // The hit test already keeps to the bounds of the viewport.
        if (IsOverflowOfViewport(ancestor))
            return true;

        if (!TryGetSharedLayoutGeometry(ancestor, out var geometry))
            return true;

        var padding = geometry.PaddingBox;
        var (_, _, across, down) = shifts.AsLargeAsShown(ancestor, (0, 0, geometry.BorderBox.Width, geometry.BorderBox.Height));
        var (left, top, width, height) = ApplyTransformChain(ancestor,
            (padding.Left, padding.Top, padding.Width + across - geometry.BorderBox.Width, padding.Height + down - geometry.BorderBox.Height));
        return (!clipsX || x >= left && x < left + width) &&
               (!clipsY || y >= top && y < top + height);
    }

    /// <summary>Whether the <c>overflow</c> of <paramref name="element"/> went to the viewport: it is the body, and the root has none of its own (CSS Overflow 3 §3.3).</summary>
    private bool IsOverflowOfViewport(DomElement element) =>
        ParentEl(element) is { } root && IsDocumentElement(root) && IsViewportBodyElement(element, root) &&
        OverflowClipAxes(root, GetComputedProps(root)) is (false, false);

    /// <summary>
    /// The axes on which <paramref name="element"/> cuts off what is in it: each whose <c>overflow</c> is not
    /// <c>visible</c>, and both when paint is contained.
    /// </summary>
    private (bool X, bool Y) OverflowClipAxes(DomElement element, Dictionary<string, string> props)
    {
        var contain = props.GetValueOrDefault("contain") ?? string.Empty;
        if (contain.Contains("paint", StringComparison.OrdinalIgnoreCase) ||
            contain.Contains("strict", StringComparison.OrdinalIgnoreCase) ||
            contain.Contains("content", StringComparison.OrdinalIgnoreCase))
        {
            return (true, true);
        }

        var (x, y) = UsedOverflowOf(element, props);
        return (x != "visible", y != "visible");
    }

    /// <summary>
    /// The <c>overflow</c> of <paramref name="element"/> on each axis as Chromium computes it. Whether a box clips,
    /// whether it scrolls, what it lets out of it and what <c>getComputedStyle()</c> says of it all go by this.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>visible</c> beside an axis that scrolls is <c>auto</c>, so <c>overflow-x: hidden</c> alone makes a box that
    /// scrolls down as well (CSS Overflow 3 §3.1). <c>clip</c> stays <c>clip</c> there: the box scrolls on the other
    /// axis alone (measured; the specification has it <c>hidden</c>).
    /// </para>
    /// <para>
    /// The style engine leaves this to the bridge, as its styles have nothing of the user agent's sheet, which counts
    /// on an axis the page says nothing of: a modal dialog, a popover and a text area are <c>auto</c>, and a list box
    /// is <c>scroll</c> on the axis its rows follow each other on and <c>hidden</c> on the other. A text area is never
    /// <c>visible</c>, even where the page says so (measured).
    /// </para>
    /// <para>
    /// A table does not scroll. It is <c>hidden</c> when that is what it has on both axes, and <c>visible</c> with
    /// anything else that would make it scroll on one (measured).
    /// </para>
    /// </remarks>
    private (string X, string Y) UsedOverflowOf(DomElement element, Dictionary<string, string> props)
    {
        var isTextArea = element.TagName.Equals("textarea", StringComparison.OrdinalIgnoreCase);
        var (defaultX, defaultY) =
            isTextArea || HasAttr(element, "popover") || IsModalDialog(element) ? ("auto", "auto")
            : !IsSelectListBox(element) ? ("visible", "visible")
            : CssWritingMode.IsVertical(props.GetValueOrDefault("writing-mode")) ? ("scroll", "hidden")
            : ("hidden", "scroll");

        var x = Keyword(GetOverflowAxisValue(props, vertical: false), defaultX);
        var y = Keyword(GetOverflowAxisValue(props, vertical: true), defaultY);
        if (DisplayOf(props) is "table" or "inline-table" && (Scrolls(x) || Scrolls(y)))
            return (x, y) is ("hidden", "hidden") ? (x, y) : ("visible", "visible");

        return (x == "visible" && (isTextArea || Scrolls(y)) ? "auto" : x, y == "visible" && (isTextArea || Scrolls(x)) ? "auto" : y);

        static string Keyword(string? declared, string byDefault) =>
            string.IsNullOrWhiteSpace(declared) ? byDefault : declared.Trim().ToLowerInvariant();
    }

    /// <summary>Whether a box with <paramref name="overflow"/> on an axis scrolls there: by the user, or by a script alone when it is <c>hidden</c>.</summary>
    private static bool Scrolls(string overflow) => overflow is "hidden" or "scroll" or "auto";

    private (double Left, double Top, double Width, double Height) GetHitTestRectForElement(DomElement element)
    {
        if (IsDocumentElement(element))
            return ViewportRectOf(element);

        if (TryGetListItemMarkerHitTestRect(element, out var listItemRect))
            return listItemRect;

        // An SVG shape's rect comes from its own geometry attributes, not from the CSS box tree it
        // is not in — see LayoutMetrics.Svg.cs. Without this every shape measured 0×0, the
        // empty-rect guard in IsElementHitTestCandidate dropped it, and a group's union-of-children
        // had nothing to union, so hit testing stopped at the <svg> root.
        if (TryGetSvgClientRect(element, out var svgRect))
            return svgRect;

        if (IsSvgTextContentElement(element) &&
            TryGetSvgTextHitTestRect(element, out var svgTextRect))
        {
            return svgTextRect;
        }

        if (IsSvgTextContentElement(element) &&
            TryGetSvgChildrenUnionRect(element, out var svgTextChildrenRect))
        {
            return svgTextChildrenRect;
        }

        return DocumentRectOf(element);
    }

    private bool TryGetListItemMarkerHitTestRect(DomElement element,
        out (double Left, double Top, double Width, double Height) rect)
    {
        rect = default;
        var props = GetComputedProps(element);
        if (!IsOutsideListItemMarkerCandidate(element, props))
            return false;

        var (Left, Top, Width, Height) = DocumentRectOf(element);
        if (Width <= 0 || Height <= 0)
            return false;

        var markerExtent = EstimateOutsideListMarkerExtent(element, props);
        if (markerExtent <= 0)
            return false;

        var isVertical = CssWritingMode.IsVertical(props.GetValueOrDefault("writing-mode"));
        if (isVertical)
        {
            rect = (Left, Top - markerExtent, Width, Height + markerExtent);
            return true;
        }

        rect = IsRightToLeft(element) ? (Left, Top, Width + markerExtent, Height)
            : (Left - markerExtent, Top, Width + markerExtent, Height);
        return true;
    }

    private double EstimateOutsideListMarkerExtent(DomElement element, IReadOnlyDictionary<string, string> props)
    {
        var fontSize = Math.Max(8, ResolveFontSizeForElement(element));
        var listStyleType = props.GetValueOrDefault("list-style-type");
        var listStyleImage = props.GetValueOrDefault("list-style-image");
        var markerCore = !string.IsNullOrWhiteSpace(listStyleImage) &&
                         !string.Equals(listStyleImage, "none", StringComparison.OrdinalIgnoreCase)
            ? Math.Max(16, fontSize)
            : string.Equals(listStyleType, "decimal", StringComparison.OrdinalIgnoreCase)
                ? fontSize * 2
                : fontSize;

        return Math.Min(40, markerCore + 8);
    }

    private bool IsPointInsideRoundedHitRect(DomElement element,
        (double Left, double Top, double Width, double Height) rect,
        double x, double y)
    {
        var radius = GetUniformHitTestBorderRadius(element, rect.Width, rect.Height);
        if (radius <= 0)
            return true;

        var rx = Math.Min(radius, rect.Width / 2);
        var ry = Math.Min(radius, rect.Height / 2);
        if (rx <= 0 || ry <= 0)
            return true;

        var localX = x - rect.Left;
        var localY = y - rect.Top;
        if (localX < 0 || localY < 0 || localX >= rect.Width || localY >= rect.Height)
            return false;

        return !IsPointInsideRoundedCorner(localX, localY, rx, ry, rect.Width, rect.Height, top: true, left: true) &&
               !IsPointInsideRoundedCorner(localX, localY, rx, ry, rect.Width, rect.Height, top: true, left: false) &&
               !IsPointInsideRoundedCorner(localX, localY, rx, ry, rect.Width, rect.Height, top: false, left: true) &&
               !IsPointInsideRoundedCorner(localX, localY, rx, ry, rect.Width, rect.Height, top: false, left: false);
    }

    private bool IsPointInsideRoundedCorner(double localX, double localY,
        double rx, double ry, double width, double height, bool top, bool left)
    {
        var cornerLeft = left ? 0 : width - rx;
        var cornerTop = top ? 0 : height - ry;
        if (localX < cornerLeft || localX >= cornerLeft + rx || localY < cornerTop || localY >= cornerTop + ry)
            return false;

        var centerX = left ? rx : width - rx;
        var centerY = top ? ry : height - ry;
        var normalizedX = (localX - centerX) / rx;
        var normalizedY = (localY - centerY) / ry;
        return normalizedX * normalizedX + normalizedY * normalizedY > 1;
    }

    private double GetUniformHitTestBorderRadius(DomElement element, double width, double height)
    {
        var rawRadius = GetComputedProps(element).GetValueOrDefault("border-radius");
        if (string.IsNullOrWhiteSpace(rawRadius) || string.Equals(rawRadius, "0", StringComparison.Ordinal))
            return 0;

        var firstToken = rawRadius
            .Split([' ', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstToken))
            return 0;

        return ParseCssLengthToPixelsWithViewport(firstToken, element, percentageBasis: Math.Min(width, height));
    }

    /// <summary>How an element is shown, which what is drawn in it takes on.</summary>
    private enum Shown
    {
        /// <summary>Not at all, for a <c>display: none</c> or a closed details, on it or around it. Nothing in it is shown either.</summary>
        No,

        /// <summary>It is <c>visibility: hidden</c> or <c>collapse</c>, and what is in it is too, unless it is made visible itself.</summary>
        Hidden,

        Visible,
    }

    /// <summary>How <paramref name="element"/> is shown in something that is shown as <paramref name="around"/> says.</summary>
    /// <remarks>
    /// <b>Anything hidden around an element hid it</b>, also when it is made visible itself. Chromium hits and
    /// focuses such an element (measured): <c>visibility</c> is inherited, and its own value is what counts.
    /// </remarks>
    private Shown ShownIn(Shown around, DomElement element)
    {
        if (around == Shown.No || IsHiddenByDetails(element))
            return Shown.No;

        var props = GetComputedProps(element);
        if (string.Equals(props.GetValueOrDefault("display"), "none", StringComparison.OrdinalIgnoreCase))
            return Shown.No;

        return props.GetValueOrDefault("visibility")?.Trim().ToLowerInvariant() switch
        {
            "hidden" or "collapse" => Shown.Hidden,

            // GetComputedProps looks for what is inherited up to the root of the element's own tree. In a shadow
            // tree it says `visible` for an `inherit` when nothing in there is set, however the host is.
            "visible" when around == Shown.Visible ||
                           DeclaredValueOf(element, "visibility") is not (null or "inherit" or "unset" or "revert" or "revert-layer") => Shown.Visible,
            _ => around,
        };
    }

    /// <summary>Whether <paramref name="element"/> is displayed, with all that it is drawn in, and is visible.</summary>
    private bool IsElementRenderedForHitTesting(DomElement element)
    {
        var path = new Stack<DomElement>();
        for (var current = element; current is not null; current = DrawnParentOf(current))
            path.Push(current);

        var shown = Shown.Visible;
        foreach (var current in path)
            shown = ShownIn(shown, current);

        return shown == Shown.Visible;
    }

    /// <summary>
    /// Whether the <c>pointer-events</c> of <paramref name="element"/> let it be hit: its own, or else those of the
    /// nearest element it is drawn in that has some.
    /// </summary>
    /// <remarks>
    /// <b>Only its own counted.</b> What is in an element with <c>pointer-events: none</c> was hit, where Chromium
    /// hits what is behind it (measured): the property is inherited.
    /// </remarks>
    private bool TakesPointerEvents(DomElement element)
    {
        var inheriting = new List<DomElement>();
        for (var current = element; current is not null; current = DrawnParentOf(current))
        {
            // GetComputedProps has nothing for an `initial`, as if nothing was set, and that is `auto` again.
            if (OwnPointerEvents(current) is { } takes)
                return takes || inheriting.Exists(inner => DeclaredValueOf(inner, "pointer-events") == "initial");

            inheriting.Add(current);
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="element"/> can be hit by the <c>pointer-events</c> it is given itself, which in SVG an
    /// attribute can do; null when it is given none that are valid, and inherits them.
    /// </summary>
    private bool? OwnPointerEvents(DomElement element)
    {
        var value = GetComputedProps(element).GetValueOrDefault("pointer-events") ??
                    (element.NamespaceUri == DomNamespaces.Svg ? GetAttr(element, "pointer-events") : null);
        return value?.Trim().ToLowerInvariant() switch
        {
            "none" => false,
            "auto" or "all" or "visible" or "visiblepainted" or "visiblefill" or "visiblestroke" or
                "painted" or "fill" or "stroke" or "bounding-box" => true,
            _ => null,
        };
    }

    /// <summary>
    /// What <paramref name="element"/> itself is given for <paramref name="property"/>, as it is written: by its
    /// <c>style</c>, or else by a style sheet, or null.
    /// </summary>
    private string? DeclaredValueOf(DomElement element, string property) =>
        InlineStyleForRead(element).TryGetValue(property, out var value) ||
        CollectMatchedRuleProperties(element).TryGetValue(property, out value)
            ? CssPriority.Strip(value).ToLowerInvariant()
            : null;

    private bool DocumentHasViewport(DomElement documentElement)
    {
        var docRoot = GetOwningDocument(documentElement);
        // The owning document comes from the canonical tree, not OwnerDocRoot.
        // The main document and rendered nested browsing contexts (iframe/object/frame — reachable
        // through a container frame in the content-document map) have a viewport. This replaces the
        // former heuristic that relied on regime-A iframe nodes carrying a null OwnerDocRoot: those
        // content documents share the CreateBrowsingContextDocument HasViewport=false marker with
        // detached programmatic documents, so the frame-container test is what distinguishes them.
        if (ReferenceEquals(docRoot, _document) || GetFrameForContentDocument(docRoot) != null)
            return true;

        // A detached programmatic document (createDocument/createHTMLDocument) is viewport-less.
        return !DocumentStateFor(docRoot).HasViewport.TryGet(out var value) ||
               value is not bool hasViewport ||
               hasViewport;
    }
}

public sealed partial class DomBridge
{
    /// <summary>
    /// One <c>check-layout-th.js</c> geometry assertion evaluated against the
    /// bridge's computed box metrics: the <c>data-*</c> attribute's expected
    /// value alongside the value the bridge computes for the same element.
    /// </summary>
    /// <param name="Element">Human-readable element descriptor (e.g. <c>span.abspos[title=start]</c>).</param>
    /// <param name="Property">The checked geometry property (e.g. <c>offset-y</c>, <c>width</c>).</param>
    /// <param name="Expected">The value declared by the test's <c>data-*</c> attribute.</param>
    /// <param name="Actual">The value the bridge's layout-metrics estimator computes.</param>
    public readonly record struct CheckLayoutAssertion(string Element, string Property, double Expected, double Actual);

    /// <summary>
    /// Evaluates the <c>data-offset-*</c> / <c>data-expected-*</c> /
    /// <c>data-total-*</c> assertions that <c>check-layout-th.js</c> tests carry,
    /// comparing each against the bridge's computed box geometry — the same metrics
    /// (<c>offsetTop</c>, <c>offsetWidth</c>, …) the test's own JavaScript would read.
    /// Returns one entry per declared assertion (the caller decides pass/fail with a
    /// tolerance). The runner uses this to turn an opaque pixel mismatch on a
    /// check-layout test into a precise, font-independent "<c>expected offset-y=15,
    /// got 0</c>" diagnostic.
    /// </summary>
    public IReadOnlyList<CheckLayoutAssertion> EvaluateCheckLayoutAssertions()
    {
        // The whole pass reads one static post-script layout snapshot, so the
        // box-geometry estimators can be memoized for its duration — without this
        // a deep tree's offset queries are exponential and time out (WPT #1113).
        return WithLayoutGeometryCache(() =>
        {
            var results = new List<CheckLayoutAssertion>();
            if (DocumentElement is { } root)
                CollectCheckLayoutAssertions(root, results);
            return results;
        });
    }

    private void CollectCheckLayoutAssertions(Broiler.Dom.DomElement element, List<CheckLayoutAssertion> results)
    {
        foreach (var (attribute, property) in CheckLayoutAttributeMap)
        {
            if (TryGetAttribute(element, attribute, out var raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var expected))
            {
                results.Add(new CheckLayoutAssertion(DescribeElement(element), property, expected, ComputeCheckLayoutMetric(element, property)));
            }
        }

        foreach (var child in ChildElements(element))
            CollectCheckLayoutAssertions(child, results);
    }

    private double ComputeCheckLayoutMetric(Broiler.Dom.DomElement element, string property)
    {
        var isRoot = IsViewportElementForMetrics(element);
        return property switch
        {
            "offset-x" => GetOffsetLeftForDomElement(element),
            "offset-y" => GetOffsetTopForDomElement(element),
            "width" => GetOffsetWidthForDomElement(element, isRoot),
            "height" => GetOffsetHeightForDomElement(element, isRoot),
            "client-width" => GetClientWidthForDomElement(element, isRoot),
            "client-height" => GetClientHeightForDomElement(element, isRoot),
            // check-layout's data-total-{x,y} is offset + border-box size on that axis.
            "total-x" => GetOffsetLeftForDomElement(element) + GetOffsetWidthForDomElement(element, isRoot),
            "total-y" => GetOffsetTopForDomElement(element) + GetOffsetHeightForDomElement(element, isRoot),
            _ => double.NaN,
        };
    }
}
