using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Features;

namespace Broiler.HtmlBridge;

/// <summary>
/// Whose a node is, in a realm that every document shares: the document a script's constructors make their nodes in.
/// </summary>
/// <remarks>
/// <para>
/// <b>What said nothing of itself was the page's.</b> The bridge mints from the page's document. So the image
/// <c>new Image()</c> gave a frame's script was the page's, and led it to the page's document, a frame of another
/// origin too, for which <c>parent.document</c> throws.
/// </para>
/// <para>
/// In a browser each goes by a global object, and every document has its own. Here the window context a script
/// runs in is the only witness to whose script it is, as it is for <see cref="CurrentScriptDocumentContext"/>;
/// nothing the page can assign is consulted.
/// </para>
/// </remarks>
public sealed partial class DomBridge : IScriptDocumentHost
{
    /// <summary>
    /// The document whose script is running: a frame's, or the page's own. A constructor that is handed no
    /// document makes its node in this one (HTML's "current global object's associated Document").
    /// </summary>
    private DomDocument CurrentScriptDomDocument() => _browsingContexts.CurrentScriptDocument ?? _document;

    DomDocument IScriptDocumentHost.ScriptDocument => CurrentScriptDomDocument();
}
