using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Scripting;
using Reply = Broiler.HtmlBridge.Tests.LoopbackCookieServer.Reply;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Which Content-Security-Policy decides whether an event handler in an attribute runs in a frame: that of the document
/// the element is in.
/// </summary>
/// <remarks>
/// <para>
/// <b>It was the page's, in every frame.</b> A document that its server sent with a policy against inline script ran each
/// <c>onclick</c> in it, and one without a policy ran none in a page that had such a policy. Its scripts went by the right
/// one, but for those of a document without a response of its own (<c>srcdoc</c>, <c>data:</c>, <c>about:blank</c>) in a
/// frame in a frame: that took the page's policy too, and not the one of the document around it.
/// </para>
/// <para>
/// What the tests expect was measured in Chromium 159, over the same pages.
/// </para>
/// </remarks>
public class FrameHandlerPolicyTests
{
    /// <summary>Admits the scripts of these pages, which have the nonce, and no handler in an attribute.</summary>
    private const string Strict = "script-src 'nonce-a'";

    private const string Open = "script-src 'unsafe-inline'";

    private const string Paragraph = "<p onclick=\"top.postMessage('handler', '*')\">x</p>";

    /// <summary>A paragraph with a handler, and a script that clicks it and then says that it ran.</summary>
    private const string Clicked =
        Paragraph + "<script nonce=\"a\">document.querySelector('p').click(); top.postMessage('script', '*');</script>";

    /// <summary>The same, and a script without the nonce, to be put in an attribute that is in double quotes.</summary>
    private const string ClickedInAttribute =
        "<p onclick=top.postMessage('handler','*')>x</p><script nonce=a>document.querySelector('p').click(); top.postMessage('script', '*')</script>" +
        "<script>top.postMessage('no nonce', '*')</script>";

    private const string Frame = "<iframe id=\"f\" src=\"/frame\"></iframe>";

    private const string Log =
        "var pageOut = document.getElementById('out'), entries = []; function log(entry) { entries.push(entry); pageOut.textContent = entries.join('|'); }" +
        "addEventListener('message', function (e) { log(e.data); });" +
        // What the page does with the document of its frame d, and with the paragraph p in it.
        "function loaded(act) { addEventListener('load', function () { var d = document.getElementById('f').contentDocument; act(d, d.querySelector('p')); log('page'); }); }";

    /// <summary>What is in the log of a page once all has loaded.</summary>
    /// <param name="body">What is in the page: <see cref="Frame"/>, if it has the one that <paramref name="frame"/> is served to.</param>
    /// <param name="policy">The page's policy.</param>
    /// <param name="script">The page's script.</param>
    /// <param name="frame">The markup of <c>/frame</c>. There are also <c>/open</c> and <c>/strict</c>, with <see cref="Clicked"/>.</param>
    /// <param name="framePolicy">The policy that <c>/frame</c> is served with.</param>
    /// <param name="type">What <c>/frame</c> is served as.</param>
    private static string Logged(
        string body, string? policy = null, string script = "", string frame = "", string? framePolicy = null, string type = "text/html")
    {
        static Reply Served(string markup, string? policy, string type = "text/html") =>
            new(Body: markup, ContentType: type, Headers: policy is null ? null : [("Content-Security-Policy", policy)]);

        using var server = new LoopbackCookieServer();
        server.Map("/frame", Served(frame, framePolicy, type)).Map("/open", Served(Clicked, null)).Map("/strict", Served(Clicked, Strict));
        var engine = new ScriptEngine();
        if (policy is not null)
            engine.Csp = CspFixture.CspOf(policy);

        using var session = engine.ExecuteInteractive(
            [Log + script], [], $"<!DOCTYPE html><html><head></head><body><div id=\"out\">nothing</div>{body}</body></html>", server.LocalhostUrl("/page"));
        return PageProbe.OutOf(session!.SettleLoadWindow(), decode: true);
    }

    /// <summary>A document from the network goes by what its response says and what its markup adds to that, and never by the page's.</summary>
    [Theory]
    [InlineData(null, null, null, "handler|script")]
    [InlineData(null, Strict, null, "script")]
    [InlineData(null, null, Strict, "script")]
    [InlineData(null, Open, Strict, "script")]
    [InlineData(Strict, null, null, "handler|script")]
    [InlineData(Strict, Open, null, "handler|script")]
    [InlineData(Strict, Strict, null, "script")]
    [InlineData(null, "default-src 'self' 'nonce-a'", null, "script")]
    [InlineData(null, Open + "; script-src-attr 'none'", null, "script")]
    [InlineData(null, Strict + "; script-src-attr 'unsafe-inline'", null, "handler|script")]
    [InlineData(null, Strict + " 'unsafe-hashes' 'sha256-dz2XUz176Ku+mjHGB2sNxCoRv8fa8AdbmW5QrfnrG4k='", null, "handler|script")]
    public void ADocumentFromTheNetworkGoesByItsOwn(string? page, string? header, string? meta, string expected) =>
        Assert.Equal(expected, Logged(Frame, page, frame: (meta is null ? "" : CspFixture.Meta(meta)) + Clicked, framePolicy: header));

    /// <summary>One without a response goes by all that the document around it does, and by what its own markup adds.</summary>
    [Theory]
    [InlineData(null, "<iframe srcdoc=\"" + ClickedInAttribute + "\"></iframe>", "handler|script|no nonce")]
    [InlineData(Strict, "<iframe srcdoc=\"" + ClickedInAttribute + "\"></iframe>", "script")]
    [InlineData(Strict, "<iframe src=\"data:text/html," + ClickedInAttribute + "\"></iframe>", "script")]
    [InlineData(null, "<iframe srcdoc=\"<meta http-equiv=Content-Security-Policy content=&quot;" + Strict + "&quot;>" + ClickedInAttribute + "\"></iframe>", "script")]
    [InlineData(Strict, "<iframe srcdoc=\"<meta http-equiv=Content-Security-Policy content=&quot;" + Open + "&quot;>" + ClickedInAttribute + "\"></iframe>", "script")]
    public void ADocumentWithoutAResponseGoesByThePages(string? page, string frame, string expected) =>
        Assert.Equal(expected, Logged(frame, page));

    /// <summary>In a frame, the document around it is the frame's, and its policy is for the scripts as for the handlers.</summary>
    [Theory]
    [InlineData(null, Strict, "<iframe srcdoc=\"" + ClickedInAttribute + "\"></iframe>", "script")]
    [InlineData(null, Strict, "<iframe src=\"data:text/html," + ClickedInAttribute + "\"></iframe>", "script")]
    [InlineData(null, Strict, "<iframe srcdoc=\"<iframe srcdoc='" +
        "<p onclick=top.postMessage(&amp;quot;handler&amp;quot;,&amp;quot;*&amp;quot;)>x</p><script nonce=a>document.querySelector(&amp;quot;p&amp;quot;).click(); top.postMessage(&amp;quot;script&amp;quot;, &amp;quot;*&amp;quot;)</script>" +
        "<script>top.postMessage(&amp;quot;no nonce&amp;quot;, &amp;quot;*&amp;quot;)</script>'></iframe>\"></iframe>", "script")]
    [InlineData(Strict, null, "<iframe srcdoc=\"" + ClickedInAttribute + "\"></iframe>", "handler|script|no nonce")]
    [InlineData(null, Strict, "<iframe src=\"/open\"></iframe>", "handler|script")]
    [InlineData(Strict, null, "<iframe src=\"/strict\"></iframe>", "script")]
    [InlineData(null, Strict, "<iframe></iframe><script nonce=\"a\">addEventListener('load', function () { var d = document.querySelector('iframe').contentDocument;" +
        " d.body.innerHTML = '<p onclick=\"top.postMessage(1, \\'*\\')\">x</p>'; d.querySelector('p').click(); top.postMessage('script', '*'); });</script>", "script")]
    public void AFrameInAFrameGoesByTheOneAroundIt(string? page, string? around, string inner, string expected) =>
        Assert.Equal(expected, Logged(Frame, page, frame: $"<body>{inner}</body>", framePolicy: around));

    /// <summary>
    /// However the attribute came to be there. One that is refused leaves the handler that there was, and a script's own
    /// handler is no inline script.
    /// </summary>
    [Theory]
    [InlineData("<p>x</p>", "p.setAttribute('onclick', 'say(1)'); p.click(); say(p.onclick);", "null")]
    [InlineData("<p>x</p>", "p.setAttributeNS(null, 'onclick', 'say(1)'); p.click(); say(p.onclick);", "null")]
    [InlineData("<p>x</p>", "p.onclick = function () { say('property'); }; p.click(); p.setAttribute('onclick', 'say(1)'); p.click(); p.removeAttribute('onclick'); p.click(); say(p.onclick);", "property|property|null")]
    [InlineData("<p>x</p>", "p.outerHTML = '<p onclick=\"say(1)\">x</p>'; document.querySelector('p').click(); say('script');", "script")]
    [InlineData(Paragraph, "p.cloneNode(true).click(); say('script');", "script")]
    [InlineData("<p>x</p><template>" + Paragraph + "</template>", "var q = document.querySelector('template').content.querySelector('p'); q.click(); document.body.appendChild(q); q.click(); say('script');", "script")]
    [InlineData("<p>x</p>", "var r = p.appendChild(document.createElement('div')).attachShadow({ mode: 'open' }); r.innerHTML = '<b onclick=\"say(1)\">x</b>'; r.querySelector('b').click(); say('script');", "script")]
    [InlineData("<p>x</p>", "var m = document.implementation.createHTMLDocument('made'); m.body.innerHTML = '<b onclick=\"say(1)\">x</b>'; var b = m.querySelector('b'); b.click(); document.body.appendChild(b); b.click(); say('script');", "script")]
    public void AStrictFrameRunsNoHandlerThatIsAnAttribute(string markup, string script, string expected) =>
        Assert.Equal(expected, Logged(Frame, framePolicy: Strict, frame:
            $"<body>{markup}<script nonce=\"a\">function say(what) {{ top.postMessage(String(what), '*'); }} var p = document.querySelector('p'); {script}</script></body>"));

    /// <summary>A hash in the policy admits the one text: another in its place is refused, and the first stays.</summary>
    [Fact]
    public void ARefusedAttributeLeavesTheOneBefore() =>
        Assert.Equal("handler|handler", Logged(Frame,
            framePolicy: Strict + " 'unsafe-hashes' 'sha256-dz2XUz176Ku+mjHGB2sNxCoRv8fa8AdbmW5QrfnrG4k='",
            frame: $"<body>{Paragraph}<script nonce=\"a\">var p = document.querySelector('p'); p.click(); p.setAttribute('onclick', 'top.postMessage(1, \"*\")'); p.click();</script></body>"));

    /// <summary>The page's own refused attributes leave a script's handler, too.</summary>
    [Fact]
    public void ARefusedAttributeOfThePageLeavesAScriptsHandler() =>
        Assert.Equal("property|function", Logged("<p>x</p>", Strict,
            "var p = document.querySelector('p'); p.onclick = function () { log('property'); }; p.setAttribute('onclick', 'log(1)'); p.click(); log(typeof p.onclick);"));

    /// <summary>What counts is the document that the element is in, and not the one whose script sets the attribute or clicks.</summary>
    [Theory]
    [InlineData(null, Strict, Paragraph, "loaded(function (d, p) { p.click(); });", "page")]
    [InlineData(null, Strict, "<p>x</p>", "loaded(function (d, p) { p.setAttribute('onclick', 'top.log(1)'); p.click(); });", "page")]
    [InlineData(Strict, null, "<p>x</p>", "loaded(function (d, p) { p.setAttribute('onclick', 'top.log(1)'); p.click(); });", "1|page")]
    [InlineData(null, Strict, Paragraph, "loaded(function (d, p) { p.click(); document.body.appendChild(p); p.click(); });", "page")]
    [InlineData(Strict, null, "<p onclick=\"top.log(1)\">x</p>", "loaded(function (d, p) { p.click(); document.body.appendChild(p); p.click(); });", "1|1|page")]
    public void TheDocumentOfTheElementCounts(string? page, string? policy, string frame, string script, string expected) =>
        Assert.Equal(expected, Logged(Frame, page, script, frame, policy));

    /// <summary>The element of a frame is in the page, and so is its <c>onload</c>.</summary>
    [Theory]
    [InlineData(null, Strict, "onload|page")]
    [InlineData(Strict, null, "page")]
    public void TheElementOfAFrameIsOfThePage(string? page, string? policy, string expected) =>
        Assert.Equal(expected, Logged("<iframe id=\"f\" src=\"/frame\" onload=\"log('onload')\"></iframe>", page, "loaded(function () {});", "x", policy));

    /// <summary>Documents that run no script of their own have a policy as well, for what the page puts in them.</summary>
    [Theory]
    [InlineData(null, "<iframe id=\"f\"></iframe>", null, "", "1|page")]
    [InlineData(Strict, "<iframe id=\"f\"></iframe>", null, "", "page")]
    [InlineData(null, Frame, Strict, "", "page")]
    [InlineData(null, Frame, Strict, "text", "page")]
    [InlineData(Strict, Frame, null, "text", "1|page")]
    public void ADocumentWithoutScriptsHasOneToo(string? page, string body, string? policy, string text, string expected) =>
        Assert.Equal(expected, Logged(body, page,
            "loaded(function (d) { d.body.innerHTML = '<p onclick=\"top.log(1)\">x</p>'; d.querySelector('p').click(); });", text, policy, "text/plain"));

    /// <summary>The next document in a frame goes by its own policy.</summary>
    [Theory]
    [InlineData(Strict, "/open", "first|handler|script")]
    [InlineData(null, "/strict", "handler|first|script")]
    public void EachDocumentOfAFrameHasItsOwn(string? policy, string next, string expected) =>
        Assert.Equal(expected, Logged(Frame, framePolicy: policy, frame:
            $"<body>{Paragraph}<script nonce=\"a\">document.querySelector('p').click(); top.postMessage('first', '*'); location.href = '{next}';</script></body>"));

    [Theory]
    [InlineData(null, "handler|script")]
    [InlineData(Open + "; script-src-attr 'none'", "script")]
    public void AnXhtmlDocumentGoesByItsOwn(string? policy, string expected) =>
        Assert.Equal(expected, Logged(Frame, framePolicy: policy, type: "application/xhtml+xml", frame:
            $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>t</title></head><body>{Clicked}</body></html>"));
}
