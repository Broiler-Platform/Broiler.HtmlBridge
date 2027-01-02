using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>
/// Gives canvases the kinds of context that the bridge has not itself, which are all but <c>2d</c>. A host hands one to
/// <see cref="DomBridgeSessionOptions.CanvasContexts"/>. Broiler.HtmlBridge.WebGL has one for <c>webgl</c> and <c>webgl2</c>.
/// </summary>
/// <remarks>It serves all pages of a host. What belongs to one of them is an <see cref="ICanvasContextSession"/>.</remarks>
public interface ICanvasContextProvider
{
    /// <summary>
    /// Begins with a page. Its realm has the interfaces and the events of the document already, and none of its scripts has run.
    /// What this puts on the global object, the windows of the page's frames have, too.
    /// </summary>
    ICanvasContextSession Begin(ICanvasContextHost page);
}

/// <summary>
/// The contexts of one page. The bridge disposes of it with the page. All calls come from the page's thread, or from the one on which
/// an engine runs a script while the page's thread waits for it.
/// </summary>
public interface ICanvasContextSession : IDisposable
{
    /// <summary>
    /// What <c>canvas.getContext(type, options)</c> finds: a new context for a canvas that has none, or the one that it has. It is
    /// <see langword="null"/> for a kind that nobody knows, for a canvas with a context of another kind, and if there can be none now.
    /// </summary>
    /// <param name="canvas">The page's object for the canvas. It is the same one for as long as the page can get at the canvas.</param>
    /// <param name="options">The second argument, or <see cref="JsValue.Missing"/>.</param>
    ICanvasContext? GetContext(JsValue canvas, string type, JsValue options);

    /// <summary>
    /// A task of the page begins: a script, a callback or an event of the user's. Its promise jobs belong to it. No task begins
    /// within another one, and <see cref="EndTask"/> comes on the same thread.
    /// </summary>
    void BeginTask();

    /// <inheritdoc cref="BeginTask"/>
    void EndTask();

    /// <summary>
    /// The page has done its animation frame, and its canvases are on the screen as they are now, whether or not somebody asks for their
    /// pictures. It comes between two tasks.
    /// </summary>
    void EndFrame();
}

/// <summary>A context that was supplied for a canvas. The bridge keeps it for as long as the page can get at the canvas.</summary>
public interface ICanvasContext
{
    /// <summary>What scripts get.</summary>
    JsValue Object { get; }

    /// <summary>The picture, for whoever paints the page.</summary>
    ILiveSurface Surface { get; }

    /// <summary>
    /// The picture as a script finds it now, in <c>toDataURL</c>, <c>drawImage</c> and wherever else a canvas can stand for an image.
    /// It can be empty although there is something on the screen. The bitmap is a copy.
    /// </summary>
    BBitmap CopyPicture();

    /// <summary>The page has given the canvas a size: another one, or the one that it has.</summary>
    /// <param name="width">In the canvas' own pixels. It can be 0.</param>
    /// <param name="height">The same for the height.</param>
    void Resize(int width, int height);
}

/// <summary>What only the page knows, for an <see cref="ICanvasContextSession"/>.</summary>
public interface ICanvasContextHost
{
    /// <summary>The realm of the page and of all its frames.</summary>
    IJsRealm Realm { get; }

    /// <summary>Whether the canvas has a context of the bridge's own. Then it can have no other one for life.</summary>
    bool HasOwnContext(JsValue canvas);

    /// <summary>The size that the page has given the canvas, in its own pixels.</summary>
    (int Width, int Height) GetSize(JsValue canvas);

    /// <summary>
    /// The pixels of an image, of a canvas or of an <c>ImageData</c>, or <see langword="null"/> if the value is none of them.
    /// </summary>
    CanvasImage? GetImage(JsValue value);

    /// <summary>
    /// Fires an event at a canvas, as the browser's own (<c>isTrusted</c>) and for the script of the canvas' document.
    /// </summary>
    /// <returns>Whether the page has prevented the default.</returns>
    bool DispatchEvent(JsValue canvas, JsValue @event);

    /// <summary>
    /// Has something done later, as a task of the page. Any thread may ask for that.
    /// </summary>
    /// <param name="delay">How long to wait, in real time.</param>
    void QueueTask(Action task, TimeSpan delay);
}

/// <summary>The pixels of something of the page that can stand for an image.</summary>
public sealed record CanvasImage
{
    /// <summary>
    /// The pixels, or <see langword="null"/> if there are none: an image is broken or still loading, or a canvas has no area. They are
    /// not to be changed, and not to be kept.
    /// </summary>
    public BBitmap? Pixels { get; init; }

    /// <summary>Whether scripts may read them. They may not if another origin has not allowed it.</summary>
    public bool IsOriginClean { get; init; } = true;

    /// <summary>
    /// The name of the interface, if it is a source of pixels that the bridge cannot read, such as <c>HTMLVideoElement</c>.
    /// </summary>
    public string? Unsupported { get; init; }
}
