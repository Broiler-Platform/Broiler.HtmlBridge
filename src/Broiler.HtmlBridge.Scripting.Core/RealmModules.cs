using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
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
/// map. A frame document therefore has a mark, which is in the keys of its modules and in the labels of its classic scripts.
/// By it a module, or an <c>import()</c>, is known for that document's, and is fetched with its cookies and under its policy
/// (<see cref="ModuleClient"/>). The page's own have none.
/// </para>
/// <para>
/// <b>Sources are read while the page waits</b>, as its classic scripts are. What the map does with one is a task
/// (<see cref="IJsModuleHost.QueueRealmTask"/>), and those run at the page's microtask checkpoints (<see cref="RunTask"/>).
/// </para>
/// </remarks>
internal sealed class RealmModules : IPageModules, IJsModuleHost
{
    private const string MarkSign = " in frame ";

    private readonly ModuleSourceReader _sources;
    private readonly Func<DomBridge?> _bridge;
    private readonly IJsModuleMap _map;
    private readonly ConcurrentQueue<Action> _tasks = new();

    // By key: every module somebody has asked for.
    private readonly Dictionary<string, Module> _modules = new(StringComparer.Ordinal);

    // A frame document's mark. The label of a script outlives its document, and does not keep it.
    private readonly ConditionalWeakTable<DomDocument, string> _marks = [];
    private readonly Dictionary<string, WeakReference<DomDocument>> _marked = new(StringComparer.Ordinal);

    // The frame roots whose evaluation somebody waits for.
    private readonly List<(IJsModule Module, TaskCompletionSource Done)> _running = [];

    /// <param name="bridge">Answers the page's bridge, once it has one.</param>
    public RealmModules(IJsModules realm, ContentSecurityPolicy? policy, string? pageUrl, Func<DomBridge?> bridge)
    {
        _sources = new ModuleSourceReader(policy, pageUrl);
        _bridge = bridge;
        _map = realm.OpenModuleMap(this, new JsModuleOptions());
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
    public string LabelScript(string label, DomDocument document) => label + MarkSign + MarkOf(document);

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
        var window = _bridge()?.ActiveWindowJobs;
        var done = new TaskCompletionSource();
        _map.LoadAsync(root.Key, JsModuleReferrer.Host(null)).AsTask().ContinueWith(
            loading => _tasks.Enqueue(() =>
            {
                if (!loading.IsCompletedSuccessfully)
                    done.TrySetException(loading.Exception?.InnerException ?? new OperationCanceledException());
                else if (window is null)
                    Evaluate(loading.Result, done);
                else
                    window.RunNow(() => Evaluate(loading.Result, done));
            }),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return done.Task;
    }

    /// <summary>
    /// Runs a root of the page's own, and throws what it threw. One that waits for a timer or an event, in a top-level
    /// <c>await</c>, goes on when that comes, and nothing waits for it.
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
            throw new InvalidOperationException(ErrorOf(module));
    }

    /// <summary>Whether <see cref="RunTask"/> has anything to do.</summary>
    public bool HasTasks => !_tasks.IsEmpty;

    /// <summary>
    /// Runs the next of the map's tasks, and answers <see langword="false"/> when there is none. No script of the page may be
    /// running.
    /// </summary>
    public bool RunTask()
    {
        for (var i = _running.Count - 1; i >= 0; i--)
        {
            var (module, done) = _running[i];
            if (module.Status is not (JsModuleStatus.Evaluated or JsModuleStatus.Errored))
                continue;

            _running.RemoveAt(i);
            if (module.Status is JsModuleStatus.Errored)
                done.TrySetException(new InvalidOperationException(ErrorOf(module)));
            else
                done.TrySetResult();
        }

        if (!_tasks.TryDequeue(out var task))
            return false;

        task();
        return true;
    }

    private void Evaluate(IJsModule module, TaskCompletionSource done)
    {
        module.Evaluate();
        _running.Add((module, done));
    }

    private string ErrorOf(IJsModule module) =>
        module.EvaluationError is { IsObject: true } error && _bridge()?.Realm is { } realm
            ? realm.ToJsString(error)
            : module.EvaluationError.ToString();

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
            return JsModuleResolution.Failed(JsModuleFailure.Refused, "the document whose script calls import() is not shown any more");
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
        if (_bridge() is not { } bridge)
            return false;

        // The last sign is the host's. What comes before may be a page's text.
        var sign = label?.LastIndexOf(MarkSign, StringComparison.Ordinal) ?? -1;
        if (sign < 0)
        {
            baseUrl = bridge.PageBaseUrl;
            return true;
        }

        mark = label![(sign + MarkSign.Length)..];
        if (!_marked.TryGetValue(mark, out var held) || !held.TryGetTarget(out var document) ||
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
