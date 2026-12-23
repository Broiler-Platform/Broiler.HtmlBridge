using Broiler.CSS.Dom;
using Broiler.Dom;
using Broiler.HtmlBridge.Logging;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The <c>load</c> and <c>error</c> of links to style sheets, whether the sheet is applied or only loaded for later
/// (<c>rel="preload" as="style"</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Most links never got one.</b> The events came with <c>appendChild</c> and with the setters of <c>href</c> and <c>rel</c>,
/// inside of that call. A link that a script added with <c>append()</c> or as markup, gave its address with
/// <c>setAttribute()</c>, or put into a component or a frame, got none. Nor did a handler hear of it that a script set after it
/// had added the link, as the code does that Vite makes for a part of a page. A page that waits for a sheet before it goes on
/// waited for ever.
/// </para>
/// <para>
/// <b>As in Chromium, measured.</b> Each sheet that a link gets, by whatever means (DomBridge/StyleSheetSets.cs), is loaded in a
/// task of its own, and the link is told once. The document's own <c>load</c> waits for the links that are in it by then.
/// </para>
/// <para>
/// <b>Not as there.</b> The links that come with a document are told when it has had its <c>DOMContentLoaded</c>, not as soon as
/// their sheets are there. And a link that has no sheet any more when its turn comes is told nothing (HTML, "process the linked
/// resource"), where Chromium tells it of the one it was to have.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// How often a document's <c>load</c> waits once more for links that have come while it waited. One that gives itself another
    /// address whenever it is told would keep it waiting for ever. What is left is loaded in the tasks that were queued for it.
    /// </summary>
    private const int MaxLinkLoadRounds = 20;

    /// <summary>
    /// Queues the loads of the links in <paramref name="added"/>, which has come into a document, or to another place in it. Not
    /// if <c>moveBefore()</c> has moved it.
    /// </summary>
    private void QueueLinkLoadsIn(DomNode added)
    {
        if (ReferenceEquals(added, _movedNode))
            return;

        foreach (var link in ShadowIncludingElementsOf(added).Where(IsLink))
        {
            StyleSheetStateFor(link).IsLoadTold = false;
            QueueLinkLoad(link);
        }
    }

    /// <summary>Queues the load of <paramref name="element"/>, if it is a link that has one to come.</summary>
    private void QueueLinkLoad(DomElement element)
    {
        // Those that are read with a document are loaded with it (LoadLinksOf).
        if (_realm is null || _mutationDeliverySuppressionDepth > 0 || !HasLoadToCome(element))
            return;

        PrefetchExternalStylesheets([element], minimumToOverlap: 1);
        _eventLoop.QueueTask(() => LoadLink(element));
    }

    /// <summary>
    /// Loads the links in <paramref name="document"/>, which is being loaded itself, that have not been loaded yet. It waits for
    /// those that come meanwhile, too, such as one that another adds when it is told.
    /// </summary>
    private void LoadLinksOf(DomDocument document)
    {
        RunJobsOfPage();
        for (var round = 0; round < MaxLinkLoadRounds; round++)
        {
            var links = ShadowIncludingElementsOf(document).Where(HasLoadToCome).ToList();
            if (links.Count == 0)
                return;

            PrefetchExternalStylesheets([.. links.Where(CanBeTold)]);
            foreach (var link in links)
            {
                LoadLink(link);
                RunJobsOfPage();
            }
        }

        // What waits for a promise goes on before the next link is told, and can add one itself (HTML, "clean up after running
        // script"). Not in a frame: a script that reaches for it can be what loads it, and is still running then.
        void RunJobsOfPage()
        {
            if (ReferenceEquals(document, _document))
                TaskCheckpointCallback?.Invoke();
        }
    }

    private void LoadLink(DomElement link)
    {
        if (_disposed || !HasLoadToCome(link))
            return;

        StyleSheetStateFor(link).IsLoadTold = true;
        if (!CanBeTold(link))
            return;

        var href = GetAttr(link, "href")!;
        // Decided as the cascade decides it, so that the link is told of a sheet that applies.
        var isLoaded = IsExternalStyleAllowedByCsp(link, href) &&
                       FetchStyleSheetText(LinkedStyleSheetUrl(link, href), LinkStyleSheetRequest(link)) is not null;
        try
        {
            DispatchAsScriptOfTarget(link, FrameLoadEvent(isLoaded ? "load" : "error", bubbles: false));
        }
        catch (Exception ex)
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.LoadLink", $"Link load handler error for '{href}': {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Whether anything can hear what <paramref name="link"/> is told. In a frame that has no window yet, because it has run no
    /// script and none has reached for it, that is only what the markup of the link says. Otherwise the sheet is for the renderer
    /// alone, which loads it itself.
    /// </summary>
    private bool CanBeTold(DomElement link)
    {
        var document = GetOwningDocument(link);
        return ReferenceEquals(document, _document) || HasAttr(link, "onload") || HasAttr(link, "onerror") ||
               (GetFrameForContentDocument(document) is { } frame && _browsingContexts.TryGetSubWindow(frame, out _));
    }

    /// <summary>Whether <paramref name="element"/> is a link to a style sheet, in a document that is shown, that has not been told of it yet.</summary>
    private bool HasLoadToCome(DomElement element) =>
        IsLink(element) && !string.IsNullOrWhiteSpace(GetAttr(element, "href")) &&
        (LinkRelIsStyleSheet(element) ? !HasAttr(element, "disabled") : LinkPreloadsStyleSheet(element) && IsForMediumOfDocument(element)) &&
        element.GetRootNode(composed: true) is DomDocument document &&
        (ReferenceEquals(document, _document) || _frameDocumentLoads.TryGetValue(document, out _) && !IsInGoneDocument(element)) &&
        !StyleSheetStateFor(element).IsLoadTold;

    /// <summary>Whether the <c>media</c> of <paramref name="link"/> matches its document. A sheet that is to apply is loaded either way.</summary>
    private bool IsForMediumOfDocument(DomElement link)
    {
        if (GetAttr(link, "media") is not { } media)
            return true;

        var (width, height) = GetViewportForDocRoot(GetStyleRootFor(link));
        return CssStyleEngine.MatchesMediaQuery(media, new CssEnvironment(width, height));
    }
}
