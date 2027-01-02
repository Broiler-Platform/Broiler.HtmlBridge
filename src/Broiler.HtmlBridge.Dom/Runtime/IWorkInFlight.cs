using System;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// Work a document handed to a worker or asynchronous network operation that will answer through the
/// document's event loop, and how a drain lets that answer arrive before the loop's clock moves on.
/// </summary>
/// <remarks>
/// <para>
/// The event loop's clock is virtual: when nothing is due, a drain moves it straight to the next
/// timer. A worker runs on its own thread in real time, so a page that posted to its worker and set a
/// timeout lost the race every time -- the timeout fired before the worker had answered, or even
/// fetched its script. A drain that may block asks <see cref="HasWorkInFlight"/> before the clock
/// would move (<see cref="HasWorkDueNow"/> false) and waits; one that must not block, a window's
/// render pump, simply does not step until the answer is queued.
/// </para>
/// <para>
/// Internal, and implemented by the bridge alone: the public <c>IDomBridgeRuntime</c> stays as it
/// is, and the drains that use this find it by asking the bridge they hold.
/// </para>
/// </remarks>
internal interface IWorkInFlight
{
    /// <summary>
    /// Whether bounded worker or network work remains, including network completions awaiting delivery.
    /// </summary>
    bool HasWorkInFlight { get; }

    /// <summary>
    /// Whether the event loop's next step runs something at the current time rather than moving its
    /// clock on to a later timer.
    /// </summary>
    bool HasWorkDueNow { get; }

    /// <summary>
    /// Whether the event loop's next step runs nothing but animation frames, of a page whose host goes on with its animation
    /// (<see cref="DomBridgeSessionOptions.AnimatesInRealTime"/>). There is always a next one, so nobody waits for the last.
    /// </summary>
    bool HasOnlyLiveFrames { get; }

    /// <summary>
    /// Waits up to <paramref name="timeout"/> for work or a timer to become runnable. May return early
    /// so the host can observe cancellation; callers recheck the work predicates. An animation frame is no
    /// reason to return: it can run at any time.
    /// </summary>
    bool AwaitWorkInFlight(TimeSpan timeout);
}
