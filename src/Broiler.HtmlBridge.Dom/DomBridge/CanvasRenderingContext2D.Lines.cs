using System.Drawing;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;

namespace Broiler.HtmlBridge;

/// <summary>The dashes of a stroke, the clip, and whether a point is in the path or on its stroke.</summary>
internal sealed partial class CanvasRenderingContext2D
{
    /// <summary>How far from an edge, in pixels, a point is still on it.</summary>
    private const double OnEdge = 1e-4;

    private float[] _lineDash = [];

    /// <summary>The pixels that can be drawn on, and how far each can; null while that is all of them.</summary>
    private CanvasCoverage? _clip;

    /// <summary>The lengths of dashes and gaps in turn; none for a stroke without gaps.</summary>
    internal IReadOnlyList<float> LineDash => _lineDash;

    /// <summary>How far into <see cref="LineDash"/> a stroke begins.</summary>
    internal float LineDashOffset { get; set; }

    private bool IsDashed => _lineDash.Any(static length => length > 0);

    /// <summary>The box of pixels that the clip leaves.</summary>
    private Rectangle DrawnBox => _clip?.Bounds ?? (_bitmap is null ? Rectangle.Empty : new(0, 0, Width, Height));

    /// <summary>Takes <paramref name="lengths"/>, twice when they are odd in number, or nothing of them when one is not a length.</summary>
    internal void SetLineDash(IReadOnlyList<double> lengths)
    {
        if (lengths.Any(static length => !double.IsFinite(length) || length < 0))
            return;

        float[] dash = [.. lengths.Select(static length => (float)Math.Min(length, float.MaxValue))];
        _lineDash = dash.Length % 2 == 0 ? dash : [.. dash, .. dash];
    }

    /// <summary>Leaves of what can be drawn on only what the current path encloses. As in Chromium, not while the transform leaves no area.</summary>
    internal void Clip(CanvasFillRule rule)
    {
        if (!TryInvert(Transform, out _))
            return;

        var inPath = CanvasCoverage.Of(_subpaths, rule, DrawnBox);
        _clip = _clip is null ? inPath : inPath.Intersect(_clip);
    }

    /// <summary>Whether the path encloses a point of the canvas, or has it on its edge, wherever the transform has gone since.</summary>
    internal bool IsPointInPath(double x, double y, CanvasFillRule rule)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
            return false;

        int winding = 0, crossings = 0;
        var edgesThere = new List<(double X, double Y)>();
        foreach (var (from, to) in CanvasCoverage.EdgesOf(_subpaths))
        {
            double alongX = (double)to.X - from.X, alongY = (double)to.Y - from.Y;
            if (IsOn(x - from.X, y - from.Y, alongX, alongY))
                edgesThere.Add((alongX, alongY));

            if (from.Y <= y == to.Y <= y || from.X + (y - from.Y) * alongX / alongY <= x)
                continue;
            crossings++;
            winding += alongY > 0 ? 1 : -1;
        }

        if (rule == CanvasFillRule.EvenOdd ? crossings % 2 != 0 : winding != 0)
            return true;

        // Edges that run along each other in opposite directions have nothing between them, such as those of a mere line.
        while (edgesThere.Count > 0)
        {
            var edge = edgesThere[^1];
            edgesThere.RemoveAt(edgesThere.Count - 1);
            var back = edgesThere.FindIndex(other =>
                edge.X * other.X + edge.Y * other.Y < 0 &&
                Math.Abs(edge.X * other.Y - edge.Y * other.X) <= 1e-6 * Math.Abs(edge.X * other.X + edge.Y * other.Y));
            if (back < 0)
                return true;
            edgesThere.RemoveAt(back);
        }

        return false;

        static bool IsOn(double x, double y, double alongX, double alongY)
        {
            var square = alongX * alongX + alongY * alongY;
            if (square == 0)
                return false;
            var share = Math.Clamp((x * alongX + y * alongY) / square, 0, 1);
            x -= share * alongX;
            y -= share * alongY;
            return x * x + y * y <= OnEdge * OnEdge;
        }
    }

    /// <summary>Whether a stroke of the path, with its dashes, would be over a point of the canvas.</summary>
    internal bool IsPointInStroke(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !(LineWidth > 0))
            return false;

        return PiecesOfStroke(_subpaths, new((float)x, (float)y, 0, 0)).Any(Contains);

        bool Contains(PointF[] piece)
        {
            bool? side = null;
            for (var i = 0; i < piece.Length; i++)
            {
                PointF from = piece[i], to = piece[(i + 1) % piece.Length];
                double alongX = (double)to.X - from.X, alongY = (double)to.Y - from.Y;
                var away = (alongX * (y - from.Y) - alongY * (x - from.X)) / Math.Sqrt(alongX * alongX + alongY * alongY);
                if (Math.Abs(away) <= OnEdge || double.IsNaN(away))
                    continue;
                if (side is { } known && known != away > 0)
                    return false;
                side = away > 0;
            }

            return side is not null;
        }
    }

    private void StrokeDashes(IEnumerable<IReadOnlyList<PointF>> lines)
    {
        if (_bitmap is not null && LineWidth > 0)
        {
            PaintCoverage(
                CanvasCoverage.Of(PiecesOfStroke(lines, DrawnBox), CanvasFillRule.NonZero, DrawnBox), StrokeStyle, StrokePaint);
        }
    }

    /// <summary>What a stroke of <paramref name="lines"/> is made of (<see cref="CanvasStroke.PiecesOf"/>), at least <paramref name="within"/> an area.</summary>
    private IEnumerable<PointF[]> PiecesOfStroke(IEnumerable<IReadOnlyList<PointF>> lines, RectangleF within)
    {
        if (!TryInvert(Transform, out var inverse))
            return [];

        var transform = Transform;
        double width = LineWidth;
        var reach = (float)Math.Min(CanvasStroke.Reach(width, transform), float.MaxValue);
        within.Inflate(reach, reach);
        return lines
            .Select(line => line
                .Where(static point => float.IsFinite(point.X) && float.IsFinite(point.Y))
                .Select(point => inverse.Transform(new BPoint(point.X, point.Y)))
                .ToList())
            .SelectMany(line => IsDashed ? CanvasStroke.DashesOf(line, _lineDash, LineDashOffset, transform, within) : [line])
            .SelectMany(line => CanvasStroke.PiecesOf(line, width, transform));
    }

    private void PaintCoverage(CanvasCoverage shape, string style, CanvasPaint? paint)
    {
        if (shape.IsEmpty)
            return;

        Paint((canvas, color) =>
        {
            using var pixels = shape.Paint(color);
            canvas.DrawBitmap(pixels, shape.Bounds, new RectangleF(0, 0, pixels.Width, pixels.Height));
        }, style, paint, shape.Bounds);
    }

    /// <summary>
    /// Draws what <paramref name="clip"/> leaves of <paramref name="operation"/>. <see cref="Broiler.Graphics.Rendering.BCanvas"/> can do
    /// that where it leaves whole pixels of a box; otherwise it is drawn apart and cut out.
    /// </summary>
    private void DrawClipped(CanvasCoverage clip, Action<Broiler.Graphics.Rendering.BCanvas> operation, RectangleF? extent)
    {
        var area = clip.Bounds;
        if (extent is { } reached)
        {
            area = Rectangle.Intersect(area, Rectangle.FromLTRB(
                (int)Math.Clamp(MathF.Floor(reached.Left) - 1, 0, Width), (int)Math.Clamp(MathF.Floor(reached.Top) - 1, 0, Height),
                (int)Math.Clamp(MathF.Ceiling(reached.Right) + 1, 0, Width), (int)Math.Clamp(MathF.Ceiling(reached.Bottom) + 1, 0, Height)));
        }

        if (_bitmap is null || area.Width <= 0 || area.Height <= 0)
            return;

        if (clip.IsWholeIn(area))
        {
            Composite(operation, area);
            return;
        }

        using var layer = new BBitmap(area.Width, area.Height);
        using (var canvas = layer.OpenCanvas())
        {
            canvas.Translate(-area.Left, -area.Top);
            operation(canvas);
        }

        using var left = clip.Cut(layer, area);
        Composite(canvas => canvas.DrawBitmap(left, area, new RectangleF(0, 0, area.Width, area.Height)));
    }

    /// <summary>A box round <paramref name="lines"/> stroked <paramref name="width"/> pixels wide, or null when they go nowhere or to infinity.</summary>
    private static RectangleF? ExtentOf(IEnumerable<IReadOnlyList<PointF>> lines, float width)
    {
        float left = float.PositiveInfinity, top = float.PositiveInfinity, right = float.NegativeInfinity, bottom = float.NegativeInfinity;
        foreach (var line in lines)
        {
            foreach (var point in line)
            {
                left = MathF.Min(left, point.X);
                right = MathF.Max(right, point.X);
                top = MathF.Min(top, point.Y);
                bottom = MathF.Max(bottom, point.Y);
            }
        }

        var box = RectangleF.FromLTRB(left - width, top - width, right + width, bottom + width);
        return float.IsFinite(box.Left) && float.IsFinite(box.Top) && float.IsFinite(box.Width) && float.IsFinite(box.Height) ? box : null;
    }

    /// <summary>Clears a pixel, as far as the clip lets it.</summary>
    private void ClearPixel(BBitmap bitmap, int x, int y)
    {
        var admitted = _clip?.At(x, y) ?? byte.MaxValue;
        if (admitted == byte.MaxValue)
        {
            bitmap.SetPixel(x, y, BColor.Transparent);
        }
        else if (admitted > 0)
        {
            var pixel = bitmap.GetPixel(x, y);
            bitmap.SetPixel(x, y, new BColor(pixel.R, pixel.G, pixel.B, (byte)Math.Round(pixel.A * (1 - admitted / 255.0))));
        }
    }
}
