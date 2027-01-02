using System.Collections.ObjectModel;
using System.Globalization;
using Broiler.Dom;
using Broiler.Graphics.Rendering;
using Broiler.HtmlBridge.Dom.Features;

namespace Broiler.HtmlBridge;

/// <summary>
/// What canvases show, for whoever paints the page. A document names the surface of each canvas by its number, and the painter
/// asks the surface for the picture. So drawing on a canvas changes nothing in the document: it is not serialized again, and not
/// parsed and laid out again.
/// </summary>
/// <remarks>
/// It was a PNG in an attribute of the canvas. A page with an animation of 1280 by 720 pixels had one encoded, decoded and laid out
/// for each frame, and canvases in frames did not show at all.
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// The attribute that has the number of a canvas' surface, in the document that is drawn alone. What a page writes there itself
    /// means nothing.
    /// </summary>
    internal const string CanvasSurfaceAttr = "data-broiler-surface";

    /// <summary>The canvases of two dimensions on which the running task draws.</summary>
    private readonly List<CanvasRenderingContext2D> _drawnCanvases = [];

    /// <summary>The surfaces that the document names which is being handed out.</summary>
    private Dictionary<ulong, ILiveSurface>? _namedSurfaces;

    private IReadOnlyDictionary<ulong, ILiveSurface> _canvasSurfaces = ReadOnlyDictionary<ulong, ILiveSurface>.Empty;

    /// <summary>
    /// The surfaces of the canvases in the document that <see cref="SerializeToHtml"/> or <see cref="GetRenderDocument"/> handed out
    /// last, by the numbers under which it names them. Whoever draws the document needs these as well.
    /// </summary>
    /// <remarks>
    /// The pictures go on to change while the page's scripts run, and any thread may ask for them. When the bridge is disposed of,
    /// contexts that the host has supplied have none any more: <see cref="CopyCanvasPictures"/> is for whoever draws later.
    /// </remarks>
    public IReadOnlyDictionary<ulong, ILiveSurface> CanvasSurfaces => Volatile.Read(ref _canvasSurfaces);

    /// <summary>
    /// The same surfaces with the pictures that they have now, for a host that draws the document when the page has gone on or is gone.
    /// </summary>
    public IReadOnlyDictionary<ulong, ILiveSurface> CopyCanvasPictures() =>
        CanvasSurfaces.ToDictionary(static it => it.Key, static ILiveSurface (it) => BBitmapSurface.CopyOf(it.Value));

    /// <summary>Makes a document for a host, and has <see cref="CanvasSurfaces"/> follow it.</summary>
    private T HandOut<T>(Func<T> makeDocument)
    {
        // Between two tasks, every picture is ready.
        if (_taskDepth == 0)
            FinishCanvasPictures();

        var outer = _namedSurfaces;
        var named = _namedSurfaces = [];
        try
        {
            var document = makeDocument();
            Volatile.Write(ref _canvasSurfaces, named);
            return document;
        }
        finally
        {
            _namedSurfaces = outer;
        }
    }

    /// <summary>
    /// The number for a canvas in a document that is drawn, or <see langword="null"/> if it cannot show anything. Whether there is a
    /// picture now does not matter: a context that is lost has none, and one again later, without another document.
    /// </summary>
    private string? NameCanvasSurface(DomElement canvas)
    {
        if (SurfaceOf(canvas) is not { } surface || CanvasBinding.SizeOf(canvas) is not { Width: > 0, Height: > 0 })
            return null;

        _namedSurfaces?.TryAdd(surface.Id, surface);
        return surface.Id.ToString(CultureInfo.InvariantCulture);
    }

    private ILiveSurface? SurfaceOf(DomElement canvas) =>
        _suppliedContexts.TryGetValue(canvas, out var context) ? context.Surface : CanvasBinding.SurfaceOf(canvas);

    private void NameCanvasSurface(DomElement canvas, DomElement projected)
    {
        if (NameCanvasSurface(canvas) is { } name)
            projected.SetAttribute(CanvasSurfaceAttr, name);
        else
            projected.RemoveAttribute(CanvasSurfaceAttr);
    }

    /// <summary>A canvas has got its context, and with that something to show. Where it is shown, the document has to name it.</summary>
    private void OnCanvasContextCreated(DomElement canvas)
    {
        if (canvas.IsConnected)
            NoteRenderStateChange(affectsLayout: false);
    }

    void ICanvasHost.OnContextCreated(DomElement canvas) => OnCanvasContextCreated(canvas);

    /// <summary>
    /// A script begins to draw on a canvas of two dimensions. The picture is ready when the task is over, and only then somebody
    /// gets to see it.
    /// </summary>
    void ICanvasHost.OnDrawingBegan(CanvasRenderingContext2D context) => _drawnCanvases.Add(context);

    private void FinishCanvasPictures()
    {
        foreach (var context in _drawnCanvases)
            context.EndDrawing();
        _drawnCanvases.Clear();
    }
}
