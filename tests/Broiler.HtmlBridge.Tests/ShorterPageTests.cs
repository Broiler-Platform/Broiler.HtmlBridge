using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page that a change leaves shorter than it is scrolled to is scrolled back to its end as soon as it is laid out.
/// </summary>
/// <remarks>
/// <para>
/// <b>Its host scrolls it back as well, but not before it draws it again.</b> A script that shows something else -- the next
/// view of an application, a list that was filtered -- and measures it at once had it as far above the window as the page
/// had been scrolled.
/// </para>
/// <para>
/// What the page answers is Chromium's, measured over the same pages in a window of 1024 by 768 pixels. That a host can
/// have a page scrolled past the end that the bridge knows of is the bridge's own matter.
/// </para>
/// </remarks>
public class ShorterPageTests
{
    // The page is as long as what is in it, which gets shorter by its id. A layout is declared by ids.
    private const string Body = "<div id=\"above\" style=\"height: 500px\"></div><button id=\"b\">x</button><div id=\"much\"></div>";
    private const string Css = "#much { height: 3000px } #less { height: 500px } #some { height: 2000px }";
    private const string Boxes = "above 0,0,1024,500 b 0,500,100,20 much 0,520,1024,3000 less 0,520,1024,500 some 0,520,1024,2000 " +
        "root 0,0,1024,3520 body 0,0,1024,3520 root-less 0,0,1024,1020 body-less 0,0,1024,1020 root-some 0,0,1024,2520 body-some 0,0,1024,2520";

    private const string Script =
        "function shorten(to) { $('much').id = to; document.documentElement.id = 'root-' + to; document.body.id = 'body-' + to; }" +
        "function where() { return Math.round($('b').getBoundingClientRect().top) + ' of ' + scrollY; }";

    private static string Run(string script, string css = Css, string body = Body, string boxes = Boxes) =>
        LaidOutPage.Run(body, boxes, Script + script, css);

    /// <summary>What is left is measured, and found, where it is seen then.</summary>
    [Fact]
    public void WhatIsLeftIsWhereItIsSeenThen() =>
        Assert.Equal("-2000 of 2500 | 248 of 252 b", Run(
            "scrollTo(0, 2500); var before = where(); shorten('less'); return before + ' | ' + where() + ' ' + document.elementFromPoint(50, 258).id;"));

    /// <summary>One that still goes as far as it is scrolled stays where it is, and so does one that is longer again by the time.</summary>
    [Theory]
    [InlineData("scrollTo(0, 400); shorten('some'); return where();", "100 of 400")]
    [InlineData("scrollTo(0, 400); shorten('less'); return where();", "248 of 252")]
    [InlineData("scrollTo(0, 2500); shorten('less'); $('less').id = 'much'; document.documentElement.id = 'root'; return where();", "-2000 of 2500")]
    public void ByNoMoreThanItHasTo(string script, string expected) => Assert.Equal(expected, Run(script));

    /// <summary>It is something else on the page that has it go on, such as a box that is placed far down.</summary>
    [Fact]
    public void WhatIsPlacedFurtherDownKeepsItLong() =>
        Assert.Equal("-2000 of 2500", Run("scrollTo(0, 2500); shorten('less'); return where();",
            body: Body + "<div id=\"far\" style=\"position: absolute; left: 0; top: 4000px; width: 10px; height: 10px\"></div>", boxes: Boxes + " far 0,4000,10,10"));

    /// <summary>A page whose root is as high as the window goes as far as what comes out of that, and is scrolled back all the same.</summary>
    [Fact]
    public void ThePageCanBeLongerThanItsRoot() =>
        Assert.Equal("-2000 of 2500 | 248 of 252", Run(
            "scrollTo(0, 2500); var before = where(); $('much').id = 'less'; return before + ' | ' + where();",
            css: Css + "html, body { height: 100% }", boxes: "above 0,0,1024,500 b 0,500,100,20 much 0,520,1024,3000 less 0,520,1024,500 root 0,0,1024,768 body 0,0,1024,768"));

    /// <summary>It is the same across.</summary>
    [Fact]
    public void APageThatIsLessWide() =>
        Assert.Equal("-2000 | -476 of 476", Run(
            "function left() { return Math.round($('b').getBoundingClientRect().left); } scrollTo(2000, 0); var before = left(); $('wide').id = 'narrow'; return before + ' | ' + left() + ' of ' + scrollX;",
            css: "#wide { width: 4000px; height: 100px } #narrow { width: 1500px; height: 100px }", body: "<div id=\"wide\"></div><button id=\"b\">x</button>",
            boxes: "root 0,0,1024,120 body 0,0,1024,120 wide 0,0,4000,100 narrow 0,0,1500,100 b 0,100,100,20"));

    /// <summary>The page is told with the next frame, as of any other scroll, and its host finds it there.</summary>
    [Fact]
    public void ThePageAndItsHostHearOfIt()
    {
        var scrolled = (0d, 0d);
        Assert.Equal("248 scroll 252 scrollend 252", LaidOutPage.Run(Body, Boxes, Script +
            "scrollTo(0, 2500); requestAnimationFrame(function () { setTimeout(function () {" +
            " ['scroll', 'scrollend'].forEach(function (type) { document.addEventListener(type, function () { $('out').textContent += ' ' + type + ' ' + scrollY; }); });" +
            " shorten('less'); $('out').textContent = Math.round($('b').getBoundingClientRect().top); }, 100); }); return '';",
            Css, during: session => scrolled = session.ViewportScroll));
        Assert.Equal((0d, 252d), scrolled);
    }

    /// <summary>
    /// How far a page goes its host knows best, which has the images: one that it has scrolled further than the layout here
    /// goes stays there, and goes back by what the page got shorter.
    /// </summary>
    [Fact]
    public void AHostCanHaveThePageLonger()
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredFrameLayoutView(ComponentPage.Boxes(Boxes)),
        }));
        using var session = engine.ExecuteInteractive(
            ["function $(id) { return document.getElementById(id); }" + Script + "function tell(what) { $('out').textContent += (what || '') + where() + '; '; }"], [], LaidOutPage.Markup(Body, Css, ""), "https://example.test/longer");
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        Do("tell()");

        // The end is at 2752 by the layout here.
        session.ScrollViewportTo(0, 2900);
        Do("tell()");
        Do("$('b').title = 'changed'; tell('changed ')");
        Assert.Equal((0d, 2900d), session.ViewportScroll);

        // The page is 2,500 pixels shorter, so its host has the end of it at 400.
        Do("shorten('less'); tell('shorter ')");
        Assert.Equal((0d, 400d), session.ViewportScroll);
        Assert.Equal("500 of 0; -2400 of 2900; changed -2400 of 2900; shorter 100 of 400;", PageProbe.OutOf(session.CurrentHtml()).Trim());

        void Do(string script)
        {
            session.RunJavaScriptUrl("javascript:void((function () { " + Uri.EscapeDataString(script) + " })())");
            for (var i = 0; i < 100 && session.HasWorkDueInLoadWindow; i++)
                session.Step();
        }
    }

    /// <summary>
    /// How far a page goes is worked out once for a layout, over all that is on it, and again when something changes that,
    /// be it a style alone.
    /// </summary>
    [Fact]
    public void HowFarItGoesIsAskedAgainWhenItHasChanged() =>
        Assert.Equal("2752 252 2752 252 1752", Run(
            "function end() { scrollTo(0, 99999); return scrollY; }" +
            "var ends = [end()]; shorten('less'); ends.push(end()); $('less').id = 'much'; document.documentElement.id = 'root'; ends.push(end());" +
            // The box in it is cut off, and later is not.
            "document.documentElement.id = 'root-less'; document.body.id = 'body-less'; $('much').id = 'around'; $('around').innerHTML = '<div id=\"in\"></div>'; ends.push(end());" +
            "$('around').style.overflow = 'visible'; ends.push(end()); return ends.join(' ');",
            css: Css + "#around { height: 500px; overflow: hidden } #in { height: 2000px }", boxes: Boxes + " around 0,520,1024,500 in 0,520,1024,2000"));
}
