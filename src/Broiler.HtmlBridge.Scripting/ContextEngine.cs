using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;
using Broiler.JavaScript.BuiltIns.Promise;
using Broiler.JavaScript.Engine;
using Broiler.JavaScript.Engine.Core;
using Broiler.JavaScript.Runtime;

namespace Broiler.HtmlBridge;

/// <summary>
/// What Broiler.JS does for the bridge of a page that runs on one of its contexts: it treats a window's job pump as its job
/// queue, takes a job behind the running script's, compiles the bridge's own script once per process, and runs modules when
/// the context is a <see cref="BridgeModuleContext"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>A pump as the engine's job queue.</b> The engine runs a promise job on the current
/// <see cref="SynchronizationContext"/> only when that context carries
/// <see cref="IJSJobPump"/>, and a promise, or an <c>await</c>, created while one is current keeps
/// it for its reactions. The wrapper forwards to the pump, which runs the job in its window's
/// context.
/// </para>
/// <para>
/// <b>A job behind the running script's.</b> The engine keeps the page's promise jobs in a queue of
/// its own, drained when the outermost execution ends, and offers no way to add a host job to it
/// except as a promise reaction. So that is how: a promise settled here, under a context that is
/// not a pump, takes a reaction whose job the engine queues behind every job already there. The
/// engine takes its own queue only while an execution is in progress; a reaction it dispatches
/// anywhere else -- its host context or the thread pool, when nothing was executing after all --
/// may run on another thread than the one that offered it, and then does nothing: the caller has
/// queued the job on the bridge's queue as well (<c>OnceJob</c>). The reaction never throws, so its
/// derived promise never rejects.
/// </para>
/// </remarks>
internal sealed class ContextEngine(JSContext context) : IPageEngine
{
    /// <summary>Whether it is that of <paramref name="other"/>.</summary>
    public bool IsOf(JSContext other) => ReferenceEquals(context, other);

    /// <inheritdoc />
    public IPageModules? Modules => context as BridgeModuleContext;

    /// <inheritdoc />
    public SynchronizationContext AsJobQueue(WindowJobPump jobs) => new JobQueue(jobs);

    /// <inheritdoc />
    public bool TryOfferToRunningScript(Action job)
    {
        ArgumentNullException.ThrowIfNull(job);

        // A promise registers itself with the current context. With none there is no engine queue to join either, and
        // another page's, on a thread that runs that one, is not this page's to join.
        if (!ReferenceEquals(JSEngine.Current, context))
            return false;

        var thread = Environment.CurrentManagedThreadId;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(NotAPump.Instance);
        try
        {
            var settled = new JSPromise((resolve, _) => resolve(JSUndefined.Value));
            settled.AddReactions((in Arguments _) =>
            {
                if (Environment.CurrentManagedThreadId != thread)
                    return JSUndefined.Value;

                try
                {
                    job();
                }
                catch (Exception ex)
                {
                    RenderLogger.LogError(LogCategory.JavaScript, "ScriptEngine.EngineJobs", $"Job error: {ex.Message}", ex);
                }

                return JSUndefined.Value;
            }, null!);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        return true;
    }

    /// <summary>
    /// Has the context compile into the code cache every context of the process shares, and its own again once the scope
    /// is disposed of.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A scope rather than a setting of the context.</b> The engine has a context option,
    /// <c>UseProcessSharedCodeCache</c>, which would apply the shared cache to <em>everything</em> the context evaluates,
    /// including page script. That would put one document's compiled code where the next document's evaluation can find it.
    /// </para>
    /// <para>
    /// <b>Correctness rests on the cache key, which the engine already defines.</b> <c>DictionaryCodeCache</c> keys on
    /// source, location, argument list and <c>JSCompilationOptions</c>, so an entry is only ever served to a context that
    /// would have compiled exactly the same thing; the compiled code binds to whichever context executes it. A context is
    /// single-threaded by construction, so saving and restoring the cache cannot race a second user of the same context.
    /// </para>
    /// </remarks>
    public IDisposable EnterBridgeScript() => new SharedCodeCache(context);

    private sealed class SharedCodeCache : IDisposable
    {
        private readonly JSContext _context;
        private readonly ICodeCache _own;

        public SharedCodeCache(JSContext context)
        {
            _context = context;
            _own = context.CodeCache;
            context.CodeCache = DictionaryCodeCache.Current;
        }

        public void Dispose() => _context.CodeCache = _own;
    }

    private sealed class JobQueue(SynchronizationContext pump) : SynchronizationContext, IJSJobPump
    {
        public override void Post(SendOrPostCallback d, object? state) => pump.Post(d, state);

        public override void Send(SendOrPostCallback d, object? state) => pump.Send(d, state);

        // A copy must post to the same pump, not to a context nothing drains.
        public override SynchronizationContext CreateCopy() => this;
    }

    // Current while the reaction above is queued, so the promise captures a context that is not a
    // pump and the engine takes its own queue.
    private sealed class NotAPump : SynchronizationContext
    {
        public static readonly NotAPump Instance = new();
    }
}
