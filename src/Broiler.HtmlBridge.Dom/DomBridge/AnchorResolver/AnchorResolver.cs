using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Resolves CSS anchor positioning — for elements that use <c>anchor()</c>
/// functions, computes the anchored position from the target anchor element's
/// known CSS position and dimensions and writes the resolved pixel values as
/// inline styles.  Also inserts a backdrop element for modal <c>&lt;dialog&gt;</c>
/// elements.  This allows the static Broiler renderer to produce the correct
/// visual output for tests that rely on CSS anchor positioning (e.g. WPT
/// <c>anchor-position-top-layer-007.html</c>).
/// </summary>
public sealed partial class DomBridge
{
    /// <summary>
    /// Native anchor-placement mode. Default off. When on, the bridge stops pre-baking
    /// <c>position-area</c> into inline pixel styles <em>for the MVP subset</em> —
    /// a box with <c>position-area</c>, an explicit dashed-ident <c>position-anchor</c>,
    /// a non-inline containing block, no intervening scroll container, and no
    /// <c>position-try</c>/<c>anchor()</c> — leaving that box's
    /// <c>position-area</c>/<c>anchor-name</c>/<c>position-anchor</c> CSS intact so the
    /// Broiler.Layout engine's anchor-placement post-pass (gated by
    /// <c>Broiler.Layout.Engine.NativeAnchorPlacement.Enabled</c>) places it during the
    /// final render. Boxes outside the MVP subset stay on the bridge path: they are
    /// baked as usual and marked <c>position-area: none</c> inline so the engine
    /// post-pass skips them. When off, every box is baked exactly as today.
    /// Internal: driven by the WPT runner lever and tests; off in production until the
    /// cutover is complete.
    /// </summary>
    internal bool NativeAnchorPlacement { get; set; }

    /// <summary>
    /// Native visual-viewport mode. When on, the bridge stops
    /// depending on the DOM `zoom` bake for the document-root pinch-zoom of the geometry read model:
    /// it sets <c>Broiler.Layout.Engine.NativeAnchorPlacement.VisualViewportScale</c> around the
    /// shared geometry snapshot (so the extracted <c>BoxGeometry</c> is scaled natively — requires
    /// <c>patches/0006-html-visual-viewport-extraction-scale.patch</c>), and folds the same scale
    /// into <see cref="GetUsedZoomForElement"/> as a root-level zoom so <c>offset*</c> divides it
    /// back out and <c>getBoundingClientRect</c> keeps it (CSSOM-View: pinch-zoom is a root zoom in
    /// this model). **On by default now that patch 0006 is applied and pinned** — the extraction scale
    /// and the read-path fold are inverse halves of one balance, and with 0006 at the pinned SHA both
    /// are live, so the native pinch-zoom read model is authoritative. Inert for a non-pinch page
    /// (<c>HasActiveVisualViewport()</c> is false unless the page sets <c>visualViewport.scale &gt; 1</c>),
    /// so the blast radius is pinch-zoomed pages only. The WPT-runner render `zoom` bake path
    /// (<c>ApplyVisualViewportSerializationState</c>, called only from <c>ResolveAnchorPositions</c>) is
    /// a separate path and is untouched.
    /// </summary>
    internal bool NativeVisualViewport { get; set; } = true;

    /// <summary>
    /// Native top-layer paint. When on, the bridge stamps a
    /// benign <c>data-broiler-top-layer</c> order marker on open modal dialogs, open popovers,
    /// and synthesized <c>::backdrop</c>s (<c>Dialogs.cs</c>). The Broiler.Layout
    /// <c>FragmentTreeBuilder</c> projects it to <see cref="Broiler.Layout.IR.Fragment.TopLayerOrder"/>,
    /// and the renderer's native top-layer paint pass (<c>PaintWalker.PaintTopLayer</c>) paints
    /// those boxes above every ordinary stacking context — the correct CSS Position 4 §top-layer
    /// behaviour, replacing the bridge's approximate very-large-z-index emulation. <b>On by
    /// default (cutover 2026-07-21):</b> the renderer's native top-layer paint pass is applied and
    /// pinned, so the default bridge stamps the marker and the engine paints the top layer. The
    /// very-large-z-index emulation is retained as a gated fallback (set this flag off — e.g. the
    /// WPT runner ties it to <see cref="NativeAnchorPlacement"/>, and <c>BROILER_WPT_NATIVE_ANCHOR=0</c>
    /// forces the whole native path off for rollback).
    /// </summary>
    internal bool NativeTopLayer { get; set; } = true;

    /// <summary>
    /// Native <c>::backdrop</c>. When on, the bridge stops
    /// synthesizing a backdrop <c>&lt;div&gt;</c> in <c>InsertDialogBackdrops</c> and instead
    /// stamps the resolved backdrop background (<c>data-broiler-backdrop</c>) on the top-layer
    /// element; the renderer generates the <c>::backdrop</c> box natively
    /// (<c>Broiler.HTML DomParser.GenerateNativeBackdrops</c>, applied and pinned). <b>On by default
    /// (cutover 2026-07-21).</b> The synthesized <c>&lt;div&gt;</c> path is retained as a gated
    /// fallback for two cases that still need it: author <c>::backdrop</c> position-try-fallbacks
    /// (the native box does not run the position-try pass, so <c>InsertDialogBackdrops</c> routes
    /// only those through the <c>&lt;div&gt;</c>), and rollback (set this off). The WPT runner keeps
    /// its own lever default-off until the full WPT <c>::backdrop</c> reftest corpus is swept.
    /// Requires <see cref="NativeTopLayer"/> to also be on (the native backdrop is painted by the
    /// top-layer pass).
    /// </summary>
    internal bool NativeBackdrop { get; set; } = true;

    /// <summary>
    /// Resolves <c>anchor()</c> function values and inserts <c>::backdrop</c>
    /// placeholder elements for modal dialogs.  Must be called after script
    /// execution and before serialization.
    /// </summary>
    /// <param name="viewportWidth">Viewport width in pixels (default 1024).</param>
    /// <param name="viewportHeight">Viewport height in pixels (default 768).</param>
    public void ResolveAnchorPositions(int viewportWidth = 1024, int viewportHeight = 768)
    {
        // The live tree carries the bakes from here on, so a render projection of it must not
        // resolve them a second time (ResolveTopLayerAndAnchorsForRender).
        _anchorPassAppliedToLiveTree = true;

        // Serialize-time bakes mutate the live tree (SetAttr / element replacement / backdrop
        // insertion) as an implementation detail of render. Suppress script-observable mutation
        // delivery so these do not deliver spurious records to — or synchronously re-enter — a
        // registered MutationObserver mid-render.
        using var mutationSuppression = SuppressMutationDelivery();

        // -1. CSS Content 3 element replacement: when the root element's
        //     `content` computes to a replaced value (an image), the root is
        //     replaced by that image and its descendants generate no boxes —
        //     so, per CSS Backgrounds 3 §body-background, the body background
        //     no longer propagates to the canvas.  Reproduce this by replacing
        //     the document body with a single <img> at the origin.
        ReplaceRootWithReplacedContent();

        // -1b. The same element replacement for non-root elements: the element renders the
        //      image and its children generate no boxes. Must precede the dialog/popover
        //      passes below so a modal <dialog> inside a replaced element is never hoisted
        //      into the top layer (WPT modal-dialog-in-replaced-renderer).
        ReplaceElementsWithReplacedContent();

        // -1c. An <object> with an image resource is a replaced element showing that resource;
        //      its children are fallback and must not render. Also precedes the dialog passes so
        //      a modal <dialog> in the fallback is never hoisted into the top layer
        //      (WPT modal-dialog-in-object).
        ReplaceImageObjectsWithResource();

        // 0. Apply UA default position:fixed to modal dialogs before anchor
        //    resolution, since browsers treat top-layer elements as fixed.
        ApplyDialogUAPositioning(Elements);
        ApplyPopoverUAPositioning(Elements);

        // 1. Build an anchor registry from CSS rules with anchor-name.
        var anchorRegistry = new Dictionary<string, AnchorInfo>(StringComparer.Ordinal);
        BuildAnchorRegistry(anchorRegistry);

        // Also register anchors from inline styles (e.g. set via JS).
        BuildInlineAnchorRegistry(anchorRegistry);

        // 1b. Parse @position-try at-rules from stylesheets.
        var positionTryRules = ParsePositionTryRules();

        // 2. Resolve anchor() function values on elements. Native mode passes the
        //    parsed @position-try rules so the anchor()-inset MVP gate can hand off a
        //    position-try box only when the engine has its fallback rules (via the
        //    NativeAnchorPlacement.PositionTryRules channel).
        ResolveAnchorFunctions(DocumentElement, anchorRegistry, positionTryRules);

        // 3. Resolve position-area values on anchored elements.
        //    Collects scroll containers that need position:relative but defers stamping it
        //    (step 3e) until after the deferred DOM moves, tagging each anchor-induced scroller
        //    with data-broiler-anchor-cb so the engine's native position-visibility pass still
        //    treats it as an intervening clip container.
        var scrollContainersNeedingRelative = new HashSet<DomElement>();
        var deferredDomMoves = new List<(DomElement element, DomElement oldParent, DomElement newParent)>();
        // Native mode makes this a per-element decision: MVP-subset boxes are
        // left un-baked (their CSS survives for the engine post-pass) while every other
        // box is baked as usual — see ResolvePositionAreaValues.
        ResolvePositionAreaValues(
            DocumentElement, anchorRegistry, scrollContainersNeedingRelative,
            deferredDomMoves);

        // 3a2. align-self/justify-self: anchor-center on elements with position-anchor but no
        //      position-area is centred natively by the engine post-pass
        //      (CssBox.TryApplyAnchorCenter), so the align-self/justify-self + position-anchor
        //      CSS reaches the render un-baked — the bridge does not pre-bake it.

        // 3b. Resolve position-try-fallbacks for elements whose base
        //     style overflows the containing block.
        ResolvePositionTryFallbacks(DocumentElement, anchorRegistry, positionTryRules);

        // 3c. position-visibility (hide anchor-positioned elements whose anchor is not visible or
        //     does not exist) is resolved natively by the Broiler.Layout engine post-pass
        //     (CssBox.ResolvePositionVisibility); the scroll-container marker stamped in step 3e
        //     gives the engine the pre-position:relative CB view the decision needs. The bridge
        //     pre-bakes no display:none of its own.

        // 3d. Apply deferred DOM moves (inline CB → block ancestor promotion).
        //     Must be done after all position-area resolution is complete
        //     to avoid collection modification during traversal.
        foreach (var (el, oldParent, newParent) in deferredDomMoves)
        {
            RemoveChildFrom(oldParent, el);
            newParent.AppendChild(el);
        }

        // 3d2. Promote any remaining absolutely positioned children of
        //      inline CBs to the block-level ancestor.  This handles
        //      non-position-area elements (like anchor elements) that
        //      the Broiler renderer can't place inside inline boxes.
        PromoteAbsPosFromInlineCBs(DocumentElement);

        // 3e. Now apply deferred position:relative to scroll containers
        //     used as containing blocks by position-area.
        foreach (var sc in scrollContainersNeedingRelative)
        {
            var scProps = GetComputedProps(sc);
            bool alreadyPositioned =
                scProps.TryGetValue("position", out var scPos) &&
                (scPos == "relative" || scPos == "absolute" ||
                 scPos == "fixed" || scPos == "sticky");
            if (!alreadyPositioned)
            {
                BakedInlineStyle(sc)["position"] = "relative";
                // Native mode: mark this scroller so the engine's position-visibility pass knows
                // its position:relative is anchor-induced (not authored) and must still count as an
                // intervening clip container — reproducing the bridge's pre-position:relative CB
                // view without which a static-scroller target would be wrongly kept visible.
                if (NativeAnchorPlacement)
                    SetAttr(sc, "data-broiler-anchor-cb", "1");
            }
        }

        // 4. Insert backdrop elements for modal dialogs.
        InsertDialogBackdrops(
            DocumentElement, viewportWidth, viewportHeight,
            anchorRegistry, positionTryRules);

        // 4b. The same top-layer passes for every nested browsing context: a frame's document is
        //     severed from this tree, so a modal <dialog> inside one is reached only by walking it
        //     separately. See SubDocuments.Loading.cs.
        ApplySubDocumentTopLayer(anchorRegistry, positionTryRules);

        // 5. Fixed-position sizing from opposing insets (e.g. top:0;bottom:0) is resolved
        //    natively by the Broiler.Layout engine (CSS2.1 §10.3.7, incl. the fixed→viewport
        //    containing block and the `inset` shorthand), so the bridge pre-bakes none of it —
        //    see NativeFixedSizingTests for the engine parity.

        // 6. Elements that establish containing blocks via non-position properties
        //    (contain:layout, transform, will-change:transform) are resolved natively by the
        //    Broiler.Layout engine (CssBox.FindPositionedContainingBlock +
        //    EstablishesNonPositionAbsPosContainingBlock), so no bridge pre-bake is needed — the
        //    bridge bakes no position:relative onto those establishers.
        //    See NativeAnchorContainCbWptTests for parity.

        // 7. The stylesheet's anchor-positioning rules (position-area, anchor-name,
        //    position-anchor, anchor()/anchor-size()) are consumed directly by the engine's
        //    native post-pass, so they must reach the renderer un-stripped: the bridge never
        //    rewrites <style> text to strip them.

        // 7a. Persist active visual-viewport pinch-zoom state into the DOM so
        //     the static renderer can reproduce zoomed fixed-position pages.
        ApplyVisualViewportSerializationState();

        // 8. Apply scroll simulation: shift content in scroll containers
        //    where JavaScript set scrollTop/scrollLeft to match Chromium output.
        ApplyScrollSimulation(DocumentElement);

        // 8b. And for every nested browsing context, whose document is severed from the main tree
        //     and so is never reached by the walk above.
        ApplySubDocumentScrollSimulation();

        // Drop any shared-layout-geometry snapshot built for anchor-box geometry
        // (TryGetAnchorLayoutBox) so later live geometry queries lay out fresh —
        // the resolution above mutated the DOM. No-op when the shared path is off.
        ClearSharedGeometrySnapshot();
    }

    /// <summary>
    /// CSS Content 3 §"content" element replacement: when the root element's
    /// computed <c>content</c> is a replaced value (an image <c>url()</c>), the
    /// root element is replaced by that image; its normal children generate no
    /// boxes.  Because the root then has no in-flow body descendant contributing
    /// a background, the body background does not propagate to the canvas
    /// (CSS Backgrounds 3 §body-background).  Broiler does not model non-pseudo
    /// element replacement in layout, so reproduce the visual result here: strip
    /// the root/body backgrounds that would otherwise reach the canvas and
    /// replace the body's contents with a single <c>&lt;img&gt;</c> of the
    /// replaced image, positioned at the initial containing block origin.
    /// </summary>
    private void ReplaceRootWithReplacedContent()
    {
        var html = FindFirstElementByTagName(DocumentElement, "html");
        if (html == null)
            return;

        var content = GetComputedProps(html).GetValueOrDefault("content")?.Trim();
        if (string.IsNullOrEmpty(content))
            return;

        var url = ExtractContentImageUrl(content);
        if (url == null)
            return;

        var body = FindFirstElementByTagName(html, "body");
        if (body == null)
            return;

        // Replacing the root's *contents* does not remove the root's own box, so the root's
        // background still becomes the canvas background (CSS Backgrounds 3 §2.11.1 — WPT
        // css/css-content/element-replacement-root-canvas-bg asserts exactly this, and clearing it
        // here left the canvas white where the reference is aquamarine).
        //
        // The body is a different matter and stays cleared: the root's descendants generate no
        // boxes once it is replaced, so a background on <body> has no box to propagate from and
        // must not reach the canvas (WPT ...-root-canvas-bg-from-body, #1316, pinned by
        // RootContentReplacementTests).
        BakedInlineStyle(body)["margin"] = "0";
        BakedInlineStyle(body)["padding"] = "0";
        BakedInlineStyle(body)["background"] = "none";
        BakedInlineStyle(body)["background-color"] = "transparent";

        ClearChildren(body);

        var img = CreateBridgeElement(
            "img",
            attributes: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["src"] = url,
            });
        body.AppendChild(img);
    }

    /// <summary>
    /// CSS Content 3 §"content" element replacement for non-root elements: an element whose
    /// computed <c>content</c> is a replaced value (an image <c>url()</c>) is replaced by that
    /// image, and — critically — <em>its children generate no boxes</em>.
    /// <para>
    /// Broiler does not model non-pseudo element replacement in layout (see
    /// <see cref="ReplaceRootWithReplacedContent"/>, which reproduces the root case the same
    /// way), so reproduce the visual result here: drop the element's children and give it a
    /// single <c>&lt;img&gt;</c> of the replaced image.
    /// </para>
    /// <para>
    /// Both halves matter for WPT
    /// <c>html/semantics/interactive-elements/the-dialog-element/modal-dialog-in-replaced-renderer</c>,
    /// whose reference is simply the replaced image with no dialog: the image half was missing
    /// (a <c>content:url()</c> div painted nothing), and the child-suppression half is what stops
    /// a nested modal <c>&lt;dialog&gt;</c> from being hoisted into the top layer and painted —
    /// an element inside a replaced renderer generates no box, top layer or not. Runs before
    /// <see cref="ApplyDialogUAPositioning"/> and backdrop synthesis, so the removed dialog is
    /// never stamped into the top layer and no <c>::backdrop</c> is synthesized for it.
    /// </para>
    /// </summary>
    private void ReplaceElementsWithReplacedContent()
    {
        var root = DocumentElement;
        if (root == null)
            return;

        List<(DomElement Element, string Url)>? pending = null;
        CollectContentReplacedElements(root, ref pending, isRoot: true);
        if (pending == null)
            return;

        foreach (var (element, url) in pending)
        {
            ClearChildren(element);

            var img = CreateBridgeElement(
                "img",
                attributes: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["src"] = url,
                });
            element.AppendChild(img);
        }
    }

    /// <summary>
    /// HTML §4.8.4: an <c>&lt;object&gt;</c> whose resource loads is a replaced element showing that
    /// resource; its child content is <em>fallback</em>, rendered only when the resource does not
    /// load. Broiler renders neither half — an <c>&lt;object&gt;</c> with an image resource painted
    /// nothing, while its fallback children (including a modal <c>&lt;dialog&gt;</c>, which was then
    /// hoisted into the top layer) painted regardless. WPT
    /// <c>html/semantics/interactive-elements/the-dialog-element/modal-dialog-in-object</c> needs
    /// both: its reference is the bare <c>&lt;object&gt;</c> showing a green rectangle, with no dialog.
    /// <para>
    /// Reproduce the visual result the same way the sibling <c>content</c> passes do: swap the
    /// fallback for a single <c>&lt;img&gt;</c> of the resource, carrying the object's
    /// <c>width</c>/<c>height</c> across so the replaced box keeps its authored size.
    /// </para>
    /// <para>
    /// Deliberately gated on an explicit <c>type="image/*"</c> attribute. Fallback exists precisely
    /// so a failed resource can degrade, and Acid2 depends on that: its eyes are nested
    /// <c>&lt;object&gt;</c>s whose outer resources must fail
    /// (<c>data:application/x-unknown</c> with no <c>type</c>, and a 404 with
    /// <c>type="text/html"</c>) so the inner fallback shows. None of those carries an
    /// <c>image/*</c> type, so this pass cannot disturb them.
    /// </para>
    /// </summary>
    private void ReplaceImageObjectsWithResource()
    {
        var root = DocumentElement;
        if (root == null)
            return;

        var objects = root.Descendants()
            .OfType<DomElement>()
            .Where(e => e.TagName.Equals("object", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var element in objects)
        {
            if (!TryGetAttribute(element, "type", out var type) ||
                !type.Trim().StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!TryGetAttribute(element, "data", out var data) || string.IsNullOrWhiteSpace(data))
                continue;

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["src"] = data.Trim(),
            };

            // Keep the authored replaced-box size (the object's own width/height).
            if (TryGetAttribute(element, "width", out var width) && !string.IsNullOrWhiteSpace(width))
                attributes["width"] = width.Trim();
            if (TryGetAttribute(element, "height", out var height) && !string.IsNullOrWhiteSpace(height))
                attributes["height"] = height.Trim();

            ClearChildren(element);

            var img = CreateBridgeElement("img", attributes: attributes);
            element.AppendChild(img);
        }
    }

    /// <summary>
    /// Collects, in document order, every element to be replaced by its <c>content</c> image.
    /// Does not descend into a collected element (its subtree is dropped anyway) and skips the
    /// root, which <see cref="ReplaceRootWithReplacedContent"/> owns.
    /// </summary>
    private void CollectContentReplacedElements(
        DomElement element, ref List<(DomElement Element, string Url)>? acc, bool isRoot)
    {
        if (!isRoot &&
            !IsText(element) &&
            !ContentReplacementSkipTags.Contains(element.TagName) &&
            !element.TagName.Equals("html", StringComparison.OrdinalIgnoreCase))
        {
            var content = GetComputedProps(element).GetValueOrDefault("content")?.Trim();
            if (!string.IsNullOrEmpty(content))
            {
                var url = ExtractContentImageUrl(content);
                if (url != null)
                {
                    (acc ??= []).Add((element, url));
                    return; // Subtree generates no boxes — nothing below to collect.
                }
            }
        }

        foreach (var child in ChildElements(element))
            CollectContentReplacedElements(child, ref acc, isRoot: false);
    }

    // Set once ResolveAnchorPositions has baked into the live tree.
    private bool _anchorPassAppliedToLiveTree;

    // The root the anchor and top-layer passes walk: the live document's, or the render projection's
    // while ResolveTopLayerAndAnchorsForRender runs them on it.
    private DomElement? _anchorPassRoot;

    private DomElement AnchorPassRoot => _anchorPassRoot ?? DocumentElement;

    // The boxes that the bridge has placed at their anchor itself, on a render projection; null while it works on the live
    // document. The engine places all others there, and places them again as a host scrolls the page.
    private HashSet<DomElement>? _placedByBridge;

    private IReadOnlyList<DomElement> AnchorPassElements =>
        _anchorPassRoot is { } root ? [.. root.InclusiveDescendants().OfType<DomElement>()] : Elements;

    /// <summary>
    /// The anchor and top-layer passes of <see cref="ResolveAnchorPositions"/>, on a render projection
    /// rather than on the live tree: what an open modal dialog, a showing popover or a fullscreen element
    /// is drawn as -- top-layer boxes above everything, with a <c>::backdrop</c> -- and where an anchored box
    /// goes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Nothing in the window ran them.</b> <see cref="ResolveAnchorPositions"/> was the WPT runner's,
    /// called once on a page that would not run again, and it bakes into the live tree; the window
    /// renders a live page on every change, from <see cref="CreateRenderProjection"/>. So a modal dialog
    /// had no backdrop and painted in its place in the page's stacking order, under a high
    /// <c>z-index</c>, clipped by an <c>overflow: hidden</c> ancestor; and an anchored popover sat at
    /// the place HTML's rules give a popover with no anchor. On the projection the bakes go to elements
    /// that are thrown away with it, and the page is untouched.
    /// </para>
    /// <para>
    /// <b>The renderer places most anchored boxes itself</b>: the window turns on the layout engine's anchor
    /// placement (Broiler.HTML's <c>PlacesAnchoredBoxes</c>) for what it draws and for the geometry its
    /// scripts read, and <see cref="IsMvpNativeAnchorBox"/> leaves those boxes to it. What this adds is what
    /// the engine cannot know: which elements are in the top layer, and a showing popover's implicit anchor
    /// (<see cref="NameImplicitAnchors"/>). Neither needs geometry, so both are written into every projection,
    /// the one a geometry snapshot lays out included -- a script reading a modal dialog's or an anchored
    /// popover's box gets the box that is drawn. The bakes of the boxes the engine does not place, and the
    /// backdrops, read geometry, so they are written only into a projection that is drawn: in a geometry
    /// snapshot's (<see cref="_layoutGeometryPassActive"/>) they would ask for the snapshot being built.
    /// </para>
    /// <para>
    /// <b>A box that the engine places goes with its anchor</b> when a host scrolls the page, and falls back to another
    /// place where it does not fit any more. One that is fixed in the window was placed here instead, for where the page was
    /// scrolled to, and stayed there. What is left to do here is a box with content that a fallback gives other limits for its
    /// size, which the engine does not take from an <c>@position-try</c> rule. The markup says that it goes along
    /// (<see cref="LetGoWithAnchor"/>).
    /// </para>
    /// <para>
    /// Only when the page has a top-layer element or mentions anchor positioning. The rest of
    /// <see cref="ResolveAnchorPositions"/> -- content replacement, inline containing blocks, scroll simulation,
    /// the visual viewport, frames -- is the WPT runner's approximation of things the window renders itself or
    /// not at all.
    /// </para>
    /// </remarks>
    private void ResolveTopLayerAndAnchorsForRender(DomElement projectedRoot)
    {
        if (_anchorPassAppliedToLiveTree)
            return;

        var hasTopLayer = HasTopLayerElement(projectedRoot);
        var usesAnchors = UsesAnchorPositioning(projectedRoot);
        if (!hasTopLayer && !usesAnchors)
            return;

        var drawn = !_layoutGeometryPassActive;
        var previousRoot = _anchorPassRoot;
        var previouslyPlaced = _placedByBridge;
        var snapshotBefore = _sharedGeometrySnapshot;
        _anchorPassRoot = projectedRoot;
        _placedByBridge = [];
        try
        {
            var elements = AnchorPassElements;
            ApplyDialogUAPositioning(elements);
            ApplyPopoverUAPositioning(elements);
            if (usesAnchors)
            {
                StampPageScroll(projectedRoot, drawn);
                NameImplicitAnchors(projectedRoot);
            }

            if (!drawn)
                return;

            var anchorRegistry = new Dictionary<string, AnchorInfo>(StringComparer.Ordinal);
            var positionTryRules = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            if (usesAnchors)
            {
                BuildAnchorRegistry(anchorRegistry);
                BuildInlineAnchorRegistry(anchorRegistry);
                positionTryRules = ParsePositionTryRules();
                ResolveAnchorFunctions(projectedRoot, anchorRegistry, positionTryRules);

                var scrollContainersNeedingRelative = new HashSet<DomElement>();
                var deferredDomMoves = new List<(DomElement element, DomElement oldParent, DomElement newParent)>();
                ResolvePositionAreaValues(projectedRoot, anchorRegistry, scrollContainersNeedingRelative, deferredDomMoves);
                ResolvePositionTryFallbacks(projectedRoot, anchorRegistry, positionTryRules);

                foreach (var (el, oldParent, newParent) in deferredDomMoves)
                {
                    RemoveChildFrom(oldParent, el);
                    newParent.AppendChild(el);
                }

                foreach (var sc in scrollContainersNeedingRelative)
                {
                    var position = GetComputedProps(sc).GetValueOrDefault("position");
                    if (position is not ("relative" or "absolute" or "fixed" or "sticky"))
                        BakedInlineStyle(sc)["position"] = "relative";
                }

                foreach (var box in _placedByBridge)
                    LetGoWithAnchor(box);
                StampAnchoredPlaces();
            }

            if (hasTopLayer)
                InsertDialogBackdrops(projectedRoot, _viewportWidth, _viewportHeight, anchorRegistry, positionTryRules);
        }
        finally
        {
            _anchorPassRoot = previousRoot;
            _placedByBridge = previouslyPlaced;

            // An anchor's box was read from a geometry snapshot of the page as it is; it is not kept,
            // so a script's later geometry read lays the page out afresh, as it did before.
            if (drawn && snapshotBefore is null)
                ClearSharedGeometrySnapshot();
        }
    }

    /// <summary>The markup's word for where the page is scrolled to (Broiler.Layout, <c>CssBox.Scroll.cs</c>).</summary>
    private const string PageScrollAttr = "data-broiler-page-scroll";

    // Where the page was scrolled to when the markup was made that a host draws, and which RenderVersion that is of.
    private (long Version, (double X, double Y) At)? _drawnMarkup;

    // The same for the layout that a geometry snapshot is taken of.
    private (double X, double Y) _laidOutAt;

    /// <summary>
    /// Where the page was scrolled to when its markup was made for a host to draw, or null if the host has to draw it anew. A
    /// box between its button and an edge of the window keeps the size that it was drawn with when the user scrolls, and a
    /// press has to find it with that.
    /// </summary>
    private (double X, double Y)? DrawnAt => _drawnMarkup is { } drawn && drawn.Version == RenderVersion ? drawn.At : null;

    /// <summary>
    /// Has the markup say where the page is scrolled to. Nothing is moved by that, as the host scrolls the page. But the size
    /// of a box between its anchor and an edge of the window goes by it, and so does the place that it fits in.
    /// </summary>
    private void StampPageScroll(DomElement projectedRoot, bool drawn)
    {
        if (drawn)
            _drawnMarkup = (RenderVersion, ViewportScroll);

        var (x, y) = drawn ? ViewportScroll : _laidOutAt;
        if (x != 0 || y != 0)
            SetAttr(projectedRoot, PageScrollAttr, FormattableString.Invariant($"{x} {y}"));
    }

    /// <summary>The markup's word for the axes on which a box goes with its <c>position-anchor</c> (Broiler.Layout, <c>CssBox.AnchoredPlaces.cs</c>).</summary>
    private const string AnchoredAxesAttr = "data-broiler-anchored";

    /// <summary>
    /// Has a box that the bridge has placed go with its anchor. One that is fixed in the window has been placed for where
    /// the page is scrolled to, and is moved back to where it would be on a page that is not: the renderer brings it from
    /// there to where the page is scrolled to then. It keeps its size.
    /// </summary>
    private void LetGoWithAnchor(DomElement element)
    {
        var declared = CollectMatchedRuleProperties(element);
        var style = BakedInlineStyle(element);
        if (style.GetValueOrDefault("position-anchor") is { } name)
            declared["position-anchor"] = name;
        if (AnchorOf(element, declared) is null || AnchoredAxesOf(element, declared) is var (across, down) && !across && !down)
            return;

        SetAttr(element, AnchoredAxesAttr, across && down ? "x y" : across ? "x" : "y");
        if ((style.GetValueOrDefault("position") ?? declared.GetValueOrDefault("position")) != "fixed")
            return;

        if (across)
            MoveBack("left", "right", GetElementScrollOffset(AnchorPassRoot, vertical: false));
        if (down)
            MoveBack("top", "bottom", GetElementScrollOffset(AnchorPassRoot, vertical: true));

        void MoveBack(string start, string end, double scrolled)
        {
            foreach (var (side, by) in new[] { (start, scrolled), (end, -scrolled) })
            {
                if (by != 0 && (style.GetValueOrDefault(side) ?? declared.GetValueOrDefault(side))?.Trim() is { Length: > 0 } inset && inset != "auto")
                    style[side] = FormattableString.Invariant($"calc({inset} + {by}px)");
            }
        }
    }

    /// <summary>
    /// CSS Anchor Positioning's implicit anchor element: a showing popover's invoker -- the
    /// <c>popovertarget</c> button that showed it, or <c>showPopover()</c>'s <c>source</c> -- anchors it
    /// when it takes that for its anchor (<see cref="TakesInvokerForAnchor"/>). The engine knows nothing of
    /// invokers, so the projection names the anchor: the popover's copy takes an <c>anchor-name</c> that the
    /// invoker alone has as its <c>position-anchor</c>, or one minted for it, which the invoker's copy then
    /// carries besides its own.
    /// </summary>
    /// <remarks>Chromium (measured): a popover with <c>position-area: bottom</c>
    /// and no anchor of its own sits under the button that showed it, and at (0, 0) when a script showed it
    /// with no source.</remarks>
    private void NameImplicitAnchors(DomElement projectedRoot)
    {
        if (_renderProjectionTargets is not { } projected)
            return;

        var count = 0;
        List<(DomElement Element, string Name)>? named = null;
        foreach (var element in projectedRoot.InclusiveDescendants().OfType<DomElement>())
        {
            if (!_popoverShowings.TryGetValue(ResolveRenderSource(element), out var showing) ||
                showing.Invoker is not { } invoker ||
                !projected.TryGetValue(invoker, out var projectedInvoker) ||
                !TakesInvokerForAnchor(Declared(element, "position-anchor"), Declared(element, "position-area")))
            {
                continue;
            }

            // The button's own name does if nothing else of the page has it. A style sheet can give one to all
            // buttons, and that of one in a component means nothing outside of it.
            var own = AnchorNamesIn(Declared(projectedInvoker, "anchor-name")).ToList();
            var lent = own.FirstOrDefault(name =>
            {
                named ??= [.. from other in projectedRoot.InclusiveDescendants().OfType<DomElement>()
                              from given in AnchorNamesIn(Declared(other, "anchor-name"))
                              select (other, given)];
                return named.FindAll(other => other.Name == name) is [var only] && ReferenceEquals(only.Element, projectedInvoker);
            });
            if (lent is null)
            {
                lent = $"--broiler-implicit-anchor-{++count}";
                BakedInlineStyle(projectedInvoker)["anchor-name"] = string.Join(", ", [.. own, lent]);
            }

            BakedInlineStyle(element)["position-anchor"] = lent;
        }

        string? Declared(DomElement element, string property) =>
            BakedInlineStyle(element).GetValueOrDefault(property) ?? CollectMatchedRuleProperties(element).GetValueOrDefault(property);
    }

    /// <summary>
    /// Whether a popover with this <c>position-anchor</c> and <c>position-area</c> has the button that showed it
    /// for its anchor. With <c>auto</c> it does, and with the initial value, <c>normal</c>, if it has an area. An
    /// <c>anchor()</c> alone does not ask for it: one without a name comes to nothing then, and what is placed by
    /// one with a name stays in the window when the page is scrolled (Chromium 159, measured).
    /// </summary>
    private static bool TakesInvokerForAnchor(string? positionAnchor, string? positionArea) =>
        positionAnchor?.Trim().ToLowerInvariant() switch
        {
            "auto" => true,
            null or "" or "normal" => positionArea?.Trim().ToLowerInvariant() is not (null or "" or "none"),
            _ => false,
        };

    /// <summary>The names that an <c>anchor-name</c> gives, which can be several.</summary>
    private static IEnumerable<string> AnchorNamesIn(string? anchorName) =>
        anchorName?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(static name => name.StartsWith("--", StringComparison.Ordinal)) ?? [];

    /// <summary>Whether anything under <paramref name="root"/> is in the top layer: an open modal dialog, a showing popover, a fullscreen element.</summary>
    private bool HasTopLayerElement(DomElement root)
    {
        foreach (var element in root.InclusiveDescendants().OfType<DomElement>())
        {
            if (_dialogRuntimeStates.TryGetValue(element, out var state) &&
                (Holds(state.Modal) || Holds(state.PopoverOpen) || Holds(state.Fullscreen)))
            {
                return true;
            }
        }

        return false;

        static bool Holds(Dom.Runtime.RuntimeValue<bool> value) => value.TryGet(out var held) && held is true;
    }

    /// <summary>
    /// Whether the page asks for anchor positioning: a style sheet or a <c>style</c> attribute that
    /// names <c>anchor</c> anything, <c>position-area</c> or <c>position-try</c>. A false match costs
    /// only the pass.
    /// </summary>
    private bool UsesAnchorPositioning(DomElement projectedRoot)
    {
        var sheets = new List<DomElement>();
        CollectStyleElementsInTree(DocumentElement, sheets);
        foreach (var sheet in sheets)
        {
            if (MentionsAnchorPositioning(GetStyleElementCssText(sheet)))
                return true;
        }

        foreach (var element in projectedRoot.InclusiveDescendants().OfType<DomElement>())
        {
            foreach (var (property, value) in EffectiveInlineStyle(element))
            {
                if (MentionsAnchorPositioning(property) || MentionsAnchorPositioning(value))
                    return true;
            }
        }

        return false;

        static bool MentionsAnchorPositioning(string? text) =>
            text is not null &&
            (text.Contains("anchor", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("position-area", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("position-try", StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyVisualViewportSerializationState()
    {
        if (!HasActiveVisualViewport())
            return;

        var scale = GetVisualViewportScale();
        if (!double.IsFinite(scale) || scale <= 1.0001)
            return;

        var combinedZoom = GetUsedZoomForElement(DocumentElement) * scale;
        BakedInlineStyle(DocumentElement)["zoom"] = combinedZoom.ToString("0.###", CultureInfo.InvariantCulture);
        ScrollStateFor(DocumentElement).Left.Set(GetVisualViewportPageOffset(vertical: false));
        ScrollStateFor(DocumentElement).Top.Set(GetVisualViewportPageOffset(vertical: true));
    }
}


public sealed partial class DomBridge
{
    /// <summary>
    /// Per-element <b>baked-style overlay</b>: the store for the bridge's
    /// serialize-time bake writers (anchor resolver, animation-snapshot resolver, synthetic form-control
    /// styling, zoom bake), split out of the script-observable inline-style dict (<see cref="InlineStyle"/>).
    /// A <c>null</c> value is a <b>tombstone</b> — a bake resolver removing an authored/prior property (e.g.
    /// the animation resolver dropping the <c>animation</c> shorthand after baking longhands, or the anchor
    /// resolver dropping <c>margin</c> after baking <c>margin-*</c>) so the merged view excludes it.
    /// GC-scoped to the element (a detached element's overlay is collected with it).
    /// </summary>
    private readonly ConditionalWeakTable<DomElement, Dictionary<string, string?>> _bakedStyleOverlays = new();

    private Dictionary<string, string?> BakedStyleOverlayFor(DomElement element) =>
        _bakedStyleOverlays.GetValue(element, static _ => new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The seam onto an element's inline-style working store for the bridge's <b>serialize-time bake
    /// writers</b> — the anchor resolver (position/insets/margins/borders/size), the animation-snapshot
    /// resolver (interpolated keyframe values), synthetic form-control styling (meter/progress) and the
    /// zoom serialization bake. Each reads the element's effective inline style and writes resolved/baked
    /// values, as the passes build on one another.
    ///
    /// The bake writes are backed by a store distinct from the script-observable inline style: they land
    /// in the per-element <see cref="BakedStyleOverlayFor">baked overlay</see>,
    /// and reads return the <b>merged</b> base ∪ overlay view (overlay wins, tombstones remove). The script
    /// path (<c>element.style</c>/<c>setAttribute</c>, which write-throughs to the <c>style=</c> attribute),
    /// the cascade cleanup and parse-time authored-style copy stay on <see cref="InlineStyle"/>, so
    /// <c>InlineStyleRuntimeState.Style</c> is never polluted by bakes. Because the
    /// bakes are strictly terminal (serialize-time, after all script/cascade writes), applying the overlay
    /// last is equivalent to writing into a single dict. The serializer's own effective-
    /// style reads (<see cref="EffectiveInlineStyle"/>) are the merge point.
    /// </summary>
    internal BakedStyleMap BakedInlineStyle(DomElement element) =>
        new(InlineStyle(element), BakedStyleOverlayFor(element));

    /// <summary>
    /// The materialized <b>merged</b> inline style for a serialize-time reader: the base
    /// <see cref="InlineStyle"/> dict with the element's <see cref="BakedStyleOverlayFor">baked overlay</see>
    /// applied (overlay values win; <c>null</c>-tombstoned keys removed). This is what the serializer emits
    /// and what the <c>style=</c> attribute is synced from, so the baked geometry reaches the renderer.
    /// Returns a fresh dictionary (safe to enumerate/order). For elements with no bakes the overlay is
    /// empty and this equals the base dict.
    /// </summary>
    internal Dictionary<string, string> EffectiveInlineStyle(DomElement element)
    {
        // Read-only (the result is a fresh dictionary), so take the non-bumping accessor — see
        // SerializeInlineStyleForEngine for why a read must not invalidate the geometry snapshot.
        var baseStyle = InlineStyleForRead(element);
        if (!_bakedStyleOverlays.TryGetValue(element, out var overlay) || overlay.Count == 0)
            return new Dictionary<string, string>(baseStyle, StringComparer.OrdinalIgnoreCase);

        var merged = new Dictionary<string, string>(baseStyle, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in overlay)
        {
            if (value is null)
                merged.Remove(key);
            else
                merged[key] = value;
        }
        return merged;
    }

    // CopyBridgeRuntimeStateTo hook: copy a source element's baked overlay onto its cloneNode copy, so a
    // clone made after a bake carries the same resolved geometry. A no-op when the source has no overlay
    // (the common case — clones are made by script, before serialize-time baking).
    private void CopyBakedStyleOverlay(DomElement source, DomElement clone)
    {
        if (!_bakedStyleOverlays.TryGetValue(source, out var sourceOverlay) || sourceOverlay.Count == 0)
            return;
        var cloneOverlay = BakedStyleOverlayFor(clone);
        cloneOverlay.Clear();
        foreach (var (key, value) in sourceOverlay)
            cloneOverlay[key] = value;
    }
}

/// <summary>
/// Value wrapper the bridge's serialize-time bake writers use (returned by
/// <see cref="DomBridge.BakedInlineStyle"/>). Writes land in the per-element baked overlay the map wraps
/// (indexer set → value; <c>Remove</c> → <c>null</c> tombstone); reads return the <b>merged</b>
/// base ∪ overlay view (overlay wins, tombstones remove). It mirrors the <see cref="Dictionary{TKey,TValue}"/>
/// surface the cluster uses (indexer get/set, <c>Remove</c>, <c>ContainsKey</c>, <c>TryGetValue</c>,
/// <c>GetValueOrDefault</c>, <c>Keys</c>, <c>Count</c>, enumeration). Enumeration/<c>Keys</c>/<c>Count</c>
/// materialize the merge; the per-key reads do not.
/// </summary>
internal readonly struct BakedStyleMap
{
    private readonly Dictionary<string, string> _base;
    private readonly Dictionary<string, string?> _overlay;

    public BakedStyleMap(Dictionary<string, string> baseStyle, Dictionary<string, string?> overlay)
    {
        _base = baseStyle;
        _overlay = overlay;
    }

    public string this[string key]
    {
        get => _overlay.TryGetValue(key, out var ov)
            ? ov ?? throw new KeyNotFoundException(key)
            : _base[key];
        set => _overlay[key] = value;
    }

    // Tombstone the key so the merged view excludes it (whether it came from base or a prior overlay write).
    // Returns whether the key was present in the merged view beforehand, matching Dictionary.Remove.
    public bool Remove(string key)
    {
        var wasPresent = ContainsKey(key);
        _overlay[key] = null;
        return wasPresent;
    }

    public bool ContainsKey(string key) =>
        _overlay.TryGetValue(key, out var ov) ? ov is not null : _base.ContainsKey(key);

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
    {
        if (_overlay.TryGetValue(key, out var ov))
        {
            value = ov;
            return ov is not null;
        }
        return _base.TryGetValue(key, out value);
    }

    public string? GetValueOrDefault(string key) => TryGetValue(key, out var value) ? value : null;

    public int Count => Materialize().Count;

    public IEnumerable<string> Keys => Materialize().Keys;

    public Dictionary<string, string>.Enumerator GetEnumerator() => Materialize().GetEnumerator();

    private Dictionary<string, string> Materialize()
    {
        var merged = new Dictionary<string, string>(_base, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in _overlay)
        {
            if (value is null)
                merged.Remove(key);
            else
                merged[key] = value;
        }
        return merged;
    }
}
