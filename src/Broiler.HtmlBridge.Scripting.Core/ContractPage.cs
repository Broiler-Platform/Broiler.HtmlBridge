using Broiler.HtmlBridge.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>
/// A page in a realm a JSEAL provider made, driven by nothing but the contract. The provider has to say whose a promise job is
/// (<see cref="JsCapabilities.JobContexts"/>) and to load modules (<see cref="JsCapabilities.Modules"/>).
/// </summary>
/// <remarks>
/// <b>The host runs the realm's promise jobs</b>, where HTML has a microtask checkpoint: once a script, a listener or a
/// timer's callback has returned and no script is left running. They are in the page's microtask queue for that
/// (<see cref="MicroTaskQueue.EngineJobs"/>), and the tasks of the module map with them.
/// </remarks>
internal sealed class ContractPage : PageRealm, IPageEngine, IEngineJobQueue
{
    // What a checkpoint runs before it gives up on a page whose jobs queue jobs for ever: a million, in rounds.
    private const int JobsInRound = 10_000;
    private const int Rounds = 100;

    private readonly MicroTaskQueue _microTasks;
    private readonly WindowJobContexts _contexts = new();
    private readonly IJsRealm _realm;
    private readonly RealmModules _modules;

    /// <summary>Makes the realm.</summary>
    /// <param name="policy">The page's policy, which says whether its <c>eval</c> may compile.</param>
    /// <param name="url">The page's address, or <see langword="null"/>.</param>
    public ContractPage(IJsEngineProvider provider, ContentSecurityPolicy? policy, string? url, MicroTaskQueue microTasks)
        : base(microTasks)
    {
        _microTasks = microTasks;
        _realm = provider.CreateRealm(new JsRealmOptions
        {
            AllowGuestEval = policy?.AllowsEval ?? true,
            DocumentUrl = url,
            JobContexts = _contexts,
        });

        try
        {
            if (_realm is not IJsModules modules)
                throw new NotSupportedException($"The '{_realm.EngineName}' engine does not load modules, which a page needs.");

            _modules = new RealmModules(modules, policy, url, () => Bridge);
            _realm.SetProperty(_realm.Global, "queueMicrotask", _realm.NewMethod("queueMicrotask", QueueMicrotask, 1));
            _microTasks.EngineJobs = this;
        }
        catch
        {
            _realm.Dispose();
            throw;
        }
    }

    public override IJsRealm Realm => _realm;

    public override IPageEngine Engine => this;

    IPageModules IPageEngine.Modules => _modules;

    public override void Drive(IDomBridgeRuntime bridge)
    {
        base.Drive(bridge);
        _contexts.Bridge = Bridge;
    }

    public override void RunScript(string source, string label)
    {
        try
        {
            _realm.EvaluateClassicScript(source, label);
        }
        catch (Exception ex)
        {
            Ends(ex);
            throw;
        }
    }

    public override void RunModule(ModuleRoot root, string? documentUrl) =>
        _modules.RunPageRoot(root, documentUrl, () => _microTasks.Drain());

    // ---- IPageEngine

    // The realm asks whose a job is (WindowJobContexts).
    SynchronizationContext? IPageEngine.AsJobQueue(WindowJobPump jobs) => null;

    bool IPageEngine.TryOfferToRunningScript(Action job)
    {
        if (!_realm.IsEntered)
            return false;

        _realm.EnqueueJob(job);
        return true;
    }

    // The provider keeps what it compiles of a host's script for the process's later realms by itself.
    IDisposable? IPageEngine.EnterBridgeScript() => null;

    // ---- IEngineJobQueue

    bool IEngineJobQueue.HasJobs => Do(() => !_realm.IsEntered && (_modules.HasTasks || _realm.HasPendingJobs), false);

    void IEngineJobQueue.Run(List<Exception> errors)
    {
        for (var round = 0; !HasEnded && !_realm.IsEntered; round++)
        {
            if (round == Rounds)
            {
                RenderLogger.LogWarning(LogCategory.JavaScript, "ContractPage.Run",
                    $"Promise jobs are still queued after {Rounds * JobsInRound} of them have run; the page goes on without the rest for now.");
                return;
            }

            try
            {
                // Fewer than it may run means that none is left. Then the module map's tasks, whose modules queue more.
                if (_realm.DrainJobs(JobsInRound) < JobsInRound && !_modules.RunTask())
                    return;
            }
            catch (Exception ex)
            {
                errors.Add(ex);
                if (!Ends(ex))
                    RenderLogger.LogError(LogCategory.JavaScript, "ContractPage.Run", $"Microtask failed: {ex.Message}", ex);
            }
        }
    }

    private JsValue QueueMicrotask(in JsCall call)
    {
        var callback = call.Length > 0 ? call[0] : JsValue.Undefined;
        if (!callback.IsFunction)
            throw call.Realm.Error(JsErrorKind.TypeError, "Callback must be a function");

        QueueMicrotask(() =>
        {
            try
            {
                _realm.Invoke(callback, JsValue.Undefined);
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, "ContractPage.queueMicrotask", $"Callback error: {ex.Message}", ex);
            }
        });
        return JsValue.Undefined;
    }

    public override void Dispose()
    {
        // The engine's next page may have its own there by now.
        if (ReferenceEquals(_microTasks.EngineJobs, this))
            _microTasks.EngineJobs = null;

        _realm.Dispose();
    }
}
