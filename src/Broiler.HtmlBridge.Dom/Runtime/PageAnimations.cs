namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>What <see cref="PageAnimations"/> asks of the bridge.</summary>
internal interface IPageAnimationHost
{
    /// <summary>Starts and ends the animations of the styles that have changed since the last frame.</summary>
    void FollowStyles(bool onlyFirst);

    /// <summary>Whether an event of <paramref name="type"/> that <paramref name="animation"/> sends would be heard.</summary>
    bool IsHeard(PageAnimation animation, string type);

    /// <summary>Whether a script waits for the end of <paramref name="animation"/>: by its promise or by its <c>finish</c> event.</summary>
    bool IsEndAwaited(PageAnimation animation);

    void Send(PageAnimation animation, AnimationChange change);

    /// <summary><paramref name="animation"/> is over: its effect ends, and its promise is kept.</summary>
    void End(PageAnimation animation);

    /// <summary>Sends the <c>finish</c> event of <paramref name="animation"/>, if it is heard.</summary>
    void SendFinish(PageAnimation animation);
}

/// <summary>The animations of the page that are still to come or under way, and the telling of what happens to them.</summary>
/// <remarks>
/// The event loop can be asked and added to from any thread, and so can this: what goes through the animations goes through a copy of the list.
/// </remarks>
/// <param name="host">The bridge.</param>
/// <param name="now">The time on the page's clock.</param>
internal sealed class PageAnimations(IPageAnimationHost host, Func<double> now) : IAnimationClock
{
    /// <summary>
    /// How long an animation may be that is let go to its end once it has started in the time that a host waits for. Without it, one that
    /// a timer starts shortly before the end of that time would stand still at its beginning.
    /// </summary>
    private const double LongestOverrunMs = DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs;

    /// <summary>
    /// How many are watched that nobody waits for, in case somebody does before they are over. A class on the body can start a transition
    /// of every element there is, and each that is watched is looked at whenever the loop asks what is next.
    /// </summary>
    private const int UnheardAnimations = 200;

    private readonly Lock _lock = new();
    private readonly List<PageAnimation> _animations = [];
    private readonly List<(PageAnimation Animation, AnimationChange Change)> _cancelled = [];

    private PageAnimation[] All
    {
        get
        {
            lock (_lock)
                return [.. _animations];
        }
    }

    private bool HasCancelled
    {
        get
        {
            lock (_lock)
                return _cancelled.Count > 0;
        }
    }

    public void DrawFrame(bool onlyFirst = false) => host.FollowStyles(onlyFirst);

    public void Add(PageAnimation animation)
    {
        lock (_lock)
        {
            if (!_animations.Contains(animation))
                _animations.Add(animation);
        }
    }

    private void Remove(List<PageAnimation> animations)
    {
        if (animations.Count == 0)
            return;

        var gone = animations.ToHashSet();
        lock (_lock)
            _animations.RemoveAll(gone.Contains);
    }

    /// <summary>Takes <paramref name="animation"/> away before its end, which is told if it was under way.</summary>
    public void Cancel(PageAnimation animation)
    {
        var change = animation.CancelAt(now());
        if (change is { } cancel && !host.IsHeard(animation, cancel.Type))
            change = null;

        lock (_lock)
        {
            _animations.Remove(animation);
            if (change is { } heard)
                _cancelled.Add((animation, heard));
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _animations.Clear();
            _cancelled.Clear();
        }
    }

    /// <summary>Drops those that nobody waits for: if they are over, and if there are very many of them.</summary>
    public void Sweep()
    {
        var time = now();
        var left = UnheardAnimations;
        var dropped = new List<PageAnimation>();
        foreach (var animation in All.Reverse())
        {
            if (animation.Source != AnimationSource.Script && double.IsInfinity(NextChangeOf(animation, time)) &&
                (animation.IsOverAt(time) || left-- <= 0))
            {
                dropped.Add(animation);
            }
        }

        Remove(dropped);
    }

    public void Pass(double time)
    {
        foreach (var animation in All)
        {
            var changes = animation.ChangesUntil(time, isLooking: true, excluding: true);
            if (changes.Count > 0 && !changes.Any(change => host.IsHeard(animation, change.Type)))
                animation.ChangesUntil(time, excluding: true);
        }
    }

    public double NextChange
    {
        get
        {
            var time = now();
            return HasCancelled ? time : All.Select(animation => NextChangeOf(animation, time)).DefaultIfEmpty(double.PositiveInfinity).Min();
        }
    }

    public bool IsAwaited
    {
        get
        {
            if (HasCancelled)
                return true;

            // One that repeats for ever is never done, and so no work that is left to do.
            var time = now();
            return All.Any(animation => !double.IsInfinity(animation.End) &&
                !double.IsInfinity(animation.NextChange(time, host.IsHeard, host.IsEndAwaited(animation))));
        }
    }

    public bool IsDueBy(double horizonMs)
    {
        if (HasCancelled)
            return true;

        var time = now();
        return All.Any(animation => NextChangeOf(animation, time) is var next && (next <= horizonMs ||
            animation.StartTime <= horizonMs && next - animation.StartTime <= LongestOverrunMs && !double.IsInfinity(animation.End)));
    }

    public void Run(Func<bool> checkpoint)
    {
        var time = now();
        var events = new List<(double At, PageAnimation Animation, Action Send)>();
        (PageAnimation Animation, AnimationChange Change)[] cancelled;
        lock (_lock)
        {
            cancelled = [.. _cancelled];
            _cancelled.Clear();
        }

        foreach (var (animation, change) in cancelled)
            events.Add((change.At, animation, () => host.Send(animation, change)));

        var ended = new List<PageAnimation>();
        foreach (var animation in All)
        {
            foreach (var change in animation.ChangesUntil(time))
            {
                if (host.IsHeard(animation, change.Type))
                    events.Add((change.At, animation, () => host.Send(animation, change)));
            }

            if (!animation.IsOverAt(time) || animation.IsEndTold)
                continue;

            animation.TellEnd();
            ended.Add(animation);
            events.Add((time, animation, () => host.SendFinish(animation)));
        }

        Remove(ended);
        foreach (var animation in ended)
            host.End(animation);

        // The promises of those that are over are kept, or broken, before any event is sent (measured).
        if (cancelled.Length + ended.Count > 0 && !checkpoint())
            return;

        foreach (var (_, _, send) in events.OrderBy(static e => e.At).ThenBy(static e => e.Animation.Source).ThenBy(static e => e.Animation.Order))
        {
            send();
            if (!checkpoint())
                return;
        }
    }

    // A script's animation changes what is drawn when it ends, whether anybody waits for it or not.
    private double NextChangeOf(PageAnimation animation, double time) =>
        animation.NextChange(time, host.IsHeard, animation.Source == AnimationSource.Script || host.IsEndAwaited(animation));
}
