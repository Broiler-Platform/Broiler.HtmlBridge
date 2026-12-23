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
