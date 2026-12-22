using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Features;
using Broiler.Net.Http;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Whose a node is, in a realm that every document shares: the document a script's constructors make their nodes
/// in, and the one that a document without a window goes by.
/// </summary>
/// <remarks>
/// <para>
/// <b>What said nothing of itself was the page's.</b> The bridge mints from the page's document. So the image
/// <c>new Image()</c> gave a frame's script was the page's, and an iframe in a document the frame had made with
/// <c>createHTMLDocument</c> had the page's origin. Each led a frame's script to the page's document, that of a
/// frame of another origin too, for which <c>parent.document</c> throws.
/// </para>
/// <para>
/// In a browser each goes by a global object, and every document has its own. Here the window context a script
/// runs in is the only witness to whose script it is, as it is for <see cref="CurrentScriptDocumentContext"/>;
/// nothing the page can assign is consulted.
/// </para>
/// </remarks>
public sealed partial class DomBridge : IScriptDocumentHost
{
    // The document whose implementation made each document that has no window: createDocument's and
    // createHTMLDocument's.
    private readonly ConditionalWeakTable<DomDocument, DomDocument> _documentCreators = new();

    // The request context of each document its frame has replaced, whose nodes a script may have kept.
    private readonly ConditionalWeakTable<DomDocument, DocumentRequestContext> _replacedDocumentContexts = new();

    /// <summary>
    /// The document whose script is running: a frame's, or the page's own. A constructor that is handed no
    /// document makes its node in this one (HTML's "current global object's associated Document").
    /// </summary>
    private DomDocument CurrentScriptDomDocument() => _browsingContexts.CurrentScriptDocument ?? _document;

    /// <summary>
    /// The document whose window and origin <paramref name="document"/> goes by: itself, or, for one that a script
    /// made, which has neither, the document whose <c>implementation</c> made it.
    /// </summary>
    /// <remarks>
    /// Chromium loads no image and no frame in a document without a window. The bridge does, and so needs to
    /// know whose they are.
    /// </remarks>
    private DomDocument ResponsibleDocumentOf(DomDocument document)
    {
        while (_documentCreators.TryGetValue(document, out var creator))
            document = creator;
        return document;
    }

    /// <summary>The frame whose document <paramref name="node"/> goes by, or null when that is the page's or one its frame has replaced.</summary>
    private DomElement? FrameOf(DomNode node) =>
        GetFrameForContentDocument(ResponsibleDocumentOf(GetOwningDocument(node)));

    /// <summary>Mints a document that a script makes through the <c>implementation</c> of <paramref name="creator"/>.</summary>
    private DomDocument CreateScriptMadeDocument(DomNode creator)
    {
        var document = CreateBrowsingContextDocument();
        if (creator is DomDocument made)
            _documentCreators.Add(document, made);
        return document;
    }

    DomDocument IScriptDocumentHost.ScriptDocument => CurrentScriptDomDocument();
}
