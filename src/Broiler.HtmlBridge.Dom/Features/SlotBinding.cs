using Broiler.Dom;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// What a slot shows, as a script asks for it: <c>assignedNodes()</c> and <c>assignedElements()</c> of a
/// <c>&lt;slot&gt;</c> (HTML §4.12.4), and <c>assignedSlot</c> of what is in one (DOM §4.2.2.7). When it changes, the
/// slot is told by a <c>slotchange</c> (DomBridge/Slots.cs).
/// </summary>
/// <remarks>
/// There was none of it, so that a component which reads what it was given by its slot stopped with a
/// <c>TypeError</c>. <c>assign()</c> is still missing: what is drawn and hit goes by the names of the slots alone.
/// </remarks>
internal static class SlotBinding
{
    /// <summary>Gives the wrapper of a slot its two methods. Any other element gets nothing.</summary>
    public static void Install(ISlotHost host, JsValue handle, DomElement element, string tag)
    {
        if (tag != "slot")
            return;

        host.Realm.DefineMethod(handle, "assignedNodes", 0,
            (in call) => Wrap(host, AssignedNodesOf(element, Flatten("assignedNodes", in call))));
        host.Realm.DefineMethod(handle, "assignedElements", 0,
            (in call) => Wrap(host, AssignedNodesOf(element, Flatten("assignedElements", in call)).OfType<DomElement>()));
    }

    /// <summary><c>assignedSlot</c>: the slot <paramref name="node"/> is in, or null, as for one in a closed shadow tree.</summary>
    public static JsValue AssignedSlot(ISlotHost host, DomNode node) =>
        AssignedSlotOf(node) is { } slot && slot.GetRootNode() is DomShadowRoot { Mode: DomShadowRootMode.Open }
            ? host.WrapNode(slot)
            : JsValue.Null;

    private static JsValue Wrap(ISlotHost host, IEnumerable<DomNode> nodes) =>
        host.Realm.NewArray([.. nodes.Select(host.WrapNode)]);

    /// <summary>The one option there is, <c>{ flatten }</c>.</summary>
    private static bool Flatten(string method, in JsCall call)
    {
        if (call[0].IsNullish)
            return false;
        if (!call[0].IsObject)
            throw call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{method}' on 'HTMLSlotElement': The provided value is not of type 'AssignedNodesOptions'.");

        return call.Realm.ToBoolean(call.Realm.GetProperty(call[0], "flatten"));
    }
}
