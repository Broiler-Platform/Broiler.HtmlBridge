using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The single owner of a document's nested-browsing-context state: the per-container
/// (<c>&lt;iframe&gt;</c>/<c>&lt;object&gt;</c>/<c>&lt;frame&gt;</c>) sub-document and sub-window JS-object
/// identity, their location/base-URL caches, the object load-failure and onload-fired marks, the
/// reverse sub-window→container map, the current-window override for the window-context switch, and the
/// severed content-document maps.
/// </summary>
/// <remarks>
/// <para>The bridge keeps the browsing-context <em>algorithms</em> (sub-document/sub-window builders,
/// window resolution, resource loading, onload dispatch); they read and mutate this state through the
/// narrow surface here. Instance-scoped to the owning bridge/document.</para>
///
/// <para><b>A sub-document and a sub-window are both a <see cref="JsValue"/>.</b>
/// <c>Dom.Features.SubWindowBinding</c> mints its window through the realm and
/// <see cref="WindowContextManager"/> takes and answers handles throughout, so no caller of this
/// class holds an engine type.</para>
///
/// <para><b>Keyed on the handle itself rather than on <see cref="JsValue.ObjectIdentity"/>, and the
/// difference is the lifecycle.</b> The tables that key on the identity are weak and need a reference
/// to be weak about. These are strong maps emptied on demand (<see cref="RemoveContainerCaches"/>,
/// <see cref="ResetSession"/>), so the handle both readers already hold is the key, as it is for
/// <see cref="EventTargetRegistry"/>'s owner map. The reverse map takes the default comparer: for an
/// object handle <see cref="JsValue.Equals(JsValue)"/> compares kind and then the carried reference by
/// <c>ReferenceEquals</c>, and <see cref="JsValue.GetHashCode"/> hashes that reference with
/// <c>RuntimeHelpers.GetHashCode</c>. Every key filed here is a plain object minted by <see cref="IJsValues.NewObject"/>, and
/// <c>SubWindowMapKeyTests</c> looks one up again under the handle a later property read produces.</para>
///
/// <para><b>The struct key opens exactly one hole, and <see cref="SetSubWindow"/> closes it.</b>
/// <see cref="JsValue.Missing"/> is <c>default</c>: a valid dictionary key that every absent handle
/// shares and hashes alike, so a <see cref="SetSubWindow"/> that tolerated one would file every
/// sub-window minted from an absent handle under a single reverse entry, silently. It throws, and it
/// throws rather than asserting because <c>eng/Broiler.Configurations.props</c> defines <c>DEBUG</c>
/// only for the Debug base configuration while the three CI jobs that run the suite build Release,
/// Release and Release-VM: a <c>Debug.Assert</c> would compile out of every one of them.
/// <c>Runtime/JsObjectRegistry.cs</c>'s <c>IdentityOf</c> is the same guard for the same reason.</para>
///
/// <para>The sub-window maps have deliberately asymmetric lifecycles:
/// the container→sub-window map (<see cref="TryGetSubWindow"/>) is dropped per container when a
/// sub-document is invalidated (<see cref="RemoveContainerCaches"/>), while the reverse sub-window→container
/// map is bulk-cleared only on session reset (<see cref="ResetSession"/>). Both are set together by
/// <see cref="SetSubWindow"/>.</para>
/// </remarks>
internal sealed class BrowsingContextManager
{
    // Per-container JS-object identity for the sub-document and sub-window objects. Both maps hold
    // handles; JsValue's own equality is reference equality for an object, so the identity rules
    // (`frame.contentDocument === frame.contentDocument`, and the same of `contentWindow`) hold.
    // Both are keyed on the container element.
    private readonly Dictionary<DomElement, JsValue> _subDocuments = [];
    private readonly Dictionary<DomElement, JsValue> _subWindows = [];

    // A navigated frame's window, emptied, until its next document is built into it.
    private readonly Dictionary<DomElement, JsValue> _retiredSubWindows = [];

    // The URL of the document each container shows, which the frame's Location and History share and
    // move; and, for a document that is at no address of its own, the base URL it inherited.
    private readonly Dictionary<DomElement, Features.DocumentUrl> _subDocumentUrls = [];
    private readonly Dictionary<DomElement, string> _subDocumentBaseUrls = [];

    // Load-state marks.
    private readonly HashSet<DomElement> _objectLoadFailures = [];
    private readonly HashSet<DomElement> _onloadFired = [];

    // What each <object>'s data turned out to be, for its current data.
    private readonly Dictionary<DomElement, ObjectContent> _objectContents = [];

    // Reverse map: a sub-window handle → the container element it belongs to. Keyed on the handle with
    // the default comparer (a window's identity is the object the handle carries, and that is what
    // handle equality compares; see the class remarks). Bulk-cleared on session reset, never
    // per-container.
    private readonly Dictionary<JsValue, DomElement> _subWindowContainers = [];

    // Severed content documents: a nested-browsing-context container ↔ its canonical DomDocument.
    private readonly Dictionary<DomElement, DomDocument> _contentDocuments = [];
    private readonly Dictionary<DomDocument, DomElement> _documentContainers = [];

    // The frames that went with the document they were in, for a script that still holds the element or the window of
    // one: what the frame showed, and which frame the window is. Weak, so that they go once no script does; a page whose
    // frame loads one advertisement after another has many of them.
    private readonly ConditionalWeakTable<DomElement, GoneFrame> _goneFrames = new();
    private readonly ConditionalWeakTable<object, DomElement> _goneWindowContainers = new();

    private sealed record GoneFrame(
        JsValue SubDocument, JsValue SubWindow, DomDocument? ContentDocument, Features.DocumentUrl? Url, string? InheritedBaseUrl, string Name);

    // The browsing-context names of frames: what `window.name` reads in a frame and what
    // `frames[name]` finds it by. Per container, and deliberately left alone by
    // RemoveContainerCaches: a frame keeps its name when it navigates, as a browsing context does.
    private readonly Dictionary<DomElement, string> _names = [];

    /// <summary>The window whose context a nested-browsing-context script is currently running in
    /// (anything that is not an object, <see cref="JsValue.Missing"/> by default, = the main window).
    /// Owned here; the window-context switch saves/restores it.</summary>
    /// <remarks>
    /// Not nullable, and nothing normalises what is stored. Both readers are in
    /// <see cref="WindowContextManager"/>: <see cref="WindowContextManager.ResolveCurrentWindow"/> asks
    /// <see cref="JsValue.IsObject"/> of it, so a primitive reads as "no override", and
    /// <see cref="WindowContextManager.RunWithWindowContext"/> saves and restores it as it stands.
    /// </remarks>
    public JsValue CurrentWindowOverride { get; set; }

    /// <summary>The document whose script is running in that window's context, or <see langword="null"/>
    /// for the top document's. Set with it by <see cref="WindowContextManager.RunWithWindowContext"/>.</summary>
    /// <remarks>
    /// Kept rather than looked up by the window's container: a frame's script goes on running after another
    /// document's has given the frame a new <c>srcdoc</c>, and it is still the old document's script.
    /// </remarks>
    public DomDocument? CurrentScriptDocument { get; set; }

    // ── Sub-document JS-object identity ──────────────────────────────────────
    public bool TryGetSubDocument(DomElement container, out JsValue subDocument)
    {
        if (_subDocuments.TryGetValue(container, out subDocument))
            return true;
        if (_goneFrames.TryGetValue(container, out var gone))
            subDocument = gone.SubDocument;
        return subDocument.IsObject;
    }
    public void SetSubDocument(DomElement container, JsValue subDocument) =>
        _subDocuments[container] = subDocument;

    // ── Sub-window JS-object identity (+ reverse container link) ─────────────
    public bool TryGetSubWindow(DomElement container, out JsValue subWindow)
    {
        if (_subWindows.TryGetValue(container, out subWindow))
            return true;
        if (_goneFrames.TryGetValue(container, out var gone))
            subWindow = gone.SubWindow;
        return subWindow.IsObject;
    }
    /// <summary>Records the sub-window object for a container and its reverse container link.</summary>
    /// <remarks>
    /// <para>
    /// <b>A handle that is not an object is refused before either map is written.</b> The class remarks
    /// say why <see cref="JsValue.Missing"/> in particular would otherwise collapse every absent window
    /// onto one reverse entry, and why this is a throw rather than an assertion.
    /// </para>
    /// <para>
    /// The check runs before either write, so a refused handle cannot leave the forward map filed and
    /// the reverse map not.
    /// </para>
    /// </remarks>
    public void SetSubWindow(DomElement container, JsValue subWindow)
    {
        if (!subWindow.IsObject)
            throw new InvalidOperationException(
                $"the sub-window map was given a handle that is not an object (kind {subWindow.Kind})");

        _subWindows[container] = subWindow;
        _subWindowContainers[subWindow] = container;
    }
    /// <summary>Every live sub-window object (used to canonicalise a window reference).</summary>
    public IEnumerable<JsValue> SubWindows => _subWindows.Values;
    /// <summary>Whether the handle is a known sub-window (has a reverse container link).</summary>
    /// <remarks>
    /// A handle that is not an object is a miss rather than a defect and needs no guard of its own:
    /// <see cref="SetSubWindow"/> never files one, so nothing that is not an object is in the map.
    /// </remarks>
    public bool IsSubWindow(JsValue window) => TryGetSubWindowContainer(window, out _);
    public bool TryGetSubWindowContainer(JsValue subWindow, out DomElement container) =>
        _subWindowContainers.TryGetValue(subWindow, out container!) ||
        subWindow.ObjectIdentity is { } identity && _goneWindowContainers.TryGetValue(identity, out container!);

    /// <summary>
    /// The window of a frame whose document <see cref="RemoveContainerCaches"/> dropped, until the
    /// frame's next document takes it back (<see cref="TryTakeRetiredSubWindow"/>).
    /// </summary>
    public bool TryGetRetiredSubWindow(DomElement container, out JsValue subWindow) =>
        _retiredSubWindows.TryGetValue(container, out subWindow);

    /// <summary>Takes back the window a frame showed its previous document in, for its next one.</summary>
    public bool TryTakeRetiredSubWindow(DomElement container, out JsValue subWindow) =>
        _retiredSubWindows.Remove(container, out subWindow);

    // ── Location / base-URL caches ───────────────────────────────────────────
    /// <summary>The URL of the document <paramref name="container"/> shows, as it is now.</summary>
    public bool TryGetLocation(DomElement container, out string location)
    {
        if (!_subDocumentUrls.TryGetValue(container, out var url))
            url = _goneFrames.TryGetValue(container, out var gone) ? gone.Url : null;
        location = url?.Href ?? string.Empty;
        return url is not null;
    }

    /// <summary>Puts <paramref name="container"/>'s next document at <paramref name="location"/>.</summary>
    /// <param name="container">The frame.</param>
    /// <param name="location">The document's URL.</param>
    /// <param name="inheritedBaseUrl">What its relative URLs resolve against when that is not its URL.</param>
    public void SetLocation(DomElement container, string location, string? inheritedBaseUrl = null)
    {
        _subDocumentUrls[container] = new Features.DocumentUrl(location);
        if (inheritedBaseUrl is null)
            _subDocumentBaseUrls.Remove(container);
        else
            _subDocumentBaseUrls[container] = inheritedBaseUrl;
    }

    /// <summary>
    /// The URL that the Location and the History of the document <paramref name="container"/> shows share:
    /// <c>about:blank</c> for one that was put nowhere.
    /// </summary>
    public Features.DocumentUrl UrlOf(DomElement container)
    {
        if (!_subDocumentUrls.TryGetValue(container, out var url))
            _subDocumentUrls[container] = url = new Features.DocumentUrl("about:blank");
        return url;
    }

    /// <summary>The base URL the document <paramref name="container"/> shows inherited, when it is at no address of its own.</summary>
    public bool TryGetInheritedBaseUrl(DomElement container, out string baseUrl)
    {
        if (!_subDocumentBaseUrls.TryGetValue(container, out baseUrl!))
            baseUrl = _goneFrames.TryGetValue(container, out var gone) ? gone.InheritedBaseUrl! : null!;
        return baseUrl is not null;
    }

    // ── Browsing-context names ───────────────────────────────────────────────
    /// <summary>
    /// The name of the frame <paramref name="container"/> holds: the one it was given or has set
    /// itself, else its container's <c>name</c> attribute, which is what a frame is named when it is
    /// created (HTML §4.8.5).
    /// </summary>
    public string NameOf(DomElement container) =>
        _names.TryGetValue(container, out var name) ? name
        : _goneFrames.TryGetValue(container, out var gone) ? gone.Name
        : container.GetAttribute("name") ?? string.Empty;

    /// <summary>Records the name of the frame <paramref name="container"/> holds.</summary>
    public void SetName(DomElement container, string name) => _names[container] = name;

    /// <summary>The top-level window's name: empty until a script names it.</summary>
    public string TopName { get; set; } = string.Empty;

    /// <summary>
    /// Fixes the name of a frame whose window is being created at its container's <c>name</c>
    /// attribute, unless it has one already. A browser reads the attribute when it creates the
    /// browsing context and not after, so renaming the container later does not rename the frame.
    /// </summary>
    public void NameAtCreation(DomElement container)
    {
        if (!_names.ContainsKey(container))
            _names[container] = container.GetAttribute("name") ?? string.Empty;
    }

    // ── Load-state marks ─────────────────────────────────────────────────────
    public bool HasObjectLoadFailed(DomElement objectElement) => _objectLoadFailures.Contains(objectElement);
    public void MarkObjectLoadFailed(DomElement objectElement) => _objectLoadFailures.Add(objectElement);
    public bool HasOnloadFired(DomElement element) => _onloadFired.Contains(element);
    public void MarkOnloadFired(DomElement element) => _onloadFired.Add(element);
    public void ClearOnloadFired(DomElement element) => _onloadFired.Remove(element);

    /// <summary>What <paramref name="objectElement"/>'s data turned out to be when it was loaded;
    /// <see langword="false"/> when it has not been loaded.</summary>
    public bool TryGetObjectContent(DomElement objectElement, out ObjectContent content) =>
        _objectContents.TryGetValue(objectElement, out content);
    public void SetObjectContent(DomElement objectElement, ObjectContent content) =>
        _objectContents[objectElement] = content;

    // ── Content documents ──────────────────────────────────────────────────
    public DomDocument? GetContentDocument(DomElement container) =>
        _contentDocuments.TryGetValue(container, out var document) ? document
        : _goneFrames.TryGetValue(container, out var gone) ? gone.ContentDocument
        : null;
    public DomElement? GetContainerForDocument(DomDocument document) =>
        _documentContainers.TryGetValue(document, out var container) ? container : null;
    /// <summary>Every nested browsing context's document this session has materialised — what a
    /// render-time pass has to walk to reach frames, which are severed from the main tree.</summary>
    public IEnumerable<DomDocument> ContentDocuments => _contentDocuments.Values;
    /// <summary>Every container that has a document.</summary>
    public IEnumerable<DomElement> Frames => _contentDocuments.Keys;
    /// <summary>How many containers have a document, those that are no longer in the page counted.</summary>
    public int FrameCount => _contentDocuments.Count;
    public void LinkContentDocument(DomElement container, DomDocument document)
    {
        _contentDocuments[container] = document;
        _documentContainers[document] = container;
    }
    /// <summary>Unlinks the container's content document (both directions) and returns the removed
    /// document so the caller can release its element runtime state; <c>null</c> if none.</summary>
    public DomDocument? UnlinkContentDocument(DomElement container)
    {
        if (!_contentDocuments.TryGetValue(container, out var document))
            return null;
        _documentContainers.Remove(document);
        _contentDocuments.Remove(container);
        return document;
    }

    // ── Lifecycle ────────────────────────────────────────────────────────────
    /// <summary>Drops the per-container caches when a sub-document is invalidated. Called from
    /// <c>DomBridge.InvalidateCachedSubDocument</c>: removes the container→sub-window entry but
    /// deliberately NOT the reverse sub-window→container entry (that is bulk-cleared on session reset).</summary>
    /// <remarks>
    /// The window is not dropped but retired: a frame that navigates keeps its window, as a browsing
    /// context keeps its WindowProxy, so <c>contentWindow</c> is the same object before and after.
    /// </remarks>
    public void RemoveContainerCaches(DomElement container)
    {
        _subDocuments.Remove(container);
        if (_subWindows.Remove(container, out var window))
            _retiredSubWindows[container] = window;
        _subDocumentUrls.Remove(container);
        _subDocumentBaseUrls.Remove(container);
        _objectContents.Remove(container);
    }

    /// <summary>
    /// Lets go of a container whose document is gone, and of its document and window: they are none of the page's any more,
    /// and are kept only for as long as a script holds the element or the window.
    /// </summary>
    /// <remarks>
    /// The window goes on answering for the document it showed, whose origin is that document's: a function of it that a
    /// script kept would run as the page's otherwise.
    /// </remarks>
    public void Retire(DomElement container)
    {
        _goneFrames.AddOrUpdate(container, new GoneFrame(
            _subDocuments.GetValueOrDefault(container),
            _subWindows.GetValueOrDefault(container),
            UnlinkContentDocument(container),
            _subDocumentUrls.GetValueOrDefault(container),
            _subDocumentBaseUrls.GetValueOrDefault(container),
            NameOf(container)));
        if (_subWindows.TryGetValue(container, out var window))
        {
            _subWindowContainers.Remove(window);
            _goneWindowContainers.AddOrUpdate(window.ObjectIdentity!, container);
        }

        RemoveContainerCaches(container);
        _retiredSubWindows.Remove(container);
        _names.Remove(container);
        _onloadFired.Remove(container);
        _objectLoadFailures.Remove(container);
    }

    /// <summary>Forgets what a container showed in a document that is gone (<see cref="Retire"/>): it is in another now.</summary>
    public void ForgetGone(DomElement container) => _goneFrames.Remove(container);

    /// <summary>Session reset (re-parse / disposal). Called from
    /// <c>DomBridge.ClearRuntimeSessionState</c>: bulk-clears the reverse sub-window→container map and
    /// the current-window override. The per-container caches keep their own lifecycle (dropped via
    /// <see cref="RemoveContainerCaches"/>).</summary>
    public void ResetSession()
    {
        _subWindowContainers.Clear();
        _goneFrames.Clear();
        _goneWindowContainers.Clear();
        _retiredSubWindows.Clear();
        _names.Clear();
        CurrentWindowOverride = JsValue.Missing;
        CurrentScriptDocument = null;
    }
}

/// <summary>
/// What an <c>&lt;object&gt;</c> renders once its data has loaded (HTML §4.8.7): the data, as an
/// image or as a nested document, or its fallback content — its children.
/// </summary>
internal enum ObjectContentKind
{
    /// <summary>The children: the data failed to load, there is none, or it is of a type rendered
    /// from markup alone (an SVG image) or not at all.</summary>
    Fallback,

    /// <summary>A nested document: HTML, XML or text.</summary>
    Document,

    /// <summary>A raster image.</summary>
    Image,
}

/// <summary>What an <c>&lt;object&gt;</c>'s data turned out to be, and the MIME type it came as.</summary>
internal readonly record struct ObjectContent(ObjectContentKind Kind, string Type);
