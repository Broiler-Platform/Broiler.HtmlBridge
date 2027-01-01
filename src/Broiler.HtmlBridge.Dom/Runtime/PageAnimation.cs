using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>Where an animation of the page comes from, in the order in which they are composed.</summary>
internal enum AnimationSource
{
    /// <summary>A CSS transition.</summary>
    Transition,

    /// <summary>A CSS animation: a name in <c>animation-name</c>.</summary>
    Style,

    /// <summary>A script's <c>animate()</c>.</summary>
    Script,
}

/// <summary>How far an animation has got (Web Animations, "animation effect phases and states").</summary>
internal enum AnimationPhase
{
    Idle,
    Before,
    Active,
    After,
}

/// <summary>An event of an animation: its type, its <c>elapsedTime</c> in milliseconds, and when on the page's clock it was due.</summary>
internal readonly record struct AnimationChange(string Type, double Elapsed, double At);

/// <summary>
/// An animation of the page on the clock of its timers, in milliseconds: when it starts and when it is over, and whether a script holds it
/// or has moved it to another time. The rules are those of Web Animations; what an animation draws is not known here.
/// </summary>
internal sealed class PageAnimation(DomElement target, string? pseudoElement, AnimationSource source, string name, AnimationTiming timing)
{
    /// <summary>Times are sums of other times, so two that are meant to be the same can differ in their last digits.</summary>
    private const double Tolerance = 1e-6;

    private static long s_lastOrder;

    private double? _start;
    private double? _held;
    private AnimationPhase _phase;
    private double _iteration;

    public DomElement Target { get; } = target;

    /// <summary>Such as <c>::before</c>, or <see langword="null"/> for the element itself.</summary>
    public string? PseudoElement { get; } = pseudoElement;

    public AnimationSource Source { get; } = source;

    /// <summary>The name of the <c>@keyframes</c>, the property of a transition, or the <c>id</c> that a script gave.</summary>
    public string Name { get; } = name;

    public AnimationTiming Timing { get; set; } = timing;

    public double Rate { get; private set; } = 1;

    /// <summary>Of two animations of the same time and source, the one that was made first comes first.</summary>
    public long Order { get; } = Interlocked.Increment(ref s_lastOrder);

    /// <summary>The object that a script has for it, once one has asked.</summary>
    public JsValue Wrapper { get; set; } = JsValue.Missing;

    /// <summary>The value that a transition goes to, the one it came from, and how much of its duration it took for going back half-way.</summary>
    public (string From, string To, double Shortened) Values { get; init; } = (string.Empty, string.Empty, 1);

    /// <summary>What a script's animation draws.</summary>
    public IReadOnlyList<KeyframeEntry> Keyframes { get; init; } = [];

    /// <summary>Whether its end has been told since it last ran.</summary>
    public bool IsEndTold { get; private set; }

    /// <summary>Whether a script has looked at it or moved it, or has heard its end, and so knows where it is.</summary>
    public bool IsSeenByScript { get; set; }

    /// <summary>Whether the style has it stand still; a script can let it run all the same.</summary>
    public bool IsPausedByStyle { get; set; }

    public double ActiveDuration => Timing is { DurationMs: > 0, Iterations: > 0 } ? Timing.DurationMs * Timing.Iterations : 0;

    /// <summary>The time at which it is over, from its start; infinite for one that repeats for ever.</summary>
    public double End => Math.Max(0, Timing.DelayMs + ActiveDuration + Timing.EndDelayMs);

    public double? StartTime => _start;

    // ------------------------------------------------------------------
    //  Where it is
    // ------------------------------------------------------------------

    public double? TimeAt(double now)
    {
        if (_held is not null || _start is not { } start)
            return _held;

        var time = (now - start) * Rate;
        return Rate > 0
            ? time >= End - Tolerance ? End : time
            : time <= Tolerance ? 0 : time;
    }

    public string PlayStateAt(double now) =>
        TimeAt(now) is null ? "idle" : _held is not null ? "paused" : IsOverAt(now) ? "finished" : "running";

    public bool IsOverAt(double now) =>
        _held is null && TimeAt(now) is { } time && (Rate > 0 ? time >= End - Tolerance : time <= Tolerance);

    /// <summary>Whether it is still to come or under way, or keeps its last value: what <c>getAnimations()</c> tells of.</summary>
    public bool IsRelevantAt(double now) => PhaseAt(now) switch
    {
        AnimationPhase.Idle => false,
        AnimationPhase.Before => Rate > 0 || Timing.Fill is "backwards" or "both",
        AnimationPhase.Active => true,
        _ => Rate < 0 || Timing.Fill is "forwards" or "both" || !IsOverAt(now),
    };

    private AnimationPhase PhaseAt(double now)
    {
        if (TimeAt(now) is not { } time)
            return AnimationPhase.Idle;
        if (time < StartsAt - Tolerance || Rate < 0 && time <= StartsAt + Tolerance)
            return AnimationPhase.Before;
        return time > EndsAt + Tolerance || Rate > 0 && time >= EndsAt - Tolerance ? AnimationPhase.After : AnimationPhase.Active;
    }

    private double StartsAt => Math.Clamp(Timing.DelayMs, 0, End);

    private double EndsAt => Math.Clamp(Timing.DelayMs + ActiveDuration, 0, End);

    /// <summary>
    /// How far it is through its keyframes, from 0 to 1, or <see langword="null"/> when it has no effect: before its start and after its end,
    /// unless it fills that time.
    /// </summary>
    public double? ProgressAt(double now)
    {
        if (TimeAt(now) is not { } time)
            return null;

        var active = time - Timing.DelayMs;
        switch (PhaseAt(now))
        {
            case AnimationPhase.Before when Timing.Fill is not ("backwards" or "both"):
            case AnimationPhase.After when Timing.Fill is not ("forwards" or "both"):
                return null;
            case AnimationPhase.Before:
                active = 0;
                break;
            case AnimationPhase.After:
                active = ActiveDuration;
                break;
        }

        var overall = Timing.DurationMs > 0 ? active / Timing.DurationMs : PhaseAt(now) == AnimationPhase.Before ? 0 : Timing.Iterations;
        if (double.IsInfinity(overall))
            return 1;
        overall += Timing.IterationStart;

        // The end of an iteration is its last keyframe, and not the first one of an iteration that does not come.
        var iteration = Math.Floor(overall);
        var progress = overall - iteration;
        if (progress == 0 && overall > 0 && active > 0 && active >= ActiveDuration - Tolerance)
        {
            progress = 1;
            iteration--;
        }

        var isBackwards = Timing.Direction switch
        {
            "reverse" => true,
            "alternate" => iteration % 2 == 1,
            "alternate-reverse" => iteration % 2 == 0,
            _ => false,
        };
        return isBackwards ? 1 - progress : progress;
    }

    // ------------------------------------------------------------------
    //  What a script or a style does to it
    // ------------------------------------------------------------------

    /// <summary>Lets it run, from its beginning if it is over or was never run. Answers whether it can.</summary>
    public bool Play(double now)
    {
        var time = TimeAt(now);
        if (Rate > 0 && time is null or < 0 || Rate > 0 && time >= End - Tolerance)
        {
            time = 0;
        }
        else if (Rate < 0 && (time is null || time <= Tolerance || time > End))
        {
            if (double.IsInfinity(End))
                return false;
            time = End;
        }

        RunFrom(now, time ?? 0);
        return true;
    }

    public void Pause(double now)
    {
        _held = TimeAt(now) ?? (Rate < 0 && !double.IsInfinity(End) ? End : 0);
        _start = null;
    }

    /// <summary>Takes it to its end. Answers whether it has one.</summary>
    public bool Finish(double now)
    {
        if (Rate > 0 && double.IsInfinity(End))
            return false;

        RunFrom(now, Rate > 0 ? End : 0);
        return true;
    }

    public void MoveTo(double now, double time)
    {
        if (_start is null)
            _held = time;
        else
            RunFrom(now, time);
    }

    public void StartAt(double? time)
    {
        _start = time;
        _held = null;
        IsEndTold = false;
    }

    public void TurnTo(double now, double rate)
    {
        if (rate == 0)
        {
            Pause(now);
            return;
        }

        var time = TimeAt(now);
        Rate = rate;
        if (time is { } at && _start is not null)
            RunFrom(now, at);
    }

    private void RunFrom(double now, double time)
    {
        _held = null;
        _start = now - time / Rate;
        IsEndTold = false;
    }

    // ------------------------------------------------------------------
    //  What is told of it
    // ------------------------------------------------------------------

    private (string Run, string Start, string Iteration, string End, string Cancel) Types => Source == AnimationSource.Transition
        ? ("transitionrun", "transitionstart", string.Empty, "transitionend", "transitioncancel")
        : (string.Empty, "animationstart", "animationiteration", "animationend", "animationcancel");

    /// <summary>
    /// The events between the last time it was looked at and now, of an animation or a transition of a style; a script's has none of these.
    /// With <paramref name="isLooking"/> they are left for the next time, and with <paramref name="excluding"/> those of this very time.
    /// </summary>
    public IReadOnlyList<AnimationChange> ChangesUntil(double now, bool isLooking = false, bool excluding = false)
    {
        if (Source == AnimationSource.Script)
            return [];
        if (excluding)
            now -= 2 * Tolerance;

        var phase = PhaseAt(now);
        var time = TimeAt(now) ?? 0;
        var iteration = phase == AnimationPhase.Active && Timing.DurationMs > 0
            ? Math.Floor((time - Timing.DelayMs + Tolerance) / Timing.DurationMs)
            : 0;
        if (phase == _phase && iteration == _iteration)
            return [];

        var types = Types;
        var starts = Math.Max(0, Math.Min(-Timing.DelayMs, ActiveDuration));
        var ends = Math.Max(0, Math.Min(End - Timing.DelayMs, ActiveDuration));
        var changes = new List<AnimationChange>();
        void Add(string type, double elapsed, double time)
        {
            if (type.Length > 0)
                changes.Add(new AnimationChange(type, elapsed, Math.Min(ClockAt(time) ?? now, now)));
        }

        if (_phase == AnimationPhase.Idle && phase != AnimationPhase.Idle)
            Add(types.Run, starts, 0);

        switch (_phase, phase)
        {
            case (AnimationPhase.Idle or AnimationPhase.Before, AnimationPhase.Active):
                Add(types.Start, starts, StartsAt);
                break;
            case (AnimationPhase.Idle or AnimationPhase.Before, AnimationPhase.After):
                Add(types.Start, starts, StartsAt);
                Add(types.End, ends, EndsAt);
                break;
            case (AnimationPhase.Active, AnimationPhase.Active):
                Add(types.Iteration, iteration * Timing.DurationMs, Timing.DelayMs + iteration * Timing.DurationMs);
                break;
            case (AnimationPhase.Active, AnimationPhase.After):
                Add(types.End, ends, EndsAt);
                break;
            case (AnimationPhase.Active, AnimationPhase.Before):
                Add(types.End, starts, StartsAt);
                break;
            case (AnimationPhase.After, AnimationPhase.Active):
                Add(types.Start, ends, EndsAt);
                break;
            case (AnimationPhase.After, AnimationPhase.Before):
                Add(types.Start, ends, EndsAt);
                Add(types.End, starts, StartsAt);
                break;
        }

        if (!isLooking)
            (_phase, _iteration) = (phase, iteration);
        return changes;
    }

    /// <summary>The event of an animation that a style or a script has taken away, or none when it was over or had not been told of.</summary>
    public AnimationChange? CancelAt(double now)
    {
        var active = Math.Clamp((TimeAt(now) ?? 0) - Timing.DelayMs, 0, ActiveDuration);
        var wasUnderWay = _phase is AnimationPhase.Before or AnimationPhase.Active;
        (_start, _held, _phase, _iteration) = (null, null, AnimationPhase.Idle, 0);
        return wasUnderWay && Source != AnimationSource.Script ? new AnimationChange(Types.Cancel, active, now) : null;
    }

    public void TellEnd() => IsEndTold = true;

    /// <summary>
    /// When on the clock it has to be looked at next: for an event that <paramref name="isHeard"/>, or for its end when
    /// <paramref name="isEndAwaited"/>. Infinite for never.
    /// </summary>
    public double NextChange(double now, Func<PageAnimation, string, bool> isHeard, bool isEndAwaited)
    {
        if (isEndAwaited && !IsEndTold && IsOverAt(now))
            return now;
        foreach (var change in ChangesUntil(now, isLooking: true))
        {
            if (isHeard(this, change.Type))
                return now;
        }

        if (_start is null)
            return double.PositiveInfinity;

        var next = double.PositiveInfinity;
        void Consider(double time)
        {
            if (ClockAt(time) is { } at && at > now + Tolerance && at < next)
                next = at;
        }

        if (isEndAwaited && !IsEndTold)
            Consider(Rate > 0 ? End : 0);
        if (Source == AnimationSource.Script)
            return next;

        var types = Types;
        var (first, last) = Rate > 0 ? (StartsAt, EndsAt) : (EndsAt, StartsAt);
        if (ClockAt(first) is { } begins && begins > now + Tolerance && isHeard(this, types.Start))
            Consider(first);
        if (isHeard(this, types.End))
            Consider(last);
        if (Rate > 0 && Timing is { Iterations: > 1, DurationMs: > 0 } && isHeard(this, types.Iteration))
        {
            var iteration = Math.Floor(((now - _start.Value) * Rate - Timing.DelayMs + Tolerance) / Timing.DurationMs) + 1;
            if (Math.Max(iteration, 1) < Timing.Iterations)
                Consider(Timing.DelayMs + Math.Max(iteration, 1) * Timing.DurationMs);
        }

        return next;
    }

    private double? ClockAt(double time) => _start is { } start && !double.IsInfinity(time) ? start + time / Rate : null;
}
