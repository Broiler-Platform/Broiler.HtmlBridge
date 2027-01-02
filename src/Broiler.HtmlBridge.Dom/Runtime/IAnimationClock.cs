namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>The animations of a page as its event loop sees them: what changes with the clock besides its timers.</summary>
internal interface IAnimationClock
{
    /// <summary>
    /// A frame is drawn, as far as scripts can tell: a style that has changed starts and ends animations. With
    /// <paramref name="onlyFirst"/>, if none has been yet.
    /// </summary>
    void DrawFrame(bool onlyFirst = false);

    /// <summary>When something of an animation is due that a script waits for or that changes what is drawn. Infinite for never.</summary>
    double NextChange { get; }

    /// <summary>Whether a script waits for an animation.</summary>
    /// <remarks>An animation that none waits for is no work that is left to do. A host that drains all work would draw each at its end.</remarks>
    bool IsAwaited { get; }

    /// <summary>The time until <paramref name="time"/> has passed. What has happened in it unheard is past for whoever listens from then on.</summary>
    void Pass(double time);

    /// <summary>Whether something is due by <paramref name="horizonMs"/>, or is in an animation that started by then.</summary>
    bool IsDueBy(double horizonMs);

    /// <summary>
    /// Tells what is due now. <paramref name="checkpoint"/> runs after each event, as after any task, and answers whether the page goes on.
    /// </summary>
    void Run(Func<bool> checkpoint);
}
