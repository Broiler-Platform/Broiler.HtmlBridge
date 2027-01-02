using System.Net;

using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Scripting;
using Reply = Broiler.HtmlBridge.Tests.LoopbackCookieServer.Reply;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The <c>onload</c> of the <c>&lt;body&gt;</c> of a frame's document, which is the handler of the frame's window.
/// </summary>
/// <remarks>
/// <para>
/// <b>It never ran.</b> A <c>load</c> listener that the frame's script added did, and the page's own <c>&lt;body onload&gt;</c>.
/// The frame's was kept as a handler of its body, where nothing fires <c>load</c>, and a frame without a script did not
/// even have a window to fire it at.
/// </para>
/// <para>
/// What the tests expect was measured in Chromium 159, over the same pages.
/// </para>
/// </remarks>
public class FrameBodyLoadTests
{
    /// <summary>The page's log, which a frame of its origin writes to with <c>parent.log(…)</c> and any other with a message.</summary>
    private const string Log =
        "var pageOut = document.getElementById('out'), entries = []; function log(entry) { entries.push(entry); pageOut.textContent = entries.join('|'); }" +
        "addEventListener('message', function (e) { log(e.data); });";

    private static string Srcdoc(string markup, string attributes = "") =>
        $"<iframe {attributes} srcdoc=\"{WebUtility.HtmlEncode(markup)}\"></iframe>";

    /// <summary>What is in the log of a page with <paramref name="frames"/> once all has loaded.</summary>
    private static string Logged(
        string frames, string script = "", string body = "", string url = "https://example.test/page", string? policy = null)
    {
        var engine = new ScriptEngine();
        if (policy is not null)
        {
            engine.Csp = new ContentSecurityPolicy();
            engine.Csp.Parse(policy);
        }

        using var session = engine.ExecuteInteractive(
            [Log + script], [], $"<!DOCTYPE html><html><head></head><body {body}><div id=\"out\">nothing</div>{frames}</body></html>", url);
        return PageProbe.OutOf(session!.SettleLoadWindow(), decode: true);
    }

    [Theory]
    [InlineData("<body onload=\"parent.postMessage('attribute', '*')\"><script>addEventListener('load', () => parent.postMessage('listener', '*'))</script></body>", "attribute|listener")]
    [InlineData("<body onload=\"parent.log('attribute')\">x</body>", "attribute")]
    [InlineData("<BODY ONLOAD=\"parent.log('attribute') // the end\">x</BODY>", "attribute")]
    [InlineData("<head><script>var who = 'frame'; function start() { parent.log('start ' + who); }</script></head><body onload=\"start()\">x</body>", "start frame")]
    [InlineData("<body onload=\"parent.log([this === window, event.type, event.target === document, event.currentTarget === window, event.eventPhase, event.bubbles, event.cancelable, document.readyState].join(' '))\">x</body>", "true load true true 2 false false complete")]
    [InlineData("<body onload=\"parent.log('attribute'); throw new Error('x')\"><script>addEventListener('load', function () { parent.log('listener'); });</script></body>", "attribute|listener")]
    [InlineData("<body onload=\"parent.log('attribute'); event.stopImmediatePropagation()\"><script>addEventListener('load', function () { parent.log('listener'); });</script></body>", "attribute")]
    public void ItRunsWhenTheFrameHasLoaded(string frame, string expected) => Assert.Equal(expected, Logged(Srcdoc(frame)));

    /// <summary>It comes where the tag is among the scripts: after the listeners of those in the head and before those of the body's.</summary>
    [Theory]
    [InlineData("<head><script>addEventListener('load', function () { parent.log('head listener'); });</script></head><body onload=\"parent.log('attribute')\"><script>addEventListener('load', function () { parent.log('body listener'); });</script></body>", "head listener|attribute|body listener")]
    [InlineData("<head><script type=\"text/template\">x</script><script defer src=\"data:text/javascript,addEventListener('load', function () { parent.log('deferred listener'); })\"></script><script>parent.log('head ' + onload);</script></head><body onload=\"parent.log('attribute')\"><script>parent.log('body ' + typeof onload);</script></body>", "head null|body function|attribute|deferred listener")]
    [InlineData("<head><script>window.onload = function () { parent.log('head'); };</script></head><body onload=\"parent.log('attribute')\">x</body>", "attribute")]
    public void ItIsSetWhereTheTagIs(string frame, string expected) => Assert.Equal(expected, Logged(Srcdoc(frame)));

    /// <summary>It is <c>window.onload</c>, which <c>document.body.onload</c> is too, on any body of the document.</summary>
    [Theory]
    [InlineData("<body onload=\"parent.log('ran')\"><script>parent.log([typeof window.onload, window.onload === document.body.onload, onload === window.onload].join(' '));</script></body>", "function true true|ran")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>addEventListener('load', function () { parent.log('listener'); }); window.onload = function () { parent.log('script'); };</script></body>", "script|listener")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>document.body.onload = function () { parent.log('script'); }; parent.log(window.onload === document.body.onload);</script></body>", "true|script")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>window.onload = null; addEventListener('load', function () { parent.log('listener ' + document.body.onload); });</script></body>", "listener null")]
    [InlineData("<body><script>addEventListener('load', function () { parent.log('listener'); }); document.body.setAttribute('onload', 'parent.log(1)');</script></body>", "listener|1")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>addEventListener('load', function () { parent.log('listener'); }); document.body.setAttribute('onload', 'parent.log(1)');</script></body>", "1|listener")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>addEventListener('load', function () { parent.log('listener'); }); document.body.removeAttribute('onload');</script></body>", "listener")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>document.body.removeAttribute('onload'); addEventListener('load', function () { parent.log('listener'); }); document.body.setAttribute('onload', 'parent.log(1)');</script></body>", "listener|1")]
    [InlineData("<body><script>var b = document.createElement('body'); b.onload = function () { parent.log('created'); }; parent.log(window.onload === b.onload);</script></body>", "true|created")]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>document.body.remove();</script></body>", "attribute")]
    public void ItIsTheHandlerOfTheWindow(string frame, string expected) => Assert.Equal(expected, Logged(Srcdoc(frame)));

    /// <summary>So nothing that is fired at the body reaches it, and the body does not hear the window.</summary>
    [Theory]
    [InlineData("<body onload=\"parent.log('attribute')\"><script>document.body.addEventListener('load', function () { parent.log('body'); }); document.addEventListener('load', function () { parent.log('document'); });</script></body>", "attribute")]
    [InlineData("<body onload=\"parent.log('attribute ' + event.isTrusted)\"><script>document.body.dispatchEvent(new Event('load')); document.body.dispatchEvent(new Event('load', { bubbles: true })); parent.log('sent');</script></body>", "sent|attribute true")]
    [InlineData("<body onload=\"parent.log('attribute ' + event.isTrusted)\"><script>window.dispatchEvent(new Event('load')); parent.log('sent');</script></body>", "attribute false|sent|attribute true")]
    public void ItIsNotAHandlerOfTheBody(string frame, string expected) => Assert.Equal(expected, Logged(Srcdoc(frame)));

    /// <summary>What is not the body of a function by itself is no handler.</summary>
    [Theory]
    [InlineData("<body onload=\"parent.log('attribute'\"><script>addEventListener('load', function () { parent.log('listener ' + onload); });</script></body>", "listener null")]
    [InlineData("<body onload=\"}), parent.log(1), (function () {\">x</body>", "nothing")]
    public void WhatIsNoCodeIsNoHandler(string frame, string expected) => Assert.Equal(expected, Logged(Srcdoc(frame)));

    /// <summary>Each frame has its own, and the page has one that is neither's.</summary>
    [Fact]
    public void EachWindowHasItsOwn()
    {
        static string Frame(string who) => Srcdoc(
            $"<head><script>var who = '{who}'; function start() {{ parent.log('start ' + who); }}</script></head><body onload=\"start()\">x</body>");

        Assert.Equal("start a|start b|page", Logged(Frame("a") + Frame("b"), body: "onload=\"log('page')\""));
    }

    /// <summary>The element hears <c>load</c> after the window in it, and the window <c>pageshow</c> after that, as ever.</summary>
    [Fact]
    public void ItRunsBeforeTheElementsLoad() =>
        Assert.Equal("DOMContentLoaded|attribute|element|pageshow", Logged(
            Srcdoc("<body onload=\"parent.log('attribute')\"><script>addEventListener('pageshow', function () { parent.log('pageshow'); });" +
                   "document.addEventListener('DOMContentLoaded', function () { parent.log('DOMContentLoaded'); });</script></body>", "id=\"f\""),
            "document.getElementById('f').addEventListener('load', function () { log('element'); });"));

    [Fact]
    public void ItRunsInAFrameThatIsAddedLater() =>
        Assert.Equal("late", Logged("",
            "addEventListener('load', function () { var f = document.createElement('iframe');" +
            " f.srcdoc = '<body onload=\"parent.log(\\'late\\')\">x</body>'; document.body.appendChild(f); });"));

    // -------- whether it may --------

    private const string Blocking = "script-src 'nonce-a'";

    /// <summary>A frame in which no script runs has no handler either.</summary>
    [Theory]
    [InlineData("sandbox", "nothing")]
    [InlineData("sandbox=\"allow-scripts\"", "attribute")]
    public void ASandboxedFrameNeedsToBeAllowedScripts(string attributes, string expected) =>
        Assert.Equal(expected, Logged(Srcdoc("<body onload=\"parent.postMessage('attribute', '*')\">x</body>", attributes)));

    /// <summary>The policy that the frame's own markup declares is for its handler as for its scripts.</summary>
    [Theory]
    [InlineData("script-src 'none'", "nothing")]
    [InlineData(Blocking, "script null")]
    [InlineData("script-src 'nonce-a' 'unsafe-hashes' 'sha256-3ttaJL5abiaPrOkP7+ZUCW5RbqSqf8v7D5P3B5E9NWk='", "script function|attribute")]
    [InlineData("script-src 'unsafe-inline'", "script function|attribute")]
    public void ThePolicyOfTheFrameDecides(string policy, string expected) =>
        Assert.Equal(expected, Logged(Srcdoc(
            $"<head><meta http-equiv=\"Content-Security-Policy\" content=\"{policy}\"></head>" +
            "<body onload=\"parent.log('attribute')\"><script nonce=\"a\">parent.log('script ' + (onload && typeof onload));</script></body>")));

    /// <summary>A <c>srcdoc</c> frame is bound by the page's policy, one from the network by that of its response alone.</summary>
    [Fact]
    public void ThePolicyOfThePageIsForASrcdocFrameAlone()
    {
        using var server = new LoopbackCookieServer();
        server.Map("/open", new Reply(Body: "<body onload=\"parent.log('open')\">x</body>"));
        server.Map("/strict", new Reply(Body: "<body onload=\"parent.log('strict')\">x</body>", Headers: [("Content-Security-Policy", Blocking)]));
        var frames = Srcdoc("<body onload=\"parent.log('srcdoc')\">x</body>") + "<iframe src=\"/open\"></iframe><iframe src=\"/strict\"></iframe>";
        var url = server.LocalhostUrl("/page");

        Assert.Equal("open", Logged(frames, url: url, policy: Blocking));
        Assert.Equal("srcdoc|open", Logged(frames, url: url));
    }

    // -------- frames from the network --------

    /// <summary>A document has the handler of its own body: not of the one before it in the frame, nor of a frame in it.</summary>
    [Fact]
    public void EachDocumentOfAFrameHasItsOwn()
    {
        using var server = new LoopbackCookieServer();
        server.Map("/first", new Reply(Body: "<body onload=\"parent.log('first'); location.href = '/second'\">x</body>"));
        server.Map("/second", new Reply(Body: "<body><script>parent.log('second ' + onload); addEventListener('load', function () { parent.log('loaded'); });</script></body>"));
        server.Map("/outer", new Reply(Body: "<body onload=\"parent.log('outer')\"><iframe src=\"/inner\"></iframe></body>"));
        server.Map("/inner", new Reply(Body: "<body onload=\"top.log('inner ' + (parent !== top))\">x</body>"));

        Assert.Equal("first|second null|loaded", Logged("<iframe src=\"/first\"></iframe>", url: server.LocalhostUrl("/page")));
        Assert.Equal("inner true|outer", Logged("<iframe src=\"/outer\"></iframe>", url: server.LocalhostUrl("/page")));
    }

    [Theory]
    [InlineData("<head><title>t</title><script>addEventListener('load', function () { parent.log('head listener'); });</script></head><body onload=\"parent.log('attribute')\"><script>addEventListener('load', function () { parent.log('listener'); });</script></body>", "head listener|attribute|listener")]
    [InlineData("<head><title>t</title></head><body onload=\"parent.log('attribute')\">x</body>", "attribute")]
    public void AnXhtmlDocumentHasOneToo(string content, string expected)
    {
        using var server = new LoopbackCookieServer();
        server.Map("/frame", new Reply(Body: $"<html xmlns=\"http://www.w3.org/1999/xhtml\">{content}</html>", ContentType: "application/xhtml+xml"));

        Assert.Equal(expected, Logged("<iframe src=\"/frame\"></iframe>", url: server.LocalhostUrl("/page")));
    }
}
