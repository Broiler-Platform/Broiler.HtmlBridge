using System;
using Broiler.Dom.Html;

namespace Broiler.HtmlBridge.Internal.Scripting;

/// <summary>
/// Document-side <b>discovery</b> of a Content Security Policy: locating the policy directive string
/// declared via a <c>&lt;meta http-equiv="Content-Security-Policy" content="…"&gt;</c> tag. This is
/// deliberately separate from <see cref="Broiler.HtmlBridge.Scripting.ContentSecurityPolicy"/>,
/// which <b>parses and evaluates</b> the directive string — discovery answers "where is the policy in
/// this document", the policy answers "what does it allow".
/// </summary>
/// <remarks>
/// Discovery is <c>Broiler.Dom.Html</c> parser output: the shared
/// <see cref="HtmlTokenizer"/> enumerates start tags, so a
/// <c>&lt;meta&gt;</c> inside a comment or a <c>&lt;script&gt;</c>/<c>&lt;style&gt;</c> raw-text body is
/// correctly ignored, and a <c>&gt;</c> inside a quoted attribute value does not truncate the tag. So is one
/// in a <c>&lt;template&gt;</c>, and one in the body, where HTML gives it no effect (§4.2.5.3). XML has rules
/// of its own: the policy of an XHTML frame is read from its tree (<c>DomBridge/SubDocuments.Loading.cs</c>).
/// </remarks>
internal static class CspMetaDiscovery
{
    /// <summary>
    /// Returns the directive string (the <c>content</c> value) of the first supported CSP
    /// <c>&lt;meta&gt;</c> tag in the head of <paramref name="html"/>, or <c>null</c> when none is present.
    /// The returned string is unparsed — hand it to
    /// <see cref="Broiler.HtmlBridge.Scripting.ContentSecurityPolicy.Parse"/>.
    /// </summary>
    public static string? FindPolicyContent(string html) =>
        HtmlMetaScanner.FindCspPolicyContent(html);
}
