using System.Net;
using System.Text;

using Broiler.HtmlBridge;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Which Content-Security-Policy decides whether an <c>on…</c> attribute in a frame is the handler of its element: those that
/// bind the document which the element is in.
/// </summary>
/// <remarks>
/// <para>
/// <b>The page's did, for every document.</b> The handlers of a frame ran that the frame's own policy forbids. And those of a
/// document from the network did not run when the page's policy forbade them, which does not bind such a document: only one
/// without a response of its own (<c>srcdoc</c>, <c>about:blank</c>, <c>data:</c>) inherits it.
/// </para>
/// <para>
/// Every expectation was measured in Chromium 159, with the same documents, headers and scripts. In a scene a handler says what
/// it is to the page, and <c>say</c> in a step does.
/// </para>
/// </remarks>
public class FrameEventHandlerPolicyTests
{
    private const string PageUrl = "https://example.test/";

    /// <summary>It lets the scripts run that have the nonce <c>a</c>, as those in these documents do, and no handler.</summary>
    private const string Nonce = "script-src 'nonce-a'";

    private const string Header = "header";
    private const string Meta = "meta";

    /// <summary>A paragraph whose handler says <paramref name="name"/>.</summary>
    private static string Paragraph(string name = "handler") => $"<p onclick=\"top.postMessage('{name}', '*')\">x</p>";

    /// <summary>A paragraph with a handler, and a script that clicks it.</summary>
    private static readonly string Clicked =
        Paragraph() + "<script nonce=\"a\">top.postMessage('script', '*'); document.querySelector('p').click();</script>";

    private static string Document(string body, string? policy = null) =>
        $"<!DOCTYPE html><html><head>{(policy is null ? "" : CspFixture.Meta(policy))}</head><body>{body}</body></html>";

    // ---------------------------------------------------------------------
    //  The frame's own policy, and the page's
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(null, "script | handler")]
    [InlineData(Nonce, "script")]
    [InlineData("script-src 'unsafe-inline'", "script | handler")]
    [InlineData("script-src 'none'", "")]
    [InlineData("default-src 'self'", "")]
    [InlineData("img-src 'none'", "script | handler")]
    [InlineData("script-src 'unsafe-inline'; script-src-attr 'none'", "script")]
    [InlineData("script-src 'nonce-a'; script-src-attr 'unsafe-inline'", "script | handler")]
    [InlineData("script-src 'nonce-a' 'unsafe-hashes' 'sha256-HASH'", "script | handler")]
    [InlineData("script-src 'nonce-a' 'sha256-HASH'", "script")]
    public void AFramesOwnPolicyJudgesItsHandlers(string? policy, string expected)
    {
        policy = policy?.Replace("HASH", Convert.ToBase64String(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("top.postMessage('handler', '*')"))));
        var page = Document("<iframe src=\"/frame\"></iframe>");

        Assert.Equal(expected, Said(page, network: new() { ["/frame"] = new(Document(Clicked), policy) }));
        Assert.Equal(expected, Said(page, network: new() { ["/frame"] = new(Document(Clicked, policy)) }));
    }

    /// <summary>And when the page sets it off, in an XHTML document too.</summary>
    [Theory]
    [InlineData("text/html", null, "handler | function")]
    [InlineData("text/html", Nonce, "object")]
    [InlineData("application/xhtml+xml", null, "handler | function")]
    [InlineData("application/xhtml+xml", Nonce, "object")]
    public void SoItDoesWhenThePageClicks(string type, string? policy, string expected)
    {
        var page = Document("<iframe src=\"/frame\"></iframe>");
        const string click = "var p = doc().querySelector('p'); p.click(); say(typeof p.onclick);";
        string Xhtml(string head) => $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head>{head}</head><body>{Paragraph()}</body></html>";
        var isXhtml = type != "text/html";

        Assert.Equal(expected, Said(page, network: new()
        {
            ["/frame"] = new(isXhtml ? Xhtml("") : Document(Paragraph()), policy, type),
        }, steps: click));
        Assert.Equal(expected, Said(page, network: new()
        {
            ["/frame"] = new(
                isXhtml ? Xhtml(policy is null ? "" : CspFixture.Meta(policy).Replace(">", "/>")) : Document(Paragraph(), policy), Type: type),
        }, steps: click));
    }

    /// <summary>
    /// The page's policy binds a frame's document that has no response of its own, and none that has one, of whichever origin.
    /// </summary>
    [Theory]
    [InlineData(Header, null, "script | handler", "script | handler")]
    [InlineData(Header, Nonce, "script | handler", "script")]
    [InlineData(Header, "script-src 'none'", "script | handler", "")]
    [InlineData(Header, "script-src 'unsafe-inline'", "script | handler", "script | handler")]
    [InlineData(Header, "script-src 'unsafe-inline'; script-src-attr 'none'", "script | handler", "script")]
    [InlineData(Meta, Nonce, "script | handler", "script")]
    [InlineData(Meta, "script-src 'none'", "script | handler", "")]
    [InlineData(Meta, "script-src 'unsafe-inline'", "script | handler", "script | handler")]
    [InlineData(Meta, "script-src 'unsafe-inline'; script-src-attr 'none'", "script | handler", "script")]
    public void ThePagesPolicyJudgesThoseOfADocumentThatInheritsIt(string delivery, string? policy, string network, string inherited)
    {
        string SaidWith(string frame) => Said(
            Document(frame, delivery == Meta ? policy : null), delivery == Header ? policy : null, new() { ["/frame"] = new(Document(Clicked)) });

        Assert.Equal(network, SaidWith("<iframe src=\"/frame\"></iframe>"));
        Assert.Equal(network, SaidWith("<iframe src=\"https://other.test/frame\"></iframe>"));
        Assert.Equal(inherited, SaidWith($"<iframe srcdoc=\"{WebUtility.HtmlEncode(Document(Clicked))}\"></iframe>"));
        Assert.Equal(inherited, SaidWith($"<iframe src=\"data:text/html,{Uri.EscapeDataString(Document(Clicked))}\"></iframe>"));
    }

    /// <summary>A document that inherits a policy and declares one is bound by both.</summary>
    [Theory]
    [InlineData(null, Nonce, "script")]
    [InlineData("script-src 'unsafe-inline'", Nonce, "script")]
    [InlineData(Nonce, "script-src 'unsafe-inline'", "script")]
    [InlineData("script-src 'unsafe-inline'", "script-src 'unsafe-inline'", "script | handler")]
    public void BothJudgeThoseOfADocumentThatDeclaresOneToo(string? pages, string declared, string expected)
    {
        var frame = $"<iframe srcdoc=\"{WebUtility.HtmlEncode(Document(Clicked, declared))}\"></iframe>";

        Assert.Equal(expected, Said(Document(frame), pages));
        Assert.Equal(expected, Said(Document(frame, pages)));
    }

    // ---------------------------------------------------------------------
    //  Each of the rest has four outcomes: with no policy at all, with one on the frame's document, on the page, and on both
    // ---------------------------------------------------------------------

    /// <summary>
    /// The policy of the element's document judges an attribute that a script sets, whichever document's script that is. One that
    /// it refuses leaves the handler there was.
    /// </summary>
    [Theory]
    [InlineData("var p = doc().querySelector('p'); p.setAttribute('onclick', \"top.postMessage('set', '*')\"); p.click(); say(typeof p.onclick);",
        "set | function", "object", "set | function", "object")]
    [InlineData("var p = doc().querySelector('p'); p.setAttributeNS(null, 'onclick', \"top.postMessage('set', '*')\"); p.click(); say(typeof p.onclick);",
        "set | function", "object", "set | function", "object")]
    [InlineData("var p = doc().createElement('p'); p.setAttribute('onclick', \"top.postMessage('set', '*')\"); p.click(); say(typeof p.onclick);",
        "set | function", "object", "set | function", "object")]
    [InlineData("doc().body.innerHTML = \"<b onclick=\\\"top.postMessage('set', '*')\\\">\"; doc().querySelector('b').click();", "set", "", "set", "")]
    [InlineData("var p = doc().querySelector('p'); p.onclick = function () { say('property'); }; p.click();" +
                " p.setAttribute('onclick', \"top.postMessage('set', '*')\"); p.click(); say(typeof p.onclick);",
        "property | set | function", "property | property | function", "property | set | function", "property | property | function")]
    public void AnAttributeThatThePageSetsInTheFrame(string step, string neither, string frames, string pages, string both) =>
        EachWay(Paragraph(), [step], neither, frames, pages, both);

    [Fact]
    public void AnAttributeThatTheFrameSets() => EachWay(
        "<p>x</p><script nonce=\"a\">var p = document.querySelector('p'); p.setAttribute('onclick', \"top.postMessage('set', '*')\"); p.click();" +
        " top.postMessage(typeof p.onclick, '*');</script>",
        [], "set | function", "object", "set | function", "object");

    /// <summary>A document of the network's that has no script, or is no HTML, is bound by its own policy as well, and not by the page's.</summary>
    [Theory]
    [InlineData("", "text/html")]
    [InlineData("text", "text/plain")]
    public void InADocumentWithoutMarkup(string content, string type)
    {
        const string step = "doc().body.innerHTML = \"<p onclick=\\\"top.postMessage('handler', '*')\\\">\"; doc().querySelector('p').click();";

        EachWay(content, [step], "handler", "", "handler", "", type);
    }

    /// <summary>An <c>about:blank</c> frame has the page's policy.</summary>
    [Theory]
    [InlineData(null, "handler")]
    [InlineData(Nonce, "")]
    public void InABlankFrame(string? policy, string expected)
    {
        const string step = "doc().body.innerHTML = \"<p onclick=\\\"top.postMessage('handler', '*')\\\">\"; doc().querySelector('p').click();";

        foreach (var frame in new[] { "<iframe></iframe>", "<iframe src=\"about:blank\"></iframe>" })
        {
            Assert.Equal(expected, Said(Document(frame), policy, steps: step));
            Assert.Equal(expected, Said(Document(frame, policy), steps: step));
        }
    }

    /// <summary>A frame in a frame inherits the policy of the frame around it, and not the page's.</summary>
    [Fact]
    public void InAFrameInTheFrame()
    {
        EachWay($"<iframe srcdoc=\"{WebUtility.HtmlEncode(Clicked)}\"></iframe>", [], "script | handler", "script", "script | handler", "script");
        EachWay("<iframe></iframe>",
            ["var d = doc().querySelector('iframe').contentDocument; d.body.innerHTML = \"<p onclick=\\\"top.postMessage('handler', '*')\\\">\"; d.querySelector('p').click();"],
            "handler", "", "handler", "");
    }

    // ---------------------------------------------------------------------
    //  Documents without a window, and elements that go from one document to another
    // ---------------------------------------------------------------------

    private const string Made = ".implementation.createHTMLDocument(''); d.body.innerHTML = \"<p onclick=\\\"top.postMessage('made', '*')\\\">\"; var p = d.querySelector('p');";

    /// <summary>
    /// A document that a script made runs no handler. An element of it has one once it is in a document that has a window, if
    /// that one's policy lets it, whoever made the other.
    /// </summary>
    [Theory]
    [InlineData("var d = document" + Made + " p.click(); say(typeof p.onclick);", "object", "object", "object", "object")]
    [InlineData("var d = doc()" + Made + " p.click(); say(typeof p.onclick);", "object", "object", "object", "object")]
    [InlineData("var d = document" + Made + " document.body.appendChild(p); p.click(); say(typeof p.onclick);",
        "made | function", "made | function", "object", "object")]
    [InlineData("var d = doc()" + Made + " document.body.appendChild(p); p.click(); say(typeof p.onclick);",
        "made | function", "made | function", "object", "object")]
    [InlineData("var d = document" + Made + " doc().body.appendChild(p); p.click(); say(typeof p.onclick);",
        "made | function", "object", "made | function", "object")]
    [InlineData("var d = doc()" + Made + " doc().body.appendChild(p); p.click(); say(typeof p.onclick);",
        "made | function", "object", "made | function", "object")]
    public void InADocumentThatAScriptMade(string step, string neither, string frames, string pages, string both) =>
        EachWay("", [step], neither, frames, pages, both);

    /// <summary>So it is for the frame's own script. A handler that something has looked for there is gone for good.</summary>
    [Theory]
    [InlineData("document.body.appendChild(p); p.click(); top.postMessage(typeof p.onclick, '*');", "made | function", "object")]
    [InlineData("p.click(); document.body.appendChild(p); p.click(); top.postMessage(typeof p.onclick, '*');", "object", "object")]
    public void InADocumentThatTheFramesScriptMade(string then, string allowed, string forbidden) => EachWay(
        "<script nonce=\"a\">var d = document" + Made + then + "</script>", [], allowed, forbidden, allowed, forbidden);

    /// <summary>What a script puts in the frame of a template there goes by the frame's policy.</summary>
    [Fact]
    public void OfATemplatesCopy() => EachWay(
        $"<template>{Paragraph()}</template>" +
        "<script nonce=\"a\">var p = document.querySelector('template').content.cloneNode(true).querySelector('p');" +
        " document.body.appendChild(p); p.click(); top.postMessage(typeof p.onclick, '*');</script>",
        [], "handler | function", "object", "handler | function", "object");

    /// <summary>An element is judged where it gets its handler, and where that is first used, but not after that.</summary>
    [Theory]
    [InlineData("var p = document.createElement('p'); p.setAttribute('onclick', \"top.postMessage('set', '*')\"); doc().body.appendChild(p); p.click(); say(typeof p.onclick);",
        "set | function", "object", "object", "object")]
    [InlineData("var p = document.createElement('p'); p.setAttribute('onclick', \"top.postMessage('set', '*')\"); p.click(); doc().body.appendChild(p); p.click(); say(typeof p.onclick);",
        "set | set | function", "set | set | function", "object", "object")]
    [InlineData("var p = doc().querySelector('p'); document.body.appendChild(p); p.click(); say(typeof p.onclick);",
        "handler | function", "object", "object", "object")]
    [InlineData("var p = doc().querySelector('p'); p.click(); document.body.appendChild(p); p.click(); say(typeof p.onclick);",
        "handler | handler | function", "object", "handler | handler | function", "object")]
    [InlineData("var p = document.importNode(doc().querySelector('p'), true); p.click(); say(typeof p.onclick);",
        "handler | function", "handler | function", "object", "object")]
    public void OfAnElementThatGoesToAnotherDocument(string step, string neither, string frames, string pages, string both) =>
        EachWay(Paragraph(), [step], neither, frames, pages, both);

    // ---------------------------------------------------------------------
    //  Sandboxed frames, and frames that navigate
    // ---------------------------------------------------------------------

    /// <summary>A frame sandboxed without <c>allow-scripts</c> runs none, whatever its policy says, also of an attribute that the page sets.</summary>
    [Theory]
    [InlineData("allow-same-origin", "object | object")]
    [InlineData("allow-same-origin allow-scripts", "handler | function | set | function")]
    public void InASandboxedFrame(string sandbox, string expected)
    {
        const string step =
            "var p = doc().querySelector('p'); p.click(); say(typeof p.onclick);" +
            " p.setAttribute('onclick', \"top.postMessage('set', '*')\"); p.click(); say(typeof p.onclick);";

        Assert.Equal(expected, Said(Document($"<iframe sandbox=\"{sandbox}\" src=\"/frame\"></iframe>"),
            network: new() { ["/frame"] = new(Document(Paragraph()), "script-src 'unsafe-inline'") }, steps: step));
        Assert.Equal(expected, Said(Document($"<iframe sandbox=\"{sandbox}\" srcdoc=\"{WebUtility.HtmlEncode(Paragraph())}\"></iframe>"), steps: step));
    }

    private const string Click = "doc().querySelector('p').click();";
    private const string Fill = "doc().body.innerHTML = \"<p onclick=\\\"top.postMessage('filled', '*')\\\">\"; ";

    /// <summary>
    /// What a frame is sent to has policies of its own: those of its response, or, without one, those of the document whose
    /// script sent it there.
    /// </summary>
    [Theory]
    [InlineData("frame().src = '/free';", Click, "free", "free", "free", "free")]
    [InlineData("frame().contentWindow.location.href = '/free';", Click, "free", "free", "free", "free")]
    [InlineData("frame().src = '/strict';", Click, "", "", "", "")]
    [InlineData("frame().src = 'about:blank';", Fill + Click, "filled", "filled", "", "")]
    [InlineData("frame().contentWindow.location.href = 'about:blank';", Fill + Click, "filled", "filled", "", "")]
    [InlineData("frame().srcdoc = \"<p onclick=\\\"top.postMessage('srcdoc', '*')\\\">\";", Click, "srcdoc", "srcdoc", "", "")]
    [InlineData("frame().contentWindow.postMessage('about:blank', '*');", Fill + Click, "filled", "", "filled", "")]
    [InlineData("frame().contentWindow.postMessage('/free', '*');", Click, "free", "free", "free", "free")]
    public void InAFrameThatNavigates(string go, string then, string neither, string frames, string pages, string both) =>
        EachWay(Going, [go, then], neither, frames, pages, both);

    /// <summary>A reload keeps them.</summary>
    [Fact]
    public void InAFrameThatNavigatesAndIsReloaded() => EachWay(Going,
        ["frame().contentWindow.postMessage('about:blank', '*');", "frame().contentWindow.location.reload();", Fill + Click],
        "filled", "", "filled", "");

    /// <summary>An element of a document that its frame has replaced has no handler any more, nor gets one, there or in the page.</summary>
    [Theory]
    [InlineData("kept.click(); say(typeof kept.onclick);")]
    [InlineData("kept.setAttribute('onclick', \"top.postMessage('set', '*')\"); kept.click(); say(typeof kept.onclick);")]
    [InlineData("document.body.appendChild(kept); kept.click(); say(typeof kept.onclick);")]
    [InlineData("say(typeof kept.onclick); document.body.appendChild(kept); kept.click();")]
    [InlineData("kept.setAttribute('onclick', \"top.postMessage('set', '*')\"); document.body.appendChild(kept); kept.click(); say(typeof kept.onclick);")]
    public void OfAnElementWhoseDocumentIsGone(string then) => EachWay(
        Paragraph(), ["window.kept = doc().querySelector('p'); frame().src = '/free';", then], "object", "object", "object", "object");

    // A frame that goes where it is told to, by its own script.
    private static readonly string Going =
        Paragraph() + "<script nonce=\"a\">addEventListener('message', function (e) { location.href = e.data; });</script>";

    /// <summary>
    /// Plays <paramref name="steps"/> on a page with a frame of its origin that shows <paramref name="body"/>: with no policy, with
    /// <see cref="Nonce"/> on the frame's document, in its header, on the page, in a <c>&lt;meta&gt;</c>, and on both.
    /// </summary>
    private static void EachWay(string body, string[] steps, string neither, string frames, string pages, string both, string type = "text/html")
    {
        foreach (var (pagePolicy, framePolicy, expected) in new[] { (null, null, neither), (null, Nonce, frames), (Nonce, null, pages), (Nonce, Nonce, both) })
        {
            Assert.Equal(expected, Said(Document("<iframe src=\"/frame\"></iframe>", pagePolicy), network: new()
            {
                ["/frame"] = new(type == "text/html" && body.Length > 0 ? Document(body) : body, framePolicy, type),
                ["/free"] = new(Document(Paragraph("free"))),
                ["/strict"] = new(Document(Paragraph("strict")), Nonce),
            }, steps: steps));
        }
    }

    /// <summary>What the network answers, with which <c>Content-Security-Policy</c> header.</summary>
    private sealed record Response(string Body, string? Policy = null, string Type = "text/html");

    /// <summary>
    /// Loads <paramref name="page"/>, which came with the policy <paramref name="header"/>, plays <paramref name="steps"/> on it, one
    /// after the other, and answers what was said.
    /// </summary>
    private static string Said(string page, string? header = null, Dictionary<string, Response>? network = null, params string[] steps)
    {
        // These are the host's, so no policy judges them.
        const string helpers =
            "function say(text) { top.postMessage(String(text), '*'); }" +
            "function frame() { return document.querySelector('iframe'); }" +
            "function doc() { return frame().contentDocument; }";
        const string listen =
            "var heard = []; addEventListener('message', function (e) { heard.push(e.data); document.documentElement.setAttribute('data-said', heard.join(' | ')); });";
        var play =
            $"(function (steps) {{ function next() {{ var step = steps.shift(); if (!step) return; try {{ step(); }} catch (e) {{ say('threw ' + e); }} setTimeout(next, 20); }}" +
            $" addEventListener('load', function () {{ setTimeout(next, 20); }}); }})([{string.Join(", ", steps.Select(static step => $"function () {{ {step} }}"))}]);";

        using var site = new Site(network ?? []);
        using var profile = new BrowserNetworkSession(new() { Handler = site });
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { Network = profile, Cookies = profile })) { Csp = CspFixture.Csp(header) };
        using var session = engine.ExecuteInteractive([helpers + listen, play], [], page, PageUrl)!;
        session.SettleLoadWindow();
        return session.CurrentDocument().DocumentElement!.GetAttribute("data-said") ?? "";
    }

    private sealed class Site(Dictionary<string, Response> network) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = network.GetValueOrDefault(request.RequestUri!.AbsolutePath) ?? new("<p>another document</p>");
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(answer.Body, Encoding.UTF8, answer.Type),
            };
            if (answer.Policy is { } policy)
                response.Headers.TryAddWithoutValidation("Content-Security-Policy", policy);
            return Task.FromResult(response);
        }
    }
}
