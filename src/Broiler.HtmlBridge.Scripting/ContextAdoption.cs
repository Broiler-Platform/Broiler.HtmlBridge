using Broiler.HtmlBridge.Dom;
using Broiler.JavaScript.Engine;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>Attaches a bridge to a Broiler.JS context a host has made itself, and makes a realm of one.</summary>
public static class ContextAdoption
{
    /// <summary>
    /// Parses <paramref name="html"/> and puts its <c>document</c> and <c>window</c> into <paramref name="context"/>, under
    /// the bridge's policy (<see cref="IDomBridgeRuntime.Csp"/>). The context stays the caller's, to dispose of after the
    /// bridge.
    /// </summary>
    public static void Attach(this IDomBridgeRuntime bridge, JSContext context, string html) =>
        bridge.Attach(RealmFor(bridge, context), html);

    /// <summary>
    /// As <see cref="Attach(IDomBridgeRuntime, JSContext, string)"/>, for a document that came from <paramref name="url"/>.
    /// </summary>
    public static void Attach(this IDomBridgeRuntime bridge, JSContext context, string html, string url) =>
        bridge.Attach(RealmFor(bridge, context), html, url);

    private static IJsRealm RealmFor(IDomBridgeRuntime bridge, JSContext context)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(context);

        var realm = Adopt(context, DomBridgeUtils.RealmOptionsFor(bridge.Csp));
        if (bridge is DomBridge domBridge)
        {
            // The one of the context it was attached to before does nothing for this one.
            if (domBridge.Engine is not ContextEngine engine || !engine.IsOf(context))
                domBridge.Engine = new ContextEngine(context);

            // Nobody else knows of the realm. Disposing of it gives the adoption up, and not the context.
            domBridge.DisposeWith(realm);
        }

        return realm;
    }

    /// <summary>
    /// Wraps the context the host handed over as a JSEAL realm, by asking the registered provider
    /// whether it recognises it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every provider is asked, not just the default one, because the object came from whichever
    /// engine the host chose to build it with and that need not be the engine a page load would
    /// otherwise select — a run with <c>BROILER_JS_ENGINE</c> set is exactly that case. A provider
    /// that does not recognise the object says so; see <see cref="IJsRealmAdoption"/>.
    /// </para>
    /// <para>
    /// A failure here is thrown rather than tolerated. A bridge with no realm would build its
    /// bindings' objects nowhere and register a document missing every global they install — a page
    /// loading with no <c>console</c> and no error.
    /// The diagnosis is short and worth stating in the message: nothing linked an engine provider.
    /// </para>
    /// <para>
    /// A page's context, the two document-free entry points' and a host's own are all adopted here. So there is
    /// one loop and one place a context the host built is matched to a provider, and a
    /// missing provider fails here, with this message, before any of the caller's scripts runs.
    /// </para>
    /// </remarks>
    /// <param name="context">
    /// The context the host built and still owns. The realm wraps it and does not dispose it.
    /// </param>
    /// <param name="options">
    /// What scripts in the realm are allowed to do, mapped by the caller from the policy that governs them
    /// (<see cref="DomBridgeUtils.RealmOptionsFor"/>). An adopted realm is bound by this exactly as a created one is.
    /// </param>
    internal static IJsRealm Adopt(JSContext context, JsRealmOptions options)
    {
        foreach (var provider in JsEngineRegistry.All)
        {
            if (provider is IJsRealmAdoption adoption &&
                adoption.TryAdopt(context, options, out var realm) &&
                realm is not null)
            {
                return realm;
            }
        }

        throw new InvalidOperationException(
            "No registered JavaScript engine provider recognised the script context the host supplied. " +
            $"{JsEngineRegistry.All.Count} provider(s) are registered. A host must reference an engine " +
            "provider assembly — Broiler.JSeal.BroilerJs for Broiler.JS — and that assembly " +
            "registers itself when it is loaded.");
    }
}
