using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow surface the co-located sub-window feature (<see cref="SubWindowBinding"/>) needs
/// from the bridge: the realm, the top-level window object, the sub-document builder it wraps (mutual
/// recursion), the browsing-context tree/link queries, sub-resource URL resolution, the scroll-geometry
/// read/write helpers, computed-style construction, and the parent realm's globals. Implemented by
/// <c>DomBridge</c> via explicit interface members (see <c>DomBridge/Hosts.Documents.cs</c>), so the module
/// reaches no arbitrary bridge private field. The module holds direct references to the shared owners it
/// uses (<c>BrowsingContextManager</c>, <c>EventTargetRegistry</c>, <c>MessagingBinding</c>); those are
/// not part of this contract.
/// </summary>
/// <remarks>
/// The contract names no engine type: a JS object is a <see cref="JsValue"/> and the scroll arguments
/// arrive as the call frame's own values. One member <em>name</em> still carries the
/// engine's word for a frame; see the remarks on it.
/// </remarks>
internal interface ISubWindowHost : IRealmHost, ISubDocumentFactoryHost
{
    /// <summary>
    /// Marks what follows, until the scope is disposed, as the work of the frame
    /// <paramref name="container"/> holds -- building its window -- for the task it runs in.
    /// </summary>
    IDisposable FrameWork(DomElement container);

    /// <summary>The top-level window object (the sub-window's <c>top</c>, and its <c>parent</c> when
    /// the sub-document is not itself nested), or a non-object when the bridge has no window.</summary>
    JsValue MainWindow { get; }

    /// <summary>The top-level document object, which a view of the top window answers as its <c>document</c>.</summary>
    JsValue MainDocument { get; }

    /// <summary>The top-level window's own Location, which its global <c>location</c> answers only outside a frame's script.</summary>
    JsValue TopLocation { get; }

    /// <summary>The top-level window's own <c>postMessage</c>, which a frame's script has swapped off the global.</summary>
    JsValue TopPostMessage { get; }

    /// <summary>
    /// The top-level document's own <c>localStorage</c> (or, with <paramref name="session"/>, its
    /// <c>sessionStorage</c>), which a view of the top window answers whoever reads it.
    /// </summary>
    JsValue PageStorage(bool session);

    /// <summary>
    /// The <c>localStorage</c> (or <c>sessionStorage</c>) of the document the frame
    /// <paramref name="container"/> shows: the page's, or the areas of the frame's own storage key.
    /// Throws the <c>SecurityError</c> a document with an opaque origin gets for reading either.
    /// </summary>
    JsValue FrameStorage(DomElement container, bool session, IJsRealm realm);

    /// <summary>Whether the document <paramref name="window"/> shows has a different origin from the top-level document.</summary>
    bool IsWindowCrossOriginToTop(JsValue window);

    /// <summary>
    /// Whether the script now running may navigate the top-level window: the page's own script, a
    /// frame of the page's origin, and a frame of another origin that the user has just activated.
    /// </summary>
    bool MayNavigateTop();

    /// <summary>
    /// Whether the document <paramref name="window"/> shows has a different origin from the document
    /// whose script is running, judged from the documents' request contexts. The caller loads the
    /// window's document first.
    /// </summary>
    bool IsWindowCrossOriginToCurrentScript(JsValue window);

    /// <summary>
    /// Whether the document of the frame <paramref name="container"/> holds -- or the top-level
    /// document, for <see langword="null"/> -- is a secure context (<see cref="SecureContexts.IsSecure"/>).
    /// </summary>
    bool IsSecureContext(DomElement? container);

    /// <summary>
    /// Whether the frame <paramref name="container"/> holds is cross-origin to the document whose
    /// script is running -- the gate on <c>contentDocument</c>, and what decides whether a script is
    /// handed a frame's window or its cross-origin view. Loads the frame when its <c>src</c> alone
    /// does not answer.
    /// </summary>
    bool IsCurrentIframeCrossOrigin(DomElement container);

    /// <summary>
    /// The host the frame's Location hands its navigations to: they load another document into the
    /// frame, and its <c>hashchange</c> is fired at the frame's window.
    /// </summary>
    ILocationHost FrameLocationHost(DomElement container);

    /// <summary>
    /// The frame's own <c>History</c>, over <paramref name="url"/>, the URL its Location shows: its
    /// <c>pushState</c> moves the frame's URL and nothing of the page's.
    /// </summary>
    JsValue FrameHistory(DomElement container, DocumentUrl url);

    /// <summary>The window of the frame whose script is running, or <see langword="null"/> for the top document's.</summary>
    JsValue? CurrentSubWindow { get; }

    /// <summary>The page's window event handler named <paramref name="attribute"/> (<c>onmessage</c>), or <c>null</c>.</summary>
    JsValue PageWindowHandler(string attribute);

    /// <summary>Sets the page's window event handler named <paramref name="attribute"/>; anything but an object clears it.</summary>
    void SetPageWindowHandler(string attribute, JsValue value);

    /// <summary>The severed content document of a nested-browsing-context container, or <c>null</c>.</summary>
    DomDocument? GetContentDocument(DomElement container);

    /// <summary>The frame whose window is the parent of <paramref name="container"/>'s, or <c>null</c> when that is the top window.</summary>
    DomElement? ParentFrameOf(DomElement container);

    /// <summary>Resolves a sub-resource URL against a base URL (for the sub-window <c>location</c>).</summary>
    string ResolveSubResourceUrl(string resourceUrl, string? baseUrl);

    /// <summary>The base URL a sub-document inherits from its ancestor browsing contexts.</summary>
    string GetInheritedSubDocumentBaseUrl(DomElement container);

    /// <summary>The current scroll offset of an element along one axis (px).</summary>
    double GetElementScrollOffset(DomElement element, bool vertical);

    /// <summary>Applies a scroll offset to an element (the sub-window scroll/scrollTo/scrollBy path).
    /// Wraps the bridge's scroll setter with the sub-window's fixed <c>clamp: false</c>.</summary>
    void SetElementScroll(DomElement element, double? left, double? top, bool relative, string? behavior);

    /// <summary>Parses <c>scroll(x,y)</c> / <c>scroll({left,top,behavior})</c> arguments.</summary>
    /// <remarks>
    /// The name still carries the engine's word for a call frame, and it is the last thing in this
    /// contract that does. It cannot be renamed from here alone: <c>IWindowScrollHost</c> — another
    /// group's contract — declares the same member and the bridge answers both with this one
    /// reading, so the two have to be renamed together or the shared reading splits in half.
    /// </remarks>
    (double? Left, double? Top, string? Behavior) GetScrollArguments(ReadOnlySpan<JsValue> supplied);

    /// <summary>The DOM element a JS object wraps, or <c>null</c> (for <c>getComputedStyle</c>).</summary>
    DomElement? FindElement(JsValue wrapper);

    /// <summary>Builds the read-only computed-style JS object for an element (sub-window
    /// <c>getComputedStyle</c>), resolving the sub-document's own stylesheets.</summary>
    JsValue BuildComputedStyleObject(DomElement? element, string? pseudoElement);

    /// <summary>
    /// Reads a global of the containing realm — the sub-window mirrors the event constructors
    /// (<c>Event</c>, <c>MouseEvent</c>, …), the language built-ins and the web globals from it.
    /// Answers <see langword="false"/> only when there is no realm to read at all; a name the realm
    /// does not define reads as <c>undefined</c> and is mirrored as such, which is what the property
    /// read this replaces produced.
    /// </summary>
    bool TryGetGlobal(string name, out JsValue value);

    /// <summary>Publishes on <paramref name="subWindow"/> whatever this frame's own scripts declared
    /// while it was being built, so a parent page can reach them as <c>frames[0].window.foo</c>.
    /// See <c>DomBridge/SubDocuments.Loading.cs</c>.</summary>
    void PublishPendingSubDocumentGlobals(DomElement containerElement, JsValue subWindow);
}
