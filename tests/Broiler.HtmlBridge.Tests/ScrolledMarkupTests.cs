namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The markup a host draws from says where the boxes and frames in a page are scrolled to, and a host is told to draw it
/// again when that changes.
/// </summary>
/// <remarks>
/// <b>The markup was the same whatever was scrolled</b>, so a window showed the top of every box and frame. The layout
/// engine (Broiler.Layout's <c>CssBox.RunScrollSimulation</c>) moves what is in a box that is marked, all but what is
/// fixed. So what an absolutely positioned element is placed by takes it back where the box is not what it is laid
/// out in: drawn by the engine, the pages here look as they do in Chromium.
/// </remarks>
public class ScrolledMarkupTests
{
    private static ComponentPage Page(string body, string boxes, string script = "", string head = "") =>
        new(body, boxes, script, head, size: "5000,5000");

    private const string Box = "<div id=\"b\" style=\"overflow: auto\"><button id=\"c\">x</button><div id=\"fill\"></div></div>";
    private const string Boxes = "b 20,100,300,200 c 20,1100,100,40 fill 20,1200,900,900";

    // The markup, with that of a frame's document in it readable as well.
    private static string Drawn(ComponentPage page) => page.Rendered
        .Replace("&quot;", "\"", StringComparison.Ordinal).Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal);

    // The marks in the markup, by the id of what they are on.
    private static string Marks(ComponentPage page) => string.Join(", ",
        from tag in Drawn(page).Split('<')
        let marks = string.Join(' ', from side in (string[])["top", "left"] where Attribute(tag, $"data-broiler-scroll-{side}") is not null select $"{side} {Attribute(tag, $"data-broiler-scroll-{side}")}")
        where marks.Length > 0
        select $"{Attribute(tag, "id")}: {marks}");

    private static string Style(ComponentPage page, string id) =>
        Attribute(Drawn(page).Split('<').Single(tag => Attribute(tag, "id") == id), "style") ?? "";

    private static string? Attribute(string tag, string name)
    {
        var start = tag.IndexOf($" {name}=\"", StringComparison.Ordinal);
        if (start < 0)
            return null;

        start += name.Length + 3;
        return tag[start..tag.IndexOf('"', start)];
    }

    /// <summary>A box says how far down and across it is scrolled, and nothing once it is back at the top.</summary>
    [Fact]
    public void AScrolledBoxIsMarked()
    {
        using var page = Page(Box, Boxes);
        Assert.Equal("", Marks(page));

        Assert.Equal("b: top 900", Marks(page.Do("$('b').scrollTop = 900")));
        Assert.Equal("b: top 900 left 30", Marks(page.Do("$('b').scrollLeft = 30")));
        Assert.Equal("", Marks(page.Do("$('b').scrollTo(0, 0)")));
    }

    /// <summary>What the focus scrolls to is seen, too: that is what the box is scrolled for.</summary>
    [Fact]
    public void ABoxScrolledToTheFocusIsMarked()
    {
        using var page = Page(Box.Replace("button", "input", StringComparison.Ordinal), Boxes);

        page.Key("Tab");

        Assert.Equal("b: top 920", Marks(page));
        Assert.Equal((20d, 180d, 100d, 40d), (page.Field!.X, page.Field.Y, page.Field.Width, page.Field.Height));
        Assert.Equal("c", page.Click(30, 190).Ask("focused()"));
    }

    /// <summary>The page's own viewport is the host's to scroll, and would be scrolled twice.</summary>
    [Fact]
    public void ThePageItselfIsNot()
    {
        using var page = Page(Box, Boxes);

        page.Do("scrollTo(0, 700)");

        Assert.Equal((0d, 700d), page.Scrolled);
        Assert.Equal("", Marks(page));
        Assert.Equal("b: top 900", Marks(page.Do("$('b').scrollTop = 900")));
    }

    /// <summary>A frame's document is marked at its root, and the boxes in it are as those of the page.</summary>
    [Fact]
    public void AScrolledFrameIsMarkedInItsDocument()
    {
        using var page = Page("<iframe id=\"f\" srcdoc=\"<html id='in'><body><div id='q' style='overflow: auto'><button id='c'>x</button><div id='fill'></div></div></body></html>\"></iframe>",
            "f 20,100,300,200 in 20,100,300,3000 q 20,300,200,100 c 20,700,100,40 fill 20,800,1,900");

        page.Do("$('f').contentWindow.scrollTo(0, 150); $('f').contentDocument.getElementById('q').scrollTop = 380");

        Assert.Equal("in: top 150, q: top 380", Marks(page));

        // It is what the frame is drawn from that says so, not what a script reads.
        Assert.Equal("false", page.Ask("$('f').contentDocument.documentElement.outerHTML.indexOf('broiler') >= 0"));
        Assert.Equal("false", page.Ask("$('f').outerHTML.indexOf('broiler') >= 0"));
    }

    /// <summary>Zoomed content is laid out bigger, and a box moves it by as many of its pixels as it is scrolled by.</summary>
    [Theory]
    [InlineData("zoom: 2", "b: top 1800")]
    [InlineData("zoom: 1", "b: top 900")]
    public void AZoomedBoxIsMarkedByWhatItIsLaidOutIn(string zoom, string expected)
    {
        using var page = Page($"<div style=\"{zoom}\">{Box}</div>", "b 20,100,600,400 c 20,2100,200,80 fill 20,2300,2,1800");

        Assert.Equal(expected, Marks(page.Do("$('b').scrollTop = 900")));
    }

    /// <summary>
    /// The renderer draws what is in a frame without any zoom, be that on the frame or in it. So a frame is marked by how far
    /// it is scrolled in what is drawn, and a box in it by how far a script has scrolled that.
    /// </summary>
    [Theory]
    [InlineData("zoom: 2", "", "in: top 900, q: top 80")]
    [InlineData("", "zoom: 2", "in: top 450, q: top 80")]
    [InlineData("", "", "in: top 900, q: top 80")]
    public void AFrameIsMarkedByWhatItIsDrawnIn(string around, string root, string expected)
    {
        using var page = Page($"<div style=\"{around}\"><iframe id=\"f\" srcdoc=\"<html id='in' style='{root}'><body><div id='q' style='overflow: auto'><div id='fill'></div></div></body></html>\"></iframe></div>",
            "f 20,100,600,400 in 20,100,600,8000 q 20,300,400,200 fill 20,300,2,3000");

        page.Do("$('f').contentWindow.scrollTo(0, 900); $('f').contentDocument.getElementById('q').scrollTop = 80");

        Assert.Equal(expected, Marks(page));
    }

    /// <summary>
    /// The engine moves whatever is in the box, and what is absolutely positioned in something around the box is moved
    /// back: by each inset that it has, whatever that is written in and wherever, or by its margins where it has none.
    /// </summary>
    [Theory]
    [InlineData("left: 0; top: 50px", "top: calc(50px + 120px) !important")]
    [InlineData("left: 0; top: 0", "top: calc(0px + 120px) !important")]
    [InlineData("left: 0; top: 25%", "top: calc(25% + 120px) !important")]
    [InlineData("left: 0; top: auto; bottom: 10px", "bottom: calc(10px + -120px) !important")]
    [InlineData("inset: 0; margin: auto", "top: calc(0px + 120px) !important; bottom: calc(0px + -120px) !important")]
    [InlineData("left: 0; top: auto; margin-top: 7px", "margin-top: calc(7px + 120px) !important; margin-bottom: calc(0px + -120px) !important")]
    public void WhatTheBoxDoesNotMoveIsMovedBack(string placed, string expected)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; position: static\"><div id=\"m\" style=\"position: absolute; width: 100px; height: 40px; {placed}\"></div><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 fill 0,0,1,2000");

        page.Do("$('b').scrollTop = 120");

        Assert.Equal("b: top 120", Marks(page));
        foreach (var inset in expected.Split("; "))
            Assert.Contains(inset, Style(page, "m").Split("; "));

        // The page's own style is as it was.
        Assert.Equal("false", page.Ask("$('m').getAttribute('style').indexOf('calc') >= 0"));
    }

    /// <summary>An element's insets can be in a style sheet, and ones that are important there have to give way.</summary>
    [Fact]
    public void AnInsetOfAStyleSheetIsMovedBackToo()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden; position: static\"><div id=\"m\" class=\"m\" style=\"top: ; left: 0\"></div><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 fill 0,0,1,2000", head: "<style>.m { position: absolute; top: 3em !important }</style>");

        page.Do("$('b').scrollTop = 120");

        Assert.Matches("top: calc\\((3em|48px) \\+ 120px\\) !important", Style(page, "m"));
    }

    /// <summary>One that is scrolled itself is moved back once, for the box it is in, and marked for what is in it.</summary>
    [Fact]
    public void WhatIsMovedBackCanBeScrolledItself()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden; position: static\"><div id=\"m\" style=\"position: absolute; overflow-y: auto; top: 50px\"><div id=\"in\" style=\"position: static\"></div></div><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 m 0,50,100,40 in 0,50,100,900 fill 0,0,1,2000");

        page.Do("$('b').scrollTop = 120; $('m').scrollTop = 30");

        Assert.Equal("b: top 120, m: top 30", Marks(page));
        Assert.Contains("top: calc(50px + 120px) !important", Style(page, "m").Split("; "));
        Assert.Contains("overflow: hidden !important", Style(page, "m").Split("; "));
    }

    /// <summary>What the box does move is left alone, and so is what the engine leaves where it is: what is fixed, but for one that a transform has the box move.</summary>
    [Theory]
    [InlineData("position: relative", "position: absolute; top: 50px", false)]
    [InlineData("position: static", "position: relative; top: 50px", false)]
    [InlineData("position: static", "position: fixed; top: 50px", false)]
    [InlineData("position: static; transform: translateX(0)", "position: absolute; top: 50px", false)]
    [InlineData("position: static; transform: translateX(0)", "position: fixed; top: 50px", true)]
    public void WhatTheEngineHasRightIsLeftAlone(string box, string placed, bool moved)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; {box}\"><div id=\"m\" style=\"{placed}\"></div><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 fill 0,0,1,2000");

        page.Do("$('b').scrollTop = 120");

        Assert.Equal(moved ? placed.Replace("50px", "calc(50px + -120px) !important", StringComparison.Ordinal) : placed, Style(page, "m"));
    }

    /// <summary>
    /// What an anchor places the engine places when everything has moved. That goes for both axes with an inset where one
    /// is an <c>anchor()</c>, and for an axis alone where the box is centered on its anchor.
    /// </summary>
    [Theory]
    [InlineData("top: anchor(bottom); left: 20px", "top: anchor(bottom); left: 20px")]
    [InlineData("top: anchor(bottom)", "top: anchor(bottom); margin-left: calc(0px + 50px) !important; margin-right: calc(0px + -50px) !important")]
    [InlineData("top: 0; bottom: 0; align-self: anchor-center; left: 20px", "top: 0; bottom: 0; align-self: anchor-center; left: calc(20px + 50px) !important")]
    [InlineData("position-area: bottom", "position-area: bottom")]
    public void WhatAnAnchorPlacesIsLeftAlone(string placed, string expected)
    {
        const string by = "position: absolute; position-anchor: --a; ";
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; position: static\"><button id=\"a\" style=\"position: static; anchor-name: --a\">x</button><div id=\"m\" style=\"{by}{placed}\"></div><div id=\"tall\" style=\"position: static\"></div><div id=\"wide\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 a 0,0,100,40 tall 0,40,1,2000 wide 0,2040,900,1");

        page.Do("$('b').scrollTop = 30; $('b').scrollLeft = 50");

        Assert.Equal(by + expected, Style(page, "m"));
    }

    /// <summary>
    /// What the engine does not place by its anchor, the page that is drawn does, in pixels: beside where the anchor is
    /// scrolled to, and on the other side of it when there is no room there. That is a box with something in it that a place
    /// to fall back to gives a limit for its size.
    /// </summary>
    [Theory]
    [InlineData(300, "top: anchor(bottom); left: anchor(left); position-try-fallbacks: --above-low", "320px 50px", "120px 20px")]
    [InlineData(300, "top: calc(anchor(bottom) + 5px); left: anchor(left); position-try-fallbacks: --above-low", "calc(320px + 5px) 50px", "calc(120px + 5px) 20px")]
    [InlineData(940, "top: anchor(bottom); left: anchor(left); position-try-fallbacks: --above-low", "960px 50px", "680px 20px")]
    public void WhatThePageHasPlacedByAnAnchorGoesWithIt(int anchorTop, string placed, string atRest, string scrolled)
    {
        using var page = AnchoredInAScrolledBox(anchorTop, placed, "<b>x</b>");
        Assert.Equal(atRest, Place());

        page.Do("$('b').scrollTo(30, 200)");

        Assert.Equal(scrolled, Place());

        string Place() => string.Join(' ', from side in (string[])["top", "left"] select Style(page, "m").Split("; ").Single(declaration => declaration.StartsWith($"{side}: ", StringComparison.Ordinal))[(side.Length + 2)..]);
    }

    /// <summary>All others the engine places, and has them fall back, when it has moved what is in the scrolled box.</summary>
    [Theory]
    [InlineData(300, "position-area: bottom span-right; position-try-fallbacks: flip-block", "<b>x</b>")]
    [InlineData(300, "top: calc(anchor(bottom) + 5px); left: anchor(left); position-try-fallbacks: flip-block", "<b>x</b>")]
    [InlineData(940, "top: anchor(bottom); left: anchor(left); position-try-fallbacks: --above", "<b>x</b>")]
    [InlineData(300, "top: anchor(bottom); left: anchor(left); right: anchor(right)", "<b>x</b>")]
    [InlineData(300, "top: anchor(bottom); left: anchor(left); right: anchor(right); width: auto", "")]
    [InlineData(300, "top: anchor(bottom); left: anchor(left); right: anchor(right); width: auto", "<b>x</b>")]
    [InlineData(940, "top: anchor(bottom); left: anchor(left); right: anchor(right); width: auto; position-try-fallbacks: --above", "<b>x</b>")]
    public void WhatTheEnginePlacesByAnAnchorIsLeftToIt(int anchorTop, string placed, string content)
    {
        using var page = AnchoredInAScrolledBox(anchorTop, placed, content);

        page.Do("$('b').scrollTo(30, 200)");

        Assert.DoesNotMatch("(^|[ ;])(top|left|right|bottom|position-try-fallbacks):", Style(page, "m"));
    }

    private static ComponentPage AnchoredInAScrolledBox(int anchorTop, string placed, string content) => Page(
        $"<div id=\"b\" style=\"overflow: hidden; position: static\"><button id=\"a\" style=\"position: static; anchor-name: --a\">x</button><div id=\"fill\" style=\"position: static\"></div></div><div id=\"m\">{content}</div>",
        $"b 0,100,400,300 a 50,{anchorTop},100,20 fill 0,100,900,2000",
        head: $"<style>#m {{ position: fixed; position-anchor: --a; width: 50px; height: 60px; {placed} }} @position-try --above {{ top: auto; bottom: anchor(top) }} @position-try --above-low {{ top: auto; bottom: anchor(top); max-height: 100px }}</style>");

    /// <summary>The copy that a view transition animates of something in a scrolled box starts over that, where the user sees it, and so does that of what is anchored to it.</summary>
    [Fact]
    public void AViewTransitionStartsOverWhatIsScrolled()
    {
        using var page = Page(
            "<div id=\"b\" style=\"overflow: hidden\"><button id=\"a\" style=\"anchor-name: --a; view-transition-name: a\">x</button><div id=\"fill\"></div></div>" +
            "<div id=\"m\" style=\"position: fixed; position-anchor: --a; left: anchor(left); top: anchor(bottom); view-transition-name: m\"></div>",
            "b 10,10,300,200 a 20,150,100,20 fill 10,10,300,900 m 20,170,100,60", head: "<style>::view-transition-group(*) { animation-duration: 300s }</style>");

        page.Do("$('b').scrollTop = 100; document.startViewTransition(function () { })");

        Assert.Equal(["translate(20px, 50px)", "translate(20px, 70px)"],
            (string[])[.. from tag in Drawn(page).Split('<') let at = tag.IndexOf("translate(20px", StringComparison.Ordinal) where at >= 0 select tag[at..(tag.IndexOf(')', at) + 1)]]);
    }

    /// <summary>
    /// A box that is scrolled cuts off what it has moved out of it on both axes, however its <c>overflow</c> is written.
    /// The engine knows that as one keyword alone, and is given one.
    /// </summary>
    [Theory]
    [InlineData("overflow: hidden", "hidden")]
    [InlineData("overflow: auto", "auto")]
    [InlineData("overflow-y: auto", "hidden !important")]
    [InlineData("overflow-x: hidden", "hidden !important")]
    [InlineData("overflow: hidden auto", "hidden !important")]
    public void AScrolledBoxCutsOffWhatIsMovedOutOfIt(string overflow, string expected)
    {
        using var page = Page(Box.Replace("overflow: auto", overflow, StringComparison.Ordinal), Boxes);
        Assert.DoesNotContain("important", Style(page, "b"));

        page.Do("$('b').scrollTop = 900");

        Assert.Equal("b: top 900", Marks(page));
        Assert.Contains($"overflow: {expected}", Style(page, "b").Split("; "));
    }

    /// <summary>
    /// What the engine has on the wrong side of a box that runs from right to left is moved to the other: a block by its
    /// margins, and what is in a row by a transform, before its own. What fits beside it is left alone, and so is what
    /// sticks to that side, which the engine puts there from anywhere.
    /// </summary>
    [Theory]
    [InlineData("width: 1000px", "", "margin-left: calc(0px + -700px) !important; margin-right: calc(0px + 700px) !important")]
    [InlineData("width: 1000px; margin: 0 auto", "", "margin-left: calc(0px + -700px) !important; margin-right: calc(0px + 700px) !important")]
    [InlineData("display: table; width: 1000px", "", "transform: translate(-700px, 0px) !important")]
    [InlineData("display: inline-block; width: 1000px; transform: scale(.5)", "", "transform: translate(-700px, 0px) scale(.5) !important")]
    [InlineData("width: 1000px", "display: flex", "transform: translate(-700px, 0px) !important")]
    [InlineData("width: 1000px; position: sticky; top: 0", "", "isolation: isolate !important; margin-left: calc(0px + -700px) !important; margin-right: calc(0px + 700px) !important")]
    public void WhatIsOnTheWrongSideOfARightToLeftBoxIsMovedToTheOther(string wide, string around, string expected)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; direction: rtl; {around}\"><div id=\"m\" style=\"position: static; {wide}\"></div><div id=\"n\" style=\"position: static\"></div><div id=\"o\" style=\"position: sticky; right: 0\"></div></div>",
            "b 0,0,300,200 m 0,0,1000,40 n 200,40,100,40 o 0,80,1000,40");
        Assert.DoesNotContain("-700", Style(page, "m"));

        // The page has given it a left, which would be an edge to stick to.
        page.Do("$('m').style.left = ''; $('b').scrollLeft = -500");

        Assert.Equal("b: left -500", Marks(page));
        foreach (var declaration in expected.Split("; "))
            Assert.Contains(declaration, Style(page, "m").Split("; "));
        if (around.Length == 0)
            Assert.DoesNotContain("important", Style(page, "n"));
        Assert.DoesNotContain("calc", Style(page, "o"));
    }

    /// <summary>What sticks to the edge of a box is a stacking context, over what comes by. It says so for the renderer, which does not take it for one.</summary>
    [Theory]
    [InlineData("$('b').scrollTop = 50", "position: sticky; top: 0; isolation: isolate !important")]
    [InlineData("", "position: sticky; top: 0")]
    public void WhatSticksIsDrawnOverWhatComesBy(string script, string expected)
    {
        using var page = new ComponentPage("<div id=\"b\" style=\"overflow: hidden\"><div id=\"m\" style=\"position: sticky; top: 0\"></div><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 20,100,300,200 fill 20,140,1,2000");

        Assert.Equal(expected, Style(page.Do(script), "m"));
    }

    /// <summary>In a frame, as on the page.</summary>
    [Fact]
    public void WhatABoxInAFrameDoesNotMoveIsMovedBack()
    {
        using var page = Page("<iframe id=\"f\" srcdoc=\"<html id='in'><body><div id='q' style='overflow-y: auto'><div id='m' style='position: absolute; top: 40px'></div><p id='n' style='position: sticky; top: 0'></p><div id='fill'></div></div></body></html>\"></iframe>",
            "f 20,100,300,200 in 20,100,300,200 q 20,100,200,100 m 20,140,50,20 fill 20,100,1,900");

        page.Do("$('f').contentDocument.getElementById('q').scrollTop = 80");

        Assert.Equal("q: top 80", Marks(page));
        Assert.Equal("position: absolute; top: calc(40px + 80px) !important", Style(page, "m"));
        Assert.Equal("position: sticky; top: 0; isolation: isolate !important", Style(page, "n"));
        Assert.Equal("overflow-y: auto; overflow: hidden !important", Style(page, "q"));
    }

    /// <summary>
    /// A host compares <c>RenderVersion</c> to know whether to draw the page again: a scroll of a box or a frame is a
    /// change, and one that goes nowhere is none. Nor is one of the page itself, which the host makes.
    /// </summary>
    [Theory]
    [InlineData("$('b').scrollTop = 900", true)]
    [InlineData("$('b').scrollLeft = 10", true)]
    [InlineData("$('b').scrollBy(0, 5)", true)]
    [InlineData("$('b').scrollTop = 0", false)]
    [InlineData("$('b').scrollTop = -50", false)]
    [InlineData("$('f').contentWindow.scrollTo(0, 500)", true)]
    [InlineData("scrollTo(0, 500)", false)]
    public void AScrollOfABoxIsDrawn(string script, bool changes)
    {
        using var page = Page(Box + "<iframe id=\"f\" srcdoc=\"<html id='in'><body></body></html>\"></iframe>", Boxes + " f 400,100,300,200 in 400,100,300,2000");
        var before = page.RenderVersion;

        Assert.Equal(changes, page.Do(script).RenderVersion != before);
    }
}
