using System.Text;
using System.Text.RegularExpressions;
using Broiler.HtmlBridge.Logging;
using Broiler.Dom;
using Broiler.CSS;
using System.Globalization;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// What a box or the viewport has to scroll over: the rendered descendants that count for its scrolling area, the
/// insets a page leaves around what is scrolled to, and which elements stand for a viewport. Where a scroll goes
/// is <c>FocusScrolling.cs</c>'s.
/// </summary>
public sealed partial class DomBridge
{
    private IEnumerable<DomElement> EnumerateRenderedDescendants(DomElement element)
    {
        foreach (var child in EnumerateRenderedChildren(element))
        {
            yield return child;

            foreach (var descendant in EnumerateRenderedDescendants(child))
                yield return descendant;
        }
    }

    /// <summary>
    /// The descendants that contribute to <paramref name="element"/>'s <em>scrollable overflow
    /// region</em> on one axis: every rendered descendant, except that a descendant which clips its own
    /// overflow there contributes its border box and nothing beneath it, and one that is fixed in the
    /// viewport nothing at all. Each comes with whether it is in the flow, and so where the layout took
    /// it, or was placed where it is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CSS Overflow 3 §3.1: a box's scrollable overflow region is the union of its own content and
    /// its descendants' scrollable overflow — and a descendant that is itself a scroll container
    /// has *already scrolled* its own overflow, so what it contributes upward is its border box.
    /// Its clipped content is reachable by scrolling *it*, not by scrolling the ancestor.
    /// </para>
    /// <para>
    /// The plain subtree walk unioned everything, so a 400×400 block inside a 120×100
    /// <c>overflow: auto</c> box made the *document* report <c>scrollHeight</c> 401 for a page
    /// whose content is 102px tall. That stayed invisible while the bridge held its viewport at
    /// 1024×768 — 401 is under 768, so the maximum scroll came out 0 either way and nothing
    /// moved. Once the bridge was given the size the run actually renders at, a 280×130 render had
    /// a 271px scroll range that does not exist, and <c>scrollIntoView</c> on content inside one of
    /// those containers scrolled the whole document to reach it.
    /// </para>
    /// <para>
    /// The axes are separate: <c>overflow-x: clip</c> on the body cuts off what is too wide for it and
    /// leaves the page as high as its content. A body whose <c>overflow</c> went to the viewport cuts off
    /// nothing: with <c>html, body { height: 100% }</c> it was the end of the page, which then did not
    /// scroll (measured).
    /// </para>
    /// </remarks>
    private IEnumerable<(DomElement Element, bool InFlow)> EnumerateScrollableOverflowDescendants(
        DomElement element, bool vertical, bool inFlow = true)
    {
        foreach (var child in EnumerateRenderedChildren(element))
        {
            var props = GetComputedProps(child);
            if (IsFixedInViewport(child, props))
                continue;

            var childInFlow = inFlow && IsInFlow(child, props);
            yield return (child, childInFlow);

            // The border box is the contribution; the subtree under it is not.
            var (clipsX, clipsY) = OverflowClipAxes(child, props);
            if ((vertical ? clipsY : clipsX) && OverflowAppliesTo(child, props) && !IsOverflowOfViewport(child))
                continue;

            foreach (var descendant in EnumerateScrollableOverflowDescendants(child, vertical, childInFlow))
                yield return descendant;
        }
    }

    /// <summary>Whether <paramref name="element"/> stays where it is in the viewport, whatever scrolls: it is fixed, and no transform around it holds it.</summary>
    private bool IsFixedInViewport(DomElement element, Dictionary<string, string> props) =>
        ClipEscapeOf(element, props) == ClipEscape.ToTransformedAncestor &&
        (IsInTopLayer(element) || FindFixedPositionContainingBlock(element, GetOwningDocumentElement(element)) is null);

    /// <summary>
    /// Whether the flow decides where <paramref name="element"/> is: it is not placed out of it, nor floated to the
    /// left, where a float stays when it is too wide for its box, whatever the direction of that (measured).
    /// </summary>
    private bool IsInFlow(DomElement element, Dictionary<string, string> props) =>
        ClipEscapeOf(element, props) == ClipEscape.None &&
        !string.Equals(props.GetValueOrDefault("float")?.Trim(), "left", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<DomElement> EnumerateRenderedChildren(DomElement element)
    {
        if (string.Equals(element.TagName, "slot", StringComparison.OrdinalIgnoreCase))
        {
            // What renders inside a slot is what the canonical assignment algorithm assigns to it
            // (DOM §4.2.2.3): a slottable is assigned to the FIRST slot of the shadow tree that
            // accepts it, never to every same-named slot — which is what testing the slot's own
            // name against each of the host's children answered. `flatten: false` keeps this walk's
            // semantics: flattening adds the fallback-content and nested-slot substitutions the
            // render-bound tree does not model. The algorithm answers in nodes; only elements
            // generate the boxes this walk measures, so text and comment slottables are filtered out.
            foreach (var assigned in DomSlotting.GetAssignedNodes(element, flatten: false).OfType<DomElement>())
                yield return assigned;

            yield break;
        }

        foreach (var child in ChildElements(element))
        {
            if (!IsText(child))
                yield return child;
        }
    }

    /// <summary>Whether <paramref name="element"/> stands for the viewport where its sizes are asked for: the root does, and the body, unless that is a box that scrolls itself.</summary>
    private bool IsViewportElementForMetrics(DomElement element) =>
        IsDocumentElement(element) ||
        IsViewportBodyElement(element, GetOwningDocumentElement(element)) && !IsScrollContainer(element, GetComputedProps(element));

    /// <summary>
    /// The <c>html</c> element <paramref name="element"/> is in; for one in none, the root element of the document
    /// it belongs to, or its topmost ancestor when that document has no root.
    /// </summary>
    private DomElement GetOwningDocumentElement(DomElement element)
    {
        var top = element;
        for (var current = element; current != null; current = ParentEl(current)!)
        {
            if (string.Equals(current.TagName, "html", StringComparison.OrdinalIgnoreCase))
                return current;
            top = current;
        }

        return GetDocumentElement(GetOwningDocument(element)) ?? top;
    }

    private DomElement? GetOuterFrameElement(DomElement documentElement)
    {
        // A sub-document's documentElement (<html>) now hangs off its canonical DomDocument
        // (the severed content document); recover the owning frame via the reverse map
        // (was ParentEl(ParentEl(<html>)) through the #subdoc-root element).
        return GetFrameForContentDocument(documentElement?.ParentNode);
    }

    /// <summary>
    /// Resolves one <c>scroll-margin-*</c> / <c>scroll-padding-*</c> longhand on
    /// <paramref name="element"/> to pixels, falling back to the corresponding 1-to-4-value
    /// box shorthand (<c>scroll-margin</c> / <c>scroll-padding</c>) when the longhand is
    /// absent.
    ///
    /// <para>The shorthand fallback is what makes <c>scroll-padding: 25%</c> and
    /// <c>scroll-margin: 25vh</c> take effect: the style engine keeps these shorthands as
    /// declared rather than expanding them into longhands, so reading only the longhand
    /// yielded 0 and <c>scrollIntoView</c> ignored both insets entirely (issue #1439).</para>
    ///
    /// <para><paramref name="percentageBasis"/> is the scrollport size along the axis, used
    /// for <c>scroll-padding</c>'s percentages (CSS Scroll Snap 1 §5.2). It is left null for
    /// <c>scroll-margin</c>, which takes <c>&lt;length&gt;</c> only.</para>
    /// </summary>
    private (double Value, DomElement Owner) ResolveScrollIntoViewInset(
        DomElement element, string propertyName, double? percentageBasis = null)
    {
        var props = GetComputedProps(element);
        var value = props.GetValueOrDefault(propertyName);
        if (string.Equals(value, "inherit", StringComparison.OrdinalIgnoreCase) && ParentEl(element) != null)
            return ResolveScrollIntoViewInset(ParentEl(element), propertyName, percentageBasis);

        if (string.IsNullOrWhiteSpace(value))
            value = ResolveScrollInsetFromShorthand(props, propertyName);

        return (ParseCssLengthToPixelsWithViewport(value, element, percentageBasis: percentageBasis), element);
    }
}
