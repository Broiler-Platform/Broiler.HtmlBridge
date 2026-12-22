using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The way an event takes from its target outward (DOM §2.9, "dispatch"): the target, what it is in, and
/// where a component is on the way, through it. From an element in a slot that is the slot and what is around
/// it in the component, and from a shadow root its host.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is in a component is not told outside of it.</b> There the event names the host as its target, and
/// it is at its target at the host too. The related target of a move or of a change of focus is told the same
/// way, and where it would be the same as the target, the event goes no further: the pointer went from one
/// element of a component to another, which is nobody's business outside.
/// </para>
/// <para>
/// An event that is not composed stays in the shadow tree of its target. It does leave one it only came into
/// through a slot.
/// </para>
/// </remarks>
internal sealed class EventPath
{
    /// <summary>One node the event comes by.</summary>
    /// <param name="Node">The node, or null for the window at the end.</param>
    /// <param name="Target">What the event names as its target here.</param>
    /// <param name="RelatedTarget">What it names as its related target here, if it has one.</param>
    /// <param name="IsAtTarget">Whether the event is at its target here: at that itself, or at the host of a shadow tree it is in.</param>
    /// <param name="IsSlotOfClosedTree">Whether this is a slot that led into a closed shadow tree.</param>
    internal readonly record struct Stop(
        DomNode? Node, DomNode Target, DomNode? RelatedTarget, bool IsAtTarget, bool IsSlotOfClosedTree)
    {
        public bool IsRootOfClosedTree => Node is DomShadowRoot { Mode: DomShadowRootMode.Closed };
    }

    private readonly List<Stop> _stops = [];

    /// <summary>
    /// The path of an event at <paramref name="target"/>, up to the topmost node it reaches. It has no stop at
    /// all when the target is not told apart from <paramref name="relatedTarget"/> from the start.
    /// </summary>
    internal EventPath(DomNode target, DomNode? relatedTarget, bool composed)
    {
        var related = relatedTarget is null ? null : DomBridgeUtils.Retarget(relatedTarget, target);
        if (related is not null && ReferenceEquals(related, target) && !ReferenceEquals(relatedTarget, target))
            return;

        var root = target.GetRootNode();
        var seen = target;
        _stops.Add(new Stop(target, target, related, IsAtTarget: true, IsSlotOfClosedTree: false));
        for (var node = target; ;)
        {
            var tree = node as DomShadowRoot;
            var slot = tree is null ? DomSlotting.FindAssignedSlot(node) : null;
            var next = tree is null ? slot ?? node.ParentNode : composed || !ReferenceEquals(tree, root) ? tree.Host : null;
            if (next is null)
                break;

            // What is seen changes with the tree alone, on the way into one through a slot and out of one.
            if (relatedTarget is not null && (tree is not null || slot is not null))
                related = DomBridgeUtils.Retarget(relatedTarget, next);

            // Out of the shadow tree the target is in, its host stands for it.
            var isAtTarget = tree is not null && !DomBridgeUtils.IsInTreeOf(next, seen.GetRootNode());
            if (isAtTarget)
            {
                if (ReferenceEquals(next, related))
                    break;

                seen = next;
            }

            _stops.Add(new Stop(next, seen, related, isAtTarget, slot?.GetRootNode() is DomShadowRoot { Mode: DomShadowRootMode.Closed }));
            node = next;
        }
    }

    /// <summary>The stops, from the target outward.</summary>
    internal IReadOnlyList<Stop> Stops => _stops;

    /// <summary>Adds a stop further out: a document that is not above the topmost node, or the window, which is no node.</summary>
    internal void Append(DomNode? node) =>
        _stops.Add(_stops[^1] with { Node = node, IsAtTarget = false, IsSlotOfClosedTree = false });

    /// <summary>
    /// Whether nothing is left of the target once the event is over (DOM "dispatch", clearTargets): what it was
    /// last at is in a shadow tree, which the event did not leave.
    /// </summary>
    internal bool EndsInShadowTree
    {
        get
        {
            var last = _stops.FindLast(static stop => stop.IsAtTarget);
            return last.Target?.GetRootNode() is DomShadowRoot || last.RelatedTarget?.GetRootNode() is DomShadowRoot;
        }
    }

    /// <summary>
    /// The stops a listener at the one with the index <paramref name="current"/> may know of (DOM
    /// <c>composedPath()</c>): not what is in a closed shadow tree that it is not in itself.
    /// </summary>
    internal IEnumerable<Stop> VisibleFrom(int current)
    {
        // How many closed trees deep the listener is, and then every other stop: one deeper than it is hidden.
        var depth = 0;
        for (var i = _stops.Count - 1; i > current; i--)
            depth += (_stops[i].IsRootOfClosedTree ? 1 : 0) - (_stops[i].IsSlotOfClosedTree ? 1 : 0);
        if (_stops[current].IsRootOfClosedTree)
            depth++;

        var inner = new List<Stop>();
        for (int i = current - 1, level = depth, limit = depth; i >= 0; i--)
        {
            if (_stops[i].IsRootOfClosedTree)
                level++;
            if (level <= limit)
                inner.Add(_stops[i]);
            if (_stops[i].IsSlotOfClosedTree)
                limit = Math.Min(limit, --level);
        }

        for (var i = inner.Count - 1; i >= 0; i--)
            yield return inner[i];

        yield return _stops[current];
        for (int i = current + 1, level = depth, limit = depth; i < _stops.Count; i++)
        {
            if (_stops[i].IsSlotOfClosedTree)
                level++;
            if (level <= limit)
                yield return _stops[i];
            if (_stops[i].IsRootOfClosedTree)
                limit = Math.Min(limit, --level);
        }
    }
}
