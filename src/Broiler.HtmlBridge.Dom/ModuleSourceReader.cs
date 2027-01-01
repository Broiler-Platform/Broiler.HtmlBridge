using System;
using System.IO;

namespace Broiler.HtmlBridge.Scripting;

/// <summary>
/// Reads the source of a page's modules, whichever engine runs them: each for the document that asks for it, under that
/// document's policy and with its network.
/// </summary>
/// <param name="policy">The page's own policy, for a module its top document asks for.</param>
/// <param name="pageUrl">The page's address.</param>
internal sealed class ModuleSourceReader(ContentSecurityPolicy? policy, string? pageUrl)
{
    // The document's network: the profile transport, the top document's request context and its
    // lifetime. Null until a bridge attaches (and for good without a transport), in
    // which case modules are fetched through the cookie-less fallback client.
    private volatile ScriptFetchContext? _fetch;

    /// <inheritdoc cref="Dom.Runtime.IPageModules.BindDocument"/>
    public void BindDocument(ScriptFetchContext? fetch) => _fetch = fetch;

    /// <summary>
    /// The address a specifier names from <paramref name="baseUrl"/>, or <see langword="null"/> for none. It is the shared
    /// resolver's answer (absolute stays; relative resolves against the base), and a <c>data:</c> URL is its own.
    /// </summary>
    public static string? Resolve(string specifier, string baseUrl) =>
        specifier.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            ? specifier
            : Internal.Scripting.UrlResolver.Resolve(specifier, baseUrl)?.AbsoluteUri;

    /// <summary>The source of the module at <paramref name="url"/>.</summary>
    /// <param name="url">A <c>data:</c> URL, or an absolute <c>file:</c> or <c>http(s):</c> one.</param>
    /// <param name="client">The document that asks for it, or <see langword="null"/> for the page's own.</param>
    /// <param name="crossOrigin">The <c>crossorigin</c> of the root it is imported under.</param>
    /// <exception cref="InvalidOperationException">The document's policy does not allow it.</exception>
    /// <exception cref="FileNotFoundException">There is none.</exception>
    public string Read(string url, ModuleClient? client, string? crossOrigin)
    {
        if (!Allows(client, url))
            throw new InvalidOperationException($"module blocked by Content-Security-Policy: {url}");

        if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var decoded = ScriptExtractionService.DecodeDataUri(url);
            return string.IsNullOrEmpty(decoded) ? throw new FileNotFoundException($"empty data module: {url}") : decoded;
        }

        var source = ScriptExtractionService.FetchExternalScript(url, pageUrl, Request(client, crossOrigin));
        return string.IsNullOrEmpty(source) ? throw new FileNotFoundException($"module not found: {url}") : source;
    }

    /// <summary>
    /// Whether the requesting document's policy admits a module script from <paramref name="url"/>: a
    /// frame's own policies, with its URL as <c>'self'</c>, or else the page's.
    /// </summary>
    private bool Allows(ModuleClient? client, string url) =>
        client is not null
            ? client.Policies.AllowsExternalScript(url, client.SelfUrl, null)
            : policy is null || policy.AllowsExternalScript(url, pageUrl, null);

    /// <summary>
    /// The request for an imported module, or <see langword="null"/> for the fallback client: a CORS
    /// script request for the document that imports it, with <c>same-origin</c> credentials, or
    /// <c>include</c> when its root said <c>crossorigin="use-credentials"</c>. A module a classic script's
    /// <c>import()</c> asked for is that script's document's (a frame's, when a frame's script called it),
    /// with the default. The policy check above is repeated for every redirect.
    /// </summary>
    private ScriptRequest? Request(ModuleClient? client, string? crossOrigin)
    {
        if (_fetch is not { } fetch)
            return null;

        return fetch.WithDocument(client?.Document ?? fetch.Document).ForScript(
            isModule: true,
            crossOrigin,
            client is null && policy is null ? null : (url, _) => Allows(client, url.AbsoluteUri));
    }
}
