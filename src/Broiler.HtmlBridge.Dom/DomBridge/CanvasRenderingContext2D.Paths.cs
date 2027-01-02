using System.Drawing;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;

namespace Broiler.HtmlBridge;

internal sealed partial class CanvasRenderingContext2D
{
    internal CanvasPaint? FillPaint { get; set; }
    internal CanvasPaint? StrokePaint { get; set; }

    public void Ellipse(double x, double y, double rx, double ry, double rotation,
        double start, double end, bool anticlockwise)
    {
        var sweep = end - start;
        if (!anticlockwise)
            sweep = sweep >= Math.Tau ? Math.Tau : (sweep % Math.Tau + Math.Tau) % Math.Tau;
        else
            sweep = -sweep >= Math.Tau ? -Math.Tau : -((-sweep % Math.Tau + Math.Tau) % Math.Tau);
        var steps = Math.Max(1, FlatteningSteps((float)Math.Max(rx, ry), Math.Abs(sweep)));
        var path = CurrentSubpath();
        var cos = Math.Cos(rotation);
        var sin = Math.Sin(rotation);
        for (var i = 0; i <= steps; i++)
        {
            var angle = start + sweep * i / steps;
            var px = rx * Math.Cos(angle);
            var py = ry * Math.Sin(angle);
            path.Add(TransformPoint(x + px * cos - py * sin, y + px * sin + py * cos));
        }
    }

    public void Bezier(double x1, double y1, double x2, double y2, double x, double y)
    {
        var path = CurrentSubpath();
        if (path.Count == 0) path.Add(TransformPoint(x1, y1));
        Flatten(path[^1], TransformPoint(x1, y1), TransformPoint(x2, y2), TransformPoint(x, y), 0);
        void Flatten(PointF a, PointF b, PointF c, PointF d, int depth)
        {
            // De Casteljau subdivision, bounded even for hostile coordinates.
            var ux = 3 * b.X - 2 * a.X - d.X; var uy = 3 * b.Y - 2 * a.Y - d.Y;
            var vx = 3 * c.X - 2 * d.X - a.X; var vy = 3 * c.Y - 2 * d.Y - a.Y;
            if (depth >= 12 || Math.Max(ux * ux, vx * vx) + Math.Max(uy * uy, vy * vy) <= 0.25)
            { path.Add(d); return; }
            static PointF Mid(PointF p, PointF q) => new((p.X + q.X) / 2, (p.Y + q.Y) / 2);
            var ab = Mid(a, b); var bc = Mid(b, c); var cd = Mid(c, d);
            var abc = Mid(ab, bc); var bcd = Mid(bc, cd); var mid = Mid(abc, bcd);
            Flatten(a, ab, abc, mid, depth + 1); Flatten(mid, bcd, cd, d, depth + 1);
        }
    }

    public void Quadratic(double cx, double cy, double x, double y)
    {
        var path = CurrentSubpath();
        if (path.Count == 0) path.Add(TransformPoint(cx, cy));
        if (!InversePoint(path[^1].X, path[^1].Y, out var p)) return;
        Bezier(p.X + (cx - p.X) * 2 / 3, p.Y + (cy - p.Y) * 2 / 3,
            x + (cx - x) * 2 / 3, y + (cy - y) * 2 / 3, x, y);
    }

    /// <summary>A line to where the circle that touches both sides of the corner at (x1, y1) does, and along it round the corner.</summary>
    public void ArcTo(double x1, double y1, double x2, double y2, double radius)
    {
        var path = CurrentSubpath();
        if (path.Count == 0) path.Add(TransformPoint(x1, y1));
        if (!InversePoint(path[^1].X, path[^1].Y, out var from)) return;

        double ax = from.X - x1, ay = from.Y - y1, bx = x2 - x1, by = y2 - y1;
        double a = Math.Sqrt(ax * ax + ay * ay), b = Math.Sqrt(bx * bx + by * by);
        var sin = (ax * by - ay * bx) / (a * b);
        if (radius == 0 || a == 0 || b == 0 || Math.Abs(sin) < 1e-6) { path.Add(TransformPoint(x1, y1)); return; }

        var toTouch = radius * (1 + (ax * bx + ay * by) / (a * b)) / Math.Abs(sin);
        ax /= a; ay /= a; bx /= b; by /= b;
        double cx = x1 + ax * toTouch - ay * radius * Math.Sign(sin), cy = y1 + ay * toTouch + ax * radius * Math.Sign(sin);
        Ellipse(cx, cy, radius, radius, 0, Math.Atan2(y1 + ay * toTouch - cy, x1 + ax * toTouch - cx),
            Math.Atan2(y1 + by * toTouch - cy, x1 + bx * toTouch - cx), anticlockwise: sin > 0);
    }

    /// <summary>
    /// A closed rectangle with round corners, by the radii of the one at (x, y) and, from there along the width, of the
    /// other three. Radii that are too large for it are all made smaller alike. The next subpath begins at (x, y).
    /// </summary>
    public void RoundRect(double x, double y, double width, double height, (double X, double Y)[] radii)
    {
        var (first, second, third, fourth) = (radii[0], radii[1], radii[2], radii[3]);
        var scale = Math.Min(
            Math.Min(Fits(width, first.X + second.X), Fits(height, second.Y + third.Y)),
            Math.Min(Fits(width, third.X + fourth.X), Fits(height, fourth.Y + first.Y)));

        // A negative size goes the other way from (x, y).
        int right = width < 0 ? -1 : 1, down = height < 0 ? -1 : 1;
        List<PointF> path = [];
        Corner(first, x, y, 1, 1, Math.PI);
        Corner(second, x + width, y, -1, 1, Math.PI * 1.5);
        Corner(third, x + width, y + height, -1, -1, 0);
        Corner(fourth, x, y + height, 1, -1, Math.PI / 2);
        path.Add(path[0]);
        _subpaths.Add(path);
        _subpaths.Add([TransformPoint(x, y)]);

        static double Fits(double size, double radii) => radii > 0 ? Math.Min(1, Math.Abs(size) / radii) : 1;

        void Corner((double X, double Y) radius, double cornerX, double cornerY, int inX, int inY, double start)
        {
            double rx = radius.X * scale, ry = radius.Y * scale;
            double cx = cornerX + inX * right * rx, cy = cornerY + inY * down * ry;
            var steps = FlatteningSteps(Math.Max(rx, ry), Math.PI / 2);
            for (var i = 0; i <= steps; i++)
            {
                var angle = start + Math.PI / 2 * i / steps;
                path.Add(TransformPoint(cx + right * rx * Math.Cos(angle), cy + down * ry * Math.Sin(angle)));
            }
        }
    }

    private void Paint(Action<BCanvas, BColor> operation, string style, CanvasPaint? paint, RectangleF? extent = null)
    {
        if (paint is null) { Draw(canvas => operation(canvas, ResolveColor(style)), extent); return; }
        if (_bitmap is null) return;
        using var mask = new BBitmap(Width, Height);
        using (var canvas = mask.OpenCanvas()) operation(canvas, new BColor(255, 255, 255));
        Colorize(mask, paint);
        Draw(canvas => canvas.DrawBitmap(mask, new RectangleF(0, 0, Width, Height), new RectangleF(0, 0, Width, Height)), extent);
    }

    private void Colorize(BBitmap mask, CanvasPaint paint)
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var coverage = mask.GetPixel(x, y).A;
                if (coverage == 0) continue;
                var color = InversePoint(x + 0.5, y + 0.5, out var local)
                    ? paint.Sample(local.X, local.Y) : BColor.Transparent;
                mask.SetPixel(x, y, new BColor(color.R, color.G, color.B,
                    (byte)Math.Clamp(Math.Round(color.A * coverage / 255.0 * GlobalAlpha), 0, 255)));
            }
    }
}
