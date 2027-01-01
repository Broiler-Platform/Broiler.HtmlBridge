using Broiler.HtmlBridge.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>
/// The realm of one page, and how its engine runs the page's scripts in it. A script engine makes one for each page
/// (<see cref="PageScriptEngine.OpenPage"/>), and disposes of it after the page's bridge.
/// </summary>
internal abstract class PageRealm : IDisposable
{
    private readonly MicroTaskQueue _microTasks;

    private protected PageRealm(MicroTaskQueue microTasks) => _microTasks = microTasks;

    /// <summary>The realm the page's bridge is attached to.</summary>
    public abstract IJsRealm Realm { get; }

    /// <summary>What the engine does for the bridge beyond the realm.</summary>
    public abstract IPageEngine Engine { get; }

    /// <summary>The page's bridge, from <see cref="Drive"/> on. <see langword="null"/> for a host's own kind of bridge too.</summary>
    protected DomBridge? Bridge { get; private set; }

    /// <summary>The page's promise jobs, if its engine leaves it to the host when they run.</summary>
    protected virtual IEngineJobQueue? Jobs => null;

    /// <summary>Whether <see cref="Drain"/> would run anything.</summary>
    public bool HasMicrotasks => _microTasks.HasWork(Jobs);

    /// <summary>The page's microtask checkpoint.</summary>
    public void Drain() => _microTasks.Drain(Jobs);

    /// <summary>Gives the page's bridge its engine and its microtask queue, before it is attached.</summary>
    public virtual void Drive(IDomBridgeRuntime bridge)
    {
        if (bridge is not DomBridge domBridge)
            return;

        Bridge = domBridge;
        domBridge.MicroTaskQueue = _microTasks;
        domBridge.Engine = Engine;
    }

    /// <summary>Runs a classic script of the document's own, which its policy has let through.</summary>
    public abstract void RunScript(string source, string label);

    /// <summary>
    /// Runs one of the document's module roots, where <see cref="IPageEngine.Modules"/> says that modules run, and the
    /// microtask checkpoint after it, and throws what it threw. <paramref name="documentUrl"/> is the base of one that carries
    /// none.
    /// </summary>
    /// <remarks>
    /// One that waits for a timer or an event then, in a top-level <c>await</c>, goes on when that comes, as a microtask of the
    /// page's. The page does not wait for it, as in HTML, and what it throws from there on is logged
    /// (<see cref="LogLaterFailure"/>).
    /// </remarks>
    public abstract void RunModule(ModuleRoot root, string? documentUrl);

    /// <summary>
    /// Has what <paramref name="root"/> throws logged, once <see cref="RunModule"/> has returned and can throw it no more.
    /// </summary>
    /// <param name="run">Completes when the root has been evaluated, and faults with what it threw.</param>
    protected static void LogLaterFailure(ModuleRoot root, Task run) =>
        run.ContinueWith(
            failed =>
            {
                var error = failed.Exception!.GetBaseException();
                RenderLogger.LogError(LogCategory.JavaScript, "PageRealm.RunModule", $"Module root {root.Key} failed: {error.Message}", error);
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    /// <summary>
    /// Queues a callback the page gave <c>queueMicrotask</c>: for the browsing context whose script called it, and behind the
    /// promise jobs that script has queued already.
    /// </summary>
    internal void QueueMicrotask(Action callback)
    {
        if (Bridge is { } bridge)
            bridge.QueueMicrotask(callback);
        else
            OnceJob.Queue(_microTasks, Engine, callback);
    }

    /// <summary>
    /// Whether the page's scripts are over for good, because one of them did not come to an end within what its engine gives a
    /// task. The document stays as it was then, and nothing asks the realm for anything any more.
    /// </summary>
    public bool HasEnded { get; private set; }

    /// <summary>
    /// Does <paramref name="work"/> with the page. Answers <paramref name="otherwise"/> if the page's scripts are over, or have
    /// ended in it.
    /// </summary>
    public T Do<T>(Func<T> work, T otherwise)
    {
        if (HasEnded)
            return otherwise;

        try
        {
            return work();
        }
        catch (Exception ex) when (Ends(ex))
        {
            return otherwise;
        }
    }

    /// <summary>Whether <paramref name="error"/> says that the realm has ended, which is noted then.</summary>
    protected bool Ends(Exception error)
    {
        if (error is not JsEngineException { RealmEnded: true })
            return false;

        if (!HasEnded)
        {
            HasEnded = true;
            RenderLogger.LogError(LogCategory.JavaScript, "PageRealm", $"The page's scripts are stopped. {error.Message}", error);
            Bridge?.StopScripts();
        }

        return true;
    }

    /// <summary>Disposes of the realm and of what the engine holds for it.</summary>
    public abstract void Dispose();
}
