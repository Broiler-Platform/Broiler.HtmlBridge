using System;
using System.Threading;

namespace Broiler.HtmlBridge;

/// <summary>
/// The clock of the task that is running for a document, which a wait on the network pauses: a
/// browser's fetch does not hold up its event loop, so the time a blocking fetch here waits is not the
/// task's, and a long task is not made of it.
/// </summary>
/// <remarks>
/// It goes where the task goes, which need not be one thread: an engine can run the page's script on another while the page's
/// waits for it. The threads that prefetch or run workers can have been started by a task, and have its clock with them, but
/// their fetches do not hold it up (<see cref="ITaskClock.Pause"/>).
/// </remarks>
internal static class TaskClock
{
    private static readonly AsyncLocal<ITaskClock?> Running = new();

    /// <summary>The clock of the running task, or <see langword="null"/> for none.</summary>
    internal static ITaskClock? Current
    {
        get => Running.Value;
        set => Running.Value = value;
    }

    /// <summary>
    /// Pauses the running task's clock until the scope is disposed, on whichever thread that is: the
    /// wait on the network an awaited fetch ends after.
    /// </summary>
    internal static WaitScope Waiting() => Running.Value is { } clock && clock.Pause() ? new WaitScope(clock) : default;

    /// <summary>A wait on the network, which <see cref="Dispose"/> ends.</summary>
    internal readonly struct WaitScope(ITaskClock? clock) : IDisposable
    {
        public void Dispose() => clock?.Resume();
    }
}

/// <summary>A task's clock, which a wait on the network stops and starts again.</summary>
internal interface ITaskClock
{
    /// <summary>
    /// A wait is starting: what follows is not the task's time. Answers <see langword="false"/>, and goes on, when it is none of
    /// the task's own, which the thread that asks tells.
    /// </summary>
    bool Pause();

    /// <summary>The wait <see cref="Pause"/> began is over.</summary>
    void Resume();
}
