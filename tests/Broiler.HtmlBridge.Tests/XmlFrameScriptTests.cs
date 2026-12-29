using Broiler.HtmlBridge;

using static Broiler.HtmlBridge.Tests.FrameScene;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The scripts of an XHTML document in a frame, and those of an SVG one that has any, run as the frame's: with its
/// <c>document</c>, <c>window</c> and <c>location</c>, and of its origin.
/// </summary>
/// <remarks>
/// <b>They ran as the page's</b>, while the frame's document was still being built and had neither a window nor an
/// origin. An XHTML page of any site read the page that had it in a frame, its cookies and storage included, and
/// <c>sandbox</c> did not stop it. What a frame's script gets was measured in Chromium 159.
/// </remarks>
public class XmlFrameScriptTests
{
    private const string PageHead = "<title>the page</title>";

    private const string FrameHead = "<title>the frame</title>";

    /// <summary>The page has a cookie and an item, and then the frame says whose it takes itself to be and what it reads.</summary>
    [Theory]
    [InlineData(OtherOriginXhtml, "the frame, https://other.test/frames/inner.xhtml?f, 0 items, cookie [], parent: threw SecurityError")]
    [InlineData(DataXhtml, "the frame, data:application/xhtml+xml, threw SecurityError items, cookie [], parent: threw SecurityError")]
    [InlineData(SandboxedDataXhtml, "the frame, data:application/xhtml+xml, threw SecurityError items, cookie [], parent: threw SecurityError")]
    [InlineData(SameOriginXhtml, "the frame, https://bank.test/frames/inner.xhtml?f, 1 items, cookie [account=4711], parent: the page")]
    public void AnXhtmlFramesScriptIsTheFramesOwn(string kind, string expected)
    {
        const string report =
            "function report() { say([document.title, location.href.split(',')[0], attempt(function () { return localStorage.length; }) + ' items'," +
            " 'cookie [' + attempt(function () { return document.cookie; }) + ']'," +
            " 'parent: ' + attempt(function () { return parent.document.title; })].join(', ')); }";
        using var scene = new FrameScene(
            kind,
            // At once, from a timer and from a job; the page has written its own by the timer.
            Xhtml(report + "say(window === parent || document !== window.document ? 'not the frame' : 'the frame'); Promise.resolve().then(function () { say('a job in ' + document.title); }); setTimeout(report, 0);", FrameHead),
            PageHead,
            pageScript: "document.cookie = 'account=4711; path=/'; localStorage.setItem('a', '1');");

        Assert.Equal("the frame\na job in the frame\n" + expected, scene.Said);
    }

    /// <summary>
    /// What the scripts declare is on the frame's window, where the page finds it, and runs as the frame's; and they
    /// reach a page of their origin through <c>parent</c>, as Acid3's do with <c>parent.notify()</c>.
    /// </summary>
    [Fact]
    public void WhatAnXhtmlFrameDeclaresIsOnItsWindow()
    {
        const string xhtml =
            "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head>" + FrameHead + "<script>function whose() { return document.title; } window.marked = 'marked';</script></head>" +
            "<body><p>x</p><script>parent.say('notified by ' + document.title);</script></body></html>";
        using var scene = new FrameScene(
            SameOriginXhtml, xhtml, PageHead,
            pageScript: "say([frames[0].whose(), frames[0].marked, typeof window.marked].join(', '));");

        Assert.Equal("notified by the frame\nthe frame, marked, undefined", scene.Said);
    }

    private const string NoScripts = "<meta http-equiv=\"Content-Security-Policy\" content=\"script-src 'none'\"/>";

    /// <summary>
    /// The scripts of an XHTML document go by the policy in its head, whatever is before that. In XML a <c>&lt;title/&gt;</c>
    /// is closed. The policy was looked for as in HTML, where it is not, so it was the text of the title, and the scripts
    /// ran. One in the body has no effect.
    /// </summary>
    [Theory]
    [InlineData("", "", "ran")]
    [InlineData(NoScripts, "", "")]
    [InlineData("<title/>" + NoScripts, "", "")]
    [InlineData("<script src=\"/x.js\"/>" + NoScripts, "", "")]
    [InlineData("<style/><template/>" + NoScripts, "", "")]
    [InlineData("<noscript>" + NoScripts + "</noscript>", "", "")]
    [InlineData("<title><![CDATA[" + NoScripts + "]]></title><!-- " + NoScripts + " -->", "", "ran")]
    [InlineData("<meta xmlns=\"\" http-equiv=\"Content-Security-Policy\" content=\"script-src 'none'\"/>", "", "ran")]
    [InlineData("", NoScripts, "ran")]
    public void AnXhtmlFramesScriptsGoByThePolicyInItsHead(string head, string body, string expected)
    {
        using var scene = new FrameScene(SameOriginXhtml, Xhtml("say('ran');", head, body));

        Assert.Equal(expected, scene.Said);
    }

    /// <summary>
    /// The policy an XHTML document declares is the frame's, whether or not it has a script: a <c>javascript:</c> URL
    /// the page gives the frame runs only if it allows that.
    /// </summary>
    [Theory]
    [InlineData("", "ran in the frame")]
    [InlineData(NoScripts, "")]
    [InlineData("<style/>" + NoScripts, "")]
    public void AnXhtmlFramesPolicyIsTheFrames(string policy, string expected)
    {
        using var scene = new FrameScene(
            DataXhtml,
            $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head>{FrameHead}{policy}</head><body><p>x</p></body></html>",
            PageHead,
            pageScript: "frames[0].location = 'javascript:void top.postMessage(\"ran in \" + document.title, \"*\")';");

        Assert.Equal(expected, scene.Said);
    }

    /// <summary>An SVG document runs the XHTML scripts in it, as its own too.</summary>
    [Fact]
    public void AnSvgFramesScriptIsTheFramesOwn()
    {
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\"><script xmlns=\"http://www.w3.org/1999/xhtml\">" +
            "top.postMessage([document.documentElement.nodeName, location.protocol, window === parent].join(), '*');</script></svg>";
        using var scene = new FrameScene(
            Srcdoc, "", PageHead,
            pageScript: $"var svg = make('iframe', 'src', 'data:image/svg+xml,{Uri.EscapeDataString(svg)}'); document.body.appendChild(svg); svg.contentWindow;");

        Assert.Equal("svg,data:,false", scene.Said, ignoreCase: true);
    }
}
