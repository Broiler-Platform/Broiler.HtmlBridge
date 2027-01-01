using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Scripting;

/// <summary>
/// A document other than the top one, as the module scripts it runs and imports are requested for: a
/// frame's request context, the Content-Security-Policies its scripts are checked against, and its base
/// URL — what a classic script's <c>import()</c> specifier resolves against.
/// </summary>
/// <param name="Document">The frame document's request context.</param>
/// <param name="Policies">
/// Every policy the frame document enforces: what its response delivered or it inherited, and what its
/// own markup declares — the set its classic scripts and module roots were already checked against.
/// </param>
/// <param name="BaseUrl">The frame document's base URL, which its <c>&lt;base&gt;</c> may have moved to any site.</param>
internal sealed record ModuleClient(DocumentRequestContext Document, ContentSecurityPolicySet Policies, string BaseUrl)
{
    /// <summary>What <see cref="Policies"/> read as <c>'self'</c>: the document's URL, or its creator's when it has none.</summary>
    public string SelfUrl => Document.DocumentUrl.AbsoluteUri;
}
