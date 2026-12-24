using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.CSS.Dom;
using Broiler.Dom;
using Broiler.Dom.Html;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;
using Broiler.HtmlBridge.Logging;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// DOM traversal APIs — <c>TreeWalker</c>, <c>NodeIterator</c>,
/// <c>Range</c>, and the node-filter machinery.
/// </summary>
public sealed partial class DomBridge
{
    // -------- TreeWalker, NodeIterator, Range builders (extracted) --------
    // The TreeWalker/NodeIterator/Range construction and every Range callback live in the co-located
    // Broiler.HtmlBridge.Dom.Features.TraversalBinding feature module, which is migrated to JSEAL.
    //
    // Every builder call site — createRange/createTreeWalker/createNodeIterator on the main document
    // and on a sub-document — goes to the module; DomBridge/Hosts.Documents.cs asks _traversal for a
    // handle directly.

    // Call sites use the canonical Broiler.Dom.DomNode.CommonAncestorWith(b), which is
    // null-tolerant and returns null for nodes in different trees — matching the deleted helper.

    private List<(double Left, double Top, double Width, double Height)> GetClientRectsForRange(DomRange state)
    {
        var rects = new List<(double Left, double Top, double Width, double Height)>();
        if (state.Collapsed)
            return rects;

        foreach (var node in GetNodesInRange(state.StartContainer, state.StartOffset, state.EndContainer, state.EndOffset))
            CollectClientRectsForRangeNode(node, rects);

        return rects;
    }

    private void CollectClientRectsForRangeNode(DomNode node, List<(double Left, double Top, double Width, double Height)> rects)
    {
        if (IsComment(node))
            return;

        if (node is DomText text)
        {
            if (text.ParentElement is DomElement parent)
            {
                var parentRects = ClientRectsOf(parent);
                foreach (var r in parentRects)
                {
                    if (!rects.Contains(r))
                        rects.Add(r);
                }
            }
            return;
        }

        if (node is not DomElement element)
            return;

        var display = GetComputedProps(element).GetValueOrDefault("display");
        if (string.Equals(display, "contents", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var child in ChildElements(element))
                CollectClientRectsForRangeNode(child, rects);

            return;
        }

        var clientRects = ClientRectsOf(element);
        rects.AddRange(clientRects);
    }

    // The canonical DomCharacterData.Data setter publishes a CharacterData record to
    // DomDocument.Mutated (with its own value-changed guard), so the observer subscription delivers
    // it.
    private void SetCharacterData(DomNode target, string? newValue) => UpdateCharacterData(target, newValue);
}

/// <summary>
/// Compatibility entry points over the shared canonical-DOM selector matcher.
/// </summary>
public sealed partial class DomBridge
{
    // Per-bridge selector matcher: the `:checked` state
    // provider reads the per-bridge FormControl table, so the matcher (and MatchesSelector) is now an
    // instance owned by the bridge — was a process-static shared matcher over the static runtime table.
    // Initialized in the constructor (a field initializer cannot capture `this`).
    private readonly CssSelectorMatcher _selectorMatcher;

    /// <summary>
    /// Whether <paramref name="element"/> matches <paramref name="selector"/>, a selector list: whether
    /// any of its selectors matches it (Selectors 4 §4.1).
    /// </summary>
    /// <remarks>
    /// The matcher takes one complex selector, and was handed the whole list, so a list matched no
    /// element at all: <c>querySelectorAll('div, p')</c> found nothing, <c>querySelector</c> answered
    /// <c>null</c> and <c>matches</c> false, where each selector alone worked (measured in Chromium).
    /// </remarks>
    internal bool MatchesSelector(
        DomElement element,
        string selector,
        DomElement? scope = null)
    {
        if (SelectorsOfList(selector) is not { } selectors)
            return _selectorMatcher.Matches(element, selector, scope);

        foreach (var complex in selectors)
        {
            if (_selectorMatcher.Matches(element, complex, scope))
                return true;
        }

        return false;
    }

    // A list's selectors are a function of its text alone, and querySelectorAll asks for them once per
    // element of the document. Bounded, as the matcher's own caches are.
    private static readonly ConcurrentDictionary<string, string[]?> SelectorListCache = new(StringComparer.Ordinal);
    private const int SelectorListCacheLimit = 1024;

    /// <summary>
    /// The selectors of the list <paramref name="selector"/>, or <see langword="null"/> for a single one.
    /// A comma in a pseudo-class's argument, an attribute value, a string, an escape or a comment
    /// separates nothing.
    /// </summary>
    private static string[]? SelectorsOfList(string selector)
    {
        if (selector.IndexOf(',') < 0)
            return null;

        if (SelectorListCache.TryGetValue(selector, out var cached))
            return cached;

        var selectors = CssSyntax.SplitTopLevel(selector, ',').ToArray();
        var list = selectors.Length > 1 ? selectors : null;
        if (SelectorListCache.Count >= SelectorListCacheLimit)
            SelectorListCache.Clear();
        SelectorListCache.TryAdd(selector, list);
        return list;
    }

    // The selector state provider the matcher asks is in DomBridge/UserActionState.cs.
}

/// <summary>
/// Sibling partial of <c>SubDocuments.cs</c>: the generic HTML-fragment DOM-mutation helpers that
/// are not sub-document-specific. Covers <c>normalize()</c> text coalescing, indexed child
/// removal/insertion, and the <c>innerHTML</c> / <c>outerHTML</c> / <c>insertAdjacentHTML</c> /
/// child-node argument fragment builders.
/// </summary>
public sealed partial class DomBridge
{
    private void NormalizeNode(DomElement node)
    {
        // Text-node coalescing is delegated to canonical DomNode.Normalize(). Its internal
        // RemoveChild / Data-set operations publish canonical DomDocument.Mutated records, which drive
        // the bridge's MutationObserver / Range / NodeIterator (mutation-consolidation steps 1-2), so
        // normalize's removals adjust ranges/iterators and deliver observer records. The one
        // bridge-only side effect canonical has no equivalent for is the style-scope invalidation,
        // applied once for the normalized subtree.
        node.Normalize();
        InvalidateStyleScope(node);
    }

    // The isEqualNode binding delegates to canonical Broiler.Dom.DomNode.IsEqualNode(other). That
    // algorithm drops the bridge copy's element-level BridgeText comparison, which is a no-op on the
    // canonical tree (an element's NodeValue is null) — so it is behaviour-equivalent. NOTE: this
    // repo has no test pinning that equivalence.

    // The insertion parent is DomNode, not DomElement, so a canonical DomDocumentFragment can be
    // an insertion parent (fragment.appendChild/append/...). The style-scope invalidation is an
    // element-only concern, guarded accordingly; the onload firing below already guards on
    // `node is DomElement`. Behaviour for element parents is identical.
    private void InsertNodeAt(DomNode parent, DomNode node, int index)
    {
        if (ReferenceEquals(node, parent) || parent.IsDescendantOf(node))
            ThrowDOMException(Realm, "The new child element contains the parent.", "HierarchyRequestError");

        if (index < 0)
            index = 0;
        if (index > parent.ChildNodes.Count)
            index = parent.ChildNodes.Count;

        if (ParentEl(node) != null)
        {
            var oldParent = ParentEl(node);
            var oldIndex = ChildIndexOf(oldParent, node);
            if (oldIndex >= 0)
            {
                if (ReferenceEquals(oldParent, parent) && oldIndex < index)
                    index--;

                RemoveNthChild(oldParent, oldIndex);
            }
        }

        DomElement[] inserted = node is DomElement element ? [element] : node is DomDocumentFragment ? [.. node.ChildNodes.OfType<DomElement>()] : [];

        // A single canonical insert. The prior
        // SetParent(node, parent) appended node at the end first, so the InsertChildAt below then
        // re-moved it to `index` — firing spurious canonical add-at-end + remove records that the
        // canonical NodeIterator/CSS mutation subscribers observe. The move-block above already
        // detached node from any old parent, so InsertChildAt alone lands it at `index` with one
        // canonical ChildList(added) record.
        InsertChildAt(parent, index, node);
        if (parent is DomElement parentElement)
            InvalidateStyleScope(parentElement);

        OnInserted(inserted);
    }

    /// <summary>
    /// <c>replaceChildren</c>: every child of <paramref name="parent"/> goes and <paramref name="nodes"/> come, in one change
    /// of the tree, so that a component that hears it goes or came finds the new children there. The caller has seen to
    /// it that <paramref name="parent"/> is in none of them.
    /// </summary>
    private void ReplaceChildren(DomNode parent, List<DomNode> nodes)
    {
        parent.ReplaceChildren(nodes);

        // What came from elsewhere, and what it left behind there, had its style by where it was.
        if (parent is DomElement element)
            InvalidateStyleScope(element);
        else
            ClearComputedPropsCache();

        OnInserted([.. parent.ChildNodes.OfType<DomElement>()]);
    }

    /// <summary>What elements that were just put somewhere start there, besides what the change of the tree does.</summary>
    private void OnInserted(IReadOnlyList<DomElement> inserted)
    {
        // An already-checked radio joining a group is the other way the "at most one checked"
        // invariant breaks — the property setter's own exclusivity walk never runs, because the
        // element was checked while it was still detached and in a group of one. Left alone, the
        // group held two checked members: a state no interaction can produce, and one that
        // submits two values for a single field.
        EnforceRadioGroupExclusivityForInsertion(inserted);

        foreach (var insertedElement in inserted)
        {
            var insertedTag = insertedElement.TagName?.ToLowerInvariant();
            if (IsNestedBrowsingContextContainer(insertedTag))
                _eventLoop.QueueTask(() => FireInsertedContainerOnloads(insertedElement));
            else
                _eventLoop.QueueTask(() => FireDescendantOnloads(insertedElement));

            // As with frames (QueueFrameLoadsIn), for what comes into a shadow tree that was written in the page.
            QueueLinkLoadsIn(insertedElement);
        }
    }

    /// <summary>
    /// The state-preserving reposition behind <c>Node.moveBefore()</c>: relocates
    /// <paramref name="node"/> under <paramref name="parent"/> before
    /// <paramref name="reference"/> without the disconnection <see cref="InsertNodeAt"/> performs.
    /// <para>
    /// The difference from <see cref="InsertNodeAt"/> is deliberate and is the entire point of the
    /// operation: no sub-document onload is fired, so a moved <c>&lt;iframe&gt;</c> does not
    /// reload.
    /// </para>
    /// <para>
    /// The move itself — including the pre-move validity steps and the pair of observer records —
    /// belongs to the canonical DOM and is delegated to <c>DomNode.MoveBefore</c>. What is left
    /// here is the bridge's own concern: marshalling the canonical <see cref="DomException"/> into
    /// a JavaScript <c>DOMException</c>, and invalidating the style scopes the reposition
    /// dirtied.
    /// </para>
    /// <para>
    /// WPT issue #1491 problem 27
    /// (<c>dom/nodes/moveBefore/preserve-render-blocking-style.html</c>).
    /// </para>
    /// </summary>
    private void MoveNodeBefore(DomNode parent, DomNode node, DomNode? reference)
    {
        // Read before the move, which is when it stops being the *old* parent.
        var oldParent = node.ParentNode;

        // What is moved can be a component, and its script moves another node meanwhile.
        var movedNode = _movedNode;
        _movedNode = node;
        try
        {
            parent.MoveBefore(node, reference);
        }
        catch (DomException ex)
        {
            ThrowDOMException(Realm, ex.Message, ex.Name);
        }
        finally
        {
            _movedNode = movedNode;
        }

        if (oldParent is DomElement oldParentElement && !ReferenceEquals(oldParent, parent))
            InvalidateStyleScope(oldParentElement);

        if (parent is DomElement parentElement)
            InvalidateStyleScope(parentElement);
    }

    private List<DomNode> BuildAdjacentHtmlNodes(DomElement contextElement, string html)
    {
        var nodes = new List<DomNode>();
        if (string.IsNullOrEmpty(html))
            return nodes;

        if (!TryBuildInnerHtmlFragmentContainer(contextElement, html, out var fragmentContainer))
            return nodes;

        // Move ALL children (raw ChildNodes) so text/comment
        // nodes in the parsed fragment survive. The detached nodes returned still belong to the
        // parser's private document until the caller inserts them, which adopts them.
        foreach (var child in fragmentContainer.ChildNodes.ToArray())
        {
            RemoveChildFrom(fragmentContainer, child);
            SetParent(child, null);
            nodes.Add(child);
        }

        return nodes;
    }

    private void SetElementInnerHtml(DomElement element, string html)
    {
        html ??= string.Empty;

        // A <template>'s children are its contents fragment, not its own child list (HTML §4.12.3),
        // so innerHTML writes the fragment. Writing the element instead left `content` holding the
        // markup from before the assignment, so a page that built a template dynamically and then
        // stamped it got the OLD markup with nothing to indicate the write had gone elsewhere.
        // The parsing context stays the element — the fragment has no tag to parse `<td>` against.
        DomNode target = element.TemplateContents ?? (DomNode)element;

        DomDocumentFragment? content = null;
        if (!string.IsNullOrEmpty(html))
            TryBuildInnerHtmlFragmentContainer(element, html, out content);
        ReplaceContent(target, content);

        ResetComputedStyleEngines();
        InvalidateStyleScope(element);
    }

    private void SetShadowRootInnerHtml(DomShadowRoot shadowRoot, string html)
    {
        html ??= string.Empty;

        var contextElement = shadowRoot.Host;
        DomDocumentFragment? content = null;
        if (!string.IsNullOrEmpty(html))
            TryBuildInnerHtmlFragmentContainer(contextElement, html, out content);
        ReplaceContent(shadowRoot, content);

        ResetComputedStyleEngines();
        if (contextElement != null)
            InvalidateStyleScope(contextElement);
    }

    /// <summary>
    /// Puts <paramref name="content"/>, or nothing, in the place of all that is in <paramref name="target"/>.
    /// </summary>
    /// <remarks>
    /// What is there goes in one step. A field in it that has the focus hears a <c>blur</c> before that, whose handler may change
    /// <paramref name="target"/>. One by one, the next child was not there any more then, and the setter threw with half of its
    /// work done.
    /// </remarks>
    private void ReplaceContent(DomNode target, DomDocumentFragment? content) => ChangeChildren(target, () =>
    {
        target.ReplaceChildren();
        // Each is moved in one step, out of the parsed fragment and to the end of the target.
        foreach (var child in content?.ChildNodes.ToArray() ?? [])
            target.AppendChild(child);
    });

    private void SetElementOuterHtml(DomElement element, string html)
    {
        html ??= string.Empty;

        var parent = ParentEl(element);
        if (parent == null)
            return;

        var index = ChildIndexOf(parent, element);
        if (index < 0)
            return;

        DomDocumentFragment? parsedContainer = null;
        if (!string.IsNullOrEmpty(html))
        {
            var parsingContext = parent.TagName.StartsWith('#')
                ? CreateBridgeElement("body")
                : parent;
            if (TryBuildInnerHtmlFragmentContainer(parsingContext, html, out var fragmentContainer))
                parsedContainer = fragmentContainer;
        }

        ChangeChildren(parent, () =>
        {
            RemoveNthChild(parent, index);
            SetParent(element, null);

            if (parsedContainer != null)
            {
                var insertIndex = index;
                foreach (var child in parsedContainer.ChildNodes.ToArray())
                {
                    // Single canonical insert (InsertChildAt moves child out of the parsed fragment and
                    // into parent at insertIndex); the prior SetParent-append + reposition fired spurious
                    // records.
                    InsertChildAt(parent, insertIndex, child);
                    insertIndex++;
                }
            }
        });

        ResetComputedStyleEngines();
        InvalidateStyleScope(parent);
    }

    private void SetElementInnerText(DomElement element, string text)
    {
        text ??= string.Empty;

        ReplaceContent(
            element.TemplateContents ?? (DomNode)element,
            text.Length > 0 ? BuildRenderedTextFragment(DomBridgeUtils.GetOwningDocument(element) ?? _document, text) : null);

        ResetComputedStyleEngines();
        InvalidateStyleScope(element);
    }

    private void SetElementOuterText(DomElement element, string text)
    {
        text ??= string.Empty;

        var parent = element.ParentNode;
        if (parent == null)
            return;

        var index = ChildIndexOf(parent, element);
        if (index < 0)
            return;

        var document = DomBridgeUtils.GetOwningDocument(element) ?? _document;
        var fragment = BuildRenderedTextFragment(document, text);
        if (fragment.ChildNodes.Count == 0)
            fragment.AppendChild(document.CreateTextNode(string.Empty));

        var previous = element.PreviousSibling;
        var next = element.NextSibling;

        ChangeChildren(parent, () =>
        {
            parent.RemoveChild(element);

            var insertIndex = index;
            foreach (var child in fragment.ChildNodes.ToArray())
            {
                InsertChildAt(parent, insertIndex, child);
                insertIndex++;
            }

            if (next != null && next.PreviousSibling is DomText)
                MergeWithNextTextNode(next.PreviousSibling);
            if (previous is DomText)
                MergeWithNextTextNode(previous);
        });

        ResetComputedStyleEngines();
        if (parent is DomElement parentElement)
            InvalidateStyleScope(parentElement);
    }

    private static DomDocumentFragment BuildRenderedTextFragment(DomDocument document, string input)
    {
        var fragment = document.CreateDocumentFragment();
        if (string.IsNullOrEmpty(input))
            return fragment;

        var position = 0;
        var length = input.Length;

        while (position < length)
        {
            var start = position;
            while (position < length && input[position] != '\n' && input[position] != '\r')
                position++;

            if (position > start)
            {
                var text = input.Substring(start, position - start);
                fragment.AppendChild(document.CreateTextNode(text));
            }

            while (position < length && (input[position] == '\n' || input[position] == '\r'))
            {
                if (input[position] == '\r' && position + 1 < length && input[position + 1] == '\n')
                    position++;

                position++;
                fragment.AppendChild(document.CreateElementNS(DomNamespaces.Html, "br"));
            }
        }

        return fragment;
    }

    private static void MergeWithNextTextNode(DomNode? node)
    {
        if (node is DomText text && text.NextSibling is DomText nextText)
        {
            text.AppendData(nextText.Data);
            nextText.ParentNode?.RemoveChild(nextText);
        }
    }

    private static bool TryBuildInnerHtmlFragmentContainer(DomElement contextElement, string html, out DomDocumentFragment container) =>
        HtmlFragmentParsing.TryBuildFragment(contextElement, html, out container!);

}

/// <summary>
/// Custom element reactions from the canonical mutation stream: every document this bridge owns is
/// subscribed, and each child-list, attribute and adoption record is handed to the registry.
/// </summary>
public sealed partial class DomBridge
{
    /// <summary>
    /// Turns the canonical mutation stream into reaction callbacks.
    /// </summary>
    /// <remarks>
    /// <c>DomDocument.Mutated</c> is raised synchronously at mutation time, which is what this needs:
    /// a browser runs <c>connectedCallback</c> before the statement after the <c>appendChild</c> that
    /// caused it. Building reactions on <c>MutationObserver</c> instead — the obvious reuse, since it
    /// already subscribes here — would have delivered every one of them a microtask late, and a
    /// component that reads its own DOM straight after inserting itself would have seen nothing.
    /// </remarks>
    private void SubscribeCustomElementReactions()
    {
        if (_customElementReactionsSubscribed)
            return;

        _customElementReactionsSubscribed = true;
        _document.Mutated += OnCustomElementRelevantMutation;
        foreach (var (other, _) in _browsingContextDocuments)
            other.Mutated += OnCustomElementRelevantMutation;
    }

    /// <summary>
    /// Subscribes a document this bridge minted for a detached browsing context, so a node adopted
    /// <em>into</em> it is heard.
    /// </summary>
    /// <remarks>
    /// Adoption publishes its record on the document the node is moving to, not the one it is leaving
    /// — so listening to the main document alone hears an adoption into the page and misses the
    /// symmetric one out of it. One binding keeps the definitions of every document this bridge owns, so
    /// the same handler serves them all.
    /// </remarks>
    private void SubscribeBrowsingContextDocument(DomDocument document)
    {
        if (!_browsingContextDocuments.TryAdd(document, document) || !_customElementReactionsSubscribed)
            return;

        document.Mutated += OnCustomElementRelevantMutation;
    }

    // An entry goes with its document, which its frame may have left long ago.
    private readonly ConditionalWeakTable<DomDocument, object> _browsingContextDocuments = [];

    private bool _customElementReactionsSubscribed;

    private void OnCustomElementRelevantMutation(DomMutationRecord record)
    {
        if (_customElements is not { } registry)
            return;

        if (record.Type == DomMutationType.Adoption)
        {
            registry.OnAdoption(record.Target, DocumentValue(record.OldDocument), DocumentValue(record.NewDocument));
            return;
        }

        if (record.Type == DomMutationType.ChildList)
        {
            // Both lists are optional on the record, and a childList record normally carries only
            // one of them. What was in no document does not leave one, such as a node that comes from a fragment.
            var added = record.AddedNodes ?? [];
            var removed = record.RemovedNodes is { Count: > 0 } gone && record.Target.IsConnected ? gone : [];
            if (_childrenChange is { } change && ReferenceEquals(change.Parent, record.Target))
            {
                change.Added.AddRange(added);
                change.Removed.AddRange(removed);
                return;
            }

            registry.OnChildListMutation(added, removed);
            // A move changes a form-associated custom element's owner and can change its disabled
            // state (an ancestor fieldset), and both are computed from the tree rather than stored.
            registry.SyncFormState();
            return;
        }

        if (record.Type == DomMutationType.Attributes && record.Target is DomElement element &&
            record.AttributeName is { } attributeName)
        {
            registry.OnAttributeMutation(element, attributeName, record.OldValue);
            // `disabled`, `form` and `id` each move a form-associated custom element between states;
            // the sweep costs one pass over the elements a page actually upgraded.
            registry.SyncFormState();
        }
    }

    /// <summary>The node whose children a setter is changing, and what has come and gone there so far.</summary>
    private sealed class ChildrenChange(DomNode parent)
    {
        public DomNode Parent { get; } = parent;

        public List<DomNode> Added { get; } = [];

        public List<DomNode> Removed { get; } = [];
    }

    private ChildrenChange? _childrenChange;

    /// <summary>
    /// Makes <paramref name="change"/>, with which a setter such as <c>innerHTML</c> puts something else in the place of children
    /// of <paramref name="parent"/>, and tells the components in what came and went when it is complete, those that came first
    /// (measured). They find the new content there, and what they change in turn does not get into the setter's way.
    /// </summary>
    private void ChangeChildren(DomNode parent, Action change)
    {
        var around = _childrenChange;
        var current = _childrenChange = new ChildrenChange(parent);
        try
        {
            change();
        }
        finally
        {
            _childrenChange = around;
            if (_customElements is { } registry)
            {
                registry.OnChildListMutation(current.Added, []);
                registry.OnChildListMutation([], current.Removed);
                registry.SyncFormState();
            }
        }
    }

    /// <summary>The JS object for a document node — the window's <c>document</c> for the page, its own
    /// wrapper for a document this bridge minted, and <c>null</c> for one that has neither.</summary>
    /// <remarks>
    /// Nothing here converts: the page's document is the bridge's document root and a minted
    /// document's wrapper is the registry's entry, both handles already held, so
    /// <c>evt.oldDocument === frameDoc</c> is preserved. The <c>null</c> for the page's own
    /// document before one is registered is kept deliberately: the root holds
    /// <see cref="JsValue.Missing"/> then, and this member answers a document or <c>null</c>, which is
    /// what a page can read.
    /// </remarks>
    private JsValue DocumentValue(DomDocument? document)
    {
        if (document is null)
            return JsValue.Null;

        if (ReferenceEquals(document, _document))
            return DocumentHandle.IsMissing ? JsValue.Null : DocumentHandle;

        return _jsObjects.TryGetDocument(document, out var wrapper) ? wrapper : JsValue.Null;
    }
}
