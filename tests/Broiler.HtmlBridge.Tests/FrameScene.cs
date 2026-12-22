using System.Collections.Concurrent;
using System.Drawing;
using System.Net;
using System.Text;

using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page at <see cref="PageUrl"/> with a frame, on a network that answers everything and notes what it was asked for.
/// Both report with <c>say</c>, a <c>postMessage</c> to the page, which a frame of any origin may send.
/// </summary>
internal sealed class FrameScene : IDisposable
{
    public const string PageUrl = "https://bank.test/account/4711?token=abc";

    // The kinds of frame.
    public const string SameOrigin = "of the page's origin";
    public const string OtherOrigin = "of another origin";
    public const string Srcdoc = "srcdoc";
    public const string SandboxedSrcdoc = "sandboxed srcdoc";
    public const string Data = "data:";
    public const string SandboxedData = "sandboxed data:";
    public const string SameOriginXhtml = "XHTML of the page's origin";
    public const string OtherOriginXhtml = "XHTML of another origin";
    public const string DataXhtml = "XHTML data:";
    public const string SandboxedDataXhtml = "sandboxed XHTML data:";

    /// <summary>The helpers of the page and of each frame. <c>link</c> is what a link to an address says it names.</summary>
    private const string Helpers =
        "function say(text) { top.postMessage(String(text), '*'); }" +
        "function make(tag, attribute, value) { var e = document.createElement(tag); e.setAttribute(attribute, value); return e; }" +
        "function link(address, d) { var a = (d || document).createElement('a'); a.setAttribute('href', address); return a.href; }" +
        "function attempt(call) { try { return call(); } catch (e) { return 'threw ' + e.name; } }";

    private readonly Site _site;
    private readonly BrowserNetworkSession _network;

    /// <param name="kind">The kind of frame, <c>#frame</c>, the page has after <paramref name="pageBody"/>.</param>
    /// <param name="frame">What the frame shows: a <see cref="Document"/> or an <see cref="Xhtml"/> one.</param>
    /// <param name="pageHead">What the page has in its head.</param>
    /// <param name="pageBody">What the page has in its body ahead of the frame.</param>
    /// <param name="pageScript">The page's script, once the frame has been loaded.</param>
    /// <param name="boxes">Where the elements they name by id are laid out, if anything is.</param>
    public FrameScene(
        string kind, string frame, string pageHead = "", string pageBody = "", string pageScript = ";", Dictionary<string, RectangleF>? boxes = null)
    {
        _site = new Site(frame);
        _network = new BrowserNetworkSession(new() { Handler = _site });
        var page = $"<!DOCTYPE html><html><head>{pageHead}</head><body><div id=\"out\"></div>{pageBody}" +
                   $"<iframe id=\"frame\" {Attributes(kind, frame)}></iframe></body></html>";
        const string listen =
            "var heard = []; addEventListener('message', function (e) { heard.push(e.data); document.getElementById('out').textContent = heard.join('\\n'); });";
        // The page's own modules, which give it, and with it the frame, a module loader.
        var modules = ScriptExtractionService.ExtractAll(page, PageUrl).ModuleRoots;
        Session = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            Network = _network,
            Cookies = _network,
            LayoutViewFactory = boxes is null ? null : () => new DeclaredFrameLayoutView(boxes),
        })).ExecuteInteractive([listen + Helpers, "document.getElementById('frame').contentWindow;", pageScript], [], page, PageUrl, modules)!;
        Session.SettleLoadWindow();
    }

    public InteractiveSession Session { get; }

    /// <summary>What was said so far, a line for each message.</summary>
    public string Said => PageProbe.OutOf(Session.SettleLoadWindow(), decode: true);

    /// <summary>What the network was asked for besides the frame's own document, in order.</summary>
    public string[] Asked => [.. _site.Asked.Where(url => !url.Contains("/frames/inner.", StringComparison.Ordinal) || !url.EndsWith("html?f", StringComparison.Ordinal))];

    /// <summary>An HTML document whose script has the <see cref="Helpers"/>.</summary>
    public static string Document(string script, string head = "", string body = "") =>
        $"<!DOCTYPE html><html><head>{head}</head><body>{body}<script>(function () {{{Helpers}{script}}})();</script></body></html>";

    /// <summary>The same as XHTML, for the kinds of frame that are.</summary>
    public static string Xhtml(string script, string head = "", string body = "") =>
        $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head>{head}</head><body>{body}" +
        $"<script><![CDATA[(function () {{{Helpers}{script}}})();]]></script></body></html>";

    /// <summary>The attributes of an <c>iframe</c> of <paramref name="kind"/> that shows <paramref name="document"/>.</summary>
    public static string Attributes(string kind, string document) => kind switch
    {
        SameOrigin => "src=\"/frames/inner.html?f\"",
        OtherOrigin => "src=\"https://other.test/frames/inner.html?f\"",
        Srcdoc => $"srcdoc=\"{WebUtility.HtmlEncode(document)}\"",
        SandboxedSrcdoc => $"sandbox=\"allow-scripts\" srcdoc=\"{WebUtility.HtmlEncode(document)}\"",
        Data => $"src=\"data:text/html,{Uri.EscapeDataString(document)}\"",
        SandboxedData => $"sandbox=\"allow-scripts\" src=\"data:text/html,{Uri.EscapeDataString(document)}\"",
        SameOriginXhtml => "src=\"/frames/inner.xhtml?f\"",
        OtherOriginXhtml => "src=\"https://other.test/frames/inner.xhtml?f\"",
        DataXhtml => $"src=\"data:application/xhtml+xml,{Uri.EscapeDataString(document)}\"",
        SandboxedDataXhtml => $"sandbox=\"allow-scripts\" src=\"data:application/xhtml+xml,{Uri.EscapeDataString(document)}\"",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public void Dispose()
    {
        Session.Dispose();
        _network.Dispose();
        _site.Dispose();
    }

    private sealed class Site(string frame) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Enqueue(request.RequestUri!.AbsoluteUri);
            var path = request.RequestUri.AbsolutePath;
            var (body, type) = path switch
            {
                "/frames/inner.html" => (frame, "text/html"),
                "/frames/inner.xhtml" => (frame, "application/xhtml+xml"),
                _ when path.EndsWith(".css", StringComparison.Ordinal) => ("p { color: rgb(1, 2, 3) }", "text/css"),
                _ when path.EndsWith(".js", StringComparison.Ordinal) => ("top.postMessage('ran " + path + "', '*');", "text/javascript"),
                _ => ("<p>another document</p>", "text/html"),
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body, Encoding.UTF8, type) };
            response.Headers.TryAddWithoutValidation("Access-Control-Allow-Origin", "*");
            return Task.FromResult(response);
        }
    }
}
