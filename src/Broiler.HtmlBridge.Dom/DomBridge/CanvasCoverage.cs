using System.Drawing;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;

namespace Broiler.HtmlBridge;

/// <summary>Which points a path encloses: HTML's <c>CanvasFillRule</c>.</summary>
internal enum CanvasFillRule
{
    NonZero,
    EvenOdd,
}

/// <summary>
/// How much of each pixel a shape covers, from 0 to 255: of those in <see cref="Bounds"/>, as it covers none of the others.
/// </summary>
/// <remarks>
/// <c>BCanvas</c> clips to rectangles alone, fills a polygon by the even-odd rule alone, whatever its subpaths are, and gives
/// every stroke round ends. This is what the canvas clips to any other shape with, and paints a dashed stroke and an
/// <c>evenodd</c> fill from. Its edges are smooth, as Chromium's are: each row of pixels is cut into
/// <see cref="LinesPerRow"/> lines, and along a line the coverage is exact.
/// </remarks>
internal sealed class CanvasCoverage
{
    private const int LinesPerRow = 16;

    private readonly byte[] _values;
    private readonly Lazy<bool> _isWhole;

    private CanvasCoverage(Rectangle bounds, byte[] values)
    {
        Bounds = bounds;
        _values = values;
        _isWhole = new(() => !_values.AsSpan().ContainsAnyExcept(byte.MaxValue));
    }

    /// <summary>A box of pixels that holds all the shape covers.</summary>
    internal Rectangle Bounds { get; }

    /// <summary>Whether the shape covers no pixel at all.</summary>
    internal bool IsEmpty => _values.Length == 0;

    /// <summary>Whether it covers every pixel of its <see cref="Bounds"/>, so that they say all there is to it.</summary>
    internal bool IsWhole => _isWhole.Value;

    internal byte At(int x, int y) => Bounds.Contains(x, y) ? _values[(y - Bounds.Top) * Bounds.Width + x - Bounds.Left] : (byte)0;

    /// <summary>Whether it covers every pixel of <paramref name="area"/>.</summary>
    internal bool IsWholeIn(Rectangle area)
    {
        if (!Bounds.Contains(area))
            return false;

        for (var y = area.Top; y < area.Bottom; y++)
        {
            if (_values.AsSpan((y - Bounds.Top) * Bounds.Width + area.Left - Bounds.Left, area.Width).ContainsAnyExcept(byte.MaxValue))
                return false;
        }

        return true;
    }

    /// <summary>
    /// What <paramref name="contours"/> enclose by <paramref name="rule"/> of the pixels <paramref name="within"/>. One that is
    /// open is closed, and a point that is nowhere is left out.
    /// </summary>
    internal static CanvasCoverage Of(IEnumerable<IReadOnlyList<PointF>> contours, CanvasFillRule rule, Rectangle within)
    {
        var edges = new List<Edge>();
        double left = double.PositiveInfinity, top = double.PositiveInfinity, right = double.NegativeInfinity, bottom = double.NegativeInfinity;
        foreach (var (from, to) in EdgesOf(contours))
        {
            left = Math.Min(left, from.X);
            right = Math.Max(right, from.X);
            top = Math.Min(top, from.Y);
            bottom = Math.Max(bottom, from.Y);
            if (from.Y != to.Y)
                edges.Add(Edge.Between(from, to));
        }

        if (edges.Count == 0)
            return new(Rectangle.Empty, []);

        var bounds = Rectangle.FromLTRB(
            (int)Math.Clamp(Math.Floor(left), within.Left, within.Right), (int)Math.Clamp(Math.Floor(top), within.Top, within.Bottom),
            (int)Math.Clamp(Math.Ceiling(right), within.Left, within.Right), (int)Math.Clamp(Math.Ceiling(bottom), within.Top, within.Bottom));
        if (bounds.Width == 0 || bounds.Height == 0)
            return new(Rectangle.Empty, []);

        edges.Sort(static (a, b) => a.Top.CompareTo(b.Top));
        var values = new byte[bounds.Width * bounds.Height];
        var next = 0;
        var crossed = new List<Edge>();
        var crossings = new List<(double X, int Direction)>();

        // What the spans of a row cover in part, pixel by pixel, and how many more than the pixel before it each is wholly in.
        var partly = new double[bounds.Width];
        var wholly = new int[bounds.Width + 1];
        for (var row = 0; row < bounds.Height; row++)
        {
            Array.Clear(partly);
            Array.Clear(wholly);
            for (var line = 0; line < LinesPerRow; line++)
            {
                var y = bounds.Top + row + (line + 0.5) / LinesPerRow;
                while (next < edges.Count && edges[next].Top <= y)
                    crossed.Add(edges[next++]);

                crossings.Clear();
                var kept = 0;
                for (var i = 0; i < crossed.Count; i++)
                {
                    var edge = crossed[i];
                    if (edge.Bottom <= y)
                        continue;
                    crossed[kept++] = edge;
                    crossings.Add((edge.Left + (y - edge.Top) * edge.Slope - bounds.Left, edge.Direction));
                }

                crossed.RemoveRange(kept, crossed.Count - kept);
                crossings.Sort(static (a, b) => a.X.CompareTo(b.X));
                var winding = 0;
                for (var i = 0; i + 1 < crossings.Count; i++)
                {
                    winding += crossings[i].Direction;
                    if (rule == CanvasFillRule.EvenOdd ? i % 2 == 0 : winding != 0)
                        Cover(partly, wholly, crossings[i].X, crossings[i + 1].X);
                }
            }

            var whole = 0;
            for (var x = 0; x < bounds.Width; x++)
            {
                whole += wholly[x];
                values[row * bounds.Width + x] = (byte)Math.Round(Math.Min(1, (whole + partly[x]) / LinesPerRow) * byte.MaxValue);
            }
        }

        return new(bounds, values);
    }

    /// <summary>What both cover, one within the other.</summary>
    internal CanvasCoverage Intersect(CanvasCoverage other)
    {
        var bounds = Rectangle.Intersect(Bounds, other.Bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return new(Rectangle.Empty, []);

        var values = new byte[bounds.Width * bounds.Height];
        for (var y = 0; y < bounds.Height; y++)
            for (var x = 0; x < bounds.Width; x++)
                values[y * bounds.Width + x] = Part(At(bounds.Left + x, bounds.Top + y), other.At(bounds.Left + x, bounds.Top + y));
        return new(bounds, values);
    }

    /// <summary>The shape in <paramref name="color"/>: the pixels of its <see cref="Bounds"/>, which are not to be empty.</summary>
    internal BBitmap Paint(BColor color)
    {
        var pixels = new byte[_values.Length * 4];
        for (var i = 0; i < _values.Length; i++)
        {
            pixels[i * 4] = color.R;
            pixels[i * 4 + 1] = color.G;
            pixels[i * 4 + 2] = color.B;
            pixels[i * 4 + 3] = Part(color.A, _values[i]);
        }

        return new(Bounds.Width, Bounds.Height, pixels, takeOwnership: true);
    }

    /// <summary>What is left of <paramref name="layer"/>, which holds the pixels of <paramref name="area"/>, in the shape.</summary>
    internal BBitmap Cut(BBitmap layer, Rectangle area)
    {
        var pixels = layer.CopyRgba();
        for (var y = 0; y < area.Height; y++)
            for (var x = 0; x < area.Width; x++)
            {
                var alpha = (y * area.Width + x) * 4 + 3;
                if (pixels[alpha] != 0)
                    pixels[alpha] = Part(pixels[alpha], At(area.Left + x, area.Top + y));
            }
        return new(area.Width, area.Height, pixels, takeOwnership: true);
    }

    /// <summary>The edges of <paramref name="contours"/>, each of which ends where it began.</summary>
    internal static IEnumerable<(PointF From, PointF To)> EdgesOf(IEnumerable<IReadOnlyList<PointF>> contours)
    {
        foreach (var contour in contours)
        {
            PointF? first = null, last = null;
            foreach (var point in contour)
            {
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
                    continue;
                if (last is { } from)
                    yield return (from, point);
                first ??= point;
                last = point;
            }

            if (first is { } start && last is { } end)
                yield return (end, start);
        }
    }

    private static byte Part(byte of, byte covered) => (byte)((of * covered + byte.MaxValue / 2) / byte.MaxValue);

    private static void Cover(double[] partly, int[] wholly, double from, double to)
    {
        from = Math.Clamp(from, 0, partly.Length);
        to = Math.Clamp(to, 0, partly.Length);
        if (to <= from)
            return;

        int first = (int)from, last = (int)to;
        if (first == last)
        {
            partly[first] += to - from;
            return;
        }

        partly[first] += first + 1 - from;
        wholly[first + 1]++;
        wholly[last]--;
        if (last < partly.Length)
            partly[last] += to - last;
    }

    /// <summary>An edge that is not level, from its upper end down.</summary>
    private readonly record struct Edge(double Top, double Bottom, double Left, double Slope, int Direction)
    {
        internal static Edge Between(PointF from, PointF to)
        {
            var (upper, lower) = from.Y < to.Y ? (from, to) : (to, from);
            return new(upper.Y, lower.Y, upper.X, ((double)lower.X - upper.X) / ((double)lower.Y - upper.Y), from.Y < to.Y ? 1 : -1);
        }
    }
}
