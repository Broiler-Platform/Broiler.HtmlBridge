using System.Security.Cryptography;
using System.Text;

using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// When <c>'unsafe-inline'</c> counts in a Content-Security-Policy: not next to a nonce or a hash, nor, for script, next to
/// <c>'strict-dynamic'</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>It counted next to a nonce.</b> A site names it there for old browsers, as <c>script-src 'nonce-…' 'unsafe-inline'</c>, and
/// means the nonce. The bridge ran every script without the nonce, unless there was a <c>'strict-dynamic'</c> as well, and every
/// event handler in an attribute and every style in any case.
/// </para>
/// <para>
/// What the tests with pages expect was measured in Chromium 159, over the same pages.
/// </para>
/// </remarks>
public class CspUnsafeInlineTests
{
    private const string Plain = "log('script')";
    private const string Handler = "log('handler')";
    private const string Style = "#s { color: rgb(1, 2, 3) }";
    private const string Attribute = "color: rgb(4, 5, 6)";

    private const string First = "var entries = []; function log(entry) { entries.push(entry); }";

    private const string Last = """
        document.querySelector('p').click();
        var link = document.createElement('a'); link.href = "javascript:log('url')"; document.body.appendChild(link).click();
        var inserted = document.createElement('script'); inserted.textContent = "log('inserted')"; document.body.appendChild(inserted);
        function color(id) { return getComputedStyle(document.getElementById(id)).color.replace(/ /g, ''); }
        if (color('s') === 'rgb(1,2,3)') log('style');
        if (color('a') === 'rgb(4,5,6)') log('attribute');
        setTimeout(function () {
          document.getElementById('out').textContent =
            ['script', 'handler', 'url', 'inserted', 'style', 'attribute'].filter(function (what) { return entries.indexOf(what) >= 0; }).join(' ') || 'none';
        }, 10);
        """;

    /// <summary>Two scripts with the nonce <c>a</c>, and everything inline without one. The second says what of that there has been.</summary>
    private const string Page =
        "<!DOCTYPE html><html><head><style>" + Style + "</style></head><body><div id=\"out\">nothing</div><script nonce=\"a\">" + First + "</script>" +
        "<p onclick=\"" + Handler + "\">x</p><i id=\"s\">x</i><i id=\"a\" style=\"" + Attribute + "\">x</i><script>" + Plain + "</script>" +
        "<script nonce=\"a\">" + Last + "</script></body></html>";

    /// <summary>The source that admits <paramref name="text"/>. A parser makes each CRLF, as a checkout on Windows has them here, a LF.</summary>
    private static string HashOf(string text) =>
        $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\n"))))}'";

    /// <summary>The policy with the hash of what is in braces: <c>{own}</c> is for the page's two scripts that have the nonce.</summary>
    private static string Hashed(string policy)
    {
        return policy.Replace("{own}", $"{HashOf(First)} {HashOf(Last)}").Replace("{script}", HashOf(Plain))
            .Replace("{handler}", HashOf(Handler)).Replace("{style}", HashOf(Style)).Replace("{attribute}", HashOf(Attribute));
    }

    /// <summary>What of the page's inline code and styles there is under <paramref name="policy"/>, as its server sends it.</summary>
    private static string Allowed(string policy, string page = Page)
    {
        const string url = "https://example.test/inline";
        var csp = CspFixture.CspOf(Hashed(policy));
        var scripts = ScriptExtractionService.ExtractAll(page, url, csp);
        using var session = new ScriptEngine { Csp = csp }.ExecuteInteractive([.. scripts.Scripts], [], page, url);

        // There is none when no script may run.
        return session is null ? "nothing" : PageProbe.OutOf(session.SettleLoadWindow(), decode: true);
    }

    private const string Scripts = "script handler url inserted";
    private const string Styles = "style attribute";

    [Theory]
    [InlineData("script-src 'unsafe-inline'", Scripts + " " + Styles)]
    [InlineData("script-src 'nonce-a' 'unsafe-inline'", Styles)]
    [InlineData("script-src 'UNSAFE-INLINE' 'NONCE-a'", Styles)]
    [InlineData("script-src {own} 'unsafe-inline'", Styles)]
    [InlineData("script-src {own} {script} 'unsafe-inline'", "script " + Styles)]
    [InlineData("script-src 'nonce-a' 'unsafe-inline' 'unsafe-hashes' {handler}", "handler " + Styles)]
    [InlineData("default-src 'nonce-a' 'unsafe-inline'", "none")]
    public void ItDoesNotCountNextToANonceOrAHash(string policy, string expected) => Assert.Equal(expected, Allowed(policy));

    /// <summary>For script, <c>'strict-dynamic'</c> is enough. It says nothing of styles.</summary>
    [Theory]
    [InlineData("script-src 'unsafe-inline' 'strict-dynamic'", "nothing")]
    [InlineData("script-src 'unsafe-inline'; script-src-attr 'unsafe-inline' 'strict-dynamic'", "script url inserted " + Styles)]
    [InlineData("style-src 'unsafe-inline' 'strict-dynamic'", Scripts + " " + Styles)]
    public void ItDoesNotCountNextToStrictDynamicForScript(string policy, string expected) => Assert.Equal(expected, Allowed(policy));

    /// <summary>What counts is what is next to it: in the one directive that is for the script, the handler or the style.</summary>
    [Theory]
    [InlineData("script-src 'nonce-a' 'unsafe-inline'; script-src-attr 'unsafe-inline'", "handler " + Styles)]
    [InlineData("script-src-elem 'nonce-a' 'unsafe-inline'; script-src-attr 'unsafe-inline'", "handler " + Styles)]
    [InlineData("script-src 'unsafe-inline'; script-src-attr 'nonce-b' 'unsafe-inline'", "script url inserted " + Styles)]
    [InlineData("default-src 'nonce-a' 'strict-dynamic'; script-src 'unsafe-inline'; style-src 'unsafe-inline'", Scripts + " " + Styles)]
    [InlineData("style-src 'nonce-a' 'unsafe-inline'; style-src-attr 'unsafe-inline'", Scripts + " attribute")]
    [InlineData("style-src 'unsafe-inline'; style-src-attr 'nonce-a' 'unsafe-inline'", Scripts + " style")]
    public void EachDirectiveIsReadByItself(string policy, string expected) => Assert.Equal(expected, Allowed(policy));

    /// <summary>A style element can have the nonce or a hash, and a style attribute a hash where there is <c>'unsafe-hashes'</c>.</summary>
    [Theory]
    [InlineData("style-src 'unsafe-inline'", Scripts + " " + Styles)]
    [InlineData("style-src 'nonce-a' 'unsafe-inline'", Scripts)]
    [InlineData("style-src {style} 'unsafe-inline'", Scripts + " style")]
    [InlineData("style-src {script} 'unsafe-inline'", Scripts)]
    [InlineData("style-src 'unsafe-inline' {attribute}", Scripts)]
    [InlineData("style-src 'unsafe-inline' 'unsafe-hashes' {attribute}", Scripts + " attribute")]
    [InlineData("style-src 'unsafe-hashes' {attribute}", Scripts + " attribute")]
    public void ItIsReadAlikeForStyles(string policy, string expected) => Assert.Equal(expected, Allowed(policy));

    /// <summary>A nonce or a hash that is not written as one is none.</summary>
    [Theory]
    [InlineData("'nonce-a_-+/=='", false)]
    [InlineData("'nonce-'", true)]
    [InlineData("'nonce-a", true)]
    [InlineData("nonce-a", true)]
    [InlineData("'nonce-!'", true)]
    [InlineData("'nonce-a==='", true)]
    [InlineData("'sha256-abc'", false)]
    [InlineData("'SHA384-abc'", false)]
    [InlineData("'sha512-abc='", false)]
    [InlineData("'sha256-'", true)]
    [InlineData("'sha1-abc'", true)]
    [InlineData("'unsafe-hashes'", true)]
    [InlineData("'report-sample'", true)]
    [InlineData("https://example.com", true)]
    public void ItCountsNextToAnythingElse(string source, bool counts) =>
        Assert.Equal(counts ? Scripts + " " + Styles : "nothing", Allowed($"script-src 'unsafe-inline' {source}; style-src 'unsafe-inline' {source}"));

    /// <summary>
    /// The hash of a script or a style is that of all its text. The bridge took the white space around a script away first, and
    /// one that is written over some lines ran by <c>'unsafe-inline'</c> alone.
    /// </summary>
    [Theory]
    [InlineData("\n  log('script');\n", "\n  log('script');\n", "script")]
    [InlineData("\r\nlog('script');\r\n", "\nlog('script');\n", "script")]
    [InlineData("\n  log('script');\n", "log('script');", "none")]
    public void AHashIsOfAllTheText(string script, string hashed, string expected) =>
        Assert.Equal(expected, Allowed(
            $"script-src 'nonce-a' 'unsafe-inline' {HashOf(hashed)}; style-src 'none'", Page.Replace(">" + Plain + "<", ">" + script + "<")));

    /// <summary>A policy that a frame's document declares is read alike.</summary>
    [Theory]
    [InlineData("'unsafe-inline'", "without with")]
    [InlineData("'nonce-a' 'unsafe-inline'", "with")]
    public void AFramesPolicyIsReadAlike(string sources, string expected)
    {
        using var session = new ScriptEngine().ExecuteInteractive(
            ["var pageOut = document.getElementById('out'), entries = []; addEventListener('message', function (e) { entries.push(e.data); pageOut.textContent = entries.join(' '); });"],
            [],
            $"<!DOCTYPE html><html><body><div id=\"out\"></div><iframe srcdoc=\"<meta http-equiv=Content-Security-Policy content=&quot;script-src {sources}&quot;>" +
            "<script>parent.postMessage('without', '*')</script><script nonce=a>parent.postMessage('with', '*')</script>\"></iframe></body></html>",
            "https://example.test/inline");

        Assert.Equal(expected, PageProbe.OutOf(session!.SettleLoadWindow()));
    }

    /// <summary>A host that asks whether the policy can block a style is told so wherever it does.</summary>
    [Theory]
    [InlineData("style-src 'unsafe-inline'", false)]
    [InlineData("style-src 'nonce-a' 'unsafe-inline'", true)]
    [InlineData("style-src-elem {style} 'unsafe-inline'; style-src-attr 'unsafe-inline'", true)]
    [InlineData("style-src-elem 'unsafe-inline'; style-src-attr 'nonce-a' 'unsafe-inline'", true)]
    [InlineData("script-src 'nonce-a' 'unsafe-inline'", false)]
    public void APolicyThatCanBlockAStyleSaysSo(string policy, bool affects) =>
        Assert.Equal(affects, CspFixture.CspOf(Hashed(policy)).AffectsStyles());
}
