using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The <c>document</c>-node mutation methods — <c>document.childNodes</c> (getter),
/// <c>document.removeChild</c>, <c>document.appendChild</c>, <c>document.insertBefore</c>,
/// <c>document.replaceChild</c> — co-located
/// as an HtmlBridge feature module. Each resolves its argument node and performs the
/// structural move on the document node via the bridge's neutral <c>internal static</c> tree helpers.
/// The document node, wrapper factory and reverse lookup are reached through the
/// <see cref="INodeMutationHost"/> contract.
/// </summary>
/// <remarks>
/// The call frame is JSEAL's: <c>DomBridge/Registration/Document.cs</c> mints all eight members
/// through the realm. The DOM exceptions go through <c>JsCall.Realm</c>'s own <c>DomError</c>, which
/// constructs against the same <c>DOMException</c> global the bridge's
/// <c>ThrowDOMException</c> reaches — including its "no constructor yet" fallback, so the
/// before-attach case is covered.
/// </remarks>
internal static class NodeMutationBinding
{
    /// <summary>
    /// The <c>NotFoundError</c> <c>DOMException</c> the pre-insert and pre-remove steps require
    /// when the named child is not a child of this parent (DOM §4.2.3) — the document-level
    /// counterpart of <c>TreeMutationBinding</c>'s helper, which carries the same rule for elements.
    /// </summary>
    private static Exception NotFoundError(IJsRealm realm, string method, string detail) =>
        realm.DomError("NotFoundError", $"Failed to execute '{method}' on 'Node': {detail}");

    /// <summary>
    /// <c>document.childNodes</c> — a live <c>NodeList</c> of the document node's children, which for
    /// a parsed HTML document is the doctype and then <c>&lt;html&gt;</c>.
    /// </summary>
    /// <remarks>
    /// It does not filter to elements: that would drop the doctype, so
    /// <c>document.childNodes.length</c> would answer 1 where a browser answers 2, and
    /// <c>document.firstChild</c>, which does not filter, would return a node
    /// <c>document.childNodes[0]</c> disagreed with. The list is live and a real
    /// <c>NodeList</c> rather than a snapshot array, for the reasons in
    /// <see cref="DomCollectionBinding"/>.
    /// </remarks>
    public static JsValue GetChildNodes(INodeMutationHost host, in JsCall call) =>
        DomCollectionBinding.NodeList(call.Realm, () =>
        {
            var nodes = new List<JsValue>();
            foreach (var child in host.DocumentNode.ChildNodes)
                nodes.Add(host.WrapNode(child));
            return nodes;
        });

    public static JsValue RemoveChild(INodeMutationHost host, in JsCall call)
    {
        if (!call[0].IsObject)
            return JsValue.Null;
        var childEl = host.FindDomNode(call[0]);
        if (childEl != null)
        {
            var doc = host.DocumentNode;
            var idx = DomBridgeUtils.ChildIndexOf(doc, childEl);
            if (idx < 0)
            {
                // DOM §4.2.3 pre-remove: "If child's parent is not parent, then throw a NotFoundError
                // DOMException." This fell straight through to `return a[0]` — and a[0] is what a
                // SUCCESSFUL removeChild returns, so the caller was handed the node back as if it had
                // been detached while the tree was untouched.
                throw NotFoundError(call.Realm, "removeChild",
                    "The node to be removed is not a child of this node.");
            }

            // A removal runs the page's blur handler first (DomDocument.Removing), and one that moved the
            // node makes Broiler.DOM refuse the removal: the page sees a DOMException.
            DomExceptionTranslation.Run(call.Realm, "removeChild", "Node", () =>
            {
                DomBridgeUtils.RemoveNthChild(doc, idx);
                DomBridgeUtils.SetParent(childEl, null);
            });
        }

        return call[0];
    }

    public static JsValue AppendChild(INodeMutationHost host, in JsCall call)
    {
        if (!call[0].IsObject)
            return JsValue.Null;
        var childEl = host.FindDomNode(call[0]);
        if (childEl != null)
        {
            var doc = host.DocumentNode;
            DomExceptionTranslation.Run(call.Realm, "appendChild", "Node", () =>
            {
                if (DomBridgeUtils.ParentEl(childEl) != null)
                {
                    var oldParent = DomBridgeUtils.ParentEl(childEl);
                    var oldIndex = DomBridgeUtils.ChildIndexOf(oldParent, childEl);
                    if (oldIndex >= 0)
                        DomBridgeUtils.RemoveNthChild(oldParent, oldIndex);
                }

                // One canonical append; the move-block above already detached childEl.
                doc.AppendChild(childEl);
            });
        }

        return call[0];
    }

    /// <summary>
    /// DOM §4.2.6 <c>ParentNode.append()</c> on the document node: insert each argument after
    /// the document's last child.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Document</c> includes the <c>ParentNode</c> mixin, so <c>append</c>, <c>prepend</c>
    /// and <c>replaceChildren</c> exist on it exactly as they do on an element. The bridge
    /// bound only the <c>Node</c>-level <c>appendChild</c>/<c>insertBefore</c>/<c>removeChild</c>,
    /// so <c>document.append(x)</c> was <c>undefined</c> — and a script calling it threw
    /// mid-way, after whatever it had already done to the tree. That is worse than it sounds
    /// for a reftest: WPT's <c>quirks/tables-inherit-color-from-body-quirk-007</c> does
    /// <c>documentElement.remove()</c> and *then* <c>document.append(clone)</c>, so the throw
    /// left a document with no root element at all and the test rendered blank.
    /// </para>
    /// <para>
    /// The insert mirrors <see cref="AppendChild"/>: a node that already has a parent is
    /// detached first, so <c>append</c> moves rather than duplicating.
    /// </para>
    /// </remarks>
    public static JsValue Append(INodeMutationHost host, in JsCall call)
    {
        if (call.Length == 0)
            return JsValue.Undefined;

        var doc = host.DocumentNode;
        foreach (var node in host.BuildChildNodeArgumentNodes(call.Arguments))
            InsertIntoDocumentAt(host, call.Realm, node, doc.ChildNodes.Count);

        return JsValue.Undefined;
    }

    /// <summary>
    /// DOM §4.2.6 <c>ParentNode.prepend()</c> on the document node: insert the arguments before
    /// the document's first child, keeping their order relative to each other.
    /// </summary>
    public static JsValue Prepend(INodeMutationHost host, in JsCall call)
    {
        if (call.Length == 0)
            return JsValue.Undefined;

        var insertIndex = 0;
        foreach (var node in host.BuildChildNodeArgumentNodes(call.Arguments))
            InsertIntoDocumentAt(host, call.Realm, node, insertIndex++);

        return JsValue.Undefined;
    }

    /// <summary>
    /// DOM §4.2.6 <c>ParentNode.replaceChildren()</c> on the document node: remove every
    /// existing child, then insert the arguments. Called with none, it empties the document.
    /// </summary>
    public static JsValue ReplaceChildren(INodeMutationHost host, in JsCall call)
    {
        var doc = host.DocumentNode;

        // The nodes are resolved before anything is removed: an argument may be a node that
        // is currently a child of the document, and clearing first would detach it and then
        // re-insert it, which is the same end state but a different set of mutation records.
        var nodes = call.Length == 0 ? [] : host.BuildChildNodeArgumentNodes(call.Arguments);

        for (var index = doc.ChildNodes.Count - 1; index >= 0; index--)
        {
            var child = DomBridgeUtils.ChildAt(doc, index);
            DomBridgeUtils.RemoveNthChild(doc, index);
            DomBridgeUtils.SetParent(child, null);
        }

        var insertIndex = 0;
        foreach (var node in nodes)
            InsertIntoDocumentAt(host, call.Realm, node, insertIndex++);

        return JsValue.Undefined;
    }

    /// <summary>
    /// Detaches <paramref name="node"/> from its current parent, if any, and inserts it into the
    /// document at <paramref name="index"/>.
    /// </summary>
    private static void InsertIntoDocumentAt(INodeMutationHost host, IJsRealm realm, DomNode node, int index)
    {
        RejectElementBeforeDoctype(host, realm, node, index);

        var oldParent = DomBridgeUtils.ParentEl(node);
        if (oldParent != null)
        {
            var oldIndex = DomBridgeUtils.ChildIndexOf(oldParent, node);
            if (oldIndex >= 0)
                DomBridgeUtils.RemoveNthChild(oldParent, oldIndex);
        }

        var doc = host.DocumentNode;
        var at = Math.Clamp(index, 0, doc.ChildNodes.Count);
        if (at == doc.ChildNodes.Count)
            doc.AppendChild(node);
        else
            DomBridgeUtils.InsertChildAt(doc, at, node);
    }

    /// <summary>
    /// DOM §4.2.3 "ensure pre-insertion validity", the one clause of it a `prepend` on a document
    /// can trip: an element may not be inserted before the document's doctype. Without the check
    /// the tree accepts `&lt;html&gt;` ahead of `&lt;!DOCTYPE&gt;`, which no serializer or
    /// documentElement lookup expects — the document reads as having no root at all, silently.
    /// <para>
    /// Scoped to the three ParentNode methods this file added. <see cref="AppendChild"/> and
    /// <see cref="InsertBefore"/> perform no validity checks either, and giving them one is a
    /// behaviour change to existing bindings rather than part of adding the mixin.
    /// </para>
    /// </summary>
    private static void RejectElementBeforeDoctype(INodeMutationHost host, IJsRealm realm, DomNode node, int index)
    {
        if (node.NodeType != DomNodeType.Element)
            return;

        var doc = host.DocumentNode;
        for (var i = index; i < doc.ChildNodes.Count; i++)
        {
            if (doc.ChildNodes[i].NodeType != DomNodeType.DocumentType)
                continue;

            throw realm.DomError("HierarchyRequestError", "Cannot insert an element before the doctype.");
        }
    }

    public static JsValue InsertBefore(INodeMutationHost host, in JsCall call)
    {
        if (!call[0].IsObject)
            return JsValue.Null;
        var newEl = host.FindDomNode(call[0]);
        if (newEl == null)
            return call[0];
        if (DomBridgeUtils.ParentEl(newEl) != null)
        {
            var oldParent = DomBridgeUtils.ParentEl(newEl);
            var oldIndex = DomBridgeUtils.ChildIndexOf(oldParent, newEl);
            if (oldIndex >= 0)
                DomExceptionTranslation.Run(call.Realm, "insertBefore", "Node", () => DomBridgeUtils.RemoveNthChild(oldParent, oldIndex));
        }

        var doc = host.DocumentNode;
        if (call[1].IsObject)
        {
            // A reference node WAS supplied, so it must be a child of this parent: DOM §4.2.3
            // pre-insert says "If child is non-null and its parent is not parent, then throw a
            // NotFoundError DOMException." Falling through to the append below would be worse than
            // a silent no-op: a silent mutation into a position the caller never asked for, leaving
            // the node at the end of the document instead of before the reference.
            var refEl = host.FindDomNode(call[1]);
            var idx = refEl != null ? DomBridgeUtils.ChildIndexOf(doc, refEl) : -1;
            if (idx < 0)
            {
                throw NotFoundError(call.Realm, "insertBefore",
                    "The node before which the new node is to be inserted is not a child of this node.");
            }

            // Single canonical insert (newEl detached above); a SetParent-append plus reposition
            // would fire spurious add-at-end/remove records.
            DomBridgeUtils.InsertChildAt(doc, idx, newEl);
            return call[0];
        }

        // A null or absent refChild means append — that IS the specified behaviour, not a fallback.
        doc.AppendChild(newEl);
        return call[0];
    }

    /// <summary>
    /// <c>document.replaceChild(node, child)</c> (DOM §4.2.3, "replace"): puts <c>node</c> in the place of <c>child</c>,
    /// which it answers. With the root element for <c>child</c> it gives the page another root.
    /// </summary>
    /// <remarks>
    /// What may not be there, such as a second element or a text, is refused before anything is moved, and stays where it
    /// was. What is no child of the document is refused before that, whatever the node is (measured).
    /// </remarks>
    public static JsValue ReplaceChild(INodeMutationHost host, in JsCall call)
    {
        if (call.Length < 2)
        {
            throw call.Realm.Error(JsErrorKind.TypeError,
                $"Failed to execute 'replaceChild' on 'Node': 2 arguments required, but only {call.Length} present.");
        }

        if (host.FindDomNode(call[0]) is not { } node)
            throw call.Realm.Error(JsErrorKind.TypeError, "Failed to execute 'replaceChild' on 'Node': parameter 1 is not of type 'Node'.");
        if (host.FindDomNode(call[1]) is not { } child)
            throw call.Realm.Error(JsErrorKind.TypeError, "Failed to execute 'replaceChild' on 'Node': parameter 2 is not of type 'Node'.");

        var doc = host.DocumentNode;
        if (!ReferenceEquals(child.ParentNode, doc))
            throw NotFoundError(call.Realm, "replaceChild", "The node to be replaced is not a child of this node.");
        if (RefusalInPlaceOf(child, node) is { } reason)
            throw call.Realm.DomError("HierarchyRequestError", $"Failed to execute 'replaceChild' on 'Node': {reason}");

        DomExceptionTranslation.Run(call.Realm, "replaceChild", "Node", () => doc.ReplaceChild(node, child));
        return call[1];
    }

    /// <summary>
    /// Why <paramref name="node"/> may not take the place of <paramref name="child"/> in its document, in Chromium's words
    /// (measured); null when that is for Broiler.DOM to say, which knows of the order of a doctype and an element.
    /// </summary>
    /// <remarks>
    /// The root element counts also when it is the node: it may not take the place of a comment next to it. Broiler.DOM
    /// would let it.
    /// </remarks>
    private static string? RefusalInPlaceOf(DomNode child, DomNode node)
    {
        IReadOnlyList<DomNode> coming = node is DomDocumentFragment ? node.ChildNodes : [node];
        if (coming.FirstOrDefault(static one => one is DomText or DomDocument) is { } misplaced)
            return $"Nodes of type '{(misplaced is DomText ? "#text" : "#document")}' may not be inserted inside nodes of type '#document'.";

        var all = child.ParentNode!.ChildNodes.Where(other => !ReferenceEquals(other, child)).Concat(coming).ToList();
        return all.Count(static one => one is DomElement) > 1 ? "Only one element on document allowed."
            : all.Count(static one => one is DomDocumentType) > 1 ? "Only one doctype on document allowed."
            : null;
    }
}
