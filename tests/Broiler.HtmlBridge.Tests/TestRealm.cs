using Broiler.HtmlBridge;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A JSEAL realm for the unit tests whose subject holds handles but does not care which engine
/// minted them: the runtime registries, the event loop's queues.
/// </summary>
/// <remarks>
/// These tests used to construct the engine's objects directly (<c>new JSObject()</c>) and live in
/// the Broiler aggregate repository, where they stopped compiling when the registries moved onto
/// <see cref="JsValue"/>. A realm is the one way to mint a handle that is an object, and it is one of the engine
/// this build of the suite runs on.
/// </remarks>
internal static class TestRealm
{
    /// <summary>A fresh realm; the caller disposes it.</summary>
    internal static IJsRealm Create() => TestEngine.Provider.CreateRealm(JsRealmOptions.Default);

    /// <summary>A native function that runs <paramref name="onCall"/> and returns <c>undefined</c>.</summary>
    internal static JsValue Callback(this IJsRealm realm, Action onCall, string name = "cb") =>
        realm.NewMethod(name, (in JsCall _) =>
        {
            onCall();
            return JsValue.Undefined;
        });
}
