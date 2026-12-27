using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Internal.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The one resolver that every document's addresses go through (<see cref="UrlResolver"/>), and what a
/// <c>&lt;base href&gt;</c> makes of a document's URL (<see cref="HtmlBaseHref.ResolveDocumentBaseUrl"/>). What
/// each answers was measured in Chromium 159, but for the base in a document with no URL.
/// </summary>
public class UrlResolverTests
{
    [Theory]
    [InlineData("https://a.test/b/c?d#e", "x", "https://a.test/b/x")]
    [InlineData("https://a.test/b/c?d#e", "?q", "https://a.test/b/c?q")]
    [InlineData("https://a.test/b/c?d#e", "#h", "https://a.test/b/c?d#h")]
    [InlineData("https://a.test/b/c?d#e", "/abs", "https://a.test/abs")]
    [InlineData("https://a.test/b/c?d#e", "//host.test/p", "https://host.test/p")]
    [InlineData("https://a.test/b/c?d#e", "https://b.test/", "https://b.test/")]
    // An empty address is the base without its fragment.
    [InlineData("https://a.test/b/c?d#e", "", "https://a.test/b/c?d")]
    [InlineData("https://a.test/b/c?d#e", " ", "https://a.test/b/c?d")]
    // Only a fragment is relative to a base that has no path.
    [InlineData("data:text/html,a/b", "x", null)]
    [InlineData("data:text/html,a/b", "", null)]
    [InlineData("data:text/html,a/b", "/abs", null)]
    [InlineData("data:text/html,a/b", "//host.test/p", null)]
    [InlineData("data:text/html,a/b", "?q", null)]
    [InlineData("data:text/html,a/b", "#h", "data:text/html,a/b#h")]
    [InlineData("data:text/html,a/b", " #h", "data:text/html,a/b#h")]
    [InlineData("data:text/html,a/b", "https://b.test/", "https://b.test/")]
    [InlineData("about:blank", "x", null)]
    [InlineData("about:srcdoc", "#h", "about:srcdoc#h")]
    [InlineData("blob:https://a.test/1-2", "x", null)]
    // A scheme that a slash follows has one, whatever it is.
    [InlineData("file:///b/c.html", "x", "file:///b/x")]
    [InlineData("custom:/y/z", "x", "custom:/y/x")]
    [InlineData("", "x", null)]
    [InlineData(null, "https://b.test/", "https://b.test/")]
    public void AnAddressResolvesAgainstABaseThatHasAPath(string? baseUrl, string url, string? expected) =>
        Assert.Equal(expected, UrlResolver.Resolve(url, baseUrl)?.AbsoluteUri);

    private const string Page = "https://a.test/b/c?d";

    [Theory]
    [InlineData(Page, null, Page)]
    [InlineData(Page, "", Page)]
    [InlineData(Page, "sub/", "https://a.test/b/sub/")]
    [InlineData(Page, " /app/ ", "https://a.test/app/")]
    [InlineData(Page, "https://b.test/dir/", "https://b.test/dir/")]
    [InlineData(Page, "//cdn.test/x/", "https://cdn.test/x/")]
    [InlineData(Page, "about:blank", "about:blank")]
    // Not a document's base, by HTML.
    [InlineData(Page, "data:,x", Page)]
    [InlineData(Page, "javascript:0", Page)]
    // Relative to a document that nothing is relative to.
    [InlineData("data:text/html,a/b", "sub/", "data:text/html,a/b")]
    [InlineData("data:text/html,a/b", "//cdn.test/x/", "data:text/html,a/b")]
    [InlineData("data:text/html,a/b", "https://b.test/dir/", "https://b.test/dir/")]
    [InlineData("", "sub/", "")]
    [InlineData(null, "https://b.test/dir/", "https://b.test/dir/")]
    public void ABaseElementMovesADocumentsBaseUrl(string? documentUrl, string? baseHref, string expected) =>
        Assert.Equal(expected, HtmlBaseHref.ResolveDocumentBaseUrl(documentUrl, baseHref));
}
