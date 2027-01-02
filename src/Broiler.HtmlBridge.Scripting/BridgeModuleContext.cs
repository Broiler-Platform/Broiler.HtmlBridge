using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.JavaScript.Modules;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Scripting;

/// <summary>
/// A <see cref="JSModuleContext"/> whose module resolution/fetch seams (patch 0008) are wired to the
/// browser host: import specifiers resolve as URLs against the importing module's URL (not filesystem
/// paths), and module sources are read through the bridge's <see cref="ScriptExtractionService"/> fetch
/// (<c>file://</c>/<c>http(s)</c>/<c>data:</c>) under the page's content-security policy. Attaching a
/// <c>DomBridge</c> to this context installs the DOM globals on the same realm the modules execute in, so
/// a module can touch <c>document</c>/<c>window</c> exactly like a classic script.
///
/// This is the engine-driven module path. It is used only when the underlying engine actually binds static
/// imports (see <see cref="EngineModuleSupport"/>); otherwise a page's modules are left unrun. It is the sole
/// module path.
/// </summary>
/// <remarks>
/// <b>It is an engine type, and so it lives on this side.</b> The module graph's resolve and fetch hooks are
/// <see langword="protected"/> overrides of the engine's own context, which is what makes the coupling the base class
/// rather than a call. The bridge sees it as <see cref="IPageModules"/>. JSEAL has a module contract now
/// (<c>IJsModules</c>), which Broiler.VM's realms implement and <c>Broiler.HtmlBridge.Scripting.Core</c> hosts; its
/// Broiler.JS provider does not yet, and never will for a context it has adopted.
/// </remarks>
internal sealed class BridgeModuleContext : JSModuleContext, IPageModules
{
    private readonly ModuleSourceReader _sources;

    // What each root key presents as (import.meta.url), where that is not the key itself: the page's
    // roots from the constructor, and the roots of every frame document registered since.
    private readonly ConcurrentDictionary<string, string> _rootUrls = new(StringComparer.Ordinal);

    // Numbers the frame documents whose roots are registered, for keys and bases of their own.
    private int _documentSerial;

    // A root's text, by its key -- a frame root's is unique to its document -- until the loader reads it
    // (ReadModuleSourceAsync): it was fetched, and authorised against its document's policy, when the
    // document's scripts were extracted.
    private readonly ConcurrentDictionary<string, string> _rootSources = new(StringComparer.Ordinal);

    // The base a root's own imports resolve against, by its key (GetModuleDirectory): the root's
    // document URL -- or its own URL, for an external root -- and for a frame's, the document's fragment.
    private readonly ConcurrentDictionary<string, string> _rootBases = new(StringComparer.Ordinal);

    // Who asked for each module: keyed by module key, and by a root's base URL (the directory its
    // imports resolve from), valued with the requesting document and the root's crossorigin setting.
    // A module inherits its importer's entry the first time it is resolved, which is HTML's
    // "descendant module scripts use the root's fetch options". The resolver hooks run on the module
    // loader's pool thread, hence concurrent.
    private readonly ConcurrentDictionary<string, ModuleRequester> _requesters = new(StringComparer.Ordinal);

    // The classic script import() running on this thread, while its specifier is being resolved; see
    // ImportForClassicScript. Per thread because the resolver hooks of module graphs already loading
    // run on the loader's pool threads at the same time, and must not see it.
    [ThreadStatic]
    private static ClassicImport? _classicImport;

    // The module this context is compiling on this thread; see CompileModuleAsync.
    [ThreadStatic]
    private static JSModule? _compiling;

    /// <summary>
    /// The document a module is fetched for (null: the attached top document, with the page's policy)
    /// and its root's <c>crossorigin</c>.
    /// </summary>
    private readonly record struct ModuleRequester(ModuleClient? Client, string? CrossOrigin);

    /// <summary>A classic script's <c>import()</c> in progress on this thread, for this context.</summary>
    private sealed class ClassicImport(BridgeModuleContext owner, ModuleClient client)
    {
        public BridgeModuleContext Owner { get; } = owner;

        public ModuleClient Client { get; } = client;

        /// <summary>Set once the call's own specifier has been resolved; nested resolutions are the module's.</summary>
        public bool Resolved { get; set; }
    }

    /// <param name="csp">The page's policy, which every module the page loads is checked against.</param>
    /// <param name="pageUrl">The page's URL.</param>
    /// <param name="roots">The page's module roots.</param>
    /// <param name="jobs">
    /// Where a promise reaction goes that is queued while no script runs, such as one a timer's callback
    /// queues: for a page, its microtask queue (<see cref="MicroTaskSynchronizationContext"/>), which is
    /// what a page without modules runs on. The default hands it to the thread pool, which runs it beside
    /// the thread that drives the page: a window that settles the page has taken the document by then.
    /// </param>
    public BridgeModuleContext(
        ContentSecurityPolicy? csp = null,
        string? pageUrl = null,
        IReadOnlyList<Broiler.HtmlBridge.Scripting.ModuleRoot>? roots = null,
        SynchronizationContext? jobs = null)
        : base(jobs ?? new SynchronizationContext())
    {
        _sources = new ModuleSourceReader(csp, pageUrl);
        if (RootUrls(roots) is { } urls)
        {
            foreach (var (key, url) in urls)
                _rootUrls[key] = url;
        }
        RegisterRoots(roots, client: null);
    }

    /// <summary>
    /// Gives this context the network of the document a bridge attached to it: modules are then
    /// fetched through <paramref name="fetch"/>'s transport, for its document, cancelled with its
    /// lifetime. <see langword="null"/> keeps the cookie-less fallback client.
    /// </summary>
    public void BindDocument(ScriptFetchContext? fetch) => _sources.BindDocument(fetch);

    /// <summary>
    /// Records module roots about to run for <paramref name="client"/>, so the modules they import
    /// are requested as that document's, with each root's <c>crossorigin</c> setting and under that
    /// document's policy. <see langword="null"/> means the attached top document. The first
    /// registration of a key wins: the module map is shared, so a module two documents import is
    /// fetched once, for whichever asked first.
    /// </summary>
    internal void RegisterRoots(IReadOnlyList<Broiler.HtmlBridge.Scripting.ModuleRoot>? roots, ModuleClient? client)
    {
        if (roots is null)
            return;

        foreach (var root in roots)
            Register(root, client);
    }

    /// <summary>
    /// Records a frame document's module roots (they run on the top document's module context) and
    /// answers them as they must be run (<see cref="StartDocumentRoot"/>): each with a key and a base
    /// URL of this document's own, so that neither the page's roots nor another frame's can already
    /// hold them, and with its text kept for the loader to read.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why the roots are renamed.</b> Who asked for a module is found by the importer's key or
    /// base, and a root's are shared. An inline root's key is its position in its own document
    /// (<c>inline:1</c>) and its base is its document's URL -- which for a <c>srcdoc</c> frame is its
    /// embedder's. The page's own inline root registered that URL first, so a sandboxed
    /// <c>srcdoc</c> frame's imports were requested as the page: with the page's cookies and as
    /// same-origin, where the frame's opaque origin allows neither. An external root's key and base
    /// are its URL, which the page, or another frame, may already have loaded as a module of its own --
    /// and a root started by key (<see cref="StartDocumentRoot"/>) would then be answered with that
    /// already-evaluated module instead of running.
    /// </para>
    /// <para>
    /// The base gets a fragment naming the document. A fragment takes no part in resolving a relative
    /// URL, so the root's imports resolve exactly as before; <c>import.meta.url</c> stays the
    /// document's URL, or the root's own (<see cref="GetModuleUrl"/>).
    /// </para>
    /// </remarks>
    public IReadOnlyList<Broiler.HtmlBridge.Scripting.ModuleRoot> RegisterDocumentRoots(
        DomDocument document,
        IReadOnlyList<Broiler.HtmlBridge.Scripting.ModuleRoot> roots,
        ModuleClient client,
        string? fallbackBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(client);

        var tag = $"broiler-document-{Interlocked.Increment(ref _documentSerial)}";
        var registered = new List<Broiler.HtmlBridge.Scripting.ModuleRoot>(roots.Count);
        foreach (var root in roots)
        {
            var baseUrl = string.IsNullOrEmpty(root.BaseUrl) ? fallbackBaseUrl : root.BaseUrl;
            var own = root with
            {
                Key = $"{root.Key}#{tag}",
                BaseUrl = string.IsNullOrEmpty(baseUrl) ? baseUrl : WithFragment(baseUrl!, tag),
            };

            // What the root presents as: its document's URL for an inline root, its own URL otherwise.
            _rootUrls[own.Key] =
                !string.IsNullOrEmpty(root.BaseUrl) && !string.Equals(root.Key, root.BaseUrl, StringComparison.Ordinal)
                    ? root.BaseUrl!
                    : root.Key;
            if (!string.IsNullOrEmpty(own.BaseUrl))
                _rootBases[own.Key] = own.BaseUrl!;
            _rootSources[own.Key] = root.Source ?? string.Empty;

            Register(own, client);
            registered.Add(own);
        }

        return registered;
    }

    /// <summary>
    /// Starts a frame's module root, registered by <see cref="RegisterDocumentRoots"/>, on the calling
    /// thread: the engine loads its graph, links it and evaluates it as it would an <c>import()</c>, and
    /// every job that takes -- the evaluation itself, each resumption of a top-level <c>await</c>, each
    /// reaction -- is posted to the job queue current on this thread. The task completes when the root
    /// has evaluated, top-level <c>await</c>s included, and faults with what the root threw.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why not <see cref="JSModuleContext.RunScriptAsync"/>.</b> That evaluates the module on a
    /// worker thread under a job pump of its own, so the frame's module ran in whichever window context
    /// was current while the worker held the context, and its continuations came back on that pump,
    /// not through the frame's window. Waiting for it inside the frame's window context bounded only
    /// the first part: a module still running when the wait gave up -- a slow static import, a long
    /// body, a top-level <c>await</c> on a timer, which could not fire while the wait blocked the
    /// thread that fires it -- carried on as the embedding page once the switch was undone. Started
    /// here, from a job of the frame's window (<c>WindowContextManager.TryEnqueueJob</c>), nothing of
    /// the root runs outside that window's jobs, and nothing waits for it.
    /// </para>
    /// <para>
    /// The root's static imports are read synchronously, as a frame's classic scripts are, through
    /// <see cref="ReadModuleSourceAsync"/>. The call holds the context, so the engine records this
    /// context as the current one for every continuation the load schedules.
    /// </para>
    /// </remarks>
    public Task StartDocumentRoot(Broiler.HtmlBridge.Scripting.ModuleRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);

        using (EnterExecution())
            return LoadModuleAsync(root.BaseUrl ?? string.Empty, root.Key);
    }

    /// <summary>
    /// Runs a root of the page's own on the calling thread, and throws what it threw. One that waits for a
    /// timer or an event, in a top-level <c>await</c>, goes on when that comes, and nothing waits for it.
    /// </summary>
    /// <remarks>
    /// <b>Why not <see cref="JSModuleContext.RunScriptAsync"/>.</b> It runs the module on a job pump of its
    /// own, which ends with the run. A promise keeps the pump it was created on for its reactions, so what
    /// the module had waiting by then -- an <c>await</c> of a timer, a <c>then</c> on a promise an event
    /// settles -- was posted to a pump that had ended, and never ran. And a root whose top-level
    /// <c>await</c> waits for a timer kept the run, and with it the page's load, waiting for good: nothing
    /// fires a timer while the thread that does is blocked.
    /// </remarks>
    /// <param name="root">The root, with its text.</param>
    /// <param name="pageUrl">The base of one that carries none.</param>
    /// <param name="checkpoint">Runs the page's microtasks, where the load goes on and the module's jobs are.</param>
    public void RunPageRoot(Broiler.HtmlBridge.Scripting.ModuleRoot root, string? pageUrl, Action checkpoint)
    {
        var baseUrl = root.BaseUrl ?? pageUrl ?? string.Empty;

        // What a classic script's import() resolves against from now on (see Resolve).
        CurrentPath = baseUrl;
        _rootBases[root.Key] = baseUrl;
        _rootSources[root.Key] = root.Source ?? string.Empty;

        Task run;
        try
        {
            using (EnterExecution())
                run = LoadModuleAsync(baseUrl, root.Key);
        }
        finally
        {
            // Read by now, unless a root before it had imported it already.
            _rootSources.TryRemove(root.Key, out _);
        }

        checkpoint();

        if (run.IsCompleted)
            run.GetAwaiter().GetResult();
        else
            LogLateFailure(run, root.Key);
    }

    private static void LogLateFailure(Task run, string key) =>
        run.ContinueWith(
            failed => RenderLogger.LogError(LogCategory.JavaScript, "BridgeModuleContext.RunPageRoot",
                $"Module root {key} failed: {failed.Exception!.GetBaseException().Message}", failed.Exception),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    // A root is a module script, whatever its URL ends in.
    protected override bool IsCommonJsModule(string moduleKey) =>
        !_rootSources.ContainsKey(moduleKey) && base.IsCommonJsModule(moduleKey);

    private void Register(Broiler.HtmlBridge.Scripting.ModuleRoot root, ModuleClient? client)
    {
        var requester = new ModuleRequester(client, root.CrossOrigin);
        _requesters.TryAdd(root.Key, requester);
        if (!string.IsNullOrEmpty(root.BaseUrl))
            _requesters.TryAdd(root.BaseUrl!, requester);
    }

    private static string WithFragment(string url, string fragment) =>
        Uri.TryCreate(url, UriKind.Absolute, out var absolute)
            ? new UriBuilder(absolute) { Fragment = fragment }.Uri.AbsoluteUri
            : $"{url.Split('#', 2)[0]}#{fragment}";

    /// <summary>
    /// What each root key presents as, for <see cref="GetModuleUrl"/>.
    /// </summary>
    /// <remarks>
    /// <c>ModuleRoot.BaseUrl</c> is already the answer for all three kinds a document produces, which
    /// is why this is a lookup rather than a rule: the extractor sets it to the page's URL for an
    /// inline root and to the root's own key for a <c>data:</c> or external one
    /// (<c>Core/Scripting/ScriptExtractionService.cs</c>, the <c>graphKey</c> switch and the line
    /// after it). Only the first of those differs from the key.
    /// </remarks>
    private static Dictionary<string, string>? RootUrls(
        IReadOnlyList<Broiler.HtmlBridge.Scripting.ModuleRoot>? roots)
    {
        if (roots is null || roots.Count == 0)
            return null;

        Dictionary<string, string>? map = null;

        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root.BaseUrl) || string.Equals(root.Key, root.BaseUrl, StringComparison.Ordinal))
                continue;

            (map ??= new Dictionary<string, string>(StringComparer.Ordinal))[root.Key] = root.BaseUrl!;
        }

        return map;
    }

    // Resolve an import specifier to its module key (an absolute URL). Mirrors the shared UrlResolver
    // contract used everywhere else in the bridge (absolute stays; relative resolves against the base;
    // else null), plus a data: passthrough (a data: URL is its own key). `dirPath` is the importing
    // module's base — for URL modules that is the module's own absolute URL (see GetModuleDirectory).
    //
    // Resolution is also where a module learns who imports it: dirPath is the importer's key (or a
    // root's base URL), so the importer's requester passes to the module here. A classic script's
    // import() is the exception: it has no importer module, and the engine hands it the base of
    // whichever root ran last, so a frame's import() is resolved against, and requested for, the
    // frame's document instead (ImportForClassicScript).
    protected override string? Resolve(string dirPath, string relativePath)
    {
        // A root started by its key (StartDocumentRoot, RunPageRoot) names itself; its key may not be a URL.
        if (_rootSources.ContainsKey(relativePath))
            return relativePath;

        if (_classicImport is { Resolved: false } classic && ReferenceEquals(classic.Owner, this))
        {
            // Only the call's own specifier: a graph that loads synchronously resolves the imported
            // module's own imports on this thread before the call returns, against that module.
            classic.Resolved = true;
            var own = ResolveKey(classic.Client.BaseUrl, relativePath);
            if (own is not null)
                _requesters.TryAdd(own, new ModuleRequester(classic.Client, CrossOrigin: null));
            return own;
        }

        var key = ResolveKey(dirPath, relativePath);
        if (key is not null && !string.IsNullOrEmpty(dirPath) && _requesters.TryGetValue(dirPath, out var importer))
            _requesters.TryAdd(key, importer);
        return key;
    }

    /// <summary>
    /// Runs <paramref name="import"/>, a classic script's <c>import()</c> call, as a request of
    /// <paramref name="client"/>'s document: its specifier resolves against that document's base URL,
    /// and the module it names — and what that module imports — is fetched for that document, under its
    /// policy, with the credentials a classic script's fetch options give it (<c>same-origin</c>).
    /// <see langword="null"/> runs the call as the engine would, as the top document's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why here, and why only the resolution.</b> A classic script reaches the engine's loader with no
    /// referrer module, so nothing the module map records says whose script it was; the bridge knows,
    /// from the window context the script runs in, and says so around the call. The engine resolves the
    /// specifier synchronously inside the call, before anything is fetched, so marking this thread for
    /// the length of the call is enough to attribute the request, and the requester map carries it to
    /// the fetch and to the module's own imports from there.
    /// </para>
    /// <para>
    /// The script's own <c>crossorigin</c> attribute is not known here (a frame's classic scripts are
    /// evaluated as source text), so the default a script without one has applies.
    /// </para>
    /// </remarks>
    internal T ImportForClassicScript<T>(ModuleClient? client, Func<T> import)
    {
        ArgumentNullException.ThrowIfNull(import);
        if (client is null)
            return import();

        var previous = _classicImport;
        _classicImport = new ClassicImport(this, client);
        try
        {
            return import();
        }
        finally
        {
            _classicImport = previous;
        }
    }

    /// <inheritdoc />
    /// <remarks>The label says nothing to this engine: see <see cref="AttributeScriptImports"/>.</remarks>
    public string LabelScript(string label, DomDocument? document) => label;

    /// <inheritdoc />
    public void RunCallback(string label, Action callback) => callback();

    /// <summary>
    /// Makes a classic script's <c>import()</c> a request of the document whose script calls it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every document shares one realm and one module context, and the engine gives an <c>import()</c>
    /// in a classic script no referrer: it resolves the specifier against whichever module root ran last
    /// and the module context fetched it as the top document's — with the page's cookies, as same-origin
    /// with the page, under the page's policy — when a frame's script, timer or promise reaction called
    /// it. The engine reaches the global <c>import</c> function for every such call, so it is replaced
    /// here by one that asks which document's script is running and hands the call on as that
    /// document's (<see cref="ImportForClassicScript{T}"/>). A module's
    /// own <c>import()</c> uses the loader the engine injects into it, and its requester is its root's.
    /// </para>
    /// <para>
    /// Only a page with a module context has one to replace: without module roots the engine runs
    /// classic script on a plain context, whose <c>import()</c> has no loader at all.
    /// </para>
    /// </remarks>
    public void AttributeScriptImports(IJsRealm realm, Func<ModuleClient?> current)
    {
        var engineImport = realm.GetProperty(realm.Global, "import");
        if (!engineImport.IsFunction)
            return;

        // Not enumerable and not writable, as the engine's own is.
        realm.DefineValue(
            realm.Global,
            "import",
            realm.NewMethod(
                "import",
                (in JsCall call) =>
                {
                    var callRealm = call.Realm;
                    var arguments = call.Arguments.ToArray();
                    return ImportForClassicScript(current(), () => callRealm.Invoke(engineImport, JsValue.Undefined, arguments));
                },
                1),
            JsPropertyFlags.Configurable);
    }

    private static string? ResolveKey(string dirPath, string relativePath) => ModuleSourceReader.Resolve(relativePath, dirPath);

    // A resolved module's own relative imports resolve against its full URL (URL relative-reference
    // semantics), not a filesystem directory; a root's against the base it was registered or run with.
    protected override string GetModuleDirectory(string fullPath) =>
        _rootBases.TryGetValue(fullPath, out var rootBase) ? rootBase : fullPath;

    /// <summary>
    /// The URL a module key presents as: <c>import.meta.url</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The override is required, and its absence is silent.</b> The base class answers a key
    /// verbatim whenever it parses as an absolute URI, and an inline root's key is <c>inline:0</c>,
    /// which does parse — <c>inline</c> reads as a scheme — so the base's null branch, the one a
    /// script could detect, is never reached and <c>import.meta.url</c> reads <c>inline:0</c>.
    /// </para>
    /// <para>
    /// <b>Only the URL depends on this; resolution does not.</b> The base a specifier resolves
    /// against arrives separately, in <see cref="RunPageRoot"/>, and for an inline root
    /// that is the page's URL — which is why a wrong <c>import.meta.url</c> leaves
    /// <c>import('./sibling.js')</c> resolving correctly, and why nothing else catches a regression
    /// here.
    /// </para>
    /// </remarks>
    protected override string GetModuleUrl(string moduleKey)
    {
        if (moduleKey is not null && _rootUrls.TryGetValue(moduleKey, out var url))
            return url;

        return base.GetModuleUrl(moduleKey);
    }

    /// <summary>Compiles a module, which is the one thing <see cref="ReadModuleSourceAsync"/> reads for.</summary>
    /// <remarks>
    /// <para>
    /// <b>Two kinds of module come to the reader without this, and a page is given neither.</b> Whose request a
    /// module is stands in the requester map under its key, which is right only while a key is fetched once.
    /// </para>
    /// <para>
    /// A <c>ShadowRealm</c> has a context and a module map of its own, and asks this one to resolve and to read.
    /// Its <c>importValue</c>, and an <c>import()</c> in it, name no document: they were requested as the page,
    /// with the page's cookies, for a cross-site frame that made the ShadowRealm, and its module map fetched
    /// again what the page had loaded. A module imported as text (<c>with { type: 'text' }</c>) has an entry of
    /// its own beside the script of the same URL, and gave a frame the source of the page's module.
    /// </para>
    /// <para>
    /// The engine reads the source inside this call, before anything is awaited, so the mark is of this thread.
    /// </para>
    /// </remarks>
    protected override Task CompileModuleAsync(JSModule module)
    {
        var previous = _compiling;
        _compiling = module;
        try
        {
            return base.CompileModuleAsync(module);
        }
        finally
        {
            _compiling = previous;
        }
    }

    // Read a resolved module's source through the bridge's CSP-gated fetch. `module.filePath` is the key
    // produced by Resolve: a data: URL or an absolute file/http URL. The policy is the requesting
    // document's: the page's, or a frame's own for a module a frame asked for.
    protected override Task<string> ReadModuleSourceAsync(JSModule module)
    {
        var key = module.filePath;

        if (!ReferenceEquals(_compiling, module))
            throw new InvalidOperationException($"a page loads no module as text, and none into a ShadowRealm: {key}");

        // A root's own text, already fetched and authorised with its document's scripts.
        if (_rootSources.TryRemove(key, out var rootSource))
            return Task.FromResult(rootSource);

        var requester = _requesters.TryGetValue(key, out var found) ? found : default;
        return Task.FromResult(_sources.Read(key, requester.Client, requester.CrossOrigin));
    }
}
