using System.Collections.Concurrent;
using System.Net;
using System.Text;

using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Pages whose frames have frames, and what is said on them: the documents tell the page what happens to them with its
/// <c>say</c>, which they reach as <c>top.say</c>, or by a message where they may not. The frames of the page are called
/// <c>f</c>, those in them <c>g</c> and <c>h</c>, and <c>&lt;g&gt;</c> is said when the element <c>g</c> gets its <c>load</c>.
/// </summary>
internal static class NestedFramePage
{
    private const string PageUrl = "http://page.test/page";

    /// <summary>A script of a document, with <c>say</c>. Its declarations stay in it: every document shares one global object here.</summary>
    public static string Script(string code) =>
        "<script>(function () { function say(text) { try { top.say(text); } catch (e) { top.postMessage(text, '*'); } } " + code + " })();</script>";

    /// <summary>A script that says <paramref name="name"/> when it runs, and again when its document's window gets its <c>load</c>.</summary>
    public static string Tell(string name, string code = "") =>
        Script($"say('{name}'); addEventListener('load', function () {{ say('{name} load'); }}); {code}");

    /// <summary>What a script does some time after its window's <c>load</c>.</summary>
    public static string Later(string code, int after = 20) =>
        $"addEventListener('load', function () {{ setTimeout(function () {{ {code} }}, {after}); }});";

    /// <summary>The attribute with which a frame's element says that it got its <c>load</c>.</summary>
    public static string Loads(string id) => $"onload=\"try {{ top.say('&lt;{id}&gt;'); }} catch (e) {{ top.postMessage('&lt;{id}&gt;', '*'); }}\"";

    public static string Srcdoc(string id, string document, string attributes = "") =>
        $"<iframe id=\"{id}\" {Loads(id)} {attributes} srcdoc=\"{WebUtility.HtmlEncode(document)}\"></iframe>";

    public static string Src(string id, string url, string attributes = "") =>
        $"<iframe id=\"{id}\" {Loads(id)} {attributes} src=\"{WebUtility.HtmlEncode(url)}\"></iframe>";

    /// <summary><paramref name="text"/> as a JavaScript string that may stand in a script in markup.</summary>
    public static string Literal(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>
    /// What was said on a page with <paramref name="body"/> until it had settled, and what the network was asked for.
    /// </summary>
    /// <param name="script">The page's script, once it has been parsed.</param>
    /// <param name="site">
    /// Pages by their paths, those of another site with its host. A body that begins with <c>-&gt; </c> is a redirect to what
    /// follows, and a path that ends in <c>.xhtml</c> is served as XHTML.
    /// </param>
    public static (string Said, string[] Asked) Run(string body, string script = "", params (string Path, string Body)[] site) =>
        Run(body, script, static session => session.SettleLoadWindow(), site);

    /// <param name="html">What of the session to answer for: its markup once it has settled, or before.</param>
    public static (string Said, string[] Asked) Run(
        string body, string script, Func<InteractiveSession, string> html, params (string Path, string Body)[] site)
    {
        var page = $"<!DOCTYPE html><html><head></head><body><div id=\"out\"></div>{body}</body></html>";
        const string listen =
            "var said = [], out = document.getElementById('out');" +
            "function say(text) { said.push(text); out.textContent = said.join('|'); }" +
            "addEventListener('message', function (e) { say(e.data); }); addEventListener('load', function () { say('page load'); });";
        using var server = new Site(site);
        using var network = new BrowserNetworkSession(new() { Handler = server });
        using var session = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { Network = network, Cookies = network }))
            .ExecuteInteractive([listen + script], [], page, PageUrl)!;
        return (PageProbe.OutOf(html(session), decode: true), [.. server.Asked]);
    }

    private sealed class Site((string Path, string Body)[] pages) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            var host = url.Host == "page.test" ? string.Empty : url.Host;
            Asked.Enqueue(host + url.PathAndQuery);
            var body = pages.FirstOrDefault(page => page.Path == host + url.AbsolutePath).Body;
            var response = new HttpResponseMessage(body is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { RequestMessage = request };
            if (body?.StartsWith("-> ", StringComparison.Ordinal) == true)
            {
                response.StatusCode = HttpStatusCode.Found;
                response.Headers.Location = new Uri(body[3..], UriKind.Relative);
            }

            var type = url.AbsolutePath.EndsWith(".xhtml", StringComparison.Ordinal) ? "application/xhtml+xml" : "text/html";
            response.Content = new StringContent(body ?? string.Empty, Encoding.UTF8, type);
            return Task.FromResult(response);
        }
    }
}
