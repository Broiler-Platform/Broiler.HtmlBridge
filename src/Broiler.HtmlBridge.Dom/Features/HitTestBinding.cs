using System.Linq;
using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The <c>document</c> point hit-testing methods — <c>document.elementFromPoint</c>,
/// <c>document.elementsFromPoint</c> — co-located as an HtmlBridge feature module.
/// <c>elementFromPoint</c> returns the element that is at a point of the document's viewport now (or <c>null</c>);
/// <c>elementsFromPoint</c> returns the whole front-to-back stack. The first of that is not always the same: on an
/// image map the one is the area and the other lists the image. The realm, the document root, the
/// wrapper factory and the point hit-test are reached through the narrow <see cref="IHitTestHost"/>
/// contract.
/// </summary>
/// <remarks>
/// Everything here is JSEAL's, the call frame included: <c>DomBridge/Registration/Document.cs</c> mints
/// both through the realm. <see cref="Coordinate"/> coerces through the realm because
/// <c>elementFromPoint("10", "20")</c> is a page passing strings.
/// </remarks>
internal static class HitTestBinding
{
    /// <param name="host">The bridge.</param>
    /// <param name="scope">The document, or the shadow root the method is called on: what is in a shadow tree that is not this one's is its host here.</param>
    /// <param name="call">The call.</param>
    public static JsValue ElementFromPoint(IHitTestHost host, DomNode scope, in JsCall call)
    {
        var hit = host.ElementFromPoint(scope, Coordinate(in call, 0), Coordinate(in call, 1));
        return hit != null ? host.WrapNode(hit) : JsValue.Null;
    }

    /// <inheritdoc cref="ElementFromPoint"/>
    public static JsValue ElementsFromPoint(IHitTestHost host, DomNode scope, in JsCall call)
    {
        var hits = host.HitTestDocumentPoint(scope, Coordinate(in call, 0), Coordinate(in call, 1));
        return host.Realm.NewArray([.. hits.Select(host.WrapNode)]);
    }

    /// <summary>
    /// One of <c>elementFromPoint</c>'s two coordinates: the number the page passed, and NaN when it
    /// passed nothing, <c>null</c> or <c>undefined</c> — which the hit test reads as "no such point"
    /// and answers with an empty stack.
    /// </summary>
    private static double Coordinate(in JsCall call, int index) =>
        call[index].IsNullish ? double.NaN : call.Realm.ToNumber(call[index]);
}
