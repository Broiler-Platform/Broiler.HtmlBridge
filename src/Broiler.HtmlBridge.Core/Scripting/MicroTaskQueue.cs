using Broiler.HtmlBridge.Logging;
using System;
using System.Collections.Generic;

namespace Broiler.HtmlBridge.Scripting;

/// <summary>
/// A simple micro-task queue that collects callbacks and drains them in
/// FIFO order. This models the micro-task queue defined by the
/// <see href="https://html.spec.whatwg.org/multipage/webappapis.html#microtask-queue">
/// HTML Living Standard</see>. Tasks enqueued during draining are processed
/// in the same drain cycle (like a real browser).
/// </summary>
public sealed class MicroTaskQueue
{
    private readonly Queue<Action> _queue = new();
    private readonly object _gate = new();
    private bool _draining;

    /// <summary>Number of tasks currently queued (excludes tasks already being drained).</summary>
    public int Count
    {
        get
        {
            lock (_gate)
                return _queue.Count;
        }
    }

    /// <summary>
    /// The promise jobs the running page's engine keeps for the host to run, or <see langword="null"/> where the engine runs
    /// them itself.
    /// </summary>
    /// <remarks>
    /// HTML has one queue for both. A job of the host's that has to keep its place among the engine's is queued there
    /// (<c>OnceJob</c>); any other was queued when no script was running, and so after them. A drain therefore runs the
    /// engine's first, and again what each task of the host's leaves there.
    /// </remarks>
    internal IEngineJobQueue? EngineJobs { get; set; }

    /// <summary>Whether a drain would run anything, of the host's or of the engine's.</summary>
    internal bool HasWork => Count > 0 || EngineJobs is { HasJobs: true };

    /// <summary>
    /// Enqueue a micro-task. If the queue is currently draining, the task
    /// will execute before the current drain cycle completes.
    /// </summary>
    /// <remarks>
    /// Safe from any thread: a <see cref="System.Threading.SynchronizationContext"/> that posts here
    /// is handed continuations by whichever thread completes the work they wait for. The tasks still
    /// run only on the thread that drains.
    /// </remarks>
    public void Enqueue(Action task)
    {
        ArgumentNullException.ThrowIfNull(task);
        lock (_gate)
            _queue.Enqueue(task);
    }

    private bool TryDequeue(out Action task)
    {
        lock (_gate)
            return _queue.TryDequeue(out task!);
    }

    /// <summary>
    /// Drain the queue, executing every task in FIFO order. Tasks added
    /// during draining are also executed. Exceptions are captured and
    /// returned so that one failing micro-task does not prevent subsequent
    /// tasks from running.
    /// </summary>
    /// <returns>List of exceptions thrown by individual tasks (empty on success).</returns>
    public IReadOnlyList<Exception> Drain()
    {
        if (_draining)
            return [];

        _draining = true;
        var errors = new List<Exception>();

        try
        {
            EngineJobs?.Run(errors);
            while (TryDequeue(out var task))
            {
                try
                {
                    task();
                }
                catch (Exception ex)
                {
                    RenderLogger.LogError(LogCategory.JavaScript, "MicroTaskQueue.Drain", $"Microtask failed: {ex.Message}", ex);
                    errors.Add(ex);
                }

                EngineJobs?.Run(errors);
            }
        }
        finally
        {
            _draining = false;
        }

        return errors;
    }
}
