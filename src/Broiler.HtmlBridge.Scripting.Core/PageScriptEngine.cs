using Broiler.HtmlBridge.Core.Diagnostics;
using Broiler.HtmlBridge.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Net;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge;

/// <summary>
/// The page pipeline every script engine shares: a document's scripts, its modules, its <c>load</c> event and the work
/// they leave behind, in the order a browser runs them in. An engine supplies the realm (<see cref="OpenPage"/>).
/// </summary>
/// <remarks>
/// <c>Broiler.HtmlBridge.Scripting</c> has the one over Broiler.JS, <c>ScriptEngine</c>, and
/// <c>Broiler.HtmlBridge.Scripting.Vm</c> the one over Broiler.VM, <c>VmScriptEngine</c>. Nobody else can derive from it.
/// </remarks>
public abstract class PageScriptEngine : ITypedScriptEngine
{
    private readonly IDomBridgeRuntimeFactory _domBridgeFactory;

    internal PageScriptEngine(IDomBridgeRuntimeFactory domBridgeFactory)
    {
        _domBridgeFactory = domBridgeFactory ?? throw new ArgumentNullException(nameof(domBridgeFactory));
    }

    /// <inheritdoc />
    public bool StrictModeEnabled { get; set; }

    /// <inheritdoc />
    public ContentSecurityPolicy? Csp { get; set; }

    /// <inheritdoc />
    public ScriptProfilingHook? Profiler { get; set; }

    /// <inheritdoc />
    public MicroTaskQueue MicroTasks { get; } = new();

    /// <inheritdoc />
    public DocumentFetchTiming? DocumentFetchTiming { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<ResourceTimingRecord> DocumentResourceTimings { get; set; } = [];

    /// <summary>
    /// Diagnostic for async-drain-limit exhaustion. <see langword="true"/> when a call to
    /// <see cref="DrainAsyncWork"/> ran out its iteration budget
    /// (<see cref="DomBridgeRuntimeLimits.AsyncDrainIterationLimit"/>) while microtasks or timers were
    /// still queued — i.e. the async work did not settle and draining stopped, which is also logged
    /// as a warning. A fresh engine per page means this reflects whether that
    /// page's async work exhausted the budget. Stays <see langword="false"/> when every drain
    /// settled normally.
    /// </summary>
    public bool AsyncDrainLimitExhausted { get; private set; }

    /// <inheritdoc />
    public abstract bool Execute(IReadOnlyList<string> scripts);

    /// <inheritdoc />
    public abstract ScriptExecutionResult ExecuteDetailed(IReadOnlyList<string> scripts);

    /// <summary>Makes the realm of a page, under <see cref="Csp"/> as it stands for that page.</summary>
    /// <param name="url">The page's address, or <see langword="null"/>.</param>
    /// <param name="roots">The page's own module roots.</param>
    internal abstract PageRealm OpenPage(string? url, IReadOnlyList<ModuleRoot> roots);

    /// <summary>
    /// What has to surround a page from before its realm is made until its scripts have run, on the calling thread; or
    /// <see langword="null"/>.
    /// </summary>
    internal virtual IDisposable? EnterPage() => null;

    /// <inheritdoc />
    public string? Execute(IReadOnlyList<string> scripts, string html)
    {
        return Execute(scripts, html, url: null);
    }

    /// <inheritdoc />
    public string? Execute(IReadOnlyList<string> scripts, string html, string? url)
    {
        return Execute(scripts, Array.Empty<string>(), html, url);
    }

    /// <inheritdoc />
    public string? Execute(IReadOnlyList<string> scripts, IReadOnlyList<string> deferredScripts, string html, string? url)
        => Execute(scripts, deferredScripts, html, url, moduleRoots: null);

    /// <summary>
    /// As <see cref="Execute(IReadOnlyList{string}, IReadOnlyList{string}, string, string?)"/>, with the
    /// document's authorised ES-module roots, which run after the <paramref name="deferredScripts"/> where the
    /// engine runs modules, and are left unrun where it does not.
    /// </summary>
    public string? Execute(IReadOnlyList<string> scripts, IReadOnlyList<string> deferredScripts, string html, string? url, IReadOnlyList<ModuleRoot>? moduleRoots)
        => ExecuteCore(scripts, deferredScripts, html, url, moduleRoots, static bridge => bridge.SerializeToHtml());

    /// <summary>
    /// Executes scripts against the canonical DOM and returns that same
    /// document for direct renderer consumption, avoiding serialization and
    /// reparsing between script execution and layout.
    /// </summary>
    public Broiler.Dom.DomDocument? ExecuteToDocument(
        IReadOnlyList<string> scripts,
        IReadOnlyList<string> deferredScripts,
        string html,
        string? url)
        => ExecuteToDocument(scripts, deferredScripts, html, url, moduleRoots: null);

    /// <summary>
    /// As <see cref="ExecuteToDocument(IReadOnlyList{string}, IReadOnlyList{string}, string, string?)"/>,
    /// with the document's authorised ES-module roots for the engine-driven module path.
    /// </summary>
    public Broiler.Dom.DomDocument? ExecuteToDocument(
        IReadOnlyList<string> scripts,
        IReadOnlyList<string> deferredScripts,
        string html,
        string? url,
        IReadOnlyList<ModuleRoot>? moduleRoots)
        => ExecuteCore(scripts, deferredScripts, html, url, moduleRoots, static bridge => bridge.GetRenderDocument());

    private T? ExecuteCore<T>(
        IReadOnlyList<string> scripts,
        IReadOnlyList<string> deferredScripts,
        string html,
        string? url,
        IReadOnlyList<ModuleRoot>? moduleRoots,
        Func<IDomBridgeRuntime, T> createResult)
        where T : class
    {
        var documentTimings = TakeDocumentTimings();
        var roots = moduleRoots ?? [];
        if (scripts.Count == 0 && deferredScripts.Count == 0 && roots.Count == 0)
            return null;

        var previousCsp = Csp;
        Csp = ContentSecurityPolicy.FromHtml(html) ?? previousCsp;

        try
        {
            using var entered = EnterPage();
            using var page = OpenPage(url, roots);
            var bridge = _domBridgeFactory.Create();
            try
            {
                Attach(page, bridge, html, url, documentTimings);

                // Event-loop ordering: run the synchronous script phases (regular → deferred → modules)
                // with only microtask checkpoints between them, then — after the window load event — drain the
                // timer queue to completion. So a timer scheduled by an early script fires after all script
                // execution (in deadline order), not eagerly between scripts, matching the HTML task model.
                RunPageScripts(page, bridge, scripts, deferredScripts, url, roots,
                    _ => MicroTasks.Drain(), DrainAsyncWork, $"{GetType().Name}.Execute");
                return createResult(bridge);
            }
            finally
            {
                // This path owns the bridge — unlike ExecuteInteractive, which hands it to the
                // returned InteractiveSession — so the per-document session (layout view and its
                // container, timers, listeners, observers) is released here instead of leaking one
                // per executed page. `createResult` has already run, and it yields either
                // serialized HTML or an isolated render projection; neither reads bridge state
                // afterwards. Runs before the enclosing `using` releases the borrowed realm.
                // The cast is because IDomBridgeRuntime is not IDisposable (see DomBridge.Lifetime).
                (bridge as IDisposable)?.Dispose();
            }
        }
        finally
        {
            Csp = previousCsp;
        }
    }

    private void Attach(
        PageRealm page, IDomBridgeRuntime bridge, string html, string? url,
        (DocumentFetchTiming? Fetch, IReadOnlyList<ResourceTimingRecord> Resources) documentTimings)
    {
        bridge.Csp = Csp;
        bridge.TaskCheckpointCallback = () => MicroTasks.Drain();
        page.Drive(bridge);
        UseDocumentFetchTiming(bridge, documentTimings.Fetch);

        if (!string.IsNullOrEmpty(url))
            bridge.Attach(page.Realm, html, url);
        else
            bridge.Attach(page.Realm, html);
        AddDocumentResourceTimings(bridge, documentTimings.Resources);
    }

    /// <summary>
    /// The single script-execution pipeline shared by the render/typed path (<see cref="ExecuteCore{T}"/>)
    /// and the interactive path (<see cref="ExecuteInteractive(IReadOnlyList{string}, IReadOnlyList{string}, string, string?, IReadOnlyList{ModuleRoot})"/>).
    /// On an already-attached <paramref name="bridge"/>/<paramref name="page"/> it runs, in document order:
    /// the regular <paramref name="scripts"/> (tracking each one's <c>&lt;script&gt;</c> DOM element index for
    /// <c>document.write</c> and applying the <see cref="Profiler"/> when set), the
    /// <paramref name="deferredScripts"/> (end-of-parse for <c>defer</c>), and the authorised
    /// module <paramref name="roots"/> (only when the engine runs modules),
    /// then fires the window <c>load</c> event (critical for <c>&lt;body onload&gt;</c> harnesses like Acid3).
    /// Async work is settled in two phases of the event-loop ordering: <paramref name="interScriptDrain"/> runs
    /// after each eval and drains only microtasks (a microtask checkpoint), so timers are <em>not</em> fired
    /// eagerly between synchronous scripts; <paramref name="finalDrain"/> runs once after the load event. The
    /// render path passes a full timer-draining <c>finalDrain</c> (so timers fire, in deadline order, after all
    /// script execution), while the interactive path drains only microtasks in both and leaves timers for the
    /// session to step. Per-script failures are caught and logged under
    /// <paramref name="logSource"/>; they do not abort the remaining scripts.
    /// </summary>
    private void RunPageScripts(
        PageRealm page,
        IDomBridgeRuntime bridge,
        IReadOnlyList<string> scripts,
        IReadOnlyList<string> deferredScripts,
        string? url,
        IReadOnlyList<ModuleRoot> roots,
        Action<IDomBridgeRuntime> interScriptDrain,
        Action<IDomBridgeRuntime> finalDrain,
        string logSource)
    {
        // Track the corresponding <script> DOM element index so that document.currentScript names
        // the running script and document.write() inserts at its position. Only the elements each
        // bucket actually runs are counted: pairing the buckets against every <script> in the tree
        // attributed the n-th executed script to the n-th element, which on any document carrying a
        // data block before a script — a JSON-LD block, an import map — is a different element
        // (ScriptElementMap).
        var initialElements = bridge.Elements;
        var classicIndices = ScriptElementMap.Classic(initialElements);
        var classicElements = new List<Broiler.Dom.DomElement>(classicIndices.Count);
        for (var ci = 0; ci < classicIndices.Count; ci++)
            classicElements.Add(initialElements[classicIndices[ci]]);

        var deferredIndices = ScriptElementMap.Deferred(initialElements);
        var deferredElements = new List<Broiler.Dom.DomElement>(deferredIndices.Count);
        for (var di = 0; di < deferredIndices.Count; di++)
            deferredElements.Add(initialElements[deferredIndices[di]]);

        // Each script, with the checkpoint after it, is one of the page's tasks, and so is the load
        // event (StartTask).
        for (var i = 0; i < scripts.Count && !page.HasEnded; i++)
        {
            bridge.CurrentScriptIndex = i < classicElements.Count ? FindScriptIndex(bridge.Elements, classicElements[i]) : -1;
            var label = ScriptLabel.Inline(i);
            StartTask(bridge);
            try
            {
                var source = PrepareSource(scripts[i]);
                RunMeasured(label, () => page.RunScript(source, label));
                interScriptDrain(bridge);
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, logSource, $"Script {label} failed: {ex.Message}", ex);
            }
            finally
            {
                EndTask(bridge);
            }
        }
        bridge.CurrentScriptIndex = -1;

        // Execute deferred scripts after all regular scripts (end-of-parsing for <script defer>).
        for (var i = 0; i < deferredScripts.Count && !page.HasEnded; i++)
        {
            // A deferred script is as much the running script as a non-deferred one, so it names
            // document.currentScript and takes document.write at its own position.
            bridge.CurrentScriptIndex = i < deferredElements.Count ? FindScriptIndex(bridge.Elements, deferredElements[i]) : -1;
            var label = ScriptLabel.Deferred(i);
            StartTask(bridge);
            try
            {
                var source = PrepareSource(deferredScripts[i]);
                RunMeasured(label, () => page.RunScript(source, label));
                interScriptDrain(bridge);
            }
            catch (Exception ex)
            {
                RenderLogger.LogError(LogCategory.JavaScript, logSource, $"Script {label} failed: {ex.Message}", ex);
            }
            finally
            {
                EndTask(bridge);
            }
        }

        bridge.CurrentScriptIndex = -1;

        // ES modules are deferred, so the authorised roots run after the classic deferred scripts. Each
        // runs in the realm the DOM is attached to, and the engine loads what it imports itself, through
        // the page's policy and network (IPageModules).
        if (page.Engine.Modules is not null)
        {
            foreach (var root in roots)
            {
                if (page.HasEnded)
                    break;

                StartTask(bridge);
                try
                {
                    RunMeasured(ScriptLabel.Module(root.Key), () => page.RunModule(root, url));
                    interScriptDrain(bridge);
                }
                catch (Exception ex)
                {
                    RenderLogger.LogError(LogCategory.JavaScript, logSource, $"Module root {root.Key} failed: {ex.Message}", ex);
                }
                finally
                {
                    EndTask(bridge);
                }
            }
        }

        page.Do(() =>
        {
            StartTask(bridge);
            try
            {
                bridge.FireWindowLoadEvent();
            }
            finally
            {
                EndTask(bridge);
            }

            finalDrain(bridge);
            return true;
        }, false);
    }

    /// <summary>
    /// Begins one of the page's tasks, which the bridge times to report the long ones
    /// (<see cref="Dom.Runtime.ITaskMonitor"/>); <see cref="EndTask"/> ends it.
    /// </summary>
    internal static void StartTask(IDomBridgeRuntime bridge) => (bridge as Dom.Runtime.ITaskMonitor)?.TaskStarted();

    /// <summary>Ends the task <see cref="StartTask"/> began.</summary>
    internal static void EndTask(IDomBridgeRuntime bridge) => (bridge as Dom.Runtime.ITaskMonitor)?.TaskEnded();

    /// <summary>
    /// Runs <paramref name="work"/> (a single script/module evaluation), timing it through
    /// <see cref="Profiler"/> when a hook is attached and running it directly otherwise. Every script the
    /// engine executes — inline (<c>inline-{i}</c>), deferred (<c>deferred-{i}</c>) and module
    /// roots (<c>module-{key}</c>) — funnels through here so the profiling hook, when set, sees a complete
    /// and consistent timeline rather than the inline scripts alone.
    /// </summary>
    internal void RunMeasured(string label, Action work)
    {
        // The same funnel serves JsEntryTrace, for the same reason it serves the profiling hook: it
        // is where every script evaluation the engine performs can be bracketed once. The two are
        // independent — the profiler is attached by a host, the trace is switched on by an
        // environment variable — and a run may have either, both or neither.
        using var turn = JsEntryTrace.Enter(JsEntryKind.Script, label);

        if (Profiler != null)
            Profiler.Measure(label, work);
        else
            work();
    }

    /// <inheritdoc />
    public InteractiveSession? ExecuteInteractive(IReadOnlyList<string> scripts, IReadOnlyList<string> deferredScripts, string html, string? url)
        => ExecuteInteractive(scripts, deferredScripts, html, url, moduleRoots: null);

    /// <summary>
    /// As <see cref="ExecuteInteractive(IReadOnlyList{string}, IReadOnlyList{string}, string, string?)"/>,
    /// with the document's authorised ES-module roots, which are run where the engine runs modules and left unrun
    /// otherwise. Modules are deferred, so they run eagerly here after the deferred scripts.
    /// </summary>
    public InteractiveSession? ExecuteInteractive(IReadOnlyList<string> scripts, IReadOnlyList<string> deferredScripts, string html, string? url, IReadOnlyList<ModuleRoot>? moduleRoots)
    {
        var documentTimings = TakeDocumentTimings();
        var roots = moduleRoots ?? [];
        if (scripts.Count == 0 && deferredScripts.Count == 0 && roots.Count == 0)
            return null;

        var previousCsp = Csp;
        Csp = ContentSecurityPolicy.FromHtml(html) ?? previousCsp;

        // Ownership of the realm + bridge transfers to the returned InteractiveSession, which
        // disposes both. If setup throws before the session is built, the catch disposes them so a
        // failed ExecuteInteractive never leaks a realm or an event loop. The CSP is restored
        // in the finally on every path.
        PageRealm? page = null;
        IDomBridgeRuntime? bridge = null;
        try
        {
            // Scoped to setup: a later session Step() runs on the caller's thread, which enters nothing.
            using var entered = EnterPage();
            page = OpenPage(url, roots);
            bridge = _domBridgeFactory.Create();
            Attach(page, bridge, html, url, documentTimings);

            // Same pipeline as the render path, but the interactive session drains only microtasks at every
            // point (inter-script and final) and leaves pending timers for the caller to step through one
            // batch at a time.
            RunPageScripts(page, bridge, scripts, deferredScripts, url, roots,
                _ => MicroTasks.Drain(), _ => MicroTasks.Drain(), $"{GetType().Name}.ExecuteInteractive");

            return new InteractiveSession(page, bridge, MicroTasks);
        }
        catch
        {
            // Failed construction must not leak the private event loop / realm.
            (bridge as IDisposable)?.Dispose();
            page?.Dispose();
            throw;
        }
        finally
        {
            Csp = previousCsp;
        }
    }

    /// <summary>
    /// Takes what the host said of the document about to run (<see cref="DocumentFetchTiming"/>,
    /// <see cref="DocumentResourceTimings"/>), so a later document is never measured by an earlier one's.
    /// </summary>
    private (DocumentFetchTiming? Fetch, IReadOnlyList<ResourceTimingRecord> Resources) TakeDocumentTimings()
    {
        var taken = (DocumentFetchTiming, DocumentResourceTimings);
        DocumentFetchTiming = null;
        DocumentResourceTimings = [];
        return taken;
    }

    /// <summary>The navigation's start as the bridge's time origin, read when it is attached.</summary>
    private static void UseDocumentFetchTiming(IDomBridgeRuntime bridge, DocumentFetchTiming? fetchTiming)
    {
        if (fetchTiming is not null && bridge is DomBridge domBridge)
            domBridge.DocumentFetchTiming = fetchTiming;
    }

    /// <summary>The host's fetches for the attached document, as its Resource Timing entries.</summary>
    private static void AddDocumentResourceTimings(IDomBridgeRuntime bridge, IReadOnlyList<ResourceTimingRecord> records)
    {
        if (records.Count > 0 && bridge is DomBridge domBridge)
            domBridge.AddDocumentResourceTimings(records);
    }

    /// <summary>
    /// Drain queued microtasks and timer tasks until the bridge-backed execution
    /// environment settles, matching the checkpointing used by the WPT harness.
    /// </summary>
    private void DrainAsyncWork(IDomBridgeRuntime bridge)
    {
        var status = AsyncDrainOperations.DrainUntilSettled(
            MicroTasks,
            bridge,
            callerName: $"{GetType().Name}.DrainAsyncWork");

        AsyncDrainLimitExhausted = status == AsyncDrainStatus.Exhausted;
    }

    /// <summary>
    /// Optionally prepend <c>"use strict";</c> to the script source.
    /// </summary>
    internal string PrepareSource(string script) => StrictModeEnabled ? "\"use strict\";\n" + script : script;

    private static int FindScriptIndex(IReadOnlyList<Broiler.Dom.DomElement> elements, Broiler.Dom.DomElement target)
    {
        for (var i = 0; i < elements.Count; i++)
        {
            if (ReferenceEquals(elements[i], target))
                return i;
        }
        return -1;
    }
}
