using System.Runtime.CompilerServices;

using Broiler.JSeal;
using Broiler.JSeal.Vm;

namespace Broiler.HtmlBridge;

/// <summary>
/// Registers the Broiler.VM JSEAL provider in a build that links this assembly.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is here and not in an assembly every configuration links</b>, because a reference from there would drag Broiler.VM
/// into every build. <c>JsEngineHosting</c> does the same for Broiler.JS, in <c>Broiler.HtmlBridge.Scripting</c>, and neither
/// knows of the other.
/// </para>
/// <para>
/// <b>It runs at assembly load, which is when this assembly is first touched.</b> A build that
/// links it does so because its host constructs a <c>VmScriptEngine</c>, so touching one
/// registers the other - and a build that does not link it registers nothing, which is exactly the
/// state every non-VM configuration should be in.
/// </para>
/// <para>
/// <b>The registry says which engine makes a worker's realm</b>, by the name of the page's own, and which one is the process's
/// default, the first that registers unless <c>BROILER_JS_ENGINE</c> names one. Which engine runs a page is not its to say: a
/// host constructs the <see cref="IScriptEngine"/> it wants.
/// </para>
/// </remarks>
public static class VmJsealHosting
{
    private static int _initialized;

    /// <summary>The provider, which runs a page as machine code where this process can run it, and interpreted elsewhere.</summary>
    internal static IJsEngineProvider Provider
    {
        get
        {
            EnsureRegistered();
            return JsEngineRegistry.Find("broiler-vm")
                ?? throw new InvalidOperationException("The Broiler.VM provider has been taken out of the engine registry.");
        }
    }

    /// <summary>Registers the provider. Idempotent, and safe from any thread.</summary>
    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0)
            return;

        VmEngineProvider.Register();
    }

    [ModuleInitializer]
    internal static void Initialize() => EnsureRegistered();
}
