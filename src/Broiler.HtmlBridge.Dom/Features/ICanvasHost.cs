using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// What <see cref="CanvasBinding"/> needs from the bridge: decoded image sources and the window object, so that
/// <c>getImageData</c>/<c>createImageData</c> can build their <c>data</c> array with the realm's own
/// <c>Uint8ClampedArray</c> constructor rather than a look-alike.
/// </summary>
/// <remarks>
/// <para>
/// A typed array's prototype comes from the constructor it was called through, so one built directly in
/// C# would carry the wrong prototype and answer <c>false</c> to <c>instanceof Uint8ClampedArray</c> —
/// which is exactly the check a page runs before trusting an <c>ImageData</c>. Going through the global
/// is what makes the result a real typed array; <c>FetchBinding</c>'s <c>Uint8Array</c> construction
/// takes the same route.
/// </para>
/// <para>
/// <b>Why the window and not <see cref="IJsRealm.Global"/>.</b> The bridge's <c>window</c> is the object
/// registration built and populated, and it is the one the page's own <c>Uint8ClampedArray</c> is looked
/// up on today. Asking the realm for <c>globalThis</c> instead would be a different object on any engine
/// that separates the two, so the contract keeps naming the window and the answer is unchanged.
/// </para>
/// </remarks>
internal interface ICanvasHost
{
    /// <summary>
    /// The page's <c>window</c>, or a non-object when the bridge has not built one yet — the caller
    /// checks, because a canvas can be wrapped before registration has run.
    /// </summary>
    JsValue Window { get; }

    /// <summary>
    /// Decoded pixels and their origin-clean flag; null pixels mean an image still loading, or a canvas that has none yet.
    /// </summary>
    CanvasImageSource ImageSource(JsValue value);

    /// <summary>Sets the <c>width</c> or the <c>height</c> attribute of a canvas as a script does.</summary>
    void WriteAttribute(DomElement canvas, string name, string value);

    /// <summary>
    /// The context that the host supplies for a canvas and a kind that is not <c>2d</c>
    /// (<see cref="DomBridgeSessionOptions.CanvasContexts"/>), or <see langword="null"/>.
    /// </summary>
    ICanvasContext? GetSuppliedContext(JsValue canvas, DomElement element, string type, JsValue options);

    /// <summary>The context that the canvas has got in that way, or <see langword="null"/>.</summary>
    ICanvasContext? SuppliedContextOf(DomElement element);

    /// <summary>A canvas has got its context of two dimensions.</summary>
    void OnContextCreated(DomElement canvas);

    /// <summary>A script begins to draw on a canvas of two dimensions (<see cref="CanvasRenderingContext2D.DrawingBegan"/>).</summary>
    void OnDrawingBegan(CanvasRenderingContext2D context);

    /// <summary>The pixels of a canvas as a script finds them now, whatever context it has. Only one without an area has none.</summary>
    CanvasImageSource PixelsOf(DomElement canvas);
}

/// <param name="Bitmap">The pixels, if there are any.</param>
/// <param name="OriginClean">Whether a script may read a canvas that they are drawn on.</param>
/// <param name="CanvasSize">The size of the canvas it is; null for an image.</param>
internal readonly record struct CanvasImageSource(
    Broiler.Graphics.Imaging.BBitmap? Bitmap, bool OriginClean, (int Width, int Height)? CanvasSize = null);
