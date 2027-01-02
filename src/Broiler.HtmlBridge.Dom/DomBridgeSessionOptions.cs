using Broiler.Layout;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge;

/// <summary>
/// Dependencies owned by one <see cref="DomBridge"/> session.
/// </summary>
/// <remarks>
/// <para>
/// <b>One options object serves every document of a navigation.</b> A host builds one
/// <see cref="DomBridgeFactory"/> per navigation (or per profile) and every hop's bridge is created
/// from it, so the members here are profile-level services, never one document's state. A bridge
/// derives its own document identity from the URL it is attached with, through
/// <see cref="DocumentContextFactory"/>.
/// </para>
/// <para>
/// <b>Without a network</b> the bridge's loaders fall back to process-wide clients that send and keep
/// no cookies, so no document's cookies leak into another's requests.
/// </para>
/// </remarks>
public sealed class DomBridgeSessionOptions
{
    // A per-session decoder seam for component tests/hosts inside this assembly's friend boundary.
    // Production uses the host's registered codec catalog through BBitmap.Decode. Tests must not
    // replace the process-global catalog, which other canvas tests deliberately leave unregistered.
    internal Func<byte[], Broiler.Graphics.Imaging.BBitmap>? ImageDecoder { get; init; }

    /// <summary>
    /// Creates the document-scoped layout view lazily. The bridge disposes the
    /// resulting view with the session.
    /// </summary>
    public Func<ILayoutView>? LayoutViewFactory { get; init; }

    /// <summary>
    /// The profile's request transport (Broiler.Net's <c>BrowserNetworkSession</c>): every sub-resource
    /// the bridge loads — external and inserted scripts, module imports, linked and imported
    /// stylesheets, frame documents and <c>fetch()</c> — is sent through it, with the requesting
    /// document's <see cref="DocumentRequestContext"/>. The transport sends and stores the profile's
    /// cookies per hop and enforces CORS and credentials modes. The bridge never disposes it.
    /// </summary>
    public IBrowserRequestTransport? Network { get; init; }

    /// <summary>
    /// The profile's <c>document.cookie</c> access, for the bridge's documents and frames. A
    /// <c>BrowserNetworkSession</c> implements it over the same store as <see cref="Network"/>. When
    /// null, each bridge keeps a private in-memory store of its own.
    /// </summary>
    public IDocumentCookieAccess? Cookies { get; init; }

    /// <summary>
    /// Builds the request context of the top-level document a bridge is attached to, from the URL
    /// passed to <c>Attach</c> (<c>about:blank</c> when the bridge is attached without a usable URL).
    /// A host whose document is not an ordinary top-level one — a sandboxed page, a document with an
    /// explicit origin — supplies it; the default is <see cref="DocumentRequestContext.CreateTopLevel"/>.
    /// Frames the document embeds are derived from the result.
    /// </summary>
    public Func<Uri, DocumentRequestContext>? DocumentContextFactory { get; init; }

    /// <summary>
    /// The size, in CSS pixels, a host shows its documents at -- asked once for each bridge, as it is
    /// made, and taken as its <see cref="DomBridge.ViewportWidth"/> and <see cref="DomBridge.ViewportHeight"/>
    /// -- or <see langword="null"/> for the default viewport.
    /// </summary>
    /// <remarks>
    /// A document's scripts see the viewport from their first line (<c>innerWidth</c>, media queries),
    /// and its geometry is laid out at it, so a host that shows the page at another size has scripts
    /// measuring a different page from the one on screen -- and a click hit-tested at the wrong place.
    /// </remarks>
    public Func<System.Drawing.Size?>? Viewport { get; init; }

    /// <summary>
    /// Whether the host shows the page's animation as it runs, as a window does, and not a picture of the page alone.
    /// </summary>
    /// <remarks>
    /// The clock of a page goes to the next timer as soon as the page has nothing to do, so that nobody waits for it. But a page that
    /// animates always has a frame to draw: each came with the next timer then, however far that was, and what should happen every second
    /// happened sixty times in one. With this, the clock is the real one while the page asks for animation frames, and the page counts as
    /// loaded (<c>InteractiveSession.SettleLoadWindow</c>) when nothing but its animation is left. The host goes on with that, a step for
    /// each frame that it shows.
    /// </remarks>
    public bool AnimatesInRealTime { get; init; }

    /// <summary>
    /// Where canvases get their contexts from, for every kind but <c>2d</c>: WebGL, for example. Without one,
    /// <c>getContext()</c> answers <see langword="null"/> for the other kinds. The bridge never disposes of it.
    /// </summary>
    public ICanvasContextProvider? CanvasContexts { get; init; }
}
