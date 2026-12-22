using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow host surface <see cref="HitTestBinding"/> needs from the bridge: the realm the element
/// stack is minted in, the document root, the JS-wrapper factory, and the point hit-test that returns the
/// front-to-back stack of elements at a point of the document's viewport.
/// </summary>
/// <remarks>
/// The contract names no engine type, and that includes the wrapper factory's own name
/// (<see cref="WrapNode"/>). See the remarks on <see cref="ITableHost"/> for why a member name counts.
/// </remarks>
internal interface IHitTestHost : IDocumentElementHost, INodeWrapperHost, IRealmHost
{
    /// <summary>The elements at the point as <paramref name="docRoot"/>, a document, its root element or a shadow root in one, sees them, topmost first.</summary>
    IReadOnlyList<DomElement> HitTestDocumentPoint(DomNode docRoot, double x, double y);

    /// <summary>
    /// The element that a press at the point goes to, as <paramref name="docRoot"/> sees it, or null: the topmost
    /// one, or in the place of an image the area of its map.
    /// </summary>
    DomElement? ElementFromPoint(DomNode docRoot, double x, double y);
}
