using System.Collections.Concurrent;
using Broiler.HtmlBridge.Core.Diagnostics;
using Broiler.JSeal;
using Broiler.HtmlBridge.Logging;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The single owner of a document's task queues and their drain:
/// <c>setTimeout</c>/<c>setInterval</c> callbacks, <c>requestAnimationFrame</c>
/// callbacks, and internally-queued frame actions, plus the id counters and the "cleared timer"
/// set. It is the one place that queues, cancels and runs pending work.
/// </summary>
/// <remarks>
/// The queues are concurrent because JS Promise/async/generator and scroll/timer continuations are
/// dispatched on ThreadPool threads, so a continuation may register a timer concurrently with a
/// drain; <c>ConcurrentDictionary.ToArray()</c> snapshots consistently and <c>TryRemove</c> drains
/// only the collected entries, so a timer registered mid-drain is carried to the next step rather
/// than wiped. Instance-scoped to the owning bridge/document; <see cref="Clear"/>
/// runs on re-parse and disposal and drops pending work without running it.
/// <para>
/// <b>A queued page callback is a <see cref="JsValue"/>, and the realm is reached through a function
/// rather than held.</b> A handle carries no way back to the realm it belongs to, so the drain has to
/// be given one to invoke through — and the realm is adopted at <c>Attach</c>, after this owner is
/// built, so what is held is an accessor and not the realm itself. It answers <see langword="null"/>
/// before an attach and after a teardown, which is a state no page callback can be queued in: only
/// script registers one, and script needs the realm that is missing.
/// </para>
/// <para>
/// <b>No registration overload takes an engine type, and this file names none.</b> The queue holds
/// what the realm minted.
/// </para>
/// </remarks>
internal sealed partial class BrowserEventLoop(Func<IJsRealm?> realm)
{
    private readonly Func<IJsRealm?> _realm = realm;
    private int _timerIdCounter;
    // Host-task ids descend from 0 so they cannot collide with the ascending setTimeout/setInterval
    // ids the page holds; see QueueTask.
    private int _hostTaskIdCounter;

    /// <summary>
    /// A queued task — a one-shot <c>setTimeout</c> (<paramref name="Period"/> <c>null</c>) or a repeating
    /// <c>setInterval</c> (<paramref name="Period"/> = its interval in ms). <paramref name="Deadline"/> is its
    /// virtual firing time (ms on the loop's virtual clock — <c>now + max(0, delay)</c> at registration; an
    /// interval reschedules to <c>Deadline + Period</c> after each tick), and <paramref name="Seq"/> a
    /// monotonic registration counter for a FIFO tiebreak among equal deadlines. The drain fires timers in
    /// <c>(Deadline, Seq)</c> order so an earlier-deadline timer runs first (HTML event-loop timer ordering) —
    /// e.g. <c>setTimeout(a, 100); setTimeout(b, 0)</c> runs <c>b</c> before <c>a</c>, and a fast
    /// <c>setInterval</c> ticks the right number of times before a slower <c>setTimeout</c>.
    /// <para>
    /// Exactly one of <paramref name="Fn"/> (a page callback, and not a function when there is none) and
    /// <paramref name="HostTask"/> (host work queued through <see cref="QueueTask"/>) is set. Keeping them as separate fields rather than wrapping
    /// every callback in an <see cref="Action"/> keeps <c>setTimeout</c> — which busy pages call constantly —
    /// free of a closure allocation per registration.
    /// </para>
    /// <para>
    /// A page callback runs with <paramref name="This"/> as its receiver and <paramref name="Args"/> as its
    /// arguments -- the window that registered it and what followed the delay, kept from the call (HTML's
    /// timer initialization steps) -- every time it runs.
    /// </para>
    /// </summary>
    private readonly record struct TimerEntry(double Deadline, long Seq, JsValue Fn, Action? HostTask, double? Period, JsValue This, JsValue[]? Args);

    private long _timerSeqCounter;
    // The loop's virtual clock (ms). Advances to the earliest pending deadline as timers fire, so a timer
    // scheduled by a callback is dated relative to the virtual "now" at that point. Not wall-clock: a
    // synchronous drain has no real time, only the relative ordering of deadlines.
    private double _virtualNowMs;

    /// <summary>How long a frame is at least, as on a display with 60 of them in a second.</summary>
    private const double FrameMs = 1000.0 / 60;

    /// <summary>
    /// How much of the time of frames that follow each other is skipped at most (<see cref="PageClock"/>): as much as a host waits for. An
    /// animation comes to its end by that, and a loop without end, such as a game's, does not run far ahead.
    /// </summary>
    private const double LongestRunOfFramesMs = DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs;

    // The time that frames have taken. It passes for the animations and not for the timers, which a host waits for until a certain deadline:
    // a page that draws for some seconds before it sets a timer would not get to see it.
    private double _framesMs;
    private double _lastFrameMs = double.NegativeInfinity;
    private double _runOfFramesMs;

    // One unified deadline-ordered queue for setTimeout and setInterval (they share an id space; clearTimeout
    // and clearInterval are interchangeable per the HTML spec).
    private readonly ConcurrentDictionary<int, TimerEntry> _timers = new();
    private readonly ConcurrentDictionary<int, byte> _clearedTimerIds = new();
    private HashSet<int>? _inFlightTimerIds;
    private int _rafIdCounter;
    private readonly ConcurrentDictionary<int, JsValue> _rafCallbacks = new();
    private int _frameActionIdCounter;
    private readonly ConcurrentDictionary<int, Action> _frameActions = new();

    internal int ClearedTimerCount => _clearedTimerIds.Count;

    /// <summary>
    /// Told when each task a drain runs begins and ends, its checkpoint included: what the page's long
    /// tasks are measured by. <see langword="null"/> for none.
    /// </summary>
    public ITaskMonitor? TaskMonitor { get; set; }

    /// <summary>The page's animations, which the clock moves as it does the timers. <see langword="null"/> for none.</summary>
    public IAnimationClock? Animations { get; set; }

    /// <summary>The virtual clock's current time, in ms from document start.</summary>
    public double VirtualNowMs => CurrentTime;

    /// <summary>The time on the clock of the <see cref="Animations"/>: that of the timers, and what the frames have taken.</summary>
    public double AnimationNowMs => CurrentTime + _framesMs;

    /// <summary>The time that the page's scripts read.</summary>
    public PageClock Clock { get; } = new();

    /// <summary>The time of the frame that is being drawn, which all of its callbacks get, or <see langword="null"/> in between.</summary>
    public double? FrameTime { get; private set; }

    // ------------------------------------------------------------------
    //  Registration / cancellation
    // ------------------------------------------------------------------

    /// <summary>Registers a one-shot timeout, returning its id. The id is allocated even when
    /// <paramref name="callback"/> is not a function (matching <c>setTimeout</c> with a non-function arg).
    /// <paramref name="delayMs"/> sets the timer's virtual deadline (<c>now + max(0, delay)</c>); it is
    /// clamped to a non-negative finite value (a <c>NaN</c>/negative/absent delay is 0), so timeouts fire in
    /// deadline order.</summary>
    public int SetTimeout(JsValue callback, double delayMs = 0) =>
        SetTimeout(callback, delayMs, JsValue.Undefined, arguments: null);

    /// <summary>As <see cref="SetTimeout(JsValue, double)"/>, the callback to run with
    /// <paramref name="thisArg"/> as its receiver and <paramref name="arguments"/> as its arguments.</summary>
    public int SetTimeout(JsValue callback, double delayMs, JsValue thisArg, JsValue[]? arguments)
    {
        var id = Interlocked.Increment(ref _timerIdCounter);
        if (callback.IsFunction)
        {
            var delay = double.IsNaN(delayMs) || delayMs < 0 ? 0 : delayMs;
            var seq = Interlocked.Increment(ref _timerSeqCounter);
            _timers[id] = new TimerEntry(CurrentTime + delay, seq, callback, HostTask: null, Period: null, thisArg, arguments);
        }
        return id;
    }

    /// <summary>
    /// Queues host work as a task on this queue, due now — the same queue the page's timers are in, so it
    /// takes its turn in <c>(Deadline, Seq)</c> order rather than after every timer that happens to be due.
    /// </summary>
    /// <remarks>
    /// This is what a script-inserted <c>&lt;script src&gt;</c>'s fetch-and-run is queued as, and the
    /// ordering is the point. A frame action would run after <em>all</em> due timers in the step, so a page
    /// that injects a script and then schedules <c>setTimeout(check, 100)</c> would run its check against a
    /// script that had not loaded — the drain advances the virtual clock to the earliest deadline, so 100 ms
    /// is "due" in the very first step. Due-now-in-registration-order instead means the load beats a timer
    /// scheduled after it and any timer with a later deadline, which is what a browser does: a fetch that
    /// completes in milliseconds settles before a timeout waiting on it.
    /// <para>
    /// The id comes from a separate descending counter, so host tasks occupy negative ids and page timers
    /// positive ones. They share the queue but not the id space: <c>clearTimeout</c> only ever sees ids
    /// <c>setTimeout</c> handed out, so the "clear every timer" loop some pages run
    /// (<c>for (i = 1; i &lt; n; i++) clearTimeout(i)</c>) cannot cancel a pending script load.
    /// </para>
    /// </remarks>
    public void QueueTask(Action task)
    {
        var id = Interlocked.Decrement(ref _hostTaskIdCounter);
        var seq = Interlocked.Increment(ref _timerSeqCounter);
        _timers[id] = new TimerEntry(CurrentTime, seq, Fn: JsValue.Missing, task, Period: null, JsValue.Undefined, Args: null);
    }

    /// <summary>Cancels a timeout and marks its id cleared so an in-flight drain skips it.</summary>
    public void ClearTimeout(int id) => CancelTimer(id);

    /// <summary>Registers a repeating interval, returning its id. <paramref name="periodMs"/> is the tick
    /// period (clamped to a non-negative finite value); the interval fires at <c>now + period</c> and then
    /// every <c>period</c> ms on the virtual clock, in deadline order with the other timers.</summary>
    public int SetInterval(JsValue callback, double periodMs = 0) =>
        SetInterval(callback, periodMs, JsValue.Undefined, arguments: null);

    /// <summary>As <see cref="SetInterval(JsValue, double)"/>, the callback to run with
    /// <paramref name="thisArg"/> as its receiver and <paramref name="arguments"/> as its arguments on every tick.</summary>
    public int SetInterval(JsValue callback, double periodMs, JsValue thisArg, JsValue[]? arguments)
    {
        var id = Interlocked.Increment(ref _timerIdCounter);
        if (callback.IsFunction)
        {
            var period = double.IsNaN(periodMs) || periodMs < 0 ? 0 : periodMs;
            var seq = Interlocked.Increment(ref _timerSeqCounter);
            _timers[id] = new TimerEntry(CurrentTime + period, seq, callback, HostTask: null, period, thisArg, arguments);
        }
        return id;
    }

    /// <summary>Cancels an interval and marks its id cleared. Interchangeable with <see cref="ClearTimeout"/>
    /// (both act on the shared timer id space).</summary>
    public void ClearInterval(int id) => CancelTimer(id);

    private void CancelTimer(int id)
    {
        _timers.TryRemove(id, out _);
        if (_inFlightTimerIds != null && _inFlightTimerIds.Contains(id))
            _clearedTimerIds[id] = 0;
    }

    /// <summary>Registers a one-shot animation-frame callback, returning its id.</summary>
    public int RequestAnimationFrame(JsValue callback)
    {
        var id = Interlocked.Increment(ref _rafIdCounter);
        if (_rafCallbacks.IsEmpty && FrameTime is null)
            _runOfFramesMs = 0;
        if (callback.IsFunction)
            _rafCallbacks[id] = callback;
        return id;
    }

    /// <summary>Cancels a pending animation-frame callback.</summary>
    public void CancelAnimationFrame(int id) => _rafCallbacks.TryRemove(id, out _);

    /// <summary>Queues an internal frame action (e.g. a smooth-scroll continuation) for the next drain step.</summary>
    public void QueueFrameAction(Action action) =>
        _frameActions[Interlocked.Increment(ref _frameActionIdCounter)] = action;

    // ------------------------------------------------------------------
    //  Drain
    // ------------------------------------------------------------------

    /// <summary>
    /// Whether any timer (timeout/interval), animation-frame callback or frame action is queued, or a script waits for an animation.
    /// </summary>
    public bool HasPendingWork =>
        !_stopped && (!_timers.IsEmpty || !_rafCallbacks.IsEmpty || !_frameActions.IsEmpty || Animations is { IsAwaited: true });

    /// <summary>
    /// Whether any queued work is due at or before <paramref name="horizonMs"/> on the virtual clock.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="HasPendingWork"/> cannot answer "is this page finished?", because an interval is
    /// never finished: it reschedules to <c>Deadline + Period</c> after every tick, so a page holding
    /// one keeps pending work forever by design. A drain that waits for the queue to empty therefore
    /// cannot terminate on the ordinary case, and each step advances the virtual clock by a whole
    /// period — so waiting it out does not merely spin, it simulates page time that a capture was
    /// never meant to cover.
    /// </para>
    /// <para>
    /// A horizon separates the two questions. Work scheduled beyond it is simply later, not stuck,
    /// and a caller can stop without calling the page broken. Work still due at time zero after
    /// repeated draining is the genuine runaway — a callback that reschedules itself with no delay —
    /// and stays visible because it never moves the clock past the horizon.
    /// </para>
    /// <para>
    /// Animation-frame callbacks and frame actions carry no deadline; they are due whenever they are
    /// queued, so they count as due at any horizon.
    /// </para>
    /// </remarks>
    public bool HasWorkDueBy(double horizonMs)
    {
        if (_stopped)
            return false;

        if (!_rafCallbacks.IsEmpty || !_frameActions.IsEmpty)
            return true;

        foreach (var kv in _timers.ToArray())
        {
            if (!_clearedTimerIds.ContainsKey(kv.Key) && kv.Value.Deadline <= horizonMs)
                return true;
        }

        return Animations?.IsDueBy(horizonMs + _framesMs) == true;
    }

    /// <summary>
    /// Whether the next <see cref="DrainStep"/> runs something at the current time on the virtual
    /// clock -- an animation frame, a frame action, a timer already due -- rather than moving the clock
    /// on to a later timer.
    /// </summary>
    public bool HasWorkDueNow
    {
        get
        {
            if (_stopped)
                return false;

            var now = CurrentTime;
            if (!_rafCallbacks.IsEmpty || !_frameActions.IsEmpty)
                return true;

            foreach (var kv in _timers.ToArray())
            {
                if (!_clearedTimerIds.ContainsKey(kv.Key) && kv.Value.Deadline <= now)
                    return true;
            }

            return Animations?.NextChange <= now + _framesMs;
        }
    }

    /// <summary>
    /// Runs pending work to a fixed point: repeatedly runs one batch (up to a safety cap) until no
    /// batch does anything, then clears the processed-timer-id set. <paramref name="taskCheckpoint"/>
    /// runs after each task (a spec-like microtask checkpoint). Used before DOM capture/serialisation.
    /// </summary>
    public void DrainAll(Action? taskCheckpoint)
    {
        const int maxIterations = 1000;
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            if (!DrainStep(taskCheckpoint))
                break;
        }

        _clearedTimerIds.Clear();
    }

    /// <summary>
    /// Runs one batch of pending timeout, interval, animation-frame and frame-action work. Returns
    /// <c>true</c> if anything ran (more may be pending), <c>false</c> if there was nothing to do.
    /// Used by interactive rendering to step through animations one frame at a time.
    /// </summary>
    public bool DrainStep(Action? taskCheckpoint)
    {
        if (_stopped)
            return false;

        _ = CurrentTime;
        void RunTaskCheckpoint()
        {
            try
            {
                if (taskCheckpoint is null)
                    return;

                using var turn = JsEntryTrace.Enter(JsEntryKind.Checkpoint, "task-checkpoint");
                taskCheckpoint.Invoke();
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, "BrowserEventLoop.DrainStep", $"Task checkpoint error: {ex.Message}", ex);
            }
        }

        // ConcurrentDictionary.ToArray() takes a consistent snapshot even while other threads
        // register callbacks, and TryRemove drains only the entries we actually collected — so a
        // timer registered concurrently (or by a callback that runs during this drain) is carried to
        // the next step instead of being wiped by a blanket Clear().

        // Advance the virtual clock to the earliest pending timer deadline, then collect every timer due at
        // that time (an interval that reschedules to the same instant, plus co-scheduled timers) in
        // (deadline, seq) order. Firing only the earliest deadline group per step is what lets a fast
        // setInterval tick the right number of times before a slower setTimeout: each step advances the
        // clock by one deadline. A timer scheduled mid-step is carried to the next step, which — together
        // with the one-group-per-step granularity — preserves the runaway self-rescheduling-timer cap of
        // DrainAll (a setTimeout(fn, 0) that reschedules itself fires once per step, bounded by the cap).
        var pending = new List<(int Id, TimerEntry Entry)>();
        var earliest = double.PositiveInfinity;
        var timerSnapshot = _timers.ToArray();
        foreach (var kv in timerSnapshot)
        {
            if (!_clearedTimerIds.ContainsKey(kv.Key) && kv.Value.Deadline < earliest)
                earliest = kv.Value.Deadline;
        }

        // A frame is drawn before time passes, and none between two tasks of the same time: a change that a timer of 4 ms takes back
        // has been seen, and one that a timer of 0 ms takes back has not (measured). What a frame starts can be due before a timer.
        var animationsDue = double.PositiveInfinity;
        if (Animations is { } animations)
        {
            if (earliest > _virtualNowMs && _frameActions.IsEmpty && (_rafCallbacks.IsEmpty || !double.IsPositiveInfinity(earliest)))
                animations.DrawFrame();
            animationsDue = animations.NextChange - _framesMs;
        }

        var next = Math.Min(earliest, animationsDue);
        if (!double.IsPositiveInfinity(next))
        {
            // A frame action was queued for now -- a posted message, a worker's reply -- so the clock
            // waits for it: it runs this step, at the current time, and a later timer the next. Moving
            // the clock first ran the timer before the message: a page that posts and gives up after a
            // timeout gave up on an answer that was already there.
            if (next > _virtualNowMs && _frameActions.IsEmpty && !HasAsyncWork)
            {
                Clock.Skip(next - _virtualNowMs);
                _virtualNowMs = next;
            }
            Animations?.Pass(_virtualNowMs + _framesMs);
            foreach (var kv in timerSnapshot)
            {
                if (kv.Value.Deadline <= _virtualNowMs && !_clearedTimerIds.ContainsKey(kv.Key)
                    && _timers.TryRemove(kv.Key, out var entry))
                    pending.Add((kv.Key, entry));
            }
            pending.Sort(static (x, y) =>
            {
                var byDeadline = x.Entry.Deadline.CompareTo(y.Entry.Deadline);
                return byDeadline != 0 ? byDeadline : x.Entry.Seq.CompareTo(y.Entry.Seq);
            });
        }

        // Collect rAF callback IDs present at the start of this step in registration order.
        // Callbacks remain in _rafCallbacks until immediately before invocation, so cancellation
        // by timers or earlier rAF callbacks in this step remains effective.
        var rafIds = _rafCallbacks.Keys.OrderBy(static id => id).ToList();

        // In the order they were queued. A ConcurrentDictionary enumerates by hash bucket, and an int
        // hashes to itself, so two actions whose ids straddle a multiple of the bucket count ran
        // backwards: a page's second message to a frame, or a port's, arrived before its first.
        var frameActionSnapshot = new List<Action>();
        foreach (var kv in _frameActions.ToArray().OrderBy(static kv => kv.Key))
        {
            if (_frameActions.TryRemove(kv.Key, out var action))
                frameActionSnapshot.Add(action);
        }

        var hasAnimationsDue = animationsDue <= _virtualNowMs;
        if (pending.Count == 0 && rafIds.Count == 0 && frameActionSnapshot.Count == 0 && !hasAnimationsDue)
            return false;

        try
        {
            if (pending.Count > 0)
                _inFlightTimerIds = new HashSet<int>(pending.Select(static p => p.Id));

            // Execute the due timers in (deadline, seq) order. Each fires at most once this step; an interval is
            // rescheduled for its next tick (Deadline + Period) for a later step unless it was cleared while
            // running, so a self-rescheduling timer/interval ticks once per step (bounded by the DrainAll cap).
            foreach (var (id, entry) in pending)
            {
                if (_stopped) break;
                if (_clearedTimerIds.ContainsKey(id)) continue;
                var monitor = TaskMonitor;
                monitor?.TaskStarted();
                try
                {
                    // A timer callback is one of the turns the host hands to script; see JsEntryTrace.
                    // Inactive by default, and the label carries the id so a repeating interval is
                    // distinguishable from a one-shot in the trace.
                    using var turn = JsEntryTrace.Enter(JsEntryKind.Timer,
                        entry.Period is null ? $"timeout#{id}" : $"interval#{id}");

                    if (entry.Fn.IsFunction)
                        _realm()?.Invoke(entry.Fn, entry.This, entry.Args);
                    else
                        entry.HostTask?.Invoke();
                }
                catch (Exception ex) { RenderLogger.LogError(LogCategory.JavaScript, "BrowserEventLoop.DrainStep", $"timer callback error: {ex.Message}", ex); }
                finally
                {
                    RunTaskCheckpoint();
                    monitor?.TaskEnded();
                }

                if (entry.Period is double period && !_clearedTimerIds.ContainsKey(id))
                {
                    var nextSeq = Interlocked.Increment(ref _timerSeqCounter);
                    _timers[id] = entry with { Deadline = entry.Deadline + period, Seq = nextSeq };
                }
            }

            // As in a browser's frame: the events of animations before the callbacks, and the page is there before its first callback.
            if (rafIds.Count > 0 && !_stopped)
            {
                BeginFrame();
                hasAnimationsDue |= Animations?.NextChange <= _lastFrameMs;
            }

            if (hasAnimationsDue && !_stopped)
            {
                var monitor = TaskMonitor;
                monitor?.TaskStarted();
                try
                {
                    using var turn = JsEntryTrace.Enter(JsEntryKind.AnimationFrame, "animations");
                    Animations!.Run(() =>
                    {
                        RunTaskCheckpoint();
                        return !_stopped;
                    });
                }
                catch (Exception ex) { RenderLogger.LogError(LogCategory.JavaScript, "BrowserEventLoop.DrainStep", $"animation event error: {ex.Message}", ex); }
                finally
                {
                    monitor?.TaskEnded();
                }
            }

            if (rafIds.Count > 0 && !_stopped)
                Animations?.DrawFrame(onlyFirst: true);

            // Execute rAF callbacks in registration order, removing immediately before invocation
            foreach (var id in rafIds)
            {
                if (_stopped || !_rafCallbacks.TryRemove(id, out var fn))
                    continue;

                var monitor = TaskMonitor;
                monitor?.TaskStarted();
                try
                {
                    using var turn = JsEntryTrace.Enter(JsEntryKind.AnimationFrame, $"raf#{id}");
                    _realm()?.Invoke(fn, JsValue.Undefined, [JsValue.Number(FrameTime ?? Clock.Now)]);
                }
                catch (Exception ex) { RenderLogger.LogError(LogCategory.JavaScript, "BrowserEventLoop.DrainStep", $"rAF callback error: {ex.Message}", ex); }
                finally
                {
                    RunTaskCheckpoint();
                    monitor?.TaskEnded();
                }
            }

            if (rafIds.Count > 0 && !_stopped)
                Animations?.DrawFrame();
            FrameTime = null;

            foreach (var action in frameActionSnapshot)
            {
                if (_stopped) break;
                var monitor = TaskMonitor;
                monitor?.TaskStarted();
                try
                {
                    // A frame action is a host action, but it reaches script through the bridge often
                    // enough that leaving it out would attribute its time to the next turn's gap.
                    using var turn = JsEntryTrace.Enter(JsEntryKind.FrameAction, "frame-action");
                    action();
                }
                catch (Exception ex) { RenderLogger.LogError(LogCategory.JavaScript, "BrowserEventLoop.DrainStep", $"frame action error: {ex.Message}", ex); }
                finally
                {
                    RunTaskCheckpoint();
                    monitor?.TaskEnded();
                }
            }

            return true;
        }
        finally
        {
            FrameTime = null;
            _inFlightTimerIds = null;
            _clearedTimerIds.Clear();
        }
    }

    /// <summary>Begins a frame: a sixtieth of a second after the last one, or later if the clock has gone on by more.</summary>
    private void BeginFrame()
    {
        var wait = Math.Max(0, _lastFrameMs + FrameMs - _virtualNowMs - _framesMs);
        _framesMs += wait;
        _lastFrameMs = _virtualNowMs + _framesMs;
        _runOfFramesMs += wait;
        if (_runOfFramesMs <= LongestRunOfFramesMs)
            Clock.Skip(wait);

        FrameTime = Clock.Now;
        Animations?.Pass(_lastFrameMs);
    }

    private bool _stopped;

    /// <summary>Whether <see cref="Stop"/> has been called.</summary>
    public bool IsStopped => _stopped;

    /// <summary>
    /// Ends the loop for good: what is queued, and what still comes, never runs. The page's scripts are over then, and every task
    /// here runs one or has something to tell them.
    /// </summary>
    public void Stop()
    {
        _stopped = true;
        ClearAsyncWork();
        _rafCallbacks.Clear();
        _frameActions.Clear();
    }

    /// <summary>Drops every queued task and resets the id counters. Runs on re-parse and disposal;
    /// pending work is discarded, never run.</summary>
    public void Clear()
    {
        ClearAsyncWork();
        _timers.Clear();
        _clearedTimerIds.Clear();
        _inFlightTimerIds = null;
        _rafCallbacks.Clear();
        _frameActions.Clear();
        _timerIdCounter = 0;
        _hostTaskIdCounter = 0;
        _timerSeqCounter = 0;
        _virtualNowMs = 0;
        (_framesMs, _lastFrameMs, _runOfFramesMs, FrameTime) = (0, double.NegativeInfinity, 0, null);
        _rafIdCounter = 0;
        _frameActionIdCounter = 0;
    }
}
