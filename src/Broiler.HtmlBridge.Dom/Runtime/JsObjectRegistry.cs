using System.Runtime.CompilerServices;

using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The single authority for JavaScript wrapper identity. A DOM node must map to exactly one
/// <see cref="JsValue"/> wrapper for as long as
/// it lives so that script identity holds (<c>node === node</c>, listeners registered on a
/// wrapper are found again, <c>Map</c>/<c>Set</c> keys are stable). This registry owns the two
/// maps — the per-node wrapper cache and the
/// sub-document-root document wrapper cache — behind one narrow surface.
/// </summary>
/// <remarks>
/// <para>
/// Wrappers are keyed by reference identity (a DOM node's identity is its object identity), never
/// by value, so a node whose contents change keeps its wrapper. Instance-scoped to the owning
/// bridge/document; <see cref="Clear"/> runs on re-parse and disposal. Not thread-safe — wrapper
/// creation happens on the document thread.
/// </para>
/// <para>
/// <b>Nothing takes a wrapper from its node.</b> Every map here is weakly keyed, so a wrapper lives as long as its node, in
/// the tree or out of it: as long as the page can still reach the node, by the wrapper or by another node of the tree
/// that it went with. The map from the nodes was a strong one, and something had to take nodes out of it. <c>innerHTML</c>
/// did so with what it removed, and a node that a script put back was another object to it, without what the script had
/// stored there. No other way out of the tree did, and what went by those stayed in memory for good.
/// </para>
/// <para>
/// <b>The <c>ConditionalWeakTable</c> keys on <see cref="JsValue.ObjectIdentity"/>, not on the
/// <c>JsValue</c> itself.</b> A weak table needs a <em>reference</em> key and a <c>JsValue</c> is a
/// struct; the reference a handle carries is the key, and a provider is already required to make it
/// canonical per guest object because handle equality is defined by it. The identity lives exactly as
/// long as the guest object does, so the weakness is what it looks like.
/// </para>
/// </remarks>
internal sealed class JsObjectRegistry
{
    /// <summary>The wrapper of each node that has one, in a box because a <see cref="JsValue"/> is a struct.</summary>
    private readonly ConditionalWeakTable<DomNode, StrongBox<JsValue>> _nodeWrappers = [];

    /// <summary>
    /// The same pairs the other way round, so a wrapper can name its node in constant time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A member that lives on an interface prototype has no node captured in a closure — it finds one
    /// from its receiver, on every call (see <c>DomBridge/NodeInterfaces.cs</c>; the
    /// <c>Element</c>, <c>HTMLElement</c> and <c>EventTarget</c> prototype members resolve theirs the
    /// same way). A scan for the wrapper would be linear in the wrappers the document has minted, so
    /// a prototype method would cost more the larger the page; this map is what makes it constant.
    /// </para>
    /// <para>
    /// A wrapper the page still holds must keep naming its node after the node leaves the tree, because in a browser a
    /// removed node goes on working — <c>var gone = host.firstChild; host.innerHTML = '…'; gone.tagName</c>
    /// still answers. So the node lives as long as script can reach the wrapper, and the wrapper as long as anything can reach
    /// the node. That is no leak: a value of a weak table counts only while its key is reached from elsewhere, so a
    /// node and a wrapper that nobody else holds go together.
    /// </para>
    /// </remarks>
    private readonly ConditionalWeakTable<object, DomNode> _wrapperNodes = new();
    // Keyed by DomNode so a canonical DomDocument browsing-context root maps to its document
    // wrapper, alongside the legacy #subdoc-root element roots.
    private readonly ConditionalWeakTable<DomNode, StrongBox<JsValue>> _documentWrappers = [];

    /// <summary>Gets the wrapper already registered for <paramref name="node"/>, if any.</summary>
    public bool TryGet(DomNode node, out JsValue wrapper) => TryGet(_nodeWrappers, node, out wrapper);

    private static bool TryGet(ConditionalWeakTable<DomNode, StrongBox<JsValue>> wrappers, DomNode node, out JsValue wrapper)
    {
        var isKnown = wrappers.TryGetValue(node, out var known);
        wrapper = isKnown ? known!.Value : JsValue.Missing;
        return isKnown;
    }

    /// <summary>
    /// Registers <paramref name="wrapper"/> as the identity of <paramref name="node"/>. Callers
    /// register the (empty) wrapper before populating it so re-entrant lookups during population
    /// resolve to the same instance.
    /// </summary>
    public void Set(DomNode node, JsValue wrapper)
    {
        var identity = IdentityOf(wrapper);

        // Re-registering a node under a new wrapper must not leave the old one naming it. The
        // comparison is handle equality, which for an object kind IS reference identity of the
        // reference the handle carries - the same question `ReferenceEquals` asked of the engine's
        // object before.
        if (TryGet(node, out var previous) && previous != wrapper)
            _wrapperNodes.Remove(IdentityOf(previous));

        _nodeWrappers.AddOrUpdate(node, new StrongBox<JsValue>(wrapper));
        _wrapperNodes.AddOrUpdate(identity, node);
    }

    /// <summary>The identity this registry's weak map keys on.</summary>
    /// <remarks>
    /// See <see cref="JsValue.ObjectIdentity"/>. It throws rather than tolerating a non-object
    /// because a wrapper that is not an object is a bridge defect, and the engine-typed surface this
    /// replaced could not express one at all.
    /// </remarks>
    private static object IdentityOf(JsValue wrapper) =>
        wrapper.ObjectIdentity ?? throw new InvalidOperationException(
            "the wrapper registry was given a handle that is not an object");

    /// <summary>The registered node→wrapper pairs, for the reverse-lookup call sites.</summary>
    public IEnumerable<KeyValuePair<DomNode, JsValue>> Entries =>
        _nodeWrappers.Select(static entry => KeyValuePair.Create(entry.Key, entry.Value.Value));

    /// <summary>
    /// Finds the node whose wrapper is <paramref name="wrapper"/> (reverse lookup by reference
    /// identity), in constant time.
    /// </summary>
    public bool TryGetNode(JsValue wrapper, out DomNode node)
    {
        // A non-object handle is simply not in the map, rather than a defect: this is asked of a
        // receiver, and a page may call an inherited member on anything.
        if (wrapper.ObjectIdentity is { } identity)
            return _wrapperNodes.TryGetValue(identity, out node!);

        node = null!;
        return false;
    }

    /// <summary>
    /// Registers the <c>document</c> wrapper for a sub-document root (<c>#subdoc-root</c>). The root
    /// element itself is also registered as a normal node wrapper by the caller; this second map
    /// answers "the document object owning this root".
    /// </summary>
    public void SetDocument(DomNode documentRoot, JsValue document) =>
        _documentWrappers.AddOrUpdate(documentRoot, new StrongBox<JsValue>(document));

    /// <summary>Gets the <c>document</c> wrapper registered for a sub-document root, if any.</summary>
    public bool TryGetDocument(DomNode documentRoot, out JsValue document) => TryGet(_documentWrappers, documentRoot, out document);

    /// <summary>Drops every wrapper identity — both node and sub-document maps. Called on re-parse and disposal.</summary>
    public void Clear()
    {
        _nodeWrappers.Clear();
        _wrapperNodes.Clear();
        _documentWrappers.Clear();
    }
}
