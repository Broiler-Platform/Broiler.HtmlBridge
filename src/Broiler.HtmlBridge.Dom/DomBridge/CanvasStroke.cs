using System.Drawing;
using Broiler.Graphics.Geometry;

namespace Broiler.HtmlBridge;

/// <summary>
/// The shape of a stroke, with the ends and corners that a canvas begins with (<c>butt</c> and <c>miter</c>, up to a
/// <c>miterLimit</c> of 10), and the dashes of a line. Both are worked out before the transform, which scales them with the rest.
/// </summary>
internal static class CanvasStroke
{
    private const double MiterLimit = 10;

    /// <summary>A dash and the gap after it that are together shorter than this, in pixels, are not told apart any more.</summary>
    private const double LeastPeriod = 0.05;

    /// <summary>How far from its line a stroke of <paramref name="width"/> can reach, in pixels.</summary>
    internal static double Reach(double width, BMatrix3x2 transform) => width / 2 * MiterLimit * ScaleOf(transform) + 1;

    /// <summary>
    /// The pieces that a stroke of <paramref name="width"/> along <paramref name="line"/> is made of, in pixels. Each is convex,
    /// and all go round the same way, so that by the nonzero rule they are one shape.
    /// </summary>
    internal static IEnumerable<PointF[]> PiecesOf(IReadOnlyList<BPoint> line, double width, BMatrix3x2 transform)
    {
        var points = new List<BPoint>(line.Count);
        foreach (var point in line)
        {
            if (points.Count == 0 || !point.Equals(points[^1]))
                points.Add(point);
        }

        if (points.Count < 2)
            yield break;

        var half = width / 2;
        var first = DirectionOf(points[0], points[1]);
        var direction = first;
        for (var i = 1; i < points.Count; i++)
        {
            BPoint from = points[i - 1], to = points[i];
            double x = -direction.Y * half, y = direction.X * half;
            yield return Placed((from.X + x, from.Y + y), (to.X + x, to.Y + y), (to.X - x, to.Y - y), (from.X - x, from.Y - y));

            // The line that ends where it began has a corner there too.
            BPoint? following = i + 1 < points.Count ? DirectionOf(to, points[i + 1]) : to.Equals(points[0]) ? first : null;
            if (following is not { } next)
                yield break;
            if (Corner(to, direction, next) is { } corner)
                yield return corner;
            direction = next;
        }

        PointF[]? Corner(BPoint at, BPoint before, BPoint after)
        {
            var turn = before.X * after.Y - before.Y * after.X;
            var along = before.X * after.X + before.Y * after.Y;
            if (Math.Abs(turn) < 1e-9)
                return null;

            // On the outer side, which is the one that the line turns away from.
            var side = turn > 0 ? -half : half;
            (double X, double Y) a = (at.X - before.Y * side, at.Y + before.X * side), b = (at.X - after.Y * side, at.Y + after.X * side);
            if (turn > 0)
                (a, b) = (b, a);
            if ((1 + along) / 2 < 1 / (MiterLimit * MiterLimit))
                return Placed((at.X, at.Y), a, b);

            var tip = side / (1 + along);
            return Placed((at.X, at.Y), a, (at.X - (before.Y + after.Y) * tip, at.Y + (before.X + after.X) * tip), b);
        }

        PointF[] Placed(params ReadOnlySpan<(double X, double Y)> corners)
        {
            var placed = new PointF[corners.Length];
            for (var i = 0; i < corners.Length; i++)
            {
                var point = transform.Transform(new BPoint(corners[i].X, corners[i].Y));
                placed[i] = new((float)point.X, (float)point.Y);
            }

            return placed;
        }
    }

    /// <summary>
    /// The dashes of <paramref name="line"/>, by <paramref name="pattern"/>: lengths of dashes and gaps in turn, which are not all
    /// zero. Those that are not <paramref name="within"/> a part of the canvas may be missing.
    /// </summary>
    /// <remarks>
    /// Only what can be seen is cut into dashes, so that a line to a point a billion pixels away takes no longer than it
    /// does to the edge of the canvas.
    /// </remarks>
    internal static List<List<BPoint>> DashesOf(
        IReadOnlyList<BPoint> line, IReadOnlyList<float> pattern, double offset, BMatrix3x2 transform, RectangleF within)
    {
        var period = pattern.Sum(static length => (double)length);
        if (line.Count < 2 || period * ScaleOf(transform) < LeastPeriod)
            return [[.. line]];

        var dashes = new List<List<BPoint>>();
        var index = 0;
        double left = pattern[0];
        Skip((offset % period + period) % period);

        var beganInDash = index % 2 == 0;
        var dash = beganInDash ? new List<BPoint> { line[0] } : null;
        for (var i = 1; i < line.Count; i++)
        {
            BPoint from = line[i - 1], to = line[i];
            var length = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
            if (length == 0 || !double.IsFinite(length))
                continue;

            var (begin, end) = PartWithin(transform.Transform(from), transform.Transform(to), within);
            if (begin > 0)
                Jump(begin * length, At(begin * length));

            var at = begin * length;
            var stop = end * length;
            while (at < stop)
            {
                var step = Math.Min(left, stop - at);
                at += step;
                left -= step;
                dash?.Add(At(at));
                if (left <= 0)
                    Turn(At(at));
            }

            if (end < 1)
                Jump(length - stop, to);

            BPoint At(double distance) =>
                distance >= length ? to : new(from.X + (to.X - from.X) * distance / length, from.Y + (to.Y - from.Y) * distance / length);
        }

        // Where a closed line ends in a dash and began in one, they are one dash, round the corner.
        if (dash is not null && dashes.Count > 0 && beganInDash && line[0].Equals(line[^1]) &&
            dash[^1].Equals(line[^1]) && dashes[0][0].Equals(line[0]))
        {
            dash.AddRange(dashes[0].Skip(1));
            dashes.RemoveAt(0);
        }

        if (dash is not null)
            dashes.Add(dash);
        return dashes;

        // Ends what is going on, a dash or a gap, and begins the next.
        void Turn(BPoint at)
        {
            if (dash is not null)
                dashes.Add(dash);
            Next();
            dash = index % 2 == 0 ? [at] : null;
        }

        // Goes on further down the line, without the dashes up to there.
        void Jump(double distance, BPoint to)
        {
            if (dash is not null)
                dashes.Add(dash);
            Skip(distance % period);
            dash = index % 2 == 0 ? [to] : null;
        }

        void Skip(double distance)
        {
            while (distance >= left)
            {
                distance -= left;
                Next();
            }

            left -= distance;
        }

        void Next()
        {
            index = (index + 1) % pattern.Count;
            left = pattern[index];
        }
    }

    /// <summary>How many pixels long something of length 1 can be.</summary>
    private static double ScaleOf(BMatrix3x2 transform) => Math.Max(
        Math.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12),
        Math.Sqrt(transform.M21 * transform.M21 + transform.M22 * transform.M22));

    private static BPoint DirectionOf(BPoint from, BPoint to)
    {
        double x = to.X - from.X, y = to.Y - from.Y;
        var length = Math.Sqrt(x * x + y * y);
        return new(x / length, y / length);
    }

    /// <summary>Which part of the line between two points is in <paramref name="area"/>, as shares of its length; (1, 1) when none is.</summary>
    private static (double Begin, double End) PartWithin(BPoint from, BPoint to, RectangleF area)
    {
        double begin = 0, end = 1;
        return Keep(from.X, to.X, area.Left, area.Right) && Keep(from.Y, to.Y, area.Top, area.Bottom) ? (begin, end) : (1, 1);

        bool Keep(double a, double b, double least, double most)
        {
            if (a == b)
                return a >= least && a <= most;

            double enters = (least - a) / (b - a), leaves = (most - a) / (b - a);
            begin = Math.Max(begin, Math.Min(enters, leaves));
            end = Math.Min(end, Math.Max(enters, leaves));
            return begin < end;
        }
    }
}
