#if BROILER_VM_JS
// The suite's engine in the VM configuration. In the others ScriptEngine is the class of that name, on Broiler.JS.
global using ScriptEngine = Broiler.HtmlBridge.VmScriptEngine;
#endif

using Broiler.JSeal;

namespace Broiler.HtmlBridge.Tests;

/// <summary>The engine this build of the suite runs on.</summary>
internal static class TestEngine
{
#if BROILER_VM_JS
    /// <summary>Its name with <see cref="JsEngineRegistry"/>.</summary>
    internal const string Name = "broiler-vm";

    /// <summary>Whether it is Broiler.VM, for what the two engines do differently and may.</summary>
    internal const bool IsVm = true;

    internal static void EnsureRegistered() => VmJsealHosting.EnsureRegistered();
#else
    /// <summary>Its name with <see cref="JsEngineRegistry"/>.</summary>
    internal const string Name = "broiler-js";

    /// <summary>Whether it is Broiler.VM, for what the two engines do differently and may.</summary>
    internal const bool IsVm = false;

    internal static void EnsureRegistered() => JsEngineHosting.EnsureRegistered();
#endif

    /// <summary>Its provider, for a test that wants a realm and no page.</summary>
    internal static IJsEngineProvider Provider
    {
        get
        {
            EnsureRegistered();
            return JsEngineRegistry.Find(Name)!;
        }
    }
}
