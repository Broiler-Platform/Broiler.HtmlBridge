using System.Runtime.CompilerServices;

using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The realm's own <c>Proxy</c> and the functions of its <c>Reflect</c>, to build a proxy without a script.
/// </summary>
/// <remarks>
/// They are taken when this is made, which has to be before a script of the page runs. A page may have a function
/// <c>Proxy</c> or <c>Reflect</c> of its own, and that takes the place of the realm's on the global object.
/// </remarks>
internal sealed class ProxyBuiltIns
{
    // A proxy has these traps, and Reflect a function for each.
    private static readonly string[] Traps =
    [
        "apply", "construct", "defineProperty", "deleteProperty", "get", "getOwnPropertyDescriptor", "getPrototypeOf",
        "has", "isExtensible", "ownKeys", "preventExtensions", "set", "setPrototypeOf",
    ];

    // By realm, for what builds its objects with no bridge at hand.
    private static readonly ConditionalWeakTable<IJsRealm, ProxyBuiltIns> Taken = [];

    private readonly IJsRealm _realm;
    private readonly JsValue _proxy;
    private readonly Dictionary<string, JsValue> _reflect;

    internal ProxyBuiltIns(IJsRealm realm)
    {
        Taken.AddOrUpdate(realm, this);
        _realm = realm;
        _proxy = realm.GetProperty(realm.Global, "Proxy");
        var reflect = realm.GetProperty(realm.Global, "Reflect");
        _reflect = Traps.ToDictionary(trap => trap, trap => realm.GetProperty(reflect, trap));
    }

    /// <summary>
    /// A proxy for <paramref name="target"/>. <paramref name="traps"/> is asked for a trap by its name each time one
    /// could run, and may decline.
    /// </summary>
    internal JsValue NewProxy(JsValue target, IJsExotic traps)
    {
        // Without a prototype, nothing a page adds to Object.prototype is taken for a trap.
        var handler = _realm.NewExotic(traps);
        _realm.SetPrototype(handler, JsValue.Null);
        return _realm.Construct(_proxy, [target, handler]);
    }

    /// <summary>Does what a proxy does without the trap <paramref name="trap"/>, which has these arguments.</summary>
    internal JsValue Reflect(string trap, params ReadOnlySpan<JsValue> arguments) =>
        _realm.Invoke(_reflect[trap], JsValue.Undefined, arguments);

    /// <summary>
    /// Takes the index <paramref name="index"/> from <paramref name="target"/>. JSEAL's own deletion is by name, and
    /// under Broiler.JS an index is no name: it would answer true and leave the index in place.
    /// </summary>
    internal static void DeleteIndex(IJsRealm realm, JsValue target, uint index)
    {
        if (!Taken.TryGetValue(realm, out var builtIns))
            throw new InvalidOperationException("The realm's built-ins are taken when a document is registered on it.");

        builtIns.Reflect("deleteProperty", target, JsValue.Number(index));
    }
}
