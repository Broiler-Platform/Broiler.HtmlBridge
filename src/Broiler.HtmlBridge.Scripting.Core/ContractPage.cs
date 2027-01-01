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
/// timer's callback has returned and no script is left running. The page's microtask queue has them for that
/// (<see cref="MicroTaskQueue.Add"/>), and the tasks of the module map with them.
/// </remarks>
internal sealed class ContractPage : PageRealm, IPageEngine, IEngineJobQueue
{
    // What a checkpoint runs before it gives up on a page whose jobs queue jobs for ever, and how many of them at a time.
    private const int MostJobs = 1_000_000;
    private const int JobsInRound = 10_000;

    private readonly MicroTaskQueue _microTasks;
    private readonly WindowJobContexts _contexts = new();
    private readonly IJsRealm _realm;
    private readonly RealmModules _modules;
    private bool _isDisposed;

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

            _modules = new RealmModules(_realm, modules, policy, url, () => Bridge);
            _realm.SetProperty(_realm.Global, "queueMicrotask", _realm.NewMethod("queueMicrotask", QueueMicrotask, 1));
            _microTasks.Add(this);
        }
        catch
        {
            _realm.Dispose();
            throw;
        }
    }

    public override IJsRealm Realm => _realm;

    public override IPageEngine Engine => this;

    protected override IEngineJobQueue Jobs => this;

    IPageModules IPageEngine.Modules => _modules;

    public override void Drive(IDomBridgeRuntime bridge)
    {
        base.Drive(bridge);
        _contexts.Bridge = Bridge;
    }

    public override void RunScript(string source, string label) =>
        Run(() => _realm.EvaluateClassicScript(source, _modules.LabelScript(label, document: null)));

    public override void RunModule(ModuleRoot root, string? documentUrl) =>
        Run(() => LogLaterFailure(root, _modules.RunPageRoot(root, documentUrl, Drain)));

    // One that ends the realm is told so as well as any other.
    private void Run(Action script)
    {
        try
        {
            script();
        }
        catch (Exception ex)
        {
            Ends(ex);
            throw;
        }
    }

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

    bool IEngineJobQueue.HasJobs => !_isDisposed && Do(() => !_realm.IsEntered && (_modules.HasTasks || _realm.HasPendingJobs), false);

    void IEngineJobQueue.Run(List<Exception> errors)
    {
        for (var left = MostJobs; !_isDisposed && !HasEnded && !_realm.IsEntered;)
        {
            if (left <= 0)
            {
                RenderLogger.LogWarning(LogCategory.JavaScript, "ContractPage.Run",
                    $"Promise jobs are still queued after {MostJobs} of them have run; the page goes on without the rest for now.");
                return;
            }

            try
            {
                var ran = _realm.DrainJobs(JobsInRound);
                left -= ran;

                // Fewer than it may run means that none is left. Then the module map's tasks, whose modules queue more. They
                // are as many as the page has modules, which the map limits (JsModuleOptions.MaxModules).
                if (ran < JobsInRound && !_modules.RunTask())
                    return;
            }
            catch (Exception ex)
            {
                // How many it ran until then is not known.
                left -= JobsInRound / 10;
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
        _isDisposed = true;
        _microTasks.Remove(this);
        _realm.Dispose();
    }
}
