using System.Runtime.CompilerServices;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// <c>slotchange</c>: a slot is told when what is assigned to it changes (DOM §4.2.2.5, "signal a slot change"), and
/// when nothing is, when what it shows instead does.
/// </summary>
/// <remarks>
/// As Chromium does it, measured. Every change counts, one that is undone at once as well. A slot is told once of all
/// that a script does in one go, in a microtask at the place of the first change among the promises, and the slots in
/// the order in which they changed. What came with the page itself is not told of.
/// </remarks>
public sealed partial class DomBridge : Dom.Features.ISlotHost
{
    // The first slot of each name in a shadow tree, in tree order: before a change of the tree, the ones that had what
    // is to be in a slot of their name.
    private readonly ConditionalWeakTable<DomShadowRoot, OrderedDictionary<string, DomElement>> _firstSlots = [];

    // Those that are still to be told, in the order of their first change.
    private readonly OrderedDictionary<DomElement, bool> _changedSlots = [];

    private void OnSlotMutation(DomMutationRecord record)
    {
        if (!_hasShadowRoots)
            return;

        switch (record.Type)
        {
            case DomMutationType.ChildList:
                var tree = record.Target.GetRootNode() as DomShadowRoot;
                if (tree is null && record.Target is not DomElement { InternalShadowRoot: not null })
                    return;

                // A slot that loses something is told before the slots that went with it, and one that gets something after
                // those that came with it (measured).
                SignalSlotAround(record.Target, record.RemovedNodes);
                if (tree is not null && (record.RemovedNodes ?? []).Concat(record.AddedNodes ?? []).Any(static node => node.InclusiveDescendants().OfType<DomElement>().Any(IsSlot)))
                    OnSlotsChanged(tree);
                SignalSlotAround(record.Target, record.AddedNodes);
                break;

            case DomMutationType.Attributes when record.Target is DomElement element && record.AttributeName is { } name:
                if (name.Equals("slot", StringComparison.OrdinalIgnoreCase) && element.ParentNode is DomElement { InternalShadowRoot: { } host })
                {
                    SignalSlotChange(SlotNamed(host, record.OldValue ?? string.Empty));
                    SignalSlotChange(SlotNamed(host, SlotNameOf(element)));
                }
                else if (name.Equals("name", StringComparison.OrdinalIgnoreCase) && IsSlot(element) && element.GetRootNode() is DomShadowRoot around)
                {
                    OnSlotsChanged(around);
                }

                break;
        }
    }

    /// <summary>
    /// <paramref name="nodes"/> went out of <paramref name="parent"/>, or came there: into the slots of a host, or into
    /// a slot of a shadow tree that nothing is assigned to, and which shows its own content.
    /// </summary>
    private void SignalSlotAround(DomNode parent, IReadOnlyList<DomNode>? nodes)
    {
        var names = (nodes ?? []).Where(IsSlottable).Select(SlotNameOf).Distinct().ToList();
        if (names.Count == 0 || parent is not DomElement element)
            return;

        if (element.InternalShadowRoot is { } tree)
        {
            foreach (var name in names)
                SignalSlotChange(SlotNamed(tree, name));
        }
        else if (IsSlot(element) && AssignedNodesOf(element).Count == 0)
        {
            SignalSlotChange(element);
        }
    }

    /// <summary>
    /// A slot of <paramref name="tree"/> came, went or got another name. Where that makes another one the first of its
    /// name, both are told, if there is something for them.
    /// </summary>
    private void OnSlotsChanged(DomShadowRoot tree)
    {
        var before = _firstSlots.TryGetValue(tree, out var known) ? known : [];
        var now = FirstSlotsOf(tree);
        _firstSlots.AddOrUpdate(tree, now);

        var changed = new HashSet<DomElement>();
        foreach (var name in tree.Host.ChildNodes.Where(IsSlottable).Select(SlotNameOf).Distinct())
        {
            var (last, next) = (before.GetValueOrDefault(name), now.GetValueOrDefault(name));
            if (ReferenceEquals(last, next))
                continue;

            if (last is not null)
                changed.Add(last);
            if (next is not null)
                changed.Add(next);
        }

        if (changed.Count == 0)
            return;

        // Those that are gone come first, and then the others in tree order (measured).
        foreach (var slot in before.Values.Where(slot => !ReferenceEquals(slot.GetRootNode(), tree)).Concat(SlotsOf(tree).Select(static entry => entry.Slot)))
        {
            if (changed.Contains(slot))
                SignalSlotChange(slot);
        }
    }

    private static OrderedDictionary<string, DomElement> FirstSlotsOf(DomShadowRoot tree)
    {
        var first = new OrderedDictionary<string, DomElement>();
        if (tree.SlotAssignment != DomSlotAssignmentMode.Manual)
        {
            foreach (var (name, slot) in SlotsOf(tree))
                first.TryAdd(name, slot);
        }

        return first;
    }

    private void SignalSlotChange(DomElement? slot)
    {
        if (slot is null || _realm is null || _mutationDeliverySuppressionDepth > 0 || !_changedSlots.TryAdd(slot, true))
            return;

        // The first one brings the microtask that tells them all. It is no job of the window whose script made the
        // change: that is dropped once a frame shows another document, and nothing would be told any more.
        if (_changedSlots.Count > 1)
            return;

        if (MicroTaskQueue is { } queue)
            Dom.Runtime.OnceJob.Queue(queue, EngineJobs, TellChangedSlots);
        else
            _eventLoop.QueueTask(TellChangedSlots);
    }

    private void TellChangedSlots()
    {
        DomElement[] slots = [.. _changedSlots.Keys];
        _changedSlots.Clear();
        foreach (var slot in slots)
        {
            // Most pages listen to none, and a component may be on one a thousand times.
            if (_eventDispatch.IsHeard(slot, "slotchange", bubbles: true, composed: false) || HasHandlerInMarkup(slot))
                DispatchAsScriptOfTarget(slot, NewTrustedEvent(Realm, "slotchange", bubbles: true, cancelable: false, composed: false, InterfacePrototype(Realm, "Event")));
        }

        // Such a handler is made when its element gets a wrapper, which it may not have yet.
        static bool HasHandlerInMarkup(DomElement slot) =>
            new Dom.Features.EventPath(slot, relatedTarget: null, composed: false).Stops.Any(static stop => stop.Node is DomElement element && HasAttr(element, "onslotchange"));
    }
}
