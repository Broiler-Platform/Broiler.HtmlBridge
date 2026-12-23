using System.Runtime.CompilerServices;
using Broiler.Dom;

namespace Broiler.HtmlBridge;

/// <summary>
/// The two ways to look past the border of a shadow tree: the flat tree, in which a page is drawn and pointed
/// at (CSS Scoping 1 §3.4), and what is seen from outside of an element inside (DOM §4.8, "retarget").
/// </summary>
public static partial class DomBridgeUtils
{
    /// <summary>
    /// What <paramref name="element"/> is in where it is drawn: the slot it is assigned to, else its parent, and
    /// for a topmost element of a shadow tree the host.
    /// </summary>
    internal static DomElement? FlatParentOf(DomElement element) =>
        DomSlotting.FindAssignedSlot(element) ?? ParentEl(element) ?? (element.ParentNode as DomShadowRoot)?.Host;

    /// <summary>
    /// The elements in <paramref name="element"/> in the flat tree, in its order: for a host those of its shadow
    /// tree, and for a slot what is assigned to it, or else its own children.
    /// </summary>
    internal static IEnumerable<DomElement> FlatDescendantsOf(DomElement element) =>
        ElementsUnder(FlatChildrenOf(element), FlatChildrenOf);

    /// <summary>
    /// The elements of <paramref name="tree"/>, itself included, and of the shadow trees in it, each of which comes before the
    /// children of its host (DOM §4.8, "shadow-including tree order").
    /// </summary>
    internal static IEnumerable<DomElement> ShadowIncludingElementsOf(DomNode tree) =>
        ElementsUnder(tree is DomElement top ? [top] : tree.ChildNodes, static element =>
            element.InternalShadowRoot is { } shadowTree ? [.. shadowTree.ChildNodes, .. element.ChildNodes] : element.ChildNodes);

    private static IReadOnlyList<DomNode> FlatChildrenOf(DomElement element) =>
        element.InternalShadowRoot is { } tree ? tree.ChildNodes
        : IsSlot(element) && DomSlotting.GetAssignedNodes(element) is { Count: > 0 } assigned ? assigned
        : element.ChildNodes;

    /// <summary>
    /// The elements of <paramref name="document"/> in the order of the page the renderer is handed, in which a
    /// shadow tree that is drawn stands in the place of the children of its host (<see cref="DrawnContentOf"/>).
    /// </summary>
    internal static IEnumerable<DomElement> DrawnDescendantsOf(DomDocument document) =>
        ElementsUnder(document.ChildNodes, static element => DrawnContentOf(element).ChildNodes);

    /// <summary>The elements among <paramref name="nodes"/> and under them, in tree order, as <paramref name="childrenOf"/> has the tree.</summary>
    private static IEnumerable<DomElement> ElementsUnder(IReadOnlyList<DomNode> nodes, Func<DomElement, IReadOnlyList<DomNode>> childrenOf)
    {
        // A page can nest them as deep as it likes: they wait on a stack, and not in nested iterators.
        var pending = new Stack<DomElement>();
        Push(nodes);
        while (pending.TryPop(out var element))
        {
            yield return element;
            Push(childrenOf(element));
        }

        void Push(IReadOnlyList<DomNode> children)
        {
            for (var i = children.Count - 1; i >= 0; i--)
            {
                if (children[i] is DomElement child)
                    pending.Push(child);
            }
        }
    }

    /// <summary>
    /// What <paramref name="element"/> is in where the renderer draws it: its parent, and for a topmost element
    /// of a shadow tree the host. The renderer does not know slots yet (<see cref="DrawnContentOf"/>). Once it
    /// does, this is <see cref="FlatParentOf"/>.
    /// </summary>
    internal static DomElement? DrawnParentOf(DomElement element) =>
        ParentEl(element) ?? (element.ParentNode as DomShadowRoot)?.Host;

    /// <summary>
    /// What holds the children <paramref name="element"/> is drawn with: itself, or for a host its shadow tree.
    /// A host whose shadow tree has a slot is drawn with its own children, and nothing of that tree, as the page
    /// is handed to the renderer (DomBridge/ShadowDom.cs).
    /// </summary>
    internal static DomNode DrawnContentOf(DomElement element) =>
        element.InternalShadowRoot is { } tree && !HasSlot(tree) ? tree : element;

    // Whether a shadow tree has a slot, and the state of its document that was found in.
    private sealed record SlotSearch(DomDocument Document, ulong Version, bool Found);

    private static readonly ConditionalWeakTable<DomShadowRoot, SlotSearch> SlotSearches = [];

    /// <summary>Whether there is a slot in <paramref name="tree"/>.</summary>
    internal static bool HasSlot(DomShadowRoot tree)
    {
        // Every move of the pointer asks this of every host on the page, some of them three times.
        var document = tree.OwnerDocument;
        var version = document.Version;
        if (SlotSearches.TryGetValue(tree, out var known) && ReferenceEquals(known.Document, document) && known.Version == version)
            return known.Found;

        var found = tree.Descendants().OfType<DomElement>().Any(IsSlot);
        SlotSearches.AddOrUpdate(tree, new SlotSearch(document, version, found));
        return found;
    }

    /// <summary>Whether <paramref name="element"/> is a <c>&lt;slot&gt;</c>.</summary>
    internal static bool IsSlot(DomElement element) => element.LocalName.Equals("slot", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="node"/> can be in a slot: an element or a text (DOM §4.2.2.2, "slottable").</summary>
    internal static bool IsSlottable(DomNode node) => node is DomElement or DomText;

    /// <summary>The name of the slot that <paramref name="node"/> is to be in. A text is to be in the one without a name.</summary>
    internal static string SlotNameOf(DomNode node) =>
        node is DomElement element && TryGetAttribute(element, "slot", out var name) ? name : string.Empty;

    /// <summary>The slots of <paramref name="tree"/> with their names, in tree order.</summary>
    internal static IEnumerable<(string Name, DomElement Slot)> SlotsOf(DomShadowRoot tree) =>
        tree.Descendants().OfType<DomElement>().Where(IsSlot).Select(static slot => (TryGetAttribute(slot, "name", out var name) ? name : string.Empty, slot));

    /// <summary>
    /// The slot of <paramref name="tree"/> that gets what is to be in <paramref name="name"/>: the first one with that
    /// name, or null. A tree whose slots a script fills itself (<c>slotAssignment: "manual"</c>) has none.
    /// </summary>
    internal static DomElement? SlotNamed(DomShadowRoot tree, string name) =>
        tree.SlotAssignment == DomSlotAssignmentMode.Manual ? null : SlotsOf(tree).FirstOrDefault(slot => slot.Name == name).Slot;

    /// <summary>The slot that <paramref name="node"/> is assigned to (DOM §4.2.2.3, "find a slot"), or null.</summary>
    internal static DomElement? AssignedSlotOf(DomNode node) =>
        IsSlottable(node) && node.ParentNode is DomElement { InternalShadowRoot: { } tree } ? SlotNamed(tree, SlotNameOf(node)) : null;

    /// <summary>
    /// What is assigned to <paramref name="slot"/> (DOM §4.2.2.3, "find slottables"); or, <paramref name="flatten"/>ed, what
    /// it shows: its own children when nothing is assigned, and for a slot of a shadow tree among them what that shows.
    /// </summary>
    internal static IReadOnlyList<DomNode> AssignedNodesOf(DomElement slot, bool flatten = false)
    {
        if (slot.GetRootNode() is not DomShadowRoot tree)
            return [];

        var name = TryGetAttribute(slot, "name", out var given) ? given : string.Empty;
        List<DomNode> assigned = ReferenceEquals(SlotNamed(tree, name), slot)
            ? [.. tree.Host.ChildNodes.Where(node => IsSlottable(node) && SlotNameOf(node) == name)]
            : [];
        if (!flatten)
            return assigned;

        return [.. (assigned.Count > 0 ? assigned : slot.ChildNodes.Where(IsSlottable)).SelectMany(static node =>
            node is DomElement inner && IsSlot(inner) && inner.GetRootNode() is DomShadowRoot ? AssignedNodesOf(inner, flatten: true) : [node])];
    }

    /// <summary>
    /// The slot that shows the text right in <paramref name="host"/>, or null when it shows none. The text is
    /// drawn in the box of the host.
    /// </summary>
    internal static DomElement? SlotOfTextIn(DomElement host)
    {
        if (host.InternalShadowRoot is null)
            return null;

        foreach (var child in host.ChildNodes)
        {
            if (child is DomText text && !string.IsNullOrWhiteSpace(text.Data) && DomSlotting.FindAssignedSlot(text) is { } slot)
                return slot;
        }

        return null;
    }

    /// <summary>
    /// <paramref name="node"/> as it is seen from <paramref name="observer"/>: itself, unless it is in a shadow
    /// tree that <paramref name="observer"/> is not in, and then the host of that, as that is seen.
    /// </summary>
    internal static DomNode Retarget(DomNode node, DomNode observer)
    {
        while (node.GetRootNode() is DomShadowRoot { Host: { } host } tree && !IsInTreeOf(observer, tree))
            node = host;

        return node;
    }

    /// <summary>Whether <paramref name="node"/> is <paramref name="root"/>, or in it or in a shadow tree in it.</summary>
    internal static bool IsInTreeOf(DomNode node, DomNode root)
    {
        for (DomNode? current = node; current is not null; current = current is DomShadowRoot tree ? tree.Host : current.ParentNode)
        {
            if (ReferenceEquals(current, root))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="node"/> is <paramref name="parent"/>, or that is in it, in a shadow tree in it or in the
    /// content of a template in it (DOM §4.2.3, "host-including inclusive ancestor"), and so can't become its child.
    /// </summary>
    internal static bool IsHostIncludingAncestor(DomNode node, DomNode parent) =>
        IsInTreeOf(parent, node) ||
        // The content of a template does not know its template, which is looked for from above.
        parent.GetRootNode(composed: true) is DomDocumentFragment top &&
        node.InclusiveDescendants().OfType<DomElement>().Any(element =>
            element.TemplateContents is { } content && IsHostIncludingAncestor(content, top) ||
            element.InternalShadowRoot is { } tree && IsHostIncludingAncestor(tree, top));
}
