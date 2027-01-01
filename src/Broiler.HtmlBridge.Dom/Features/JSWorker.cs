using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Broiler.JSeal;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// One worker: a thread that owns a realm, runs the worker script in it, and then pumps messages
/// until it is closed or terminated.
/// </summary>
/// <remarks>
/// <para>
/// <b>Five things a worker contract has to decide, and the answers this file gives:</b>
/// </para>
/// <list type="number">
/// <item><description>
/// <b>Who creates the second realm, and on which thread.</b> This thread does, through
/// <see cref="IJsEngineProvider.CreateRealm"/>, on the first line of <see cref="Pump"/> — so the
/// realm is built, used and disposed by one thread and never touched from another. The provider is
/// the one the <em>page's</em> realm names, because the two exchange structured clones and a clone
/// carries the engine that made it, and the options carry the page realm's decision about
/// <c>'unsafe-eval'</c>, so a worker is no way round that decision. (Where its own script may come
/// from is the creating document's <c>worker-src</c> decision, taken before this worker exists; what
/// it imports is checked against no source list: see the comment in <see cref="Pump"/>.)
/// </description></item>
/// <item><description>
/// <b>How a value is cloned out of one realm into another.</b> <see cref="IJsClone"/>, in the two
/// halves the crossing actually has: <see cref="IJsClone.Detach"/> on the sending thread and
/// <see cref="IJsClone.Adopt"/> on this one.
/// </description></item>
/// <item><description>
/// <b>What the host holds between the two clones.</b> A <see cref="JsDetachedValue"/> — a carrier
/// belonging to no realm, which is what the inbox is a queue of. That is the "third thing" the
/// contract had to name, and naming it is what let the inbox stop being a queue of engine values.
/// </description></item>
/// <item><description>
/// <b>How long a realm stays current on a thread.</b> Unchanged, and that is the point: a provider
/// makes its realm current for one contract call. The clone is now a contract call, so it happens
/// inside that bracket and mints into <em>this</em> realm rather than into whichever realm the thread
/// last touched. Nothing here brackets a host-authored block with a realm, so the ambient state
/// <see cref="JsCall"/> keeps off the contract stays off it.
/// </description></item>
/// <item><description>
/// <b>What drives the worker realm's job queue.</b> This loop does, explicitly, by draining after
/// every message and every timer batch — because <see cref="IJsJobs"/> is pull-shaped on purpose: in
/// a browser the decision of when a microtask checkpoint happens belongs to the event loop, and this
/// loop <em>is</em> the worker's event loop. A promise a worker callback creates reports to the realm
/// the provider built for it, and this is where that queue is emptied. Without the drain the queue
/// would fill and never run, which is a live-lock nothing would report.
/// </description></item>
/// </list>
/// <para>
/// <b>No engine type is named here at all.</b> <c>DomBridge.RegisterDOMException</c> takes an
/// <see cref="IJsRealm"/> and is handed this worker's realm directly, which is also the more honest
/// call — the constructor belongs to the realm it is installed in, and a worker has its own on its
/// own thread.
/// </para>
/// <para>
/// <b>One thread, one realm, for the thread's whole life.</b> The realm is created on the worker
/// thread, every script and every handler runs on that
/// thread, and it is disposed there. Nothing outside ever evaluates in it. The page and the worker
/// meet only at two concurrent queues.
/// </para>
/// <para>
/// <b>Blocking take, not a spin.</b> The pump waits on a <see cref="BlockingCollection{T}"/>, so an
/// idle worker costs nothing; termination completes the collection, which wakes the pump and ends it.
/// </para>
/// </remarks>
internal sealed class JSWorker
{
    private readonly string _name;
    private WorkerScript _script;

    /// <summary>The script to fetch before anything runs, for a worker whose script is on the network.</summary>
    private readonly WorkerScriptSource.Network? _fetch;

    /// <summary>
    /// The document whose worker this is, as the requests it makes are made for: what it imports, and
    /// its own script when that is fetched. <see langword="null"/> for a worker read from a file, whose
    /// imports are files too.
    /// </summary>
    private readonly DocumentRequestContext? _client;

    private readonly IWorkerHost _host;
    private readonly IJsEngineProvider _provider;
    private readonly JsRealmOptions _options;
    private readonly BlockingCollection<WorkerTask> _inbox = new(new ConcurrentQueue<WorkerTask>());
    private readonly CancellationTokenSource _cancel = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new();

    private readonly WorkerTimers _timers = new();

    private JsValue _handle;
    private WorkerBinding? _owner;
    private WorkerMessaging? _messaging;
    private volatile bool _closed;

    /// <summary>
    /// One task of the worker's event loop: a message from the page for the worker's global, with the
    /// ports transferred with it, or work its own ports queued -- a message waiting for a port.
    /// </summary>
    /// <remarks>
    /// Every task is work the page waits on (<see cref="IsInFlight"/>): a message for one of the
    /// worker's ports may be the page's question, and one between two of the worker's own ports may be
    /// the step before its answer. The allowance still bounds the wait.
    /// </remarks>
    private readonly record struct WorkerTask(JsDetachedValue? Message, PortEnd[] Ports, Action? Run);

    // The work the page has handed this worker and is waiting on: starting up (fetching and running its
    // script), and every message not yet handled. See IsInFlight.
    private readonly object _busyLock = new();
    private readonly ManualResetEventSlim _idle = new(initialState: true);
    private int _busy;
    private long _busySince;

    /// <param name="name">The specifier the page constructed the worker with, for its thread and labels.</param>
    /// <param name="script">The worker's resolved top-level script.</param>
    /// <param name="host">The bridge services the worker reaches the page through.</param>
    /// <param name="provider">The engine the page's realm runs on, which the worker's realm must share.</param>
    /// <param name="options">
    /// What the worker's realm is built with: the constructing realm's decision about
    /// <c>'unsafe-eval'</c> (<see cref="WorkerBinding"/> derives it), so what <c>'unsafe-eval'</c> refuses
    /// the page it refuses the worker.
    /// </param>
    public JSWorker(string name, WorkerScript script, IWorkerHost host, IJsEngineProvider provider, JsRealmOptions options)
        : this(name, script, fetch: null, client: null, host, provider, options)
    {
    }

    /// <summary>A worker whose script is carried in its URL: a <c>data:</c> or <c>blob:</c> one.</summary>
    /// <param name="client">The document whose requests its imports are.</param>
    public JSWorker(string name, WorkerScript script, DocumentRequestContext client, IWorkerHost host, IJsEngineProvider provider, JsRealmOptions options)
        : this(name, script, fetch: null, client, host, provider, options)
    {
    }

    /// <summary>A worker whose script is fetched over the network, on the worker's own thread, before it runs.</summary>
    public JSWorker(string name, WorkerScriptSource.Network fetch, IWorkerHost host, IJsEngineProvider provider, JsRealmOptions options)
        : this(name, default, fetch, fetch.Client, host, provider, options)
    {
    }

    private JSWorker(
        string name, WorkerScript script, WorkerScriptSource.Network? fetch, DocumentRequestContext? client,
        IWorkerHost host, IJsEngineProvider provider, JsRealmOptions options)
    {
        _name = name;
        _script = script;
        _fetch = fetch;
        _client = client;
        _host = host;
        _provider = provider;
        _options = options;
        _thread = new Thread(Pump) { IsBackground = true, Name = $"broiler-worker:{name}" };
    }

    /// <summary>
    /// Whether the page should let this worker finish before the page's clock moves on: it has work
    /// the page handed it -- starting up, or a message -- that it has not finished, and has not been at
    /// it for longer than <paramref name="allowance"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why the page waits at all.</b> The page's timers run on a virtual clock that jumps to the next
    /// deadline as soon as nothing is due, while a worker runs on a thread in real time. A page that
    /// posts to its worker and gives up on it after five seconds -- reCAPTCHA's frame does exactly that
    /// -- had its five seconds pass before the worker had even fetched its script. In a browser the
    /// worker answers in milliseconds, long before a timer of that length.
    /// </para>
    /// <para>
    /// <b>The allowance bounds it.</b> A worker that is still busy after it has stopped counting, so
    /// one stuck in a loop holds the page up once, for that long, and no more.
    /// </para>
    /// </remarks>
    public bool IsInFlight(TimeSpan allowance)
    {
        lock (_busyLock)
            return _busy > 0 && Stopwatch.GetElapsedTime(_busySince) < allowance;
    }

    /// <summary>Waits up to <paramref name="timeout"/> for the worker to finish the work it was handed.</summary>
    public bool WaitUntilIdle(TimeSpan timeout) => _idle.Wait(timeout);

    private void BeginWork()
    {
        lock (_busyLock)
        {
            if (_busy++ == 0)
            {
                _busySince = Stopwatch.GetTimestamp();
                _idle.Reset();
            }
        }
    }

    private void EndWork()
    {
        lock (_busyLock)
        {
            if (_busy > 0 && --_busy == 0)
                _idle.Set();
        }
    }

    private void EndAllWork()
    {
        lock (_busyLock)
        {
            _busy = 0;
            _idle.Set();
        }
    }

    /// <summary>
    /// Binds the page-side handle and starts the thread. Separate from the constructor because the
    /// handle does not exist until the binding has built it, and the thread must not deliver a
    /// message before there is something to deliver it to.
    /// </summary>
    public void Attach(JsValue handle, WorkerBinding owner)
    {
        _handle = handle;
        _owner = owner;

        // Starting up is the first work the page waits on: fetching the script and running it.
        BeginWork();
        _thread.Start();
    }

    /// <summary>
    /// Queues an already-detached clone for the worker, with the ends of the ports transferred with it.
    /// Called on the page thread.
    /// </summary>
    public void Post(JsDetachedValue detached, PortEnd[] ports)
    {
        if (!Enqueue(new WorkerTask(detached, ports, Run: null)))
        {
            // Terminated or closed: the message is not delivered, and the ports it carried go nowhere.
            foreach (var port in ports)
                port.Close();
        }
    }

    /// <summary>
    /// Queues <paramref name="task"/> to run on the worker's thread, as a task of its event loop. Called
    /// from any thread; answers whether it was queued, which a closed or terminated worker does not.
    /// </summary>
    private bool QueueTask(Action task) => Enqueue(new WorkerTask(Message: null, [], task));

    private bool Enqueue(WorkerTask task)
    {
        if (_closed || _cancel.IsCancellationRequested)
            return false;

        BeginWork();
        try
        {
            _inbox.Add(task);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The inbox was completed by a concurrent terminate() or close(); the task is simply not
            // run, which is what they mean.
            EndWork();
            return false;
        }
    }

    public void Terminate()
    {
        if (_cancel.IsCancellationRequested)
            return;

        _cancel.Cancel();
        try { _inbox.CompleteAdding(); } catch (ObjectDisposedException) { }
        EndAllWork();

        if (_thread.IsAlive && !_thread.Join(TimeSpan.FromSeconds(5)))
        {
            // A worker stuck in an infinite loop cannot be interrupted safely; say so rather than
            // block the page's teardown forever. The thread is a background thread, so it does not
            // keep the process alive.
            RenderLogger.LogWarning(LogCategory.JavaScript, "JSWorker.Terminate",
                $"Worker '{_name}' did not stop within 5s; abandoning the thread.");
        }
    }

    private void Pump()
    {
        IJsRealm? realm = null;
        try
        {
            // A network worker's script is fetched here, on the worker's thread, so the page's script
            // that constructed it never waits on the network. One that cannot be had is the `error`
            // event a browser fires at the Worker object.
            if (_fetch is { } fetch)
            {
                var (fetched, failure) = _host.FetchWorkerScriptAsync(fetch.Url, fetch.Client, imported: false, _cancel.Token).GetAwaiter().GetResult();
                if (fetched is null)
                {
                    if (!_cancel.IsCancellationRequested)
                    {
                        RenderLogger.LogWarning(LogCategory.JavaScript, "JSWorker.Pump",
                            $"Worker script '{fetch.Url}' could not be loaded: {failure}");
                        QueueError($"Worker script could not be loaded: {failure}");
                    }

                    return;
                }

                _script = fetched.Value;
            }

            realm = _provider.CreateRealm(_options);
            InstallWorkerGlobals(realm);

            try
            {
                // A worker's top-level script is a classic script and 'unsafe-eval' has nothing to say
                // about it, so this is not the eval-gated member -- which it was, on the reasoning that
                // the text is the page's. True, and not what decides it. The decision the classic
                // member expects of its caller was taken for this script before the worker existed:
                // the creating document's worker-src, falling back to child-src, script-src and
                // default-src (IWorkerHost.ResolveWorkerSource). A script it imports is not checked.
                // The page's 'unsafe-eval' decision does reach the worker: its realm is built above with
                // the options WorkerBinding derived from the constructing realm, so eval, the Function
                // constructors and ShadowRealm.prototype.evaluate inside a worker, and inside a script
                // it imports, are refused exactly when the page's are.
                realm.EvaluateClassicScript(_script.Source, $"worker:{_name}");
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, "JSWorker.Pump",
                    $"Worker '{_name}' script threw: {ex.Message}", ex);
                QueueError($"Worker script error: {ex.Message}");
                return;
            }

            // The worker's first microtask checkpoint: a top-level promise the script created has to
            // run its reactions before the loop parks on the inbox, or it would wait for a message
            // that may never come.
            DrainJobs(realm);

            _started.Set();
            EndWork();

            // The pump waits for whichever comes first: an inbound message, or the next timer
            // deadline. A plain blocking take would sleep through every timer; a poll would burn a
            // core. TryTake's timeout is exactly "time until the next deadline", so an idle worker
            // with no timers blocks indefinitely and one with timers wakes only when it must.
            while (!_cancel.IsCancellationRequested && !_closed)
            {
                var untilNext = _timers.TimeUntilNext();
                var waitMs = untilNext is null
                    ? Timeout.Infinite
                    : (int)Math.Min(int.MaxValue, Math.Ceiling(untilNext.Value));

                bool took;
                WorkerTask task;
                try
                {
                    took = _inbox.TryTake(out task, waitMs, _cancel.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    // CompleteAdding raced us and the collection is drained: close() or terminate().
                    break;
                }

                if (took)
                {
                    if (task.Run is { } run)
                        RunTask(run);
                    else if (task.Message is { } detached)
                        DispatchToWorker(realm, detached, task.Ports);
                }

                // Always after the take, whether it produced a message or timed out: a message that
                // arrives just before a deadline must not postpone the timer past it.
                _timers.RunDue();

                // One checkpoint per turn of the loop, covering both the handler and the timers: this
                // is the worker's event loop, and draining the realm's jobs is what an event loop
                // does between one piece of script and the next.
                DrainJobs(realm);

                // The message is handled, and any reply it posted is already queued for the page.
                if (took)
                    EndWork();
            }
        }
        catch (OperationCanceledException)
        {
            // terminate(): the expected way out.
        }
        catch (Exception ex)
        {
            RenderLogger.LogError(LogCategory.JavaScript, "JSWorker.Pump",
                $"Worker '{_name}' failed: {ex.Message}", ex);
        }
        finally
        {
            _started.Set();
            _timers.ClearAll();
            _messaging?.CloseAll();
            EndAllWork();
            realm?.Dispose();
        }
    }

    private void RunTask(Action task)
    {
        try
        {
            task();
        }
        catch (Exception ex)
        {
            RenderLogger.LogError(LogCategory.JavaScript, "JSWorker.Pump",
                $"A task of worker '{_name}' threw: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Runs the realm's queued microtasks, reporting a job that threw rather than letting it end the
    /// worker.
    /// </summary>
    /// <remarks>
    /// A job that throws stops the drain and leaves its successors queued, which the contract says
    /// and which is right — the next checkpoint runs them. What is wrong is losing the failure, and
    /// JSEAL has no logger to report one to by construction, so the host that drives the drain is
    /// where the report belongs. That host is this file.
    /// </remarks>
    private void DrainJobs(IJsRealm realm)
    {
        try
        {
            realm.DrainJobs();
        }
        catch (Exception ex)
        {
            RenderLogger.LogError(LogCategory.JavaScript, "JSWorker.DrainJobs",
                $"A microtask in worker '{_name}' threw: {ex.Message}", ex);

            // What the worker ran did not come to an end, and its engine has taken the realm away: the worker is over, and every
            // turn of its loop comes by here.
            if (ex is JsEngineException { RealmEnded: true })
            {
                _closed = true;
                QueueError($"Worker error: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Materializes the page's detached clone into the worker's realm and calls its handler. Runs on
    /// the worker thread, and the realm it is adopted into is this realm because that is the one
    /// asked — which is what makes the resulting objects the worker's own.
    /// </summary>
    private void DispatchToWorker(IJsRealm realm, JsDetachedValue detached, PortEnd[] ends)
    {
        if (!WorkerTransfer.CanStructuredClone(realm))
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "JSWorker.DispatchToWorker",
                $"Worker '{_name}' cannot receive a message: this engine does not implement structured clone.");
            return;
        }

        try
        {
            var data = realm.Adopt(detached);

            // The ports the page transferred with the message arrive as ports of this worker.
            var ports = new JsValue[ends.Length];
            for (var i = 0; i < ports.Length; i++)
                ports[i] = _messaging!.Import(ends[i]);

            var evt = realm.NewObject();
            realm.DefineValue(evt, "type", JsValue.String("message"));
            realm.DefineValue(evt, "data", data);
            realm.DefineValue(evt, "origin", JsValue.String(string.Empty));
            realm.DefineValue(evt, "lastEventId", JsValue.String(string.Empty));
            realm.DefineValue(evt, "source", JsValue.Null);
            realm.DefineValue(evt, "ports", realm.NewArray(ports));

            var handler = realm.GetProperty(realm.Global, "onmessage");
            if (handler.IsFunction)
            {
                realm.Invoke(handler, JsValue.Undefined, [evt]);
                DomBridgeUtils.RunJobsAfterCallback(realm);
            }

            var listeners = realm.GetProperty(realm.Global, ListenersProperty);
            if (listeners.IsArray)
            {
                foreach (var listener in WorkerTransfer.ArrayElements(realm, listeners))
                {
                    if (listener.IsFunction)
                    {
                        realm.Invoke(listener, JsValue.Undefined, [evt]);
                        DomBridgeUtils.RunJobsAfterCallback(realm);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            RenderLogger.LogError(LogCategory.JavaScript, "JSWorker.DispatchToWorker",
                $"Worker '{_name}' message handler threw: {ex.Message}", ex);

            // That the realm has ended, the loop's checkpoint finds out and tells the page (DrainJobs).
            if (ex is not JsEngineException { RealmEnded: true })
                QueueError($"Worker message handler error: {ex.Message}");
        }
    }

    /// <summary>
    /// Where <c>addEventListener('message', …)</c> keeps its listeners: an ordinary array on the
    /// worker global, which is a property a worker script can see and always could.
    /// </summary>
    private const string ListenersProperty = "__broilerWorkerListeners";

    /// <summary>
    /// The worker global. Small on purpose — see <see cref="WorkerBinding"/>'s remarks for what is
    /// deliberately absent rather than half-built.
    /// </summary>
    /// <remarks>
    /// Every member is installed with a plain write, in the order it always was, because the order a
    /// worker script sees from <c>Object.getOwnPropertyNames(self)</c> is observable. Each function is
    /// a <see cref="IJsValues.NewMethod"/>, so none carries a <c>prototype</c> and none is
    /// constructable, which is what WebIDL asks of an operation. They were built with the engine's
    /// constructable function type for a long time, and that is now corrected.
    /// </remarks>
    private void InstallWorkerGlobals(IJsRealm realm)
    {
        // A real DOMException, so a worker catching a NetworkError or DataCloneError finds a .name
        // and .code to branch on rather than the bare string the fallback produces.
        DomBridgeUtils.RegisterDOMException(realm);

        var global = realm.Global;

        // `self` is the global, which under this realm is the same object `this` evaluated to at the
        // top level — the fact JsCapabilities.GlobalIsVariableScope asserts, said directly instead of
        // through an evaluation.
        realm.SetProperty(global, "self", global);
        realm.SetProperty(global, "onmessage", JsValue.Null);
        realm.SetProperty(global, ListenersProperty, realm.NewArray());

        realm.SetProperty(global, "postMessage",
            realm.NewMethod("postMessage", PostMessageFromWorker, 1));

        realm.SetProperty(global, "addEventListener",
            realm.NewMethod("addEventListener", AddWorkerEventListener, 2));

        realm.SetProperty(global, "removeEventListener",
            realm.NewMethod("removeEventListener", RemoveWorkerEventListener, 2));

        realm.SetProperty(global, "setTimeout", realm.NewMethod("setTimeout",
            (in call) => JsValue.Number(_timers.Add(CallbackOf(in call), DelayOf(in call), repeating: false)), 1));

        realm.SetProperty(global, "setInterval", realm.NewMethod("setInterval",
            (in call) => JsValue.Number(_timers.Add(CallbackOf(in call), DelayOf(in call), repeating: true)), 1));

        // One id space, and clearTimeout/clearInterval interchangeable, per the HTML spec — the same
        // contract the page's loop keeps. One function object under two names, as it always was.
        var clear = realm.NewMethod("clearTimeout", (in call) =>
        {
            if (call.Length > 0 && !call[0].IsNullish)
                _timers.Clear((int)call.Realm.ToNumber(call[0]));

            return JsValue.Undefined;
        }, 1);
        realm.SetProperty(global, "clearTimeout", clear);
        realm.SetProperty(global, "clearInterval", clear);

        realm.SetProperty(global, "importScripts", realm.NewMethod("importScripts", ImportScripts, 1));

        // WorkerGlobalScope.location: the URL the worker's script came from, which a worker script
        // reads to find its own directory or origin. A worker read from a file has no URL to give.
        JsValue? location = null;
        if (_script.Url is { } url)
        {
            location = BuildLocation(realm, url);
            realm.SetProperty(global, "location", location.Value);
        }

        // Worker global interfaces (WorkerGlobalScope, DedicatedWorkerGlobalScope, WorkerNavigator,
        // WorkerLocation) and prototype hierarchy (HTML §10.1-10.3).
        WorkerEnvironmentBinding.Install(realm, _name, location);
        GeometryBinding.Install(realm, global, isWorker: true);

        // performance.now(), on the worker's own time origin: when it started (HR-Time §5). A worker
        // script times its work with it as readily as a page's does, and reCAPTCHA's threw on its
        // first line without it.
        realm.SetProperty(global, "performance", BuildPerformance(realm));

        // The rest of what a worker's global has and a script reaches for without a document:
        // atob/btoa, crypto.getRandomValues, TextEncoder/TextDecoder and URL/URLSearchParams -- the
        // page's own implementations, which need nothing but a realm. reCAPTCHA's worker encodes
        // text first thing.
        realm.DefineMethod(global, "btoa", 1, Base64Binding.Btoa);
        realm.DefineMethod(global, "atob", 1, Base64Binding.Atob);
        // A worker is as secure as the document that made it, and a network worker's own URL is too.
        // A data: worker's client is a context of its own, made beside that document with the worker's
        // URL: the document is its parent, and a data: worker is secure where it is (Chromium).
        // isSecureContext reports it, as a getter with no setter, as on a window.
        var owner = _client is { Parent: { } parent } client && client.DocumentUrl == _script.Url ? parent : _client;
        var secure = (owner is null || SecureContexts.IsSecure(owner)) &&
                     SecureContexts.IsPotentiallyTrustworthy(_script.Url);
        realm.SetProperty(global, "crypto", CryptoBinding.Build(realm, () => secure));
        realm.DefineAccessor(global, "isSecureContext", (in _) => JsValue.Boolean(secure), null);
        realm.EvaluateHostScript(PolyfillAssets.Worker, "polyfill:worker");

        // MessageChannel and MessagePort: the host's, so that a port can be transferred to the page.
        _messaging = new WorkerMessaging(realm, QueueTask, QueueError, _name);
        _messaging.Install(global);

        realm.SetProperty(global, "close", realm.NewMethod("close", (in _) =>
        {
            _closed = true;
            // A closing worker stops its timers; leaving them would keep the pump awake past close().
            _timers.ClearAll();
            try { _inbox.CompleteAdding(); } catch (ObjectDisposedException) { }
            return JsValue.Undefined;
        }, 0));

        // A worker without console is a worker nobody can debug; routed to the same logger the rest
        // of the bridge uses rather than to the page's console object, which belongs to another realm.
        var console = realm.NewObject();
        foreach (var level in new[] { "log", "info", "warn", "error", "debug" })
        {
            var captured = level;
            realm.DefineValue(console, captured, realm.NewMethod(captured, (in call) =>
            {
                var text = call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty;
                RenderLogger.LogDebug(LogCategory.JavaScript, $"worker:{_name}", $"[{captured}] {text}");
                return JsValue.Undefined;
            }, 1));
        }

        realm.SetProperty(global, "console", console);
    }

    /// <summary>
    /// <c>postMessage</c> inside the worker: clone here, on this thread and in this realm, then hand
    /// the carrier to the page.
    /// </summary>
    /// <remarks>
    /// The clone happens on this side for three reasons that all point the same way: it is where a
    /// <c>DataCloneError</c> belongs, it is what makes post-send mutation invisible to the page, and a
    /// transfer list detaches the <em>worker's</em> own buffers, which only this realm can do.
    /// </remarks>
    private JsValue PostMessageFromWorker(in JsCall call)
    {
        var realm = call.Realm;

        if (!WorkerTransfer.CanStructuredClone(realm))
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "JSWorker.postMessage",
                $"Worker '{_name}' cannot post: this engine does not implement structured clone.");
            return JsValue.Undefined;
        }

        // A port of this worker in the transfer list goes to the page: it is recognised here, and
        // travels beside the clone as the end the page reaches it through.
        var (buffers, transferredPorts) = WorkerTransfer.BuildTransferList(
            realm, call.Length > 1 ? call[1] : JsValue.Undefined, _messaging!.IsPort);

        JsDetachedValue detached;
        try
        {
            detached = realm.Detach(call.Length > 0 ? call[0] : JsValue.Undefined, buffers);
        }
        catch (JsEngineException ex)
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "JSWorker.postMessage",
                $"Worker '{_name}' posted a value that could not be cloned: {ex.Message}", ex);
            return JsValue.Undefined;
        }

        // Only once the clone has been taken: a message that cannot be sent transfers nothing.
        var ports = _messaging.ExportAll(transferredPorts);

        var handle = _handle;
        var owner = _owner;
        if (!handle.IsObject || owner is null || _cancel.IsCancellationRequested)
        {
            foreach (var port in ports)
                port.Close();

            return JsValue.Undefined;
        }

        // Onto the page's event loop, not into it: the queue is concurrent, and the page's own
        // drain is what will run this.
        _host.QueueFrameAction(() => owner.DeliverToPage(handle, detached, ports));
        return JsValue.Undefined;
    }

    /// <remarks>
    /// Only <c>message</c> is honoured, as before. The type is read with the realm's coercion because
    /// the former <c>a[0].ToString()</c> was the observable ECMAScript one and a page may pass an
    /// object with a <c>toString</c>; the listener array is appended to by index, which is what
    /// growing an array is.
    /// </remarks>
    private static JsValue AddWorkerEventListener(in JsCall call)
    {
        var realm = call.Realm;
        if (call.Length < 2 || !call[1].IsFunction ||
            !string.Equals(realm.ToJsString(call[0]), "message", StringComparison.Ordinal))
        {
            return JsValue.Undefined;
        }

        var listeners = realm.GetProperty(realm.Global, ListenersProperty);
        if (listeners.IsArray)
            realm.DefineIndex(listeners, (uint)realm.GetProperty(listeners, "length").AsNumber, call[1]);

        return JsValue.Undefined;
    }

    private static JsValue RemoveWorkerEventListener(in JsCall call)
    {
        var realm = call.Realm;
        if (call.Length < 2 || !call[1].IsFunction ||
            !string.Equals(realm.ToJsString(call[0]), "message", StringComparison.Ordinal))
        {
            return JsValue.Undefined;
        }

        var listeners = realm.GetProperty(realm.Global, ListenersProperty);
        if (listeners.IsArray)
        {
            var elements = WorkerTransfer.ArrayElements(realm, listeners);
            var targetIdentity = call[1].ObjectIdentity;
            var remaining = new System.Collections.Generic.List<JsValue>();
            var removed = false;
            foreach (var element in elements)
            {
                if (!removed && element.IsObject && ReferenceEquals(element.ObjectIdentity, targetIdentity))
                {
                    removed = true;
                    continue;
                }
                remaining.Add(element);
            }

            if (removed)
            {
                realm.SetProperty(realm.Global, ListenersProperty, realm.NewArray(remaining.ToArray()));
            }
        }

        return JsValue.Undefined;
    }

    /// <summary>
    /// <c>importScripts(...urls)</c>: fetch and run each in order, synchronously, in this global.
    /// </summary>
    /// <remarks>
    /// Specifiers resolve against the worker's own script directory, which is what the HTML spec means
    /// by "relative to the worker's script URL" — not the document's base path.
    /// </remarks>
    private JsValue ImportScripts(in JsCall call)
    {
        var realm = call.Realm;

        for (var i = 0; i < call.Length; i++)
        {
            var specifier = call[i].IsMissing ? string.Empty : realm.ToJsString(call[i]);
            if (string.IsNullOrWhiteSpace(specifier))
                continue;

            // A worker whose script has a URL imports by URL, relative to its own script's, over the
            // network; one read from a file imports files, as before.
            if (_script.Url is { } workerUrl && _client is { } client)
            {
                if (!Uri.TryCreate(workerUrl, specifier, out var url))
                    throw realm.DomError("SyntaxError", $"importScripts: '{specifier}' is not a valid URL.");

                var (fetched, failure) = _host.FetchWorkerScriptAsync(url, client, imported: true, _cancel.Token).GetAwaiter().GetResult();
                if (fetched is null)
                    throw realm.DomError("NetworkError", $"importScripts: could not load '{specifier}': {failure}");

                realm.EvaluateClassicScript(fetched.Value.Source, $"worker:{_name}:{specifier}");
                continue;
            }

            var imported = _host.ResolveWorkerScript(specifier, _script.BaseDirectory);
            if (imported is null)
            {
                // Spec: a script that cannot be fetched is a NetworkError, and it aborts the
                // whole call — later specifiers in the same call do not run.
                throw realm.DomError("NetworkError", $"importScripts: could not load '{specifier}'.");
            }

            // Deliberately not wrapped: a throwing imported script propagates to the caller,
            // exactly as an inline one would. Swallowing it here would leave the worker running
            // with a half-initialised global and no way to find out.
            realm.EvaluateClassicScript(imported.Value.Source, $"worker:{_name}:{specifier}");
        }

        return JsValue.Undefined;
    }

    /// <summary>A <c>Performance</c> whose <c>now()</c> counts milliseconds since the worker started.</summary>
    private static JsValue BuildPerformance(IJsRealm realm)
    {
        var performance = realm.NewObject();
        var started = Stopwatch.GetTimestamp();
        realm.DefineValue(performance, "timeOrigin", JsValue.Number(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), JsPropertyFlags.Enumerable);
        realm.DefineValue(performance, "now", realm.NewMethod("now",
            (in _) => JsValue.Number(Stopwatch.GetElapsedTime(started).TotalMilliseconds), 0));
        return performance;
    }

    /// <summary>A <c>WorkerLocation</c>: the parts of the worker script's URL, read-only, and its <c>href</c> as its string.</summary>
    private static JsValue BuildLocation(IJsRealm realm, Uri url)
    {
        var location = realm.NewObject();
        var href = JsValue.String(url.AbsoluteUri);
        var hierarchical = url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps;
        realm.DefineValue(location, "href", href, JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "origin", JsValue.String(Broiler.Net.Sites.Origin.FromUrl(url).ToString()), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "protocol", JsValue.String(url.Scheme + ":"), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "host", JsValue.String(hierarchical ? url.Authority : string.Empty), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "hostname", JsValue.String(hierarchical ? url.Host : string.Empty), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "port", JsValue.String(hierarchical && !url.IsDefaultPort
            ? url.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "pathname", JsValue.String(hierarchical ? url.AbsolutePath : url.AbsoluteUri[(url.Scheme.Length + 1)..]), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "search", JsValue.String(hierarchical ? url.Query : string.Empty), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "hash", JsValue.String(hierarchical ? url.Fragment : string.Empty), JsPropertyFlags.Enumerable);
        realm.DefineValue(location, "toString", realm.NewMethod("toString", (in _) => href, 0));
        return location;
    }

    /// <summary>
    /// The callback argument of a timer call as the work to run when it comes due, or
    /// <see langword="null"/> when argument zero is not a function.
    /// </summary>
    /// <remarks>
    /// <see cref="WorkerTimers"/> schedules deadlines and names no JavaScript type, so the call into
    /// JavaScript is made here, as HTML's timer initialization steps make it: with the worker's global
    /// as <c>this</c>, and with the arguments that followed the delay, kept from the call and handed over
    /// every time the timer runs. A null answer is what keeps <c>setTimeout("string")</c> handing back a
    /// clearable id that never fires.
    /// </remarks>
    private static Action? CallbackOf(in JsCall call)
    {
        if (!call[0].IsFunction)
            return null;

        var realm = call.Realm;
        var callback = call[0];
        JsValue[] arguments = call.Length > 2 ? call.Arguments[2..].ToArray() : [];
        return () => realm.Invoke(callback, realm.Global, arguments);
    }

    /// <summary>The delay argument of a timer call, defaulting to 0 when absent or not a number.</summary>
    /// <remarks>
    /// The realm's coercion rather than the handle's, because the former <c>DoubleValue</c> was the
    /// engine's <c>ToNumber</c> and <c>setTimeout(f, "10")</c> is a call a page makes.
    /// </remarks>
    private static double DelayOf(in JsCall call) =>
        call.Length > 1 && !call[1].IsNullish ? call.Realm.ToNumber(call[1]) : 0;

    private void QueueError(string message)
    {
        var handle = _handle;
        var owner = _owner;
        if (!handle.IsObject || owner is null)
            return;

        _host.QueueFrameAction(() => owner.FireErrorEvent(handle, message));
    }
}
