using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Broiler.HtmlBridge.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;
using Broiler.VM;
using Broiler.VM.Abstractions;
using Broiler.VM.Profile.JavaScript;
using Broiler.VM.Profile.JavaScript.Compiler;
using Broiler.VM.Profile.JavaScript.Format;

namespace Broiler.HtmlBridge;

/// <summary>
/// An <see cref="IScriptEngine"/> that runs script on the Broiler.VM JavaScript profile.
/// Selected by the <c>Debug-VM</c> and <c>Release-VM</c> configurations.
/// </summary>
/// <remarks>
/// <para>
/// <b>A page runs in a realm of <c>Broiler.JSeal.Vm</c></b>, as machine code where the process can run it, and
/// through the pipeline that the engine on Broiler.JS uses too (<see cref="PageScriptEngine"/>). Nothing of
/// Broiler.JS is in this assembly's closure, so a host that takes this engine can leave the other out, and can be
/// compiled by Native AOT then.
/// </para>
/// <para>
/// <b>Scripts that come without a document are this class's own.</b> <see cref="Execute(IReadOnlyList{string})"/>,
/// <see cref="ExecuteDetailed(IReadOnlyList{string})"/> and its module-roots overload compile,
/// verify, instantiate and invoke on the VM directly, interpreted, and keep what they compile
/// (<see cref="VmCompilationCache"/>). Theirs is a realm with no host in it, and the two have nothing to share but the engine.
/// </para>
/// <para>
/// <b>One artifact, one instance, one realm per such call.</b> The scripts are compiled into a
/// single artifact with one entry point each and invoked in order against one instance, which is
/// what makes script 1 see script 0's declarations. That is the shape Broiler.VM's own wide host
/// uses and the reason its compiler takes a LIST of scripts rather than a concatenation:
/// concatenating would change <c>this</c> inside a constructor and change what a directive
/// prologue means.
/// </para>
/// </remarks>
public sealed class VmScriptEngine : PageScriptEngine
{
    /// <summary>The identity this engine presents to the verifier.</summary>
    /// <remarks>
    /// It names what is calling, not who is running it. A user or machine name here would put an
    /// environment detail into a diagnostic the log retains.
    /// </remarks>
    private const string Caller = "broiler-browser://htmlbridge";

    private const string LogContext = "VmScriptEngine";

    /// <summary>
    /// The compiled artifacts this engine reuses. Process-wide by default, so two pages running one
    /// library compile it once.
    /// </summary>
    /// <remarks>
    /// Settable only from inside the assembly, and only so a test can hold an isolated cache
    /// instead of racing every other test through the shared one. A page cannot reach it.
    /// </remarks>
    internal VmCompilationCache Cache { get; set; } = VmCompilationCache.Shared;

    /// <summary>
    /// The artifacts compiled for this engine's own <c>eval</c>, <c>new Function</c> and
    /// <c>import()</c>. Separate from <see cref="Cache"/>, and deliberately not shared.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>SEPARATING IT IS A POLICY CHOICE AND NOT A CORRECTNESS FIX.</b> Sharing it would be
    /// sound: the provider is a pure function of the payload and its constants, and the contract
    /// explicitly endorses a host caching a provider's answers (ADR 0008). The rule that does
    /// restrict reuse is about HANDLES, and this caches bytes that are re-verified into a fresh
    /// handle under the requesting operation's own allowance every time.
    /// </para>
    /// <para>
    /// <b>THE REASON THAT DECIDES IT IS EVICTION.</b> A page chooses how many distinct strings it
    /// evaluates, the shared cache holds sixty-four entries, and a document's entry is stamped once
    /// before its scripts run and then ages like any other. So <c>for (var i = 0; i &lt; 64; i++)
    /// eval('var x' + i)</c> evicts every compiled document in the process — no hostility required,
    /// one loop-happy page is enough, and it destroys the other cache's whole reason for existing.
    /// Separated, a page can only evict itself.
    /// </para>
    /// <para>
    /// <b>A timing signal is the second and weaker reason.</b> The realm installs <c>Date</c> with a
    /// working <c>now</c>, so a page can time its own <c>eval</c> and, from a shared cache, learn
    /// whether another page had already evaluated a given string. Real rather than theoretical —
    /// but the clock is milliseconds, there is no <c>performance</c>, no timer and no
    /// <c>SharedArrayBuffer</c> to build a better one, and the attacker must guess the other page's
    /// source byte for byte. It supports the decision; it does not carry it.
    /// </para>
    /// <para>
    /// <b>THE ISOLATION IS PER NAVIGATION CHAIN, NOT PER PAGE.</b> <c>BrowserApp</c> builds one
    /// engine before its hop loop and reuses it across meta-refresh and script-initiated
    /// navigations, which can cross origins — so two documents in one redirect chain do share this.
    /// Clearing it per hop is the fix if the VM engine ever reaches that path.
    /// </para>
    /// <para>
    /// The byte bound matches <see cref="Cache"/>'s rather than being smaller, because
    /// <c>eval</c> strings are not the large case and module graphs are: an artifact bigger than
    /// the bound is never cached at all, and one just under it would evict everything else.
    /// </para>
    /// </remarks>
    internal VmCompilationCache GuestLoadCache { get; set; } = new(maximumEntries: 32, maximumBytes: 8 * 1024 * 1024);

    public VmScriptEngine()
        : this(new DomBridgeFactory())
    {
    }

    public VmScriptEngine(IDomBridgeRuntimeFactory domBridgeFactory)
        : base(domBridgeFactory)
    {
        VmJsealHosting.EnsureRegistered();
    }

    /// <inheritdoc />
    /// <remarks>
    /// The provider is asked for by its name. Which engine is the process's default has no say in what this class is.
    /// </remarks>
    internal override PageRealm OpenPage(string? url, IReadOnlyList<ModuleRoot> roots) =>
        new ContractPage(VmJsealHosting.Provider, Csp, url, MicroTasks);

    /// <summary>
    /// Whether this engine will answer a guest-initiated load — <c>eval</c>, <c>new Function</c>,
    /// dynamic <c>import()</c> — for the policy currently set.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>On this path the policy decides the SHAPE OF THE RUNTIME rather than the outcome of a
    /// check.</b> A profile cannot compile a string on its own, so <c>eval</c>, <c>new Function</c>
    /// and dynamic <c>import()</c> are answerable only by a registered artifact provider. When
    /// <see cref="ContentSecurityPolicy.AllowsEval"/> is false this engine registers none, and the
    /// core refuses every guest-initiated load deterministically — a contract outcome the script may
    /// catch, rather than an engine consulting a policy object mid-execution. See
    /// <see cref="RuntimeOptions"/> and <see cref="VmSourceProvider"/>.
    /// </para>
    /// <para>
    /// No policy means yes: a document that states none is not a document that forbids evaluation,
    /// and defaulting to refusal would make the VM engine quietly stricter than the Broiler.JS one
    /// on the same page.
    /// </para>
    /// </remarks>
    internal bool AnswersGuestLoads => Csp is not { AllowsEval: false };

    /// <inheritdoc />
    public override bool Execute(IReadOnlyList<string> scripts) => ExecuteDetailed(scripts).Success;

    /// <inheritdoc />
    public override ScriptExecutionResult ExecuteDetailed(IReadOnlyList<string> scripts) =>
        ExecuteDetailed(scripts, null);

    /// <summary>
    /// Executes <paramref name="scripts"/> with the document's authorised module roots available to
    /// a dynamic <c>import()</c>.
    /// </summary>
    /// <remarks>
    /// <b>This overload is this engine's own and is not on <see cref="IScriptEngine"/>.</b> The
    /// interface carries module roots only on the overloads that also take a document,
    /// and widening it would change a surface that out-of-repo consumers implement.
    /// The roots are the same <see cref="ModuleRoot"/> values <c>ScriptExtractionService</c>
    /// produces, so a caller that has extracted a document already has them.
    /// </remarks>
    public ScriptExecutionResult ExecuteDetailed(
        IReadOnlyList<string> scripts, IReadOnlyList<ModuleRoot>? moduleRoots, string? documentUrl = null)
    {
        ArgumentNullException.ThrowIfNull(scripts);

        if (scripts.Count == 0)
            return new ScriptExecutionResult { Success = true };

        var modules = moduleRoots is { Count: > 0 }
            ? new VmModuleMap(moduleRoots, documentUrl)
            : VmModuleMap.Empty;

        var compiled = Compile(scripts, documentUrl);

        if (!compiled.Succeeded || compiled.Artifact is null)
            return new ScriptExecutionResult { Success = false, Errors = AttributeRefusal(scripts, compiled) };

        var created = VmRuntime.Create(ProfileCatalog(), RuntimeOptions(modules));

        if (!created.TryGetRuntime(out var runtime))
        {
            // A runtime this engine asked for and this engine's own composition refused is a defect
            // here rather than anything the page did, and it is reported against every script
            // because not one of them ran.
            return Failed(
                scripts,
                $"the Broiler.VM runtime refused creation: {created.Outcome}/{created.Reason}");
        }

        using (runtime)
        {
            return Run(runtime, compiled.Artifact, scripts.Count);
        }
    }

    /// <summary>Compiles a document's scripts into one artifact, one entry point each.</summary>
    private JsCompilation Compile(IReadOnlyList<string> scripts, string? documentUrl)
    {
        var units = new List<JsScriptUnit>(scripts.Count);

        for (var index = 0; index < scripts.Count; index++)
            units.Add(Unit(scripts[index], index, documentUrl));

        // THE SURFACE AND THE FORM ARE NAMED RATHER THAN DEFAULTED, and that is worth the two
        // extra arguments: JsCompiler's parameterless request happens to default to exactly this
        // pair today, so a browser that took the default would keep compiling correctly right up
        // until Broiler.VM had a reason to change what an unstated request means -- and would then
        // compile a document's scripts under a different manifest with nothing said about it.
        // Naming them makes that a compile error in the profile's own vocabulary instead.
        //
        // THROUGH THE CACHE, so a document seen twice is compiled once. The bytes it returns are
        // still verified on every use: what is saved is the lowering and not the verification, and
        // Broiler.VM's own contract is what makes that distinction non-negotiable.
        return Cache.GetOrCompile(units, [], WideBytecode);
    }

    /// <summary>What this engine asks the front end for: the wide surface, lowered to bytecode.</summary>
    /// <remarks>
    /// The wide surface because a page's scripts are ordinary JavaScript — objects, closures,
    /// exceptions and a standard library — and the numeric manifest admits none of that. Bytecode
    /// because the native form is admitted only under the numeric manifest, so it is not a form
    /// this engine could ask for even if it wanted to.
    /// </remarks>
    private static readonly JsCompileRequest WideBytecode =
        new(JsFeatureManifest.Wide, JsOutputForm.Bytecode);

    /// <summary>One script as a compilation unit, named and referred from the document.</summary>
    /// <remarks>
    /// THE REFERRER IS THE DOCUMENT'S URL, and it is what makes `import('./a.mjs')` in a classic
    /// script mean the same thing it means in a module beside it. A module carries the key the host
    /// resolved it to and needs no second identity; a script is a text, so the host that read the
    /// text says where it was read from. Left empty, the profile still asks for the module - and
    /// VmModuleMap resolves nothing from a referrer it does not recognise, so every import() from a
    /// script would answer not-found for a reason no page could see.
    /// </remarks>
    private JsScriptUnit Unit(string source, int index, string? documentUrl) =>
        new(EntryPoint(index), source, SliceParseOptions.Script, StrictModeEnabled, documentUrl ?? string.Empty);

    /// <summary>The entry point the compiler emits for the <paramref name="index"/>-th script.</summary>
    private static string EntryPoint(int index) =>
        string.Create(CultureInfo.InvariantCulture, $"script{index}");

    /// <summary>
    /// Says which scripts a refused compilation refuses, by compiling each one alone.
    /// </summary>
    /// <remarks>
    /// <b>A diagnostic carries a line and a column and no unit, so the batch cannot say which
    /// script it was reading.</b> Reporting every diagnostic against script 0 would name the wrong
    /// script whenever the fault is in a later one, which on a page with a dozen scripts is most
    /// of the time. Compiling each unit alone answers it exactly, and costs a second pass only on
    /// the path that already failed.
    /// <para>
    /// A batch that refuses while every script compiles alone is possible — a later script can
    /// redeclare an earlier one's lexical binding — and is reported against all of them, because
    /// that refusal genuinely belongs to no single script.
    /// </para>
    /// </remarks>
    private IReadOnlyList<ScriptError> AttributeRefusal(IReadOnlyList<string> scripts, JsCompilation batch)
    {
        var errors = new List<ScriptError>();

        for (var index = 0; index < scripts.Count; index++)
        {
            var alone = JsCompiler.Compile([Unit(scripts[index], index, null)], [], WideBytecode);

            if (alone.Succeeded)
                continue;

            errors.Add(Error(index, "the Broiler.VM front end refused the source: " + First(alone)));
        }

        if (errors.Count != 0)
            return errors;

        var whole = "the Broiler.VM front end refused the document's scripts together, " +
            "though each compiles alone: " + First(batch);

        for (var index = 0; index < scripts.Count; index++)
            errors.Add(Error(index, whole));

        return errors;
    }

    /// <summary>Verifies, instantiates and invokes; one entry point per script, then the drain.</summary>
    private ScriptExecutionResult Run(VmRuntime runtime, byte[] artifact, int scripts)
    {
        var descriptor = new VmArtifactDescriptor(
            JavaScriptProfile.Id,
            JsFormat.FormatVersion,
            JavaScriptProfile.WideManifest,
            default,
            VmCallerIdentity.FromCanonicalIdentity(Caller));

        var verified = runtime.Verify(in descriptor, artifact, CancellationToken.None);

        if (!verified.TryGetArtifact(out var verifiedArtifact))
        {
            // AN ARTIFACT THIS ENGINE'S OWN FRONT END PRODUCED AND ITS OWN VERIFIER REFUSED IS A
            // DEFECT HERE, not a property of the page, and the message says so rather than
            // blaming the script. Exhaustion is the exception: verification is work, it is
            // charged, and running out of allowance while doing it is an answer about size.
            var reason = verified.Outcome == VmOutcome.ResourceExhaustion
                ? $"verifying the document's scripts spent the allowance: {verified.Reason}"
                : "the Broiler.VM verifier refused an artifact this engine produced: " +
                  $"{verified.Diagnostics.ProfileDiagnosticCode} ({verified.Outcome}/{verified.Reason})";

            return Failed(scripts, reason);
        }

        var instantiated = runtime.Instantiate(verifiedArtifact, CancellationToken.None);

        if (!instantiated.TryGetInstance(out var instance))
        {
            return Failed(
                scripts,
                instantiated.Outcome == VmOutcome.ResourceExhaustion
                    ? $"instantiating the document's scripts spent the allowance: {instantiated.Reason}"
                    : "the artifact verified and would not instantiate: " +
                      $"({instantiated.Outcome}/{instantiated.Reason})");
        }

        var errors = new List<ScriptError>();

        // THE LAST TIME ROUND IS THE JOB QUEUE. A queue drained at a point nobody stated is a
        // behaviour no embedder can reason about, so the profile never chooses and this engine
        // does: after the last script, which is what makes `Promise.resolve(1).then(f)` run f
        // before Execute returns. A page drains its own through MicroTasks instead (ContractPage).
        for (var index = 0; index <= scripts; index++)
        {
            var drain = index == scripts;
            var name = drain ? JavaScriptProfile.DrainEntryPoint : EntryPoint(index);
            var label = drain ? "the job queue" : ScriptLabel.Inline(index);

            // Attributing a fault to a script means attributing the DRAIN's fault to the last one:
            // a rejected promise settles there, and reporting it against a script index nobody can
            // point at would be worse than naming the last script that could have queued it.
            var attributed = drain ? Math.Max(scripts - 1, 0) : index;

            VmInvocationResult result = default;

            Measured(label, () =>
            {
                var request = new VmInvocationRequest(new VmUtf8Text(Encoding.UTF8.GetBytes(name)));
                result = instance.Invoke(in request, CancellationToken.None);
            });

            if (result.Outcome == VmOutcome.ResourceExhaustion)
            {
                errors.Add(Error(
                    attributed,
                    $"{label} did not settle within its allowance: {result.Reason} " +
                    $"on {result.Diagnostics.ExhaustedDimension}"));

                // The allowance is spent for the whole runtime, not for this entry point, so every
                // later invocation would answer the same way. Stopping says it once.
                break;
            }

            if (JavaScriptProfile.TryGetUncaught(in result, out var uncaught))
            {
                errors.Add(Error(attributed, "uncaught " + uncaught.Message));

                // A script that throws does not stop the ones after it: that is what a document
                // does, and it is why ScriptExecutionResult carries a list rather than a first
                // error. The drain still runs, because a rejected job is still a job.
                continue;
            }

            if (JavaScriptProfile.TryGetWideCompletion(in result, out _))
                continue;

            errors.Add(Error(
                attributed,
                $"the invocation of {label} answered {result.Outcome}/{result.Reason} and carried no payload, " +
                "which is a defect in this engine rather than in the script"));
        }

        return new ScriptExecutionResult { Success = errors.Count == 0, Errors = errors };
    }

    /// <summary>Runs <paramref name="work"/> under the profiling hook when one is attached.</summary>
    private void Measured(string label, Action work)
    {
        if (Profiler is { } profiler)
            profiler.Measure(label, work);
        else
            work();
    }

    /// <summary>The catalog: one profile, arriving through its own static accessor.</summary>
    /// <remarks>
    /// No name is looked up, no directory scanned and no assembly loaded — which is the Native AOT
    /// contract Broiler.VM states, and the reason a profile is a typed reference here rather than a
    /// plug-in.
    /// </remarks>
    private static VmCatalog ProfileCatalog() => VmCatalog.CreateBuilder()
        .Add(JavaScriptProfile.Descriptor)
        .Build();

    /// <summary>The runtime this engine creates for one document.</summary>
    /// <remarks>
    /// <para>
    /// <b>The allowance is the profile's own declared default.</b> An engine with an opinion about
    /// how long a page's script may run would be imposing a policy the profile did not declare.
    /// What the default buys is that a script which never terminates ends in a bounded number of
    /// instructions rather than never — and ends at the same instruction on a fast machine and a
    /// slow one, because the VM charges fuel per instruction and not per second.
    /// </para>
    /// <para>
    /// <b>THE CAPABILITY SET IS WHERE THIS ENGINE'S CONTENT POLICY LIVES.</b> <c>print</c> reaches
    /// the render log unconditionally, which is this composition's decision. The other two are the
    /// interesting ones and both follow from the page:
    /// </para>
    /// <para>
    /// The <b>source provider</b> is registered only when the page's CSP permits evaluation. A
    /// profile cannot compile a string on its own, so registering it is the permission and
    /// withholding it is the prohibition — <c>eval</c>, <c>new Function</c> and <c>import()</c> are
    /// then refused by the core deterministically rather than by a check inside an engine. A page
    /// with <c>unsafe-eval</c> and one without get two differently shaped runtimes.
    /// </para>
    /// <para>
    /// The <b>resolver</b> is registered alongside it, and answers what a specifier names using the
    /// document's own module map. Admitting the module surface is the descriptor's act; saying what
    /// a specifier resolves to is this one's, and it is answered from the roots the document
    /// declared rather than by fetching anything.
    /// </para>
    /// </remarks>
    private VmRuntimeCreationOptions RuntimeOptions(VmModuleMap modules)
    {
        var ceilings = ImmutableArray.CreateBuilder<VmCeilingSpec>();

        foreach (var dimension in VmBudgetDimensions.All)
        {
            ceilings.Add(dimension == VmBudgetDimension.LiveRuntimes
                ? VmCeilingSpec.AdoptParentRemaining(dimension)
                : VmCeilingSpec.AdoptProfileDefault(dimension));
        }

        var capabilities = ImmutableArray.CreateBuilder<VmCapabilityRegistration>();
        capabilities.Add(VmCapabilityRegistration.Value(JavaScriptProfile.WriteCapability, Write));

        if (AnswersGuestLoads)
        {
            capabilities.Add(VmCapabilityRegistration.ArtifactProvider(
                JavaScriptProfile.SourceProviderCapability,
                new VmSourceProvider(modules, WideBytecode, GuestLoadCache)));

            capabilities.Add(VmCapabilityRegistration.Value(
                JavaScriptProfile.ResolveCapability,
                (VmBytes argument, out VmOpaqueRef result) =>
                {
                    result = default;

                    // Refused is a POLICY answer and not a failed call, which is exactly what it
                    // means here: the artifact was resolved by rules that are not this document's,
                    // and this host declines to evaluate it.
                    return modules.Confirms(argument.Span)
                        ? VmHostCallOutcome.Completed
                        : VmHostCallOutcome.Refused;
                }));
        }
        else
        {
            RenderLogger.LogDebug(
                LogCategory.JavaScript,
                LogContext,
                "The page's content security policy forbids evaluation, so no source provider is " +
                "registered and every guest-initiated load will be refused by the runtime.");
        }

        return new VmRuntimeCreationOptions(
            aggregateBudget: null,
            ceilings: ceilings.ToImmutable(),
            maxSuspendedResidency: TimeSpan.FromMinutes(1),
            maxLiveSuspendedOperations: 1,
            guestLoadBounds: VmGuestLoadBoundsSpec.AdoptProfileMaxima,
            externalSuspension: VmExternalSuspensionMode.Disabled,
            capabilities: capabilities.ToImmutable());
    }

    /// <summary>The one host capability this engine registers: write a line to the render log.</summary>
    private static VmHostCallOutcome Write(VmBytes argument, out VmOpaqueRef result)
    {
        result = default;
        RenderLogger.LogDebug(LogCategory.JavaScript, LogContext, Encoding.UTF8.GetString(argument.Span));
        return VmHostCallOutcome.Completed;
    }

    /// <summary>The first diagnostic of a refused compilation, or a line saying there was none.</summary>
    private static string First(JsCompilation compilation) =>
        compilation.Diagnostics.Count == 0
            ? "and named no diagnostic, which is a defect in the front end rather than in the source"
            : compilation.Diagnostics[0].ToString();

    /// <summary>A result in which nothing ran, reported against every script, because nothing did.</summary>
    private static ScriptExecutionResult Failed(IReadOnlyList<string> scripts, string message) =>
        Failed(scripts.Count, message);

    private static ScriptExecutionResult Failed(int scripts, string message)
    {
        var errors = new List<ScriptError>(scripts);

        for (var index = 0; index < scripts; index++)
            errors.Add(Error(index, message));

        return new ScriptExecutionResult { Success = false, Errors = errors };
    }

    /// <summary>
    /// One error, logged as it is recorded.
    /// </summary>
    /// <remarks>
    /// The stack trace is empty and stays empty: what a caller wants for a VM fault is the guest's
    /// frames, and a CLR trace of this engine's own call stack would be a plausible-looking answer
    /// to a different question. <c>ScriptError.StackTrace</c> documents itself as a .NET trace, so
    /// leaving it empty says "none captured" rather than misreporting one.
    /// </remarks>
    private static ScriptError Error(int index, string message)
    {
        RenderLogger.LogWarning(
            LogCategory.JavaScript, LogContext, $"Script {ScriptLabel.Inline(index)} failed: {message}");

        return new ScriptError { ScriptIndex = index, Message = message, StackTrace = string.Empty };
    }
}
