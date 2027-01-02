using System.Diagnostics;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The time that the scripts of a page read, in milliseconds since its time origin: that of <c>performance.now()</c> and the entries beside
/// it, of an animation frame, and of <c>document.timeline</c>. A page compares them, so they are one.
/// </summary>
/// <remarks>
/// It is the real time. But where nobody watches the page, as in a capture, the event loop does not wait for the next timer or the next frame.
/// The page is then told of the time that it would have waited. Otherwise an animation that goes by the time would be caught on its way,
/// wherever it had got to when the frames ran out.
/// </remarks>
internal sealed class PageClock
{
    private long _origin = Stopwatch.GetTimestamp();
    private double _skipped;

    /// <summary>Whether somebody sees the frames of the page as they are drawn.</summary>
    public bool IsWatched { get; set; }

    public double Now => At(Stopwatch.GetTimestamp());

    /// <summary>The time at <paramref name="timestamp"/>, which is one of <see cref="Stopwatch.GetTimestamp"/> and counts as no earlier than the time origin.</summary>
    public double At(long timestamp) => Math.Max(0, Stopwatch.GetElapsedTime(_origin, timestamp).TotalMilliseconds) + _skipped;

    /// <summary>Begins anew for a page whose time origin is <paramref name="origin"/>.</summary>
    public void Start(long origin) => (_origin, _skipped) = (origin, 0);

    /// <summary>The event loop goes on without having waited for so long.</summary>
    public void Skip(double milliseconds)
    {
        if (!IsWatched)
            _skipped += milliseconds;
    }
}
