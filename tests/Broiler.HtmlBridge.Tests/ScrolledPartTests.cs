namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A host is told what part of the page a turn of the wheel has moved, when that is all that changed: it can move that on the
/// screen, and need not lay the page out again for every turn.
/// </summary>
/// <remarks>
/// Whether what it draws then is what it draws once the page is laid out again, Broiler.Browser's tests see.
/// </remarks>
public class ScrolledPartTests
{
    private const string Fill = "<div id=\"i\"></div>";

    private static ComponentPage Page(string body, string boxes, string script = "") => new(body, boxes, script, size: "3000,3000");

    // A box b of 200 by 200 pixels with 800 in it, 20 pixels across the page and 100 down.
    private static ComponentPage Box(string content = "", string style = "", string script = "", string around = "@") => Page(
        around.Replace("@", $"<div id=\"b\" style=\"overflow: auto; {style}\">{Fill}{content}</div>"),
        "w 20,100,200,200 b 20,100,200,200 i 20,100,200,800 c 30,110,50,50 a 400,0,10,10", script);

    /// <summary>It is what the box shows inside of its border, and as far as its content went.</summary>
    [Fact]
    public void WhatABoxHasMoved()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: auto\">{Fill}</div>", "b 20,100,200,200 b:inside 23,103,194,194 i 23,103,600,900");

        Assert.Equal(new ScrolledPart(23, 103, 194, 194, 0, -100, false), page.Wheel(50, 150, 0, 100).Turned.Scrolled);
        Assert.Equal(new ScrolledPart(23, 103, 194, 194, 0, -60, false), page.Wheel(50, 150, 0, 60, goesOn: true).Turned.Scrolled);
        Assert.Equal(new ScrolledPart(23, 103, 194, 194, 0, 160, false), page.Wheel(50, 150, 0, -500).Turned.Scrolled);
        Assert.Equal(new ScrolledPart(23, 103, 194, 194, -80, 0, false), page.Wheel(50, 150, 80, 0).Turned.Scrolled);

        // To the page, or to nothing: the box has not moved.
        Assert.Null(page.Wheel(50, 150, 0, -500).Turned.Scrolled);
        Assert.Null(page.Wheel(600, 150, 0, 60).Turned.Scrolled);
    }

    /// <summary>For a frame it is what that shows of its document, in the pixels of the page.</summary>
    [Fact]
    public void WhatAFrameHasMoved()
    {
        using var page = Page("<iframe id=\"f\" srcdoc=\"<html id='in'><body style='margin: 0'><div id='p' style='height: 900px'></div></body></html>\"></iframe>",
            "f 10,100,200,150 f:inside 12,102,196,146 in 12,102,196,900 p 12,102,196,900");
        page.Do("$('f').contentDocument");

        Assert.Equal(new ScrolledPart(12, 102, 196, 146, 0, -100, true), page.Wheel(50, 150, 0, 100).Turned.Scrolled);
    }

    /// <summary>In a panel that is fixed in the window it is where the host draws that, on a page that is scrolled.</summary>
    [Fact]
    public void WhereItIsOnAPageThatIsScrolled()
    {
        using var page = Page($"<div id=\"k\" style=\"position: fixed; left: 50px; top: 60px\"><div id=\"b\" style=\"left: 10px; top: 10px; overflow: auto\">{Fill}</div></div>",
            "k 50,60,320,220 b 60,70,300,200 i 60,70,300,2000");
        page.Do("scrollTo(0, 400)");

        Assert.Equal(new ScrolledPart(60, 470, 300, 200, 0, -100, false), page.Wheel(100, 100, 0, 100).Turned.Scrolled);
        page.Do("scrollTo(0, 300)");
        Assert.Equal(new ScrolledPart(60, 370, 300, 200, 0, -100, false), page.Wheel(100, 100, 0, 100, goesOn: true).Turned.Scrolled);
    }

    /// <summary>It is told nothing when that is not all that changed, or not all of it moved alike.</summary>
    [Theory]
    [InlineData("<div id=\"c\" style=\"position: sticky; top: 0\"></div>")]
    [InlineData("<iframe id=\"c\"></iframe>")]
    [InlineData("", "transform: rotate(10deg)")]
    [InlineData("", "", "document.body.style.transform = 'scale(0.5)'")]
    [InlineData("<div id=\"c\" style=\"anchor-name: --a\"></div>", "", "document.body.insertAdjacentHTML('beforeend', '<div id=\"a\" style=\"position: fixed; position-anchor: --a; top: anchor(top)\"></div>')")]
    [InlineData("", "", "$('b').addEventListener('wheel', function () { this.title = 'x'; })")]
    [InlineData("", "", "$('b').addEventListener('wheel', function () { Promise.resolve().then(function () { $('b').title = 'x'; }); })")]
    [InlineData("", "", "", "<div id=\"w\" style=\"overflow: hidden\">@<p id=\"n\">beside it</p></div>")]
    public void WhenItIsNotThatSimple(string content, string style = "", string script = "", string around = "@")
    {
        using var page = Box(content, style, script, around);
        var turned = page.Wheel(60, 140, 0, 100).Turned;

        Assert.Equal((null, "0/100"), (turned.Scrolled, page.Ask("at('b')")));
    }

    /// <summary>What looks like that and is as simple is told.</summary>
    [Theory]
    [InlineData("<div id=\"c\" style=\"overflow: auto\"><div style=\"position: sticky; top: 0\"></div></div>")]
    [InlineData("<div id=\"c\" style=\"position: absolute\"></div>")]
    [InlineData("<iframe style=\"display: none\"></iframe>")]
    [InlineData("<div id=\"c\" style=\"anchor-name: --a\"></div>", "document.body.insertAdjacentHTML('beforeend', '<div id=\"a\" style=\"position: fixed; top: anchor(--a top)\"></div>')")]
    [InlineData("", "$('b').addEventListener('wheel', function () { window.x = 1; }); $('b').onscroll = function () { this.title = 'x'; }")]
    [InlineData("", "", "<div id=\"w\" style=\"overflow: hidden\"> @ <p style=\"display: none\">x</p></div>")]
    public void WhenItIsThatSimpleAfterAll(string content, string script = "", string around = "@")
    {
        using var page = Box(content, script: script, around: around);

        Assert.Equal(new ScrolledPart(20, 100, 200, 200, 0, -100, false), page.Wheel(190, 290, 0, 100).Turned.Scrolled);
    }
}
