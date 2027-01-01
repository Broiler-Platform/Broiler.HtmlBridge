using Broiler.HtmlBridge.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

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

    // The promise jobs of each page whose engine keeps them for the host to run. The pages of one script engine share this queue.
    private ImmutableArray<IEngineJobQueue> _engineJobs = [];

    /// <summary>
    /// Has the promise jobs of a page run in the drains, until they are taken away (<see cref="Remove"/>). Nobody does for an
    /// engine that runs them itself.
    /// </summary>
    /// <remarks>
    /// HTML has one queue for both. A job of the host's that has to keep its place among the engine's is queued there
    /// (<c>OnceJob</c>); any other was queued when no script was running, and so after them. A drain therefore runs the
    /// engine's first, and again what each task of the host's leaves there.
    /// </remarks>
    internal void Add(IEngineJobQueue page) => ImmutableInterlocked.Update(ref _engineJobs, static (pages, one) => pages.Add(one), page);

    /// <summary>Takes a page's promise jobs out again: the page is gone.</summary>
    internal void Remove(IEngineJobQueue page) => ImmutableInterlocked.Update(ref _engineJobs, static (pages, one) => pages.Remove(one), page);

    /// <summary>Whether <see cref="Drain(IEngineJobQueue?)"/> would run anything.</summary>
    internal bool HasWork(IEngineJobQueue? page) => Count > 0 || PagesOf(page).Any(static jobs => jobs.HasJobs);

    private ImmutableArray<IEngineJobQueue> PagesOf(IEngineJobQueue? page) => page is null ? _engineJobs : [page];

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
    public IReadOnlyList<Exception> Drain() => Drain(page: null);

    /// <summary>
    /// The microtask checkpoint of a page: <see cref="Drain()"/>, and of the promise jobs only the page's own. Another page of
    /// the same script engine has a checkpoint of its own, and may be on another thread.
    /// </summary>
    /// <param name="page">The page's jobs, or <see langword="null"/> for those of every page.</param>
    internal IReadOnlyList<Exception> Drain(IEngineJobQueue? page)
    {
        if (_draining)
            return [];

        _draining = true;
        var errors = new List<Exception>();

        try
        {
            RunPromiseJobs();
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

                RunPromiseJobs();
            }
        }
        finally
        {
            _draining = false;
        }

        return errors;

        void RunPromiseJobs()
        {
            foreach (var jobs in PagesOf(page))
                jobs.Run(errors);
        }
    }
}
