using Broiler.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The frames in a document, the page's or a frame's: when they load, which of them load nothing, and that they go
/// when the document does.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only the page's own frames loaded.</b> One in a frame's document had no document, ran no script and got no
/// <c>load</c> until a script reached for its <c>contentDocument</c> or <c>contentWindow</c>: the player in an
/// embedded page, the bank's form in the shop's payment frame.
/// </para>
/// <para>
/// <b>In Chromium's order, measured.</b> A document loads its frames once it has had its <c>DOMContentLoaded</c>, and
/// goes <c>complete</c> and gets its <c>load</c> when all of them have loaded, so an inner frame's <c>load</c>, that of
/// its element and its <c>pageshow</c> come before the outer one's. It waits for the frames that a script adds
/// meanwhile too, to it or to the document of a frame in it, and for one that a script sends elsewhere until that has
/// loaded there.
/// </para>
/// <para>
/// <b>A document that frames itself ends</b> where it does in Chromium: a frame may have the URL of one document around
/// it, whatever the fragment, and of no more than one. A frame of the page at <c>/a</c> that has a frame at <c>/a</c>
/// shows it, and the frame in that one stays an empty <c>about:blank</c> and gets no <c>load</c>. A redirect may not lead
/// there either. What <c>about:</c> URLs name, and what a form's <c>post</c> answers, does not count.
/// </para>
/// <para>
/// <b>A nesting that has another URL each time ends as well.</b> Chromium stops it at a thousand frames in a page, and
/// so does this. But Chromium loads each in tasks of its own and never gets there: it was 236 deep after half a minute.
/// Here they load one inside the other before the page has loaded, so they end at <see cref="MaxFrameDepth"/> too.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>How many documents deep a frame may be, the page's counted.</summary>
    private const int MaxFrameDepth = 32;

    /// <summary>How many frames a page may have, those in its frames counted: Chromium's number.</summary>
    private const int MaxFramesInPage = 1000;

    /// <summary>
    /// How often a document's <c>load</c> waits once more for frames that were added or sent elsewhere while it waited:
    /// two documents that send their frame to each other would keep it waiting for ever, as they do in Chromium. What is
    /// left then loads in the tasks that were queued for it.
    /// </summary>
    private const int MaxFrameLoadRounds = 20;

    /// <summary>Loads the frames in <paramref name="document"/>, and in the documents of those, until there is none left to load.</summary>
    private void LoadFramesOf(DomDocument document)
    {
        for (var round = 0; round < MaxFrameLoadRounds && FireDescendantOnloads(document); round++)
        {
        }
    }

    /// <summary>
    /// Loads <paramref name="frame"/> if it has not loaded yet, or where a script has sent it since; and otherwise the
    /// frames that have come into its document since that loaded. Answers whether it loaded anything.
    /// </summary>
    private bool LoadFrame(DomElement frame)
    {
        if (_pendingFrameNavigations.TryGetValue(frame, out var navigation))
        {
            NavigateFrame(frame, navigation);
            return true;
        }

        return FireSubDocumentOnload(frame) ||
               GetContentDocument(frame) is { } document && FireDescendantOnloads(document);
    }

    /// <summary>
    /// Queues the load of the frames in <paramref name="added"/>, which has come into the page or into the document of a
    /// frame, whichever way a script put it there: as markup, with <c>document.write()</c>, by a range.
    /// </summary>
    /// <remarks>
    /// <see cref="OnInserted"/> did it for what a script inserts as a node, and does so still, as the bridge is not told of
    /// what comes into a shadow tree that was written in the page. A frame that came another way, and <c>innerHTML</c> is
    /// how most players and maps come, loaded only when a script reached for its document.
    /// </remarks>
    private void QueueFrameLoadsIn(DomNode added)
    {
        if (_realm is null || _mutationDeliverySuppressionDepth > 0 || added is not DomElement element || !HasFrames(element) ||
            element.GetRootNode(composed: true) is not DomDocument document)
        {
            return;
        }

        // Not in a document that is being read, which loads its frames itself, nor in one that is not shown anywhere.
        if (!ReferenceEquals(document, _document) && !_frameDocumentLoads.TryGetValue(document, out _))
            return;

        _eventLoop.QueueTask(() =>
        {
            if (element.GetRootNode(composed: true) is not DomDocument)
                return;
            if (IsNestedBrowsingContextContainer(element.TagName.ToLowerInvariant()))
                FireInsertedContainerOnloads(element);
            else
                FireDescendantOnloads(element);
        });

        static bool HasFrames(DomNode tree) => tree.InclusiveDescendants().OfType<DomElement>().Any(static element =>
            IsNestedBrowsingContextContainer(element.TagName.ToLowerInvariant()) || element.InternalShadowRoot is { } shadowRoot && HasFrames(shadowRoot));
    }

    /// <summary>Whether a script has sent a frame around <paramref name="frame"/> elsewhere, and what is in that goes.</summary>
    private bool IsFrameAroundLeaving(DomElement frame) =>
        DocumentsAround(frame).Any(document => GetFrameForContentDocument(document) is { } outer && _pendingFrameNavigations.ContainsKey(outer));

    /// <summary>
    /// Whether the page shows what is in <paramref name="frame"/>: that is in the page's document, or in the document of
    /// a frame that the page shows.
    /// </summary>
    private bool IsFrameInPage(DomElement frame)
    {
        while (frame.GetRootNode(composed: true) is DomDocument document)
        {
            if (ReferenceEquals(document, _document))
                return true;
            if (GetFrameForContentDocument(document) is not { } outer)
                return false;
            frame = outer;
        }

        return false;
    }

    /// <summary>The documents around the one <paramref name="frame"/> shows, from the one its element is in to the page's.</summary>
    private IEnumerable<DomDocument> DocumentsAround(DomElement frame)
    {
        for (DomElement? container = frame; container is not null;)
        {
            var document = ResponsibleDocumentOf(GetOwningDocument(container));
            yield return document;
            container = GetFrameForContentDocument(document);
        }
    }

    /// <summary>
    /// Whether two documents around <paramref name="frame"/> have the URL <paramref name="url"/> already, whatever their
    /// fragments: Chromium allows one, as sites depend on it.
    /// </summary>
    private bool IsFramedInItself(DomElement frame, string url) =>
        !url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) &&
        DocumentsAround(frame).Count(document => IsSameDocumentUrl(url, DocumentUrlOf(document))) > 1;

    /// <summary>
    /// Whether the <c>src</c> of <paramref name="frame"/> names a document that would be framed in itself. One that is set to
    /// that keeps the document it has (Chromium, measured).
    /// </summary>
    private bool IsSourceFramedInItself(DomElement frame) =>
        !(frame.TagName.Equals("iframe", StringComparison.OrdinalIgnoreCase) && HasAttr(frame, "srcdoc")) &&
        IsFramedInItself(frame, ResolveSubResourceUrl(GetSubResourceUrl(frame), BaseUrlOf(frame)));

    /// <summary>
    /// Whether <paramref name="frame"/> loads nothing and shows an empty document: it would show a document that is framed
    /// in itself, there are too many documents around it or frames in the page, or the document it is in is gone.
    /// </summary>
    private bool IsFrameLeftEmpty(DomElement frame)
    {
        var framedInItself = _frameNavigations.TryGetValue(frame, out var navigation)
            ? navigation is { Body: null, Html: null } && IsFramedInItself(frame, navigation.Url)
            : IsSourceFramedInItself(frame);
        var reason =
            framedInItself ? "its document would be framed in itself"
            : DocumentsAround(frame).Count() >= MaxFrameDepth ? $"it is {MaxFrameDepth} documents deep"
            : _browsingContexts.FrameCount >= MaxFramesInPage && _browsingContexts.Frames.Count(IsFrameInPage) >= MaxFramesInPage
                ? $"the page has {MaxFramesInPage} frames"
            : IsInGoneDocument(frame) ? "the document it is in is gone"
            : null;
        if (reason is null)
            return false;

        RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.NestedFrames", $"A frame loads nothing: {reason}");
        return true;
    }

    /// <summary>
    /// Whether <paramref name="frame"/> is in a document that its own frame no longer shows, or whose frame has left the
    /// page. It has no window there, and nothing loads (Chromium, measured).
    /// </summary>
    private bool IsInGoneDocument(DomElement frame)
    {
        var document = ResponsibleDocumentOf(GetOwningDocument(frame));
        return _replacedDocumentContexts.TryGetValue(document, out _) ||
               GetFrameForContentDocument(document) is { } outer && IsFrameGone(outer);
    }

    /// <summary>
    /// Whether <paramref name="frame"/> was in the page and is not any more: it was taken out, or the document it is in
    /// is gone. What is in it runs no more then, as in a browser, which destroys it.
    /// </summary>
    private bool IsFrameGone(DomElement frame) =>
        GetContentDocument(frame) is { } document &&
        _frameDocumentLoads.TryGetValue(document, out var load) && load.BeganInPage &&
        !IsFrameInPage(frame);

    /// <summary>Whether <paramref name="window"/> is that of a frame that has left the page (<see cref="IsFrameGone"/>).</summary>
    private bool IsWindowGone(JsValue window) =>
        window.IsObject && _browsingContexts.TryGetSubWindowContainer(window, out var frame) && IsFrameGone(frame);

    /// <summary>
    /// The frames in <paramref name="document"/>, which its own frame no longer shows, go with it, and those in their
    /// documents. A script that still holds one finds the document that it showed; going back to
    /// <paramref name="document"/> loads them anew.
    /// </summary>
    private void DiscardFramesOf(DomDocument document)
    {
        foreach (var frame in _browsingContexts.Frames.Where(frame => ReferenceEquals(GetOwningDocument(frame), document)).ToList())
        {
            if (GetContentDocument(frame) is { } shown)
                ReleaseFrameDocument(shown);
            if (_browsingContexts.TryGetSubWindow(frame, out var window))
                _eventTargets.ForgetWindow(window);
            _subWindows.Forget(frame);
            _browsingContexts.Retire(frame);
            ForgetFrameNavigation(frame);
            _frameHistories.Remove(frame);
            _frameHistoryLoads.Remove(frame);
        }
    }
}
