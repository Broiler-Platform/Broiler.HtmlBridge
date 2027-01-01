using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Scripting;
using Broiler.JavaScript.Engine;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

public sealed partial class ScriptEngine
{
    /// <summary>A page on a Broiler.JS context of its own, which is a module context when the page has module roots.</summary>
    private sealed class ContextPage : PageRealm
    {
        private readonly JSContext _context;
        private readonly BridgeModuleContext? _modules;

        public ContextPage(ScriptEngine engine, string? url, IReadOnlyList<ModuleRoot> roots)
            : base(engine.MicroTasks)
        {
            // Drive the engine's own module machinery only when it actually binds imports (patches 0010/0011);
            // otherwise the page runs on a plain JSContext and its module roots are left unrun.
            _modules = roots.Count > 0 && EngineModuleSupport.Available ? new BridgeModuleContext(engine.Csp, url, roots) : null;
            _context = _modules ?? new JSContext();
            try
            {
                engine.RegisterRuntimeExtensions(_context, QueueMicrotask);

                // The policy is in force before any script of the page is compiled. AllowsEval answers only whether it
                // permits evaluation -- 'unsafe-eval' in script-src, or in default-src when script-src is absent, and
                // yes when neither is present: a page that forbids it still runs its own script elements.
                Realm = ContextAdoption.Adopt(_context, DomBridgeUtils.RealmOptionsFor(engine.Csp));
                Engine = new ContextEngine(_context);
            }
            catch
            {
                _context.Dispose();
                throw;
            }
        }

        public override IJsRealm Realm { get; }

        public override IPageEngine Engine { get; }

        public override void RunScript(string source, string label) => _context.Eval(source, label);

        public override void RunModule(ModuleRoot root, string? documentUrl) =>
            _modules!.RunScriptAsync(root.Source, root.BaseUrl ?? documentUrl ?? string.Empty, uniqueModuleID: root.Key)
                .GetAwaiter().GetResult();

        // The realm first: it is a view of the context, and disposing of it gives up the adoption and nothing else.
        public override void Dispose()
        {
            Realm.Dispose();
            _context.Dispose();
        }
    }
}
