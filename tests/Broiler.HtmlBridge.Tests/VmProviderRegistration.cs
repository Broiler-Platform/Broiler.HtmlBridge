#if BROILER_VM_JS

using System.Runtime.CompilerServices;

using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Registers the Broiler.VM provider when this assembly is loaded, for the theories over every registered engine.
/// </summary>
/// <remarks>
/// The provider registers itself once something touches its assembly. Which test does that first depends on their order, and
/// the rows of a theory are made in another process than they run in: one with a row for the VM failed where it was not
/// registered yet, and without this none had such a row.
/// </remarks>
internal static class VmProviderRegistration
{
    [ModuleInitializer]
    internal static void Register() => VmJsealHosting.EnsureRegistered();
}

#endif
