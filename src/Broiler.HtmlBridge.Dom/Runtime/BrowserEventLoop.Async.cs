using System.Diagnostics;

namespace Broiler.HtmlBridge.Dom.Runtime;

internal sealed partial class BrowserEventLoop
{
    private readonly object _asyncGate = new();
    private readonly Dictionary<CancellationTokenSource, Action?> _asyncRequests = [];
    private long _asyncGeneration;
    private long _realClockStart;
    private double _realClockBase;
    private bool _isAnimating;

    internal bool HasAsyncWork
    {
        get { lock (_asyncGate) return _asyncRequests.Count != 0; }
    }

    /// <summary>
    /// Whether the clock is the real one while the page asks for animation frames
    /// (<see cref="DomBridgeSessionOptions.AnimatesInRealTime"/>).
    /// </summary>
    public bool AnimatesInRealTime { get; init; }

    // Real I/O must race timers in real time, and so must an animation that somebody watches. Without
    // these, retain the deterministic virtual clock used by captures and animation tests.
    private bool IsRealTime
    {
        get { lock (_asyncGate) return _asyncRequests.Count != 0 || _isAnimating; }
    }

    private double CurrentTime
    {
        get
        {
            lock (_asyncGate)
            {
                UpdateRealClock();
                return _virtualNowMs;
            }
        }
    }

    private void UpdateRealClock()
    {
        if (IsRealTime)
            _virtualNowMs = Math.Max(_virtualNowMs,
                _realClockBase + Stopwatch.GetElapsedTime(_realClockStart).TotalMilliseconds);
    }

    /// <summary>The clock begins to go by itself, unless it does already.</summary>
    private void StartRealClock()
    {
        if (!IsRealTime)
            (_realClockBase, _realClockStart) = (_virtualNowMs, Stopwatch.GetTimestamp());
    }

    /// <summary>The page has asked for a frame.</summary>
    private void BeginAnimation()
    {
        if (!AnimatesInRealTime)
            return;

        lock (_asyncGate)
        {
            StartRealClock();
            _isAnimating = true;
        }
    }

    private void EndAnimationIfOver()
    {
        lock (_asyncGate)
        {
            if (!_rafCallbacks.IsEmpty)
                return;

            UpdateRealClock();
            _isAnimating = false;
        }
    }

    /// <summary>
    /// When an interval ticks next. What it has missed during a long frame, or while nobody saw the page, it does not make up for.
    /// </summary>
    private double NextTick(double due) => _isAnimating ? Math.Max(due, CurrentTime) : due;

    /// <summary>Runs only CLR I/O off-thread; delivers its outcome on the owning event loop.
    /// Work must dispose transport resources before returning its result.</summary>
    internal Action StartAsync<T>(Func<CancellationToken, Task<T>> work, Action<T, Exception?> complete,
        Action? abandoned = null)
    {
        var cancellation = new CancellationTokenSource();
        long generation;
        lock (_asyncGate)
        {
            generation = _asyncGeneration;
            StartRealClock();
            _asyncRequests.Add(cancellation, abandoned);
        }
        _ = Run();
        return Cancel;

        void Cancel()
        {
            try { cancellation.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        async Task Run()
        {
            T result = default!;
            Exception? error = null;
            try { result = await work(cancellation.Token).ConfigureAwait(false); }
            catch (Exception ex) { error = ex; }
            lock (_asyncGate)
            {
                if (generation == _asyncGeneration)
                {
                    QueueTask(() =>
                    {
                        lock (_asyncGate)
                        {
                            if (generation != _asyncGeneration)
                            {
                                (result as IDisposable)?.Dispose();
                                return;
                            }
                            UpdateRealClock();
                            _asyncRequests.Remove(cancellation);
                        }
                        complete(result, error);
                    });
                    Monitor.PulseAll(_asyncGate);
                }
                else
                {
                    (result as IDisposable)?.Dispose();
                }
            }
            // The returned cancellation action is safe even after completion.
            cancellation.Dispose();
        }
    }

    internal bool AwaitAsyncWork(TimeSpan timeout)
    {
        lock (_asyncGate)
        {
            if (_asyncRequests.Count == 0 || HasTaskDueBy(CurrentTime)) return true;
            // Wake for a network result, a due page timer, or host cancellation checks.
            var milliseconds = Math.Min(50, timeout.TotalMilliseconds);
            var now = CurrentTime;
            foreach (var timer in _timers.Values)
                milliseconds = Math.Min(milliseconds, Math.Max(0, timer.Deadline - now));
            if (milliseconds > 0)
                Monitor.Wait(_asyncGate, TimeSpan.FromMilliseconds(milliseconds));
            return _asyncRequests.Count == 0 || HasTaskDueBy(CurrentTime);
        }
    }

    private void ClearAsyncWork()
    {
        KeyValuePair<CancellationTokenSource, Action?>[] pending;
        lock (_asyncGate)
        {
            ++_asyncGeneration;
            pending = [.. _asyncRequests];
            _asyncRequests.Clear();
            // A completion cannot enqueue between generation invalidation and this clear.
            _timers.Clear();
            Monitor.PulseAll(_asyncGate);
        }
        foreach (var (cancellation, abandoned) in pending)
        {
            try { cancellation.Cancel(); }
            catch (ObjectDisposedException) { }
            // Teardown runs on the owner thread, before the realm is released.
            abandoned?.Invoke();
        }
    }
}
