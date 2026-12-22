using Broiler.JSeal;
using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow set of bridge services the <see cref="TraversalBinding"/> feature module needs, in place
/// of a direct reach into <c>DomBridge</c> private state from the traversal callbacks: the realm,
/// JS-wrapper identity, node lookup, the range geometry helpers
/// that live in the bridge, the clone and the parse the <c>Range</c> content operations take from it, and the
/// document whose script is running. No member
/// exposes arbitrary bridge feature state, so the module never holds a god-object back-reference.
/// </summary>
/// <remarks>
/// The JavaScript vocabulary is JSEAL's: a wrapper is a <see cref="JsValue"/> and errors are raised
/// through <see cref="IJsRealm"/>, so nothing here names an engine type. The bridge's implementation
/// (<c>DomBridge/Hosts.Nodes.cs</c>) meets no engine object — both lookups forward the handle.
/// The inherited <see cref="IRealmHost.Realm"/> is never null here — the traversal APIs are only
/// reachable from an attached document — and the inherited
/// <see cref="IDocumentNodeHost.DocumentNode"/> is the root a range created without an explicit one
/// belongs to. Nothing here mints a range's nodes: they belong to the document of its start node, which is not
/// the page's in a frame, and that document makes them.
/// </remarks>
internal interface ITraversalHost : IDocumentNodeHost, INodeWrapperHost, IRealmHost, IScriptDocumentHost
{
    /// <summary>Resolves the canonical node behind a JS wrapper, or null.</summary>
    DomNode? FindNode(JsValue wrapper);

    /// <summary>Resolves the canonical element behind a JS wrapper, or null.</summary>
    DomElement? FindElement(JsValue wrapper);

    /// <summary>The used-value client rectangles covering the range's content (bridge geometry).</summary>
    IReadOnlyList<(double Left, double Top, double Width, double Height)> GetClientRectsForRange(DomRange range);

    /// <summary>Builds a CSSOM-View <c>DOMRect</c> JS object from a used-value rectangle.</summary>
    JsValue CreateDomRect((double Left, double Top, double Width, double Height) rectData);

    /// <summary>Builds a CSSOM-View <c>DOMRectList</c> JS object from used-value rectangles.</summary>
    JsValue CreateDomRectList(IReadOnlyList<(double Left, double Top, double Width, double Height)> rects);

    /// <summary>Mints a JS-wrapped comment node registered for wrapper lookup
    /// (<c>document.createComment</c>).</summary>
    JsValue CreateCommentNode(string data);

    /// <summary>Clones a node for a range content operation, carrying host runtime state, registered
    /// for wrapper lookup.</summary>
    DomNode CloneRangeNode(DomNode node, bool deep);

    /// <summary>
    /// Parses <paramref name="html"/> as a fragment in <paramref name="contextElement"/>'s content
    /// model and returns its parentless top-level nodes, for
    /// <c>Range.createContextualFragment</c>. The same parse <c>insertAdjacentHTML</c> uses: the nodes
    /// belong to the parser's own document until the caller puts them in one of its.
    /// </summary>
    List<DomNode> ParseHtmlFragment(DomElement contextElement, string html);

    /// <summary>
    /// Whether <paramref name="documentRoot"/> is a nested browsing context's document — an
    /// <c>&lt;iframe&gt;</c>/<c>&lt;object&gt;</c>/<c>&lt;frame&gt;</c> content document — rather than
    /// a free-standing <c>createDocument</c>/<c>createHTMLDocument</c> result. It is what separates
    /// the two for <c>getSelection()</c>, which a browser answers with <c>null</c> for a document that
    /// is not being displayed anywhere.
    /// </summary>
    bool HasBrowsingContext(DomNode documentRoot);
}
