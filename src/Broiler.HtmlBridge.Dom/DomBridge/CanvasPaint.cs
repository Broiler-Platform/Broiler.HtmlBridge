using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>What a fill or a stroke can be painted with besides one color: a gradient or a pattern.</summary>
internal abstract class CanvasPaint
{
    /// <summary>The object a script knows it by, which <c>fillStyle</c> reads back as.</summary>
    internal JsValue Handle { get; set; }

    /// <summary>The color at a point, in the coordinates that the canvas has when it is painted.</summary>
    internal abstract BColor Sample(double x, double y);
}

/// <summary>A <c>CanvasPattern</c>: the pixels that an image had when it was made, over and over.</summary>
/// <param name="pixels">The pixels, or null for a canvas on which nothing was ever drawn.</param>
/// <param name="repeatX">Whether it goes on to the left and the right.</param>
/// <param name="repeatY">Whether it goes on upwards and downwards.</param>
/// <param name="originClean">Whether a script may read a canvas that is painted with it.</param>
internal sealed class CanvasPatternPaint(BBitmap? pixels, bool repeatX, bool repeatY, bool originClean) : CanvasPaint
{
    private BMatrix3x2? _toPixels = BMatrix3x2.Identity;

    internal bool OriginClean => originClean;

    /// <summary>Places the pattern by <paramref name="transform"/>. By one that flattens it to a line, it paints nothing.</summary>
    internal void SetTransform(BMatrix3x2 transform) =>
        _toPixels = CanvasRenderingContext2D.TryInvert(transform, out var inverse) ? inverse : null;

    internal override BColor Sample(double x, double y)
    {
        if (pixels is null || _toPixels is not { } toPixels)
            return BColor.Transparent;

        var at = toPixels.Transform(new BPoint(x, y));
        return Place(at.X, pixels.Width, repeatX) is { } column && Place(at.Y, pixels.Height, repeatY) is { } row
            ? pixels.GetPixel(column, row)
            : BColor.Transparent;
    }

    private static int? Place(double at, int length, bool repeats)
    {
        at = Math.Floor(at);
        if (repeats)
            at -= Math.Floor(at / length) * length;
        return at >= 0 && at < length ? (int)at : null;
    }
}
