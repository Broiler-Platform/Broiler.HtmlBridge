using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;

using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>
/// The ES modules of a page in a realm with JSEAL's module contract (<see cref="IJsModules"/>): the host's side of it, which
/// says what a specifier names, reads the source, and runs the roots.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every document has modules of its own</b>, as in HTML, though a page and its frames share one realm and so one module
/// map. A frame document therefore has a mark, which is in the keys of its modules. By it a module is known for that
/// document's, and is fetched with its cookies and under its policy (<see cref="ModuleClient"/>). The page's own have none.
/// </para>
/// <para>
/// <b>Whose an <c>import()</c> is, the label of its script says</b>, and the host has put the document at the end of that
/// (<see cref="LabelScript"/>). The realm resolves a specifier once for a label, so nothing else can make a difference here,
/// as the window that is current would. A label without a document is that of the bridge's own script, and is refused: the
/// bridge calls functions that pages give it, and one of them may be <c>eval</c>.
/// </para>
/// <para>
/// <b>Sources are read while the page waits</b>, as its classic scripts are. What the map does with one is a task
/// (<see cref="IJsModuleHost.QueueRealmTask"/>), and those run at the page's microtask checkpoints (<see cref="RunTask"/>).
/// </para>
/// </remarks>
internal sealed class RealmModules : IPageModules, IJsModuleHost
{
    private const string InPage = " in page";
    private const string InFrame = " in frame ";

    private readonly IJsRealm _realm;
    private readonly ModuleSourceReader _sources;
    private readonly Func<DomBridge?> _bridge;
    private readonly IJsModuleMap _map;
    private readonly ConcurrentQueue<Action> _tasks = new();

    // By key: every module somebody has asked for.
    private readonly Dictionary<string, Module> _modules = new(StringComparer.Ordinal);

    // A frame document's mark. The label of a script outlives its document, and does not keep it.
    private readonly ConditionalWeakTable<DomDocument, string> _marks = [];
    private readonly Dictionary<string, WeakReference<DomDocument>> _marked = new(StringComparer.Ordinal);

    // The frame roots that are loading, in the order they were started, and the roots that run and somebody waits for.
    // Whether one is there is asked where the page's tasks run: the map completes what it answers on any thread, and later.
    private readonly List<(Task<IJsModule> Loading, WindowJobPump? Window, TaskCompletionSource Done)> _loading = [];
    private readonly List<(IJsModule Module, WindowJobPump? Window, TaskCompletionSource Done)> _running = [];

    // By label: a function of a script with that label, which calls RunCallback's callback.
    private readonly Dictionary<string, JsValue> _callers = new(StringComparer.Ordinal);
    private Action? _callback;

    /// <param name="modules">The module contract of <paramref name="realm"/>.</param>
    /// <param name="bridge">Answers the page's bridge, once it has one.</param>
    public RealmModules(IJsRealm realm, IJsModules modules, ContentSecurityPolicy? policy, string? pageUrl, Func<DomBridge?> bridge)
    {
        _realm = realm;
        _sources = new ModuleSourceReader(policy, pageUrl);
        _bridge = bridge;
        _map = modules.OpenModuleMap(this, new JsModuleOptions());
    }

    /// <summary>A module: where it is from, and for whom.</summary>
    /// <param name="Url">What its <c>import.meta.url</c> says, and what it is fetched from.</param>
    /// <param name="BaseUrl">What the specifiers in it resolve against.</param>
    /// <param name="Mark">The mark of the frame document it is for, or <see langword="null"/> for the page's.</param>
    /// <param name="Client">That document, or <see langword="null"/> for the page's.</param>
    /// <param name="CrossOrigin">The <c>crossorigin</c> of the root it was imported under.</param>
    private sealed record Module(string Url, string BaseUrl, string? Mark, ModuleClient? Client, string? CrossOrigin)
    {
        /// <summary>A root's own text, until it is loaded: it came with its document, whose policy has let it through.</summary>
        public string? Source { get; set; }
    }

    // ---- the page's side

    /// <inheritdoc />
    public void BindDocument(ScriptFetchContext? fetch) => _sources.BindDocument(fetch);

    /// <inheritdoc />
    /// <remarks>Nothing to do: the realm says whose script calls, by its label.</remarks>
    public void AttributeScriptImports(IJsRealm realm, Func<ModuleClient?> current)
    {
    }

    /// <inheritdoc />
    /// <remarks>A label may say anything before its end, which is the host's.</remarks>
    public string LabelScript(string label, DomDocument? document) =>
        document is null ? label + InPage : label + InFrame + MarkOf(document);

    /// <inheritdoc />
    /// <remarks>The realm takes code for that of the nearest script on its stack, so this puts one there.</remarks>
    public void RunCallback(string label, Action callback)
    {
        if (!_callers.TryGetValue(label, out var caller))
        {
            var factory = _realm.EvaluateHostScript("(function (run) { 'use strict'; return function () { run(); }; })", label);
            var run = _realm.NewMethod("run", RunNext, 0);
            _callers[label] = caller = _realm.Invoke(factory, JsValue.Undefined, [run]);
        }

        // What the callback throws is the bridge's to handle, and is not to become an error of the page's on its way.
        ExceptionDispatchInfo? error = null;
        _callback = () =>
        {
            try
            {
                callback();
            }
            catch (Exception ex)
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        };
        _realm.Invoke(caller, JsValue.Undefined);
        error?.Throw();
    }

    private JsValue RunNext(in JsCall call)
    {
        var callback = _callback;
        _callback = null;
        callback?.Invoke();
        return JsValue.Undefined;
    }

    /// <inheritdoc />
    public IReadOnlyList<ModuleRoot> RegisterDocumentRoots(
        DomDocument document, IReadOnlyList<ModuleRoot> roots, ModuleClient client, string? fallbackBaseUrl)
    {
        var mark = MarkOf(document);
        return [.. roots.Select(root => root with { Key = Register(root, fallbackBaseUrl, mark, client) })];
    }

    /// <inheritdoc />
    public Task StartDocumentRoot(ModuleRoot root)
    {
        // The module runs as the window that starts it, and not at all once that has gone.
        var done = new TaskCompletionSource();
        _loading.Add((_map.LoadAsync(root.Key, JsModuleReferrer.Host(null)).AsTask(), _bridge()?.ActiveWindowJobs, done));
        return done.Task;
    }

    /// <summary>
    /// Runs a root of the page's own, and throws what it threw. One that waits for a timer or an event, in a top-level
    /// <c>await</c>, goes on when that comes, and nothing waits for it. What it throws then is logged.
    /// </summary>
    /// <param name="checkpoint">Runs the page's microtasks, the tasks here included.</param>
    public void RunPageRoot(ModuleRoot root, string? pageUrl, Action checkpoint)
    {
        var loading = _map.LoadAsync(Register(root, pageUrl, mark: null, client: null), JsModuleReferrer.Host(null)).AsTask();
        checkpoint();

        var module = loading.IsCompleted
            ? loading.GetAwaiter().GetResult()
            : throw new InvalidOperationException("its sources have been read, and it was not linked");
        module.Evaluate();
        checkpoint();

        if (module.Status is JsModuleStatus.Errored)
            throw new InvalidOperationException(ErrorOf(module, window: null));
        if (module.Status is JsModuleStatus.Evaluated)
            return;

        var done = new TaskCompletionSource();
        _running.Add((module, null, done));
        LogLateFailure(done.Task, root.Key);
    }

    private static void LogLateFailure(Task run, string key) =>
        run.ContinueWith(
            failed => RenderLogger.LogError(LogCategory.JavaScript, "RealmModules.RunPageRoot",
                $"Module root {key} failed: {failed.Exception!.GetBaseException().Message}", failed.Exception),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    /// <summary>Whether <see cref="RunTask"/> has anything to do.</summary>
    public bool HasTasks => !_tasks.IsEmpty || NextLoaded() >= 0;

    /// <summary>
    /// Runs the next of the map's tasks, and answers <see langword="false"/> when there is none. No script of the page may be
    /// running.
    /// </summary>
    public bool RunTask()
    {
        for (var i = _running.Count - 1; i >= 0; i--)
        {
            var (module, window, done) = _running[i];
            if (module.Status is not (JsModuleStatus.Evaluated or JsModuleStatus.Errored))
                continue;

            _running.RemoveAt(i);
            if (module.Status is JsModuleStatus.Errored)
                done.TrySetException(new InvalidOperationException(ErrorOf(module, window)));
            else
                done.TrySetResult();
        }

        if (_tasks.TryDequeue(out var task))
        {
            task();
            return true;
        }

        if (NextLoaded() is var next && next < 0)
            return false;

        var (loading, owner, started) = _loading[next];
        _loading.RemoveAt(next);
        if (!loading.IsCompletedSuccessfully)
            started.TrySetException(loading.Exception?.InnerException ?? new OperationCanceledException());
        else
            RunIn(owner, () => Evaluate(loading.Result, owner, started));

        return true;
    }

    // As the window's whose jobs they are, and not at all once its document has gone.
    private static void RunIn(WindowJobPump? window, Action action)
    {
        if (window is null)
            action();
        else
            window.RunNow(action);
    }

    // The next frame root to run, or -1. A document's run in the order they are in it, so one that is there waits for those before it.
    private int NextLoaded() => _loading.FindIndex(root =>
        root.Loading.IsCompleted && _loading.Find(first => ReferenceEquals(first.Window, root.Window)).Loading == root.Loading);

    private void Evaluate(IJsModule module, WindowJobPump? window, TaskCompletionSource done)
    {
        module.Evaluate();
        _running.Add((module, window, done));
    }

    // An object has its text from a function that may be the page's, or the frame's: then as the frame, like the module itself.
    private string ErrorOf(IJsModule module, WindowJobPump? window)
    {
        var text = "the module threw";
        RunIn(window, () =>
        {
            try
            {
                text = _realm.ToJsString(module.EvaluationError);
            }
            catch (JsEngineException ex) when (!ex.RealmEnded)
            {
                // That function threw as well.
            }
        });
        return text;
    }

    private string Register(ModuleRoot root, string? fallbackBaseUrl, string? mark, ModuleClient? client)
    {
        // An inline root's key is its place in its document, and its base the document's. It presents itself as the document.
        var baseUrl = string.IsNullOrEmpty(root.BaseUrl) ? fallbackBaseUrl ?? string.Empty : root.BaseUrl;
        var isInline = !string.Equals(root.Key, root.BaseUrl, StringComparison.Ordinal) && !string.IsNullOrEmpty(root.BaseUrl);
        var key = KeyOf(mark, root.Key);
        _modules.TryAdd(key, new Module(isInline ? baseUrl : root.Key, baseUrl, mark, client, root.CrossOrigin) { Source = root.Source ?? string.Empty });
        return key;
    }

    // A space is in no URL.
    private static string KeyOf(string? mark, string url) => mark is null ? url : $"{mark} {url}";

    private string MarkOf(DomDocument document) => _marks.GetValue(document, marked =>
    {
        var mark = (_marked.Count + 1).ToString(CultureInfo.InvariantCulture);
        _marked[mark] = new WeakReference<DomDocument>(marked);
        return mark;
    });

    // ---- the realm's side: it calls these while a script or the map is at work, so neither may call it back

    JsModuleResolution IJsModuleHost.Resolve(in JsModuleRequest request)
    {
        // A root, by the key it was registered under.
        if (request.Kind is JsModuleRequestKind.HostRoot)
            return JsModuleResolution.Resolved(new JsModuleKey(request.Specifier));

        string baseUrl;
        string? mark = null, crossOrigin = null;
        ModuleClient? client = null;
        if (request.Referrer.Key is { } importer)
        {
            // What a module imports is for its document, and fetched as its root is (HTML's descendant module scripts).
            var module = _modules[importer.Value];
            (baseUrl, mark, client, crossOrigin) = (module.BaseUrl, module.Mark, module.Client, module.CrossOrigin);
        }
        else if (!TryGetDocumentOf(request.Referrer.Label, out mark, out client, out baseUrl))
        {
            return JsModuleResolution.Failed(JsModuleFailure.Refused, "import() is not called by a script of a document that is shown");
        }

        if (ModuleSourceReader.Resolve(request.Specifier, baseUrl) is not { } url)
            return JsModuleResolution.Failed(JsModuleFailure.UnsupportedSpecifier, $"module specifier does not resolve: {request.Specifier}");

        var key = KeyOf(mark, url);
        _modules.TryAdd(key, new Module(url, url, mark, client, crossOrigin));
        return JsModuleResolution.Resolved(new JsModuleKey(key));
    }

    ValueTask<JsModuleSource> IJsModuleHost.LoadAsync(JsModuleKey key, CancellationToken cancellationToken)
    {
        var module = _modules[key.Value];
        try
        {
            var text = module.Source ?? _sources.Read(module.Url, module.Client, module.CrossOrigin);
            module.Source = null;
            return new ValueTask<JsModuleSource>(new JsModuleSource(WithMeta(text, module.Url), module.Url));
        }
        catch (FileNotFoundException missing)
        {
            return new ValueTask<JsModuleSource>(JsModuleSource.Failed(JsModuleFailure.NotFound, missing.Message));
        }
        catch (Exception refused)
        {
            return new ValueTask<JsModuleSource>(JsModuleSource.Failed(JsModuleFailure.Refused, refused.Message));
        }
    }

    void IJsModuleHost.QueueRealmTask(Action task) => _tasks.Enqueue(task);

    /// <summary>The document whose classic script has <paramref name="label"/>.</summary>
    private bool TryGetDocumentOf(string? label, out string? mark, out ModuleClient? client, out string baseUrl)
    {
        mark = null;
        client = null;
        baseUrl = string.Empty;
        if (label is null || _bridge() is not { } bridge)
            return false;

        if (label.EndsWith(InPage, StringComparison.Ordinal))
        {
            baseUrl = bridge.PageBaseUrl;
            return true;
        }

        var at = label.LastIndexOf(InFrame, StringComparison.Ordinal);
        if (at < 0 ||
            !_marked.TryGetValue(mark = label[(at + InFrame.Length)..], out var held) || !held.TryGetTarget(out var document) ||
            !bridge.TryGetModuleClient(document, out client) || client is null)
        {
            return false;
        }

        baseUrl = client.BaseUrl;
        return true;
    }

    /// <summary>
    /// <paramref name="text"/> with the module's address in its <c>import.meta</c>. The realm makes that object and puts
    /// nothing into it, and the address is the host's to give (HTML, HostGetImportMetaProperties).
    /// </summary>
    /// <remarks>It is done as the module begins to run, in its first line, so that no line of it moves.</remarks>
    private static string WithMeta(string text, string url)
    {
        if (!text.Contains("meta", StringComparison.Ordinal))
            return text;

        // A hashbang comment is one only where the text begins.
        var at = text.StartsWith("#!", StringComparison.Ordinal) ? text.AsSpan().IndexOfAny("\n\r\u2028\u2029") + 1 : 0;
        return at == 0 && text.StartsWith("#!", StringComparison.Ordinal)
            ? text
            : $"{text.AsSpan(0, at)}import.meta.url=\"{JsonEncodedText.Encode(url)}\";{text.AsSpan(at)}";
    }
}
