using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Internal.Scripting;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// What the relative URLs in each document resolve against (HTML's "document base URL"): its first
/// <c>&lt;base href&gt;</c>, else its own URL, which <c>pushState</c> moves.
/// </summary>
/// <remarks>
/// <para>
/// A <c>srcdoc</c> and an <c>about:blank</c> document, sandboxed or not, inherit the base that their container's
/// document had when they were made; what that one does to its URL or its <c>&lt;base&gt;</c> later does not move
/// theirs. In a <c>data:</c> document without a <c>&lt;base&gt;</c>, and in one that a script made, a relative URL
/// names nothing and stays as it is written. All as in Chromium (measured).
/// </para>
/// <para>
/// There was one base for all of them, the page's. A frame's link <c>next.html</c> went to a file beside the page,
/// and an empty <c>href</c> was the page's whole address, its query included, to script of any origin.
/// </para>
/// <para>
/// <b>A base is not what a policy calls <c>'self'</c>.</b> A document says what its base is; where it came from it
/// cannot say. A policy is asked about a URL with the document's
/// <see cref="Broiler.Net.Http.DocumentRequestContext.DocumentUrl"/>: with the base, a frame would have widened its
/// own policy to any site it put in a <c>&lt;base&gt;</c>.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    private sealed class DocumentBaseUrl
    {
        public string? Fallback;
        public ulong Version;
        public string Url = string.Empty;
    }

    // Each document's base URL, as last worked out.
    private readonly ConditionalWeakTable<DomDocument, DocumentBaseUrl> _baseUrls = new();

    // The base URL, without its <base>, of each document its frame has replaced, whose nodes a script may have kept.
    private readonly ConditionalWeakTable<DomDocument, string> _replacedDocumentBaseUrls = new();

    /// <summary>The base URL of <paramref name="node"/>'s document.</summary>
    /// <remarks>
    /// Finding the <c>&lt;base href&gt;</c> means walking every descendant, most documents declare none, and a page
    /// with many sheets asks for each of them; so the answer is kept until the document or its URL changes.
    /// <see cref="DomDocument.Version"/> counts every tree edit and attribute write.
    /// </remarks>
    private string BaseUrlOf(DomNode node)
    {
        var document = BaseDocumentOf(node);
        var fallback = FallbackBaseUrlOf(document);
        var known = _baseUrls.GetOrCreateValue(document);
        if (known.Fallback is null || known.Version != document.Version || !string.Equals(known.Fallback, fallback, StringComparison.Ordinal))
        {
            known.Url = HtmlBaseHref.ResolveDocumentBaseUrl(
                fallback,
                document.DocumentElement is { } root && TryFindDocumentBaseHref(root, out var baseHref) ? baseHref : null);
            known.Version = document.Version;
            known.Fallback = fallback;
        }

        return known.Url;
    }

    /// <summary>
    /// The base URL that <paramref name="document"/> has without a <c>&lt;base&gt;</c>, and which a
    /// <c>&lt;base&gt;</c>'s own <c>href</c> resolves against (HTML's "fallback base URL").
    /// </summary>
    private string FallbackBaseUrlOf(DomDocument document)
    {
        if (GetFrameForContentDocument(document) is { } frame)
            return _browsingContexts.TryGetInheritedBaseUrl(frame, out var inherited) ? inherited : DocumentUrlOf(document);

        return _replacedDocumentBaseUrls.TryGetValue(document, out var kept) ? kept : DocumentUrlOf(document);
    }

    /// <summary>
    /// The URL of <paramref name="document"/> now: the page's, that of the frame it is shown in, or
    /// <c>about:blank</c> for one that no window shows.
    /// </summary>
    private string DocumentUrlOf(DomDocument document) =>
        ReferenceEquals(document, _document) ? CurrentPageUrl
        : GetFrameForContentDocument(document) is { } frame && _browsingContexts.TryGetLocation(frame, out var url) ? url
        : "about:blank";

    /// <summary>The document whose base URL is <paramref name="node"/>'s.</summary>
    /// <remarks>
    /// One that is neither the page's, a frame's nor a script's is the projection the page is drawn from, or what
    /// the parser is filling for the script that is running.
    /// </remarks>
    private DomDocument BaseDocumentOf(DomNode node)
    {
        var document = GetOwningDocument(node);
        if (ReferenceEquals(document, _document) ||
            GetFrameForContentDocument(document) is not null ||
            _documentCreators.TryGetValue(document, out _) ||
            _replacedDocumentBaseUrls.TryGetValue(document, out _))
        {
            return document;
        }

        return _renderProjectionDocument is null ? CurrentScriptDomDocument() : _document;
    }

    /// <summary>
    /// The absolute URL that <paramref name="url"/>, written in <paramref name="node"/>'s document, names there, or
    /// <paramref name="url"/> itself when it names none.
    /// </summary>
    private string ResolveInDocumentOf(DomNode node, string url) =>
        UrlResolver.Resolve(url, BaseUrlOf(node))?.AbsoluteUri ?? url;
}
