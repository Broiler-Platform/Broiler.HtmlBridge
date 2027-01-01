using Broiler.JavaScript.Runtime;
using Broiler.JavaScript.Engine;
using Broiler.JavaScript.BuiltIns.Function;
using Broiler.HtmlBridge.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge;

/// <summary>
/// Executes JavaScript using the Broiler.JS engine.
/// A fresh <see cref="JSContext"/> is created for each call to
/// <see cref="Execute(IReadOnlyList{string})"/> so that scripts from different pages are isolated.
/// </summary>
public sealed partial class ScriptEngine : PageScriptEngine
{
    public ScriptEngine()
        : this(new DomBridgeFactory())
    {
    }

    public ScriptEngine(IDomBridgeRuntimeFactory domBridgeFactory)
        : base(domBridgeFactory)
    {
    }

    /// <inheritdoc />
    public override bool Execute(IReadOnlyList<string> scripts)
    {
        if (scripts.Count == 0)
            return true;

        using var context = new JSContext();
        RegisterRuntimeExtensions(context, MicroTasks.Enqueue);
        AdoptDocumentFreeRealm(context);
        var allSucceeded = true;
        for (var i = 0; i < scripts.Count; i++)
        {
            var label = ScriptLabel.Inline(i);
            try
            {
                var source = PrepareSource(scripts[i]);
                RunMeasured(label, () => context.Eval(source, label));
                MicroTasks.Drain();
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, "ScriptEngine.Execute", $"Script {label} failed: {ex.Message}", ex);
                allSucceeded = false;
            }
        }
        MicroTasks.Drain();
        return allSucceeded;
    }

    /// <inheritdoc />
    public override ScriptExecutionResult ExecuteDetailed(IReadOnlyList<string> scripts)
    {
        if (scripts.Count == 0)
            return new ScriptExecutionResult { Success = true };

        using var context = new JSContext();
        RegisterRuntimeExtensions(context, MicroTasks.Enqueue);
        AdoptDocumentFreeRealm(context);
        var errors = new List<ScriptError>();

        for (var i = 0; i < scripts.Count; i++)
        {
            try
            {
                var source = PrepareSource(scripts[i]);
                RunMeasured($"inline-{i}", () => context.Eval(source));
                MicroTasks.Drain();
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, "ScriptEngine.ExecuteDetailed", $"Script inline-{i} failed: {ex.Message}", ex);
                errors.Add(new ScriptError
                {
                    ScriptIndex = i,
                    Message = ex.Message,
                    StackTrace = ex.StackTrace ?? string.Empty
                });
            }
        }
        MicroTasks.Drain();

        return new ScriptExecutionResult
        {
            Success = errors.Count == 0,
            Errors = errors
        };
    }

    /// <summary>
    /// Current on this thread for the whole of script execution, because a promise captures
    /// its synchronization context when it is created, not when it settles. Without it the
    /// engine resumes continuations on the thread pool, concurrently with this thread.
    /// </summary>
    /// <remarks>
    /// An interactive session's later steps run on the caller's thread, which installs nothing. A
    /// reaction queued there while no script runs goes to the context the realm was built with, so that
    /// has to be this one too, which the session drains, and not the thread pool: a plain context takes
    /// it from here, and a module context is given it (<see cref="ContextPage"/>).
    /// </remarks>
    internal override IDisposable EnterPage() => MicroTaskSynchronizationContext.Install(MicroTasks);

    /// <inheritdoc />
    internal override PageRealm OpenPage(string? url, IReadOnlyList<ModuleRoot> roots) => new ContextPage(this, url, roots);

    /// <summary>
    /// Register runtime extensions on the JS context:
    /// <c>queueMicrotask</c>, CSP-gated <c>eval</c>, and fallback <c>WeakRef</c> and
    /// <c>FinalizationRegistry</c> constructors, each installed only when the context does not
    /// already define it. Broiler.JS defines both natively, so on this engine the fallbacks stay out.
    /// </summary>
    /// <param name="context">The context the page's script runs on.</param>
    /// <param name="queueMicrotask">
    /// What queues a callback the script gives <c>queueMicrotask</c>. A document's keeps its place among the promise
    /// jobs its script has queued (<see cref="PageRealm.QueueMicrotask"/>); the document-free entry points queue onto
    /// <see cref="PageScriptEngine.MicroTasks"/>, which they drain after each script.
    /// </param>
    private void RegisterRuntimeExtensions(JSContext context, Action<Action> queueMicrotask)
    {
        // queueMicrotask(fn)
        context["queueMicrotask"] = new JSFunction((in Arguments a) => JsScriptEngineQueueMicrotask001Core(in a, queueMicrotask), "queueMicrotask", 1);

        // CSP-GATED eval WRAPPER, AND IT IS NARROWER THAN IT LOOKS.
        //
        // It replaces one global binding, so it refuses `eval(...)` and nothing else: `new Function`,
        // and every route through Function.prototype.constructor, reach the compiler past it.
        //
        // That gap is closed on every path by the realm adopted over this context from this same
        // policy, which refuses at the engine's own eval hook -- raised for eval, for the
        // dynamic-function constructor every function kind shares, at every arity, and for
        // ShadowRealm.prototype.evaluate. A page's ContextPage adopts it;
        // Execute(scripts) and ExecuteDetailed(scripts) adopt it themselves, straight after this
        // method, and never dispose it, so it refuses for as long as anything can run on the context
        // (AdoptDocumentFreeRealm).
        // So, wherever that realm is subscribed, the stub adds precedence, not cover: the engine treats a
        // call whose callee is not the intrinsic eval as an ordinary call, so `eval(...)` reaches this
        // stub and never the hook, and a page catches a plain Error carrying its InvalidOperationException
        // where `new Function('...')` gets SyntaxError. Retiring it would give eval the realm's SyntaxError
        // on every path, the document paths a browser loads included, which a page can see and belongs in
        // its own change -- one that must also keep eval refused in work that outlives a document's
        // bridge, where only this stub still refuses it.
        if (Csp != null && !Csp.AllowsEval)
        {
            context["eval"] = new JSFunction((in Arguments _) => JsScriptEngineEval002Core(in _), "eval", 1);
        }
    }

    /// <summary>
    /// Wraps the context a document-free entry point built as a JSEAL realm, under the policy set on
    /// <see cref="Csp"/>, and never disposes that realm, so a script there, and work it leaves to run after
    /// the call returns, meets the refusal a document's script meets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only <see cref="Execute(IReadOnlyList{string})"/> and
    /// <see cref="ExecuteDetailed(IReadOnlyList{string})"/> call this</b>, each straight after
    /// <see cref="RegisterRuntimeExtensions"/>, which is where a page's <see cref="ContextPage"/> adopts. A
    /// page must never call it: a second adoption puts a second realm, with its own job queue, over one context.
    /// </para>
    /// <para>
    /// The adoption and the policy mapping are a page's (<see cref="ContextAdoption.Adopt"/>,
    /// <c>DomBridgeUtils.RealmOptionsFor</c>), so the refusal has one definition on every path: a realm built
    /// without guest evaluation subscribes the engine's compile hook, and one built with it subscribes
    /// nothing. An adopted realm never makes its job pump current, entered or not
    /// (<c>BroilerJsRealm.Enter</c>), so it leaves promise reactions where the context already sends them.
    /// Nothing disposes the realm, and this returns nothing so that no caller can. For an adopted realm,
    /// disposal clears a job queue nothing on this path fills, unsubscribes the refusal, and marks the realm
    /// disposed, a mark only code holding the realm could observe (<c>BroilerJsRealm.Dispose</c>). The
    /// handler is static, so the subscription holds no reference to the realm, and disposing the context
    /// neither cancels its timers nor detaches the handler, so the refusal lasts as long as anything can run
    /// on the context. (<c>BroilerJsRealm</c>'s remarks name <c>ScriptEngine</c>'s
    /// <c>MicroTaskSynchronizationContext</c> as what an adopted context captured, and a comment in its
    /// <c>Dispose</c> names <c>InteractiveSession</c> as what disposes it. Neither holds here: this context
    /// captured the synchronization context of the thread that called the entry point, if it had one, and
    /// the entry point disposes it.)
    /// </para>
    /// <para>
    /// <b>The refusal lasts as long as anything can run on the context.</b> These entry points install no
    /// <c>MicroTaskSynchronizationContext</c>, and disposing the context cancels nothing a script scheduled,
    /// so work a script leaves behind can run after the call returns: a promise reaction scheduled while no
    /// script is executing, such as one a <c>queueMicrotask</c> callback schedules, which the engine posts to
    /// the synchronization context the context captured when it was built, or to the thread pool; and a
    /// callback on the engine's own <c>setTimeout</c>, <c>setInterval</c> or <c>setImmediate</c>, which post
    /// to a synchronization context (<c>setTimeout</c> and <c>setInterval</c> throw a <c>TypeError</c> unless
    /// the thread that built the context had one). Such work still runs, which is why the realm stays
    /// subscribed. The engine enters a function's own realm to invoke it (<c>JSFunction.InvokeFunction</c>,
    /// <c>CreateInstance</c>) and a job's posting context to run it (<c>RunJob</c>), so a compile attempted
    /// there is dispatched on this context and meets the <c>SyntaxError</c>, whichever thread runs it, and
    /// <c>eval</c> there meets the stub. That rests on a callable capturing its realm when it is created; a
    /// <c>JSFunction</c> whose constructors never call <c>CaptureRealm</c> has no realm until something asks
    /// for one while a context is current, and then takes that context; an ask made while none is current
    /// enters no context and leaves it without a realm. Everything that compiles nothing still runs,
    /// including a call to <c>queueMicrotask</c>, which enqueues its callback onto <see cref="MicroTasks"/>
    /// on whatever thread makes the call, so that callback runs only when something drains that queue.
    /// <c>LateWorkEvaluationPolicyTests</c> pins the refusal.
    /// </para>
    /// <para>
    /// Two costs a bare context did not have. Adoption reads the provider's capabilities, and the
    /// Broiler.JS provider adds its module flags only when the delegate <c>JsEngineHosting</c> installs
    /// reports <see cref="EngineModuleSupport"/> available; if nothing in the process has asked
    /// <see cref="EngineModuleSupport"/> yet, its one-time probe runs then and can hold the calling thread
    /// for up to five seconds. And when no registered provider adopts, this throws, so the entry point
    /// throws instead of running its scripts ungated.
    /// </para>
    /// </remarks>
    private void AdoptDocumentFreeRealm(JSContext context) =>
        _ = ContextAdoption.Adopt(context, DomBridgeUtils.RealmOptionsFor(Csp));
}
