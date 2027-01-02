using System.Drawing;
using Broiler.CSS;
using Broiler.Graphics;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Media.Image;

namespace Broiler.HtmlBridge;

/// <summary>
/// The HTML5 Canvas 2D context that backs the <c>canvas.getContext("2d")</c> binding (see the
/// <c>CanvasBinding</c> feature module — which builds the context and its drawing
/// callbacks). Internal to the Canvas binding.
/// </summary>
/// <remarks>
/// <para>
/// <b>This context has pixels.</b> It owns a <see cref="BBitmap"/> the size of the canvas and rasterises
/// every drawing call into it through <see cref="BCanvas"/>, so <c>getImageData</c> and <c>toDataURL</c>
/// report what was actually drawn.
/// </para>
/// <para>
/// It has not always. An earlier revision removed a <c>CanvasDrawCommand</c> recorder that no renderer ever
/// read, leaving every drawing method a literal empty body — a style-state stub with no backing store.
/// The pixel-readback API was then deliberately left <em>absent</em> rather than stubbed, because
/// returning zeroed pixels would have turned an honest <c>TypeError</c> (which every feature detector on
/// the web reads correctly as "no canvas readback") into a false claim of support. That reasoning held
/// only while nothing rasterised; a real backing store is what retires it, and it is what this type now
/// is. See <c>docs/html5test-exceptions.md</c>.
/// </para>
/// <para>
/// <b>What is exact and what is approximate.</b> Rect fills, <c>clearRect</c>, path fills and strokes,
/// <c>globalAlpha</c> and the separable <c>globalCompositeOperation</c> blend modes rasterise through
/// <see cref="BCanvas"/> and are as exact as that rasteriser is. Text is drawn through
/// <see cref="BImageRenderer"/>'s glyph path — real outlines from the system font — and measured through
/// <see cref="BTextMeasurer"/>. Its built-in provider resolves the same face and advances the pen the
/// same way, so with it <c>measureText</c> and the <c>textAlign</c> placement derived from it match the
/// drawn glyphs; both are unshaped (no kerning, no ligatures, no fallback along the family list). That
/// holds only while no host has registered a platform text-metrics provider, and the shipping Windows
/// browser does register one, so there measurement and placement follow DirectWrite rather than the drawn
/// face (see <see cref="MeasureTextWidth"/>). Affine transforms affect path coordinates, text and images;
/// transformed image sampling is nearest-neighbour and path stroke widths remain in device pixels. Dashed
/// strokes, clips and <c>evenodd</c> fills are not <see cref="BCanvas"/>'s, which has none of them: their
/// pixels are worked out here (<see cref="CanvasCoverage"/>, <see cref="CanvasStroke"/>), with smooth edges, and
/// the width of a dashed stroke goes by the transform too. Every stroke has <c>butt</c> ends and <c>miter</c>
/// corners to <c>isPointInStroke</c>, while an undashed one is drawn with round ones.
/// </para>
/// <para>
/// <b>A zero-area canvas has no bitmap.</b> <c>&lt;canvas width="0"&gt;</c> is legal and
/// <see cref="BBitmap"/> rejects a zero dimension, so <see cref="_bitmap"/> is null there and every
/// operation degrades to the answer the spec gives for an empty bitmap. The same null stands in when the
/// requested bitmap is too large to allocate.
/// </para>
/// <para>
/// <b>Not <see cref="IDisposable"/>.</b> The bitmap is a <c>byte[]</c> and <see cref="BBitmap"/>'s own
/// <c>Dispose</c> only sets a flag, so there is nothing to release deterministically; the context lives
/// as long as the canvas element that owns it and the GC reclaims both. A <c>Dispose</c> nothing calls
/// would be a footgun rather than hygiene — calling it would leave every later drawing call throwing
/// <c>ObjectDisposedException</c> on a canvas the page still holds.
/// </para>
/// </remarks>
internal sealed partial class CanvasRenderingContext2D
{
    /// <summary>
    /// Largest bitmap this context will allocate, in pixels (256 MiB of RGBA). A page is free to ask for
    /// a canvas far larger than it can use — <c>width</c> and <c>height</c> are unsigned longs in the IDL
    /// — and the spec's answer to a bitmap that cannot be allocated is to have no bitmap rather than to
    /// fault, so an over-large request degrades exactly as a zero-area one does.
    /// </summary>
    private const long MaxBitmapPixels = 64L * 1024 * 1024;

    private BBitmap? _bitmap;
    private bool _isDrawing;
    internal BBitmap? Bitmap => _bitmap;

    /// <summary>
    /// What the canvas shows, for whoever paints the page. It has a new picture when <see cref="EndDrawing"/> says so, and not with
    /// each drawing: nobody is to see half of a picture.
    /// </summary>
    internal BBitmapSurface Surface { get; } = new();

    /// <summary>Called with the first drawing after <see cref="EndDrawing"/>. Whoever listens says when the picture is ready.</summary>
    internal Action<CanvasRenderingContext2D>? DrawingBegan { get; init; }

    /// <summary>The picture is ready, and can be shown.</summary>
    internal void EndDrawing()
    {
        if (!_isDrawing)
            return;

        _isDrawing = false;
        Surface.EndEdit();
    }

    /// <summary>The bitmap, for somebody who is going to change it.</summary>
    private BBitmap? BeginDrawing()
    {
        if (!_isDrawing && DrawingBegan is { } began)
        {
            _isDrawing = true;
            Surface.BeginEdit();
            began(this);
        }

        return _bitmap;
    }

    internal bool OriginClean { get; private set; } = true;

    /// <summary>Keeps scripts from reading the canvas from now on.</summary>
    internal void Taint() => OriginClean = false;

    internal void DrawImage(BBitmap source, RectangleF destination, RectangleF sourceRect, bool originClean)
    {
        if (_bitmap is null) return;
        OriginClean &= originClean;
        // A self-copy must read the pixels from before the operation. Alpha belongs to the draw,
        // not the loaded image, so never change the source's backing store.
        BBitmap? copy = null;
        try
        {
            if (ReferenceEquals(source, _bitmap) || GlobalAlpha != 1)
            {
                copy = source.Copy();
                if (GlobalAlpha != 1)
                {
                    for (int y = 0; y < copy.Height; y++)
                        for (int x = 0; x < copy.Width; x++)
                        {
                            var pixel = copy.GetPixel(x, y);
                            copy.SetPixel(x, y, new BColor(pixel.R, pixel.G, pixel.B,
                                (byte)Math.Round(pixel.A * Math.Clamp(GlobalAlpha, 0, 1))));
                        }
                }
            }
            if (Transform.IsIdentity)
                Draw(canvas => canvas.DrawBitmap(copy ?? source, destination, sourceRect), destination);
            else
                DrawTransformedImage(copy ?? source, destination, sourceRect);
        }
        finally { copy?.Dispose(); }
    }
    private BFontStyle _resolvedFont = CanvasFont.Default;
    private readonly Stack<CanvasState> _stateStack = new();
    private readonly List<List<PointF>> _subpaths = [];

    public CanvasRenderingContext2D(int width, int height) => Allocate(width, height);

    /// <summary>Canvas width in pixels.</summary>
    public int Width { get; private set; }
    /// <summary>Canvas height in pixels.</summary>
    public int Height { get; private set; }
    /// <summary>Current fill color.</summary>
    public string FillStyle { get; set; } = "#000000";
    /// <summary>Current stroke color.</summary>
    public string StrokeStyle { get; set; } = "#000000";
    /// <summary>Current line width.</summary>
    public float LineWidth { get; set; } = 1.0f;
    /// <summary>
    /// The last <c>font</c> value that parsed, read back as it was assigned rather than serialized. Set
    /// through <see cref="TrySetFont"/>, which keeps it and the font it resolved to together.
    /// </summary>
    public string Font { get; private set; } = "10px sans-serif";
    /// <summary>Current text alignment.</summary>
    public string TextAlign { get; set; } = "start";
    /// <summary>Current global alpha (transparency).</summary>
    public float GlobalAlpha { get; set; } = 1.0f;
    /// <summary>Current compositing/blending operator.</summary>
    public BCanvas.BlendMode GlobalCompositeOperation { get; set; } = BCanvas.BlendMode.normal;

    /// <summary>
    /// Reacts to <c>canvas.width</c>/<c>canvas.height</c> being assigned: HTML resets the bitmap to
    /// transparent black and the context to its default state on <em>every</em> assignment, even one
    /// that does not change the value — which is what makes <c>canvas.width = canvas.width</c> the
    /// idiomatic way to clear a canvas. Doing this only on a size change would break that idiom
    /// silently, so the caller decides when it happens and this always resets.
    /// </summary>
    public void ResetSurface(int width, int height)
    {
        BeginDrawing();
        var previous = _bitmap;
        Allocate(width, height);
        previous?.Dispose();

        _stateStack.Clear();
        OriginClean = true;
        _subpaths.Clear();
        FillStyle = "#000000";
        StrokeStyle = "#000000";
        FillPaint = StrokePaint = null;
        Transform = BMatrix3x2.Identity;
        LineWidth = 1.0f;
        _lineDash = [];
        LineDashOffset = 0;
        _clip = null;
        Font = "10px sans-serif";
        _resolvedFont = CanvasFont.Default;
        TextAlign = "start";
        GlobalAlpha = 1.0f;
        GlobalCompositeOperation = BCanvas.BlendMode.normal;
    }

    /// <summary>
    /// Assigns <c>font</c>. HTML ignores a value that does not parse as a CSS <c>font</c> value, and the
    /// CSS-wide keywords, so such a value changes nothing and answers false. The size is resolved here
    /// rather than at draw time because the spec fixes a relative size when the attribute is set.
    /// </summary>
    public bool TrySetFont(string value)
    {
        if (!CanvasFont.TryResolve(value, out BFontStyle? font))
            return false;

        Font = value;
        _resolvedFont = font;
        return true;
    }

    private void Allocate(int width, int height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        _bitmap = Width > 0 && Height > 0 && (long)Width * Height <= MaxBitmapPixels
            ? new BBitmap(Width, Height)
            : null;
        Surface.Show(_bitmap);
    }

    // ---- rectangles -------------------------------------------------------------------------------

    /// <summary>Fills a rectangle at the specified position and size.</summary>
    public void FillRect(float x, float y, float width, float height)
    {
        if (width == 0 || height == 0)
            return;
        PointF[] points = RectPoints(x, y, width, height);
        Paint((canvas, color) => canvas.FillPolygon(points, color), FillStyle, FillPaint, ExtentOf([points], 0));
    }

    /// <summary>Strokes a rectangle outline at the specified position and size.</summary>
    public void StrokeRect(float x, float y, float width, float height)
    {
        PointF[] points = RectPoints(x, y, width, height, true);
        if (IsDashed)
        {
            StrokeDashes([points]);
            return;
        }

        float lineWidth = Math.Max(LineWidth, 0f);
        Paint((canvas, color) => canvas.DrawPathStroke(points, color, lineWidth), StrokeStyle, StrokePaint, ExtentOf([points], lineWidth));
    }

    /// <summary>
    /// Clears a rectangular area, making it fully transparent. This <em>replaces</em> the pixels rather
    /// than compositing onto them, so it is written straight to the bitmap: every blending path in
    /// <see cref="BCanvas"/> would leave a fully transparent source with no effect at all.
    /// </summary>
    public void ClearRect(float x, float y, float width, float height)
    {
        if (width == 0 || height == 0 || BeginDrawing() is not { } bitmap)
            return;

        if (!Transform.IsIdentity)
        {
            using var mask = new BBitmap(Width, Height);
            using (var canvas = mask.OpenCanvas()) canvas.FillPolygon(RectPoints(x, y, width, height), BColor.White);
            for (var py = 0; py < Height; py++)
                for (var px = 0; px < Width; px++)
                    if (mask.GetPixel(px, py).A != 0) ClearPixel(bitmap, px, py);
            return;
        }

        RectangleF rect = Normalize(x, y, width, height);
        int minX = Math.Max(0, (int)MathF.Floor(rect.Left));
        int minY = Math.Max(0, (int)MathF.Floor(rect.Top));
        int maxX = Math.Min(Width - 1, (int)MathF.Ceiling(rect.Right) - 1);
        int maxY = Math.Min(Height - 1, (int)MathF.Ceiling(rect.Bottom) - 1);

        for (int py = minY; py <= maxY; py++)
        {
            for (int px = minX; px <= maxX; px++)
                ClearPixel(bitmap, px, py);
        }
    }

    // ---- paths ------------------------------------------------------------------------------------

    /// <summary>Begins a new drawing path.</summary>
    public void BeginPath() => _subpaths.Clear();

    /// <summary>Moves the pen to the specified point without drawing.</summary>
    public void MoveTo(float x, float y) => _subpaths.Add([TransformPoint(x, y)]);

    /// <summary>Draws a straight line from the current point to the specified point.</summary>
    public void LineTo(float x, float y) => CurrentSubpath().Add(TransformPoint(x, y));

    /// <summary>
    /// Draws an arc centered at (x, y) with the given radius and angles, flattened into line segments
    /// fine enough that the chord never departs from the true arc by more than a quarter pixel.
    /// </summary>
    public void Arc(float x, float y, float radius, float startAngle, float endAngle)
    {
        if (radius <= 0)
        {
            CurrentSubpath().Add(new PointF(x, y));
            return;
        }

        double sweep = endAngle - startAngle;
        // A canvas arc without an explicit direction runs clockwise, wrapping at most one full turn.
        if (sweep > Math.Tau)
            sweep = Math.Tau;
        else if (sweep < -Math.Tau)
            sweep = -Math.Tau;

        int steps = FlatteningSteps(radius, Math.Abs(sweep));
        List<PointF> subpath = CurrentSubpath();
        for (int i = 0; i <= steps; i++)
        {
            double angle = startAngle + (sweep * i / steps);
            subpath.Add(new PointF(
                x + (float)(radius * Math.Cos(angle)),
                y + (float)(radius * Math.Sin(angle))));
        }
    }

    /// <summary>Closes the current path by connecting the last point to the first.</summary>
    public void ClosePath()
    {
        if (_subpaths.Count == 0)
            return;
        List<PointF> subpath = _subpaths[^1];
        if (subpath.Count > 1 && subpath[0] != subpath[^1])
            subpath.Add(subpath[0]);
    }

    /// <summary>Fills the current path with the current fill style.</summary>
    /// <remarks>
    /// Only <see cref="CanvasFillRule.EvenOdd"/> takes the subpaths together. By the other rule each is filled by itself, as
    /// <see cref="BCanvas.FillPolygon"/> does that, so one that goes round the other way leaves no hole in another.
    /// </remarks>
    public void Fill(CanvasFillRule rule = CanvasFillRule.NonZero)
    {
        if (_subpaths.Count == 0)
            return;
        if (rule == CanvasFillRule.EvenOdd)
        {
            PaintCoverage(CanvasCoverage.Of(_subpaths, rule, DrawnBox), FillStyle, FillPaint);
            return;
        }

        Paint((canvas, color) =>
        {
            foreach (List<PointF> subpath in _subpaths)
            {
                if (subpath.Count >= 3)
                    canvas.FillPolygon([.. subpath], color);
            }
        }, FillStyle, FillPaint, ExtentOf(_subpaths, 0));
    }

    /// <summary>Strokes the current path with the current stroke style.</summary>
    public void Stroke()
    {
        if (_subpaths.Count == 0 || LineWidth <= 0)
            return;
        if (IsDashed)
        {
            StrokeDashes(_subpaths);
            return;
        }

        Paint((canvas, color) =>
        {
            foreach (List<PointF> subpath in _subpaths)
            {
                if (subpath.Count >= 2)
                    canvas.DrawPathStroke(subpath, color, LineWidth);
            }
        }, StrokeStyle, StrokePaint, ExtentOf(_subpaths, LineWidth));
    }

    // ---- text -------------------------------------------------------------------------------------

    /// <summary>Fills text at the specified position, where <paramref name="y"/> is the baseline.</summary>
    public void FillText(string text, float x, float y) => DrawText(text, x, y, ResolveColor(FillStyle), FillPaint);

    /// <summary>
    /// Strokes text at the specified position. The glyph rasteriser fills outlines rather than stroking
    /// them, so this paints the same glyphs in the stroke colour — the shape is right and the hairline
    /// interior of an outlined glyph is not.
    /// </summary>
    public void StrokeText(string text, float x, float y) => DrawText(text, x, y, ResolveColor(StrokeStyle), StrokePaint);

    /// <summary>
    /// Advance width of <paramref name="text"/> in the current font, after HTML's text preparation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is <see cref="BTextMeasurer.MeasureAdvance"/>. Broiler.Graphics' built-in metrics provider
    /// resolves the face exactly as <see cref="BImageRenderer"/> does and mirrors its pen advance, so with it
    /// the width is the drawn run's (unshaped, rounded to hundredths of a pixel) whatever the family, weight
    /// and slant. Nothing in this repository replaces that provider, so it is what the tests measure.
    /// </para>
    /// <para>
    /// <b>Caveat: the provider is process-global, and the shipping Windows browser replaces it.</b>
    /// Broiler.Graphics.Windows' <c>Direct2DRenderer</c> registers its DirectWrite provider when it is
    /// constructed (<c>BTextMeasurer.UseProviderIfDefault</c>), and Broiler.Browser.Windows' window creates
    /// one. From then on this returns DirectWrite's shaped, kerned advance, in a face DirectWrite resolves
    /// for itself — Segoe UI for <c>sans-serif</c>, Times New Roman for <c>serif</c>, Consolas for
    /// <c>monospace</c> — while <see cref="DrawText"/> still draws through the renderer's own faces (Arial
    /// first for <c>sans-serif</c>). There, even in the default font, <c>measureText</c>, <c>textAlign</c>
    /// placement and the scratch bitmap's extent follow DirectWrite rather than the glyphs drawn, and a long
    /// run can again be clipped by the scratch's one-em margin. It can also throw where the arithmetic
    /// estimate this replaced could not: a failed DirectWrite call surfaces from <c>measureText</c>,
    /// <c>fillText</c> and <c>strokeText</c>. No consumed API reaches the built-in provider once another is
    /// registered.
    /// </para>
    /// </remarks>
    public double MeasureTextWidth(string text) =>
        string.IsNullOrEmpty(text) ? 0.0 : BTextMeasurer.MeasureAdvance(CanvasFont.PrepareText(text), _resolvedFont);

    // ---- pixel access -----------------------------------------------------------------------------

    /// <summary>
    /// Reads back a rectangle of straight-alpha RGBA pixels. Out-of-bounds pixels read as transparent
    /// black, as the spec requires, so the returned buffer is always <c>width * height * 4</c> bytes.
    /// </summary>
    public byte[] GetImageData(int sx, int sy, int width, int height)
    {
        var data = new byte[(long)width * height * 4];
        if (_bitmap is null)
            return data;

        for (int row = 0; row < height; row++)
        {
            int srcY = sy + row;
            if (srcY < 0 || srcY >= Height)
                continue;
            for (int column = 0; column < width; column++)
            {
                int srcX = sx + column;
                if (srcX < 0 || srcX >= Width)
                    continue;

                BColor pixel = _bitmap.GetPixel(srcX, srcY);
                int offset = ((row * width) + column) * 4;
                data[offset] = pixel.R;
                data[offset + 1] = pixel.G;
                data[offset + 2] = pixel.B;
                data[offset + 3] = pixel.A;
            }
        }

        return data;
    }

    /// <summary>
    /// Writes a block of straight-alpha RGBA pixels back into the bitmap at
    /// (<paramref name="dx"/>, <paramref name="dy"/>). The pixels <em>replace</em> what is there —
    /// putImageData is not affected by <c>globalAlpha</c>, the composite operator or the clip.
    /// </summary>
    public void PutImageData(byte[] data, int dataWidth, int dataHeight, int dx, int dy)
    {
        if (BeginDrawing() is not { } bitmap)
            return;

        for (int row = 0; row < dataHeight; row++)
        {
            int destY = dy + row;
            if (destY < 0 || destY >= Height)
                continue;
            for (int column = 0; column < dataWidth; column++)
            {
                int destX = dx + column;
                if (destX < 0 || destX >= Width)
                    continue;

                int offset = ((row * dataWidth) + column) * 4;
                if (offset + 3 >= data.Length)
                    return;

                bitmap.SetPixel(destX, destY, new BColor(
                    data[offset], data[offset + 1], data[offset + 2], data[offset + 3]));
            }
        }
    }

    // ---- state ------------------------------------------------------------------------------------

    /// <summary>Saves the current drawing state onto a stack.</summary>
    public void Save() => _stateStack.Push(new CanvasState
    {
        FillStyle = FillStyle,
        StrokeStyle = StrokeStyle,
        FillPaint = FillPaint,
        StrokePaint = StrokePaint,
        Transform = Transform,
        LineWidth = LineWidth,
        LineDash = _lineDash,
        LineDashOffset = LineDashOffset,
        Clip = _clip,
        Font = Font,
        ResolvedFont = _resolvedFont,
        TextAlign = TextAlign,
        GlobalAlpha = GlobalAlpha,
        GlobalCompositeOperation = GlobalCompositeOperation,
    });

    /// <summary>Restores the most recently saved drawing state from the stack.</summary>
    public void Restore()
    {
        if (_stateStack.Count == 0)
            return;
        var state = _stateStack.Pop();
        FillStyle = state.FillStyle;
        StrokeStyle = state.StrokeStyle;
        FillPaint = state.FillPaint;
        StrokePaint = state.StrokePaint;
        Transform = state.Transform;
        LineWidth = state.LineWidth;
        _lineDash = state.LineDash;
        LineDashOffset = state.LineDashOffset;
        _clip = state.Clip;
        Font = state.Font;
        _resolvedFont = state.ResolvedFont;
        TextAlign = state.TextAlign;
        GlobalAlpha = state.GlobalAlpha;
        GlobalCompositeOperation = state.GlobalCompositeOperation;
    }

    // ---- internals --------------------------------------------------------------------------------

    /// <summary>
    /// Runs one drawing operation against the bitmap, wrapped in a blend layer when
    /// <see cref="GlobalCompositeOperation"/> asks for one. The layer is per-operation because a canvas
    /// operator applies to each draw against the accumulated bitmap, not to a group of them.
    /// </summary>
    /// <param name="operation">What draws.</param>
    /// <param name="extent">What it can reach, in pixels, when that is known: a clip leaves the rest alone.</param>
    private void Draw(Action<BCanvas> operation, RectangleF? extent = null)
    {
        if (_clip is null)
            Composite(operation);
        else
            DrawClipped(_clip, operation, extent);
    }

    /// <summary>The same without the clip, but for the pixels of <paramref name="within"/> alone when there is one.</summary>
    private void Composite(Action<BCanvas> operation, Rectangle? within = null)
    {
        if (BeginDrawing() is not { } bitmap)
            return;

        using BCanvas canvas = bitmap.OpenCanvas();
        if (within is { } box)
            canvas.PushClip(box);
        BCanvas.BlendMode? blendMode = BlendModeFor(GlobalCompositeOperation);
        if (blendMode is null)
        {
            operation(canvas);
            return;
        }

        canvas.SaveBlendLayer(blendMode);
        operation(canvas);
        canvas.RestoreBlendLayer();
    }

    /// <summary>
    /// Maps a <c>globalCompositeOperation</c> to the blend mode <see cref="BCanvas"/> implements, or
    /// null for plain source-over.
    /// </summary>
    private static BCanvas.BlendMode? BlendModeFor(BCanvas.BlendMode operation) => operation switch
    {
        BCanvas.BlendMode.multiply or BCanvas.BlendMode.screen or BCanvas.BlendMode.overlay or BCanvas.BlendMode.darken
            or BCanvas.BlendMode.lighten or BCanvas.BlendMode.difference or BCanvas.BlendMode.plus_lighter => operation,
        _ => null,
    };

    /// <summary>
    /// How script spells each operator. The enum cannot carry a hyphen, so neither direction may go through
    /// it by name: <c>ToString</c> answers <c>plus_lighter</c>, and <c>Enum.TryParse</c> also accepts digits,
    /// comma-separated lists and surrounding whitespace, each of which would set a state no page asked for.
    /// <c>source-over</c> is held as <c>normal</c>: it is the operator every blend mode already composites
    /// with, and a <c>normal</c> blend is plain drawing, which is all <see cref="Draw"/> does for it.
    /// </summary>
    private static readonly (string Keyword, BCanvas.BlendMode Operation)[] CompositeOperationKeywords =
    [
        ("source-over", BCanvas.BlendMode.normal),
        ("multiply", BCanvas.BlendMode.multiply),
        ("screen", BCanvas.BlendMode.screen),
        ("overlay", BCanvas.BlendMode.overlay),
        ("darken", BCanvas.BlendMode.darken),
        ("lighten", BCanvas.BlendMode.lighten),
        ("difference", BCanvas.BlendMode.difference),
        ("plus-lighter", BCanvas.BlendMode.plus_lighter),
    ];

    /// <summary>
    /// Whether the setter should accept this <c>globalCompositeOperation</c>. HTML requires an
    /// unrecognised value to be ignored — the state keeps its previous value — and this context treats
    /// an operator it cannot actually composite as unrecognised for the same reason the pixel APIs were
    /// absent rather than stubbed: a value that reads back as if it had been applied is a claim of
    /// support, and every canvas feature detector tests exactly this round-trip.
    /// </summary>
    public static bool IsSupportedCompositeOperation(string? operation) =>
        TryParseCompositeOperation(operation, out _);

    /// <summary>
    /// The operator a supported <c>globalCompositeOperation</c> keyword names. The value is lowercased and
    /// then compared ordinally, which is how the string state this replaced decided what to accept. Fails for
    /// anything <see cref="Draw"/> would not composite as named, so an accepted value is always one that is
    /// applied.
    /// </summary>
    public static bool TryParseCompositeOperation(string? value, out BCanvas.BlendMode operation)
    {
        string? lowered = value?.ToLowerInvariant();
        foreach ((string keyword, BCanvas.BlendMode candidate) in CompositeOperationKeywords)
        {
            if (string.Equals(lowered, keyword, StringComparison.Ordinal)
                && (candidate == BCanvas.BlendMode.normal || BlendModeFor(candidate) is not null))
            {
                operation = candidate;
                return true;
            }
        }

        operation = BCanvas.BlendMode.normal;
        return false;
    }

    /// <summary>
    /// The keyword <c>globalCompositeOperation</c> reads back as. An operator with no keyword cannot be
    /// stored through the setter; should one arrive another way it reads as <c>source-over</c>, which is
    /// what <see cref="Draw"/> composites it as.
    /// </summary>
    public static string CompositeOperationKeyword(BCanvas.BlendMode operation)
    {
        foreach ((string keyword, BCanvas.BlendMode candidate) in CompositeOperationKeywords)
        {
            if (candidate == operation)
                return keyword;
        }

        return "source-over";
    }

    private List<PointF> CurrentSubpath()
    {
        if (_subpaths.Count == 0)
            _subpaths.Add([]);
        return _subpaths[^1];
    }

    /// <summary>
    /// Segment count for flattening an arc so the chord's sagitta stays under a quarter pixel:
    /// <c>r(1 - cos(θ/2)) ≤ ¼</c>. Bounded at both ends so a hairline arc still gets a few segments and
    /// a huge one cannot produce an unbounded polygon.
    /// </summary>
    private static int FlatteningSteps(double radius, double sweep)
    {
        if (sweep <= 0)
            return 1;
        double maxAngle = 2 * Math.Acos(Math.Max(-1.0, 1.0 - (0.25 / radius)));
        int steps = maxAngle <= 0 ? int.MaxValue : (int)Math.Ceiling(sweep / maxAngle);
        return Math.Clamp(steps, 4, 4096);
    }

    /// <summary>Turns a possibly negative-extent rectangle into the positive one the rasteriser wants.</summary>
    private static RectangleF Normalize(float x, float y, float width, float height) =>
        new(
            width < 0 ? x + width : x,
            height < 0 ? y + height : y,
            Math.Abs(width),
            Math.Abs(height));

    /// <summary>
    /// Resolves a CSS colour string and folds <see cref="GlobalAlpha"/> into it. An unparseable style is
    /// the spec's no-op — the style keeps its previous value — but by the time it reaches here the
    /// setter has already accepted it, so black is the fallback the reference implementations use.
    /// </summary>
    private BColor ResolveColor(string style)
    {
        if (!CssValueParser.TryParseColor(style, out CssColor color))
            color = new CssColor(0, 0, 0);

        float alpha = color.Alpha * Math.Clamp(GlobalAlpha, 0f, 1f);
        return new BColor(color.Red, color.Green, color.Blue, (byte)Math.Clamp((int)MathF.Round(alpha), 0, 255));
    }

    /// <summary>
    /// Rasterises one text run through <see cref="BImageRenderer"/>, which owns the glyph outlines, and
    /// composites the result.
    /// </summary>
    /// <remarks>
    /// The renderer clears whatever surface it is handed, so the run cannot be drawn straight onto the
    /// canvas and goes to a scratch bitmap first. That scratch is sized to <b>the part of the run the
    /// canvas can actually show</b>, not to the run: a page may draw a megabyte of text at
    /// <c>font: 1000px</c>, and a scratch sized to that would be an allocation no machine has — while
    /// every pixel of it outside the canvas is discarded on composite anyway. The run's origin is
    /// shifted by however much of it falls off the left or top edge, so clipping the surface moves no
    /// glyph. The run's extent is <see cref="MeasureTextWidth"/>, the advance the glyphs are drawn with,
    /// so the scratch's right edge does not cut off a run wider than an estimate of it.
    /// </remarks>
    private void DrawText(string text, float x, float y, BColor color, CanvasPaint? paint)
    {
        if (_bitmap is null || string.IsNullOrEmpty(text) || (paint is null && color.A == 0))
            return;

        text = CanvasFont.PrepareText(text);
        if (!Transform.IsIdentity || paint is not null)
        {
            var list = new BRenderList();
            list.PushTransform(Transform);
            list.DrawText(new BTextRun(text, _resolvedFont, paint is null ? color : BColor.White),
                new BPoint(x - AlignmentOffset(MeasureTextWidth(text)), y - _resolvedFont.Size * 0.8));
            list.PopTransform();
            DrawTransformedList(list, paint);
            return;
        }
        double fontSize = _resolvedFont.Size;
        double runWidth = MeasureTextWidth(text);

        // Where the run would land on the canvas, with a margin for glyphs that overhang their advance.
        double margin = fontSize;
        double left = x - AlignmentOffset(runWidth) - margin;
        double top = y - fontSize;
        double right = left + runWidth + (margin * 2);
        double bottom = top + (fontSize * 2);

        // Intersect with the canvas; everything outside it is discarded on composite regardless.
        double visibleLeft = Math.Max(0, left);
        double visibleTop = Math.Max(0, top);
        int scratchWidth = (int)Math.Ceiling(Math.Min(Width, right) - visibleLeft);
        int scratchHeight = (int)Math.Ceiling(Math.Min(Height, bottom) - visibleTop);
        if (scratchWidth <= 0 || scratchHeight <= 0)
            return;

        // BImageRenderer places a run's baseline at origin.Y + fontSize * 0.8, so an origin this far
        // above the baseline puts it where the caller asked. Both coordinates are relative to the
        // scratch, which starts at the visible corner rather than at the run's own.
        var origin = new BPoint(
            left + margin - visibleLeft,
            (y - (fontSize * 0.8)) - visibleTop);

        var renderList = new BRenderList(1);
        renderList.DrawText(new BTextRun(text, _resolvedFont, color), origin);

        using var renderer = new BImageRenderer();
        using BBitmap scratch = renderer.RenderToImage(
            renderList,
            new BSurfaceDescriptor(new BSize(scratchWidth, scratchHeight), 1.0),
            new BFrameContext(BColor.Transparent));

        var destination = new RectangleF((float)visibleLeft, (float)visibleTop, scratchWidth, scratchHeight);
        var source = new RectangleF(0, 0, scratchWidth, scratchHeight);
        Draw(canvas => canvas.DrawBitmap(scratch, destination, source), destination);
    }

    /// <summary>
    /// Leftward shift for the current <c>textAlign</c>. <c>start</c>/<c>end</c> resolve as for
    /// left-to-right text: this context has no direction of its own to consult.
    /// </summary>
    private float AlignmentOffset(double runWidth) => TextAlign?.ToLowerInvariant() switch
    {
        "center" => (float)(runWidth / 2),
        "right" or "end" => (float)runWidth,
        _ => 0f,
    };

    private sealed class CanvasState
    {
        public string FillStyle { get; init; } = string.Empty;
        public string StrokeStyle { get; init; } = string.Empty;
        public CanvasPaint? FillPaint { get; init; }
        public CanvasPaint? StrokePaint { get; init; }
        public BMatrix3x2 Transform { get; init; }
        public float LineWidth { get; init; }
        public float[] LineDash { get; init; } = [];
        public float LineDashOffset { get; init; }
        public CanvasCoverage? Clip { get; init; }
        public string Font { get; init; } = string.Empty;
        public BFontStyle ResolvedFont { get; init; } = CanvasFont.Default;
        public string TextAlign { get; init; } = string.Empty;
        public float GlobalAlpha { get; init; }
        public BCanvas.BlendMode GlobalCompositeOperation { get; init; } = BCanvas.BlendMode.normal;
    }
}
