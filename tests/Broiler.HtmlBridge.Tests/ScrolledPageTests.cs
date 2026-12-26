namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// On a page that is scrolled itself, the cases in which it takes more than the scroll to say where something is: a root
/// element that is transformed, what is fixed in one, an anchor that is fixed, a view transition, and a click that no pointer
/// made.
/// </summary>
/// <remarks>
/// <para>
/// The others are <see cref="ScrolledPositionTests"/>', and what a host draws and presses is
/// <see cref="HostDrawnPositionTests"/>'.
/// </para>
/// <para>
/// What a script is told is Chromium's, measured over the same pages, in a window of 1024 by 768 pixels. A page is 5,000
/// pixels wide and high, and the boxes declared are where things are with nothing scrolled. Points are the window's.
/// </para>
/// </remarks>
public class ScrolledPageTests
{
    // Where something is, to a tenth of a pixel, and what is at a point: of the page, or of the document in its frame f. An
    // event is told with its place in the window, on the page and in its target.
    private const string Measuring =
        "function tenths(n) { return Math.round(n * 10) / 10; }" +
        "function box(e) { var r = e.getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(tenths).join(); }" +
        "function rect(id) { return box($(id)); }" +
        "function hit(x, y) { return nameOf(document.elementFromPoint(x, y)); }" +
        "function framed(id) { return box($('f').contentDocument.getElementById(id)); }" +
        "function hitFramed(x, y) { return nameOf($('f').contentDocument.elementFromPoint(x, y)); }" +
        "function tell(type) { document.addEventListener(type, function (e) {" +
        " note(e.type + ' ' + nameOf(e.target) + ' ' + [e.clientX, e.clientY, e.pageX, e.pageY, e.offsetX, e.offsetY].map(tenths).join()); }, true); }";

    private static ComponentPage Page(string body, string boxes, string tell = "mousedown") =>
        new(body, boxes, $"{Measuring}tell('{tell}');", size: "5000,5000");

    /// <summary>A transform draws what is on the page before the page is scrolled, that of the root as well.</summary>
    [Theory]
    [InlineData("t", "transform: scale(.5); transform-origin: 0 0", 0, 500, "10,-150,50,20")]
    [InlineData("t", "transform: rotate(90deg); transform-origin: 0 0", 0, 100, "-740,-80,40,100")]
    [InlineData("root", "transform: scale(.5); transform-origin: 0 0", 0, 300, "10,50,50,20")]
    [InlineData("root", "transform: scale(2); transform-origin: 0 0", 30, 1000, "10,400,200,80")]
    [InlineData("root", "transform: rotate(90deg); transform-origin: 400px 400px", 0, 100, "60,-80,40,100")]
    public void ATransformedPageIsScrolled(string element, string style, int left, int top, string expected)
    {
        using var page = Page("<div id=\"t\"><button id=\"c\">x</button></div>", "t 0,0,1000,1000 c 20,700,100,40");
        page.Do($"$('{element}').style.cssText += '; {style}'");

        Assert.Equal(expected, page.Do($"scrollTo({left}, {top})").Ask("rect('c')"));
    }

    /// <summary>As above, in a frame.</summary>
    [Fact]
    public void TheTransformedDocumentOfAFrameIsScrolled()
    {
        using var page = Page(
            "<iframe id=\"f\" srcdoc=\"<html id='in' style='transform: scale(.5); transform-origin: 0 0'><body style='margin: 0'><div id='p' style='height: 1000px'></div>" +
            "<button id='c' style='display: block; width: 100px; height: 40px; margin: 0; border: 0; padding: 0'>x</button><div id='s' style='height: 1000px'></div></body></html>\"></iframe>",
            "f 20,100,300,200 in 20,100,300,2040 p 20,100,300,1000 c 20,1100,100,40 s 20,1140,300,1000");

        page.Do("$('f').contentWindow.scrollTo(0, 450)");

        Assert.Equal("0,50,50,20 c", page.Ask("framed('c') + ' ' + hitFramed(10, 60)"));
    }

    /// <summary>
    /// What is fixed is so in a root element that is transformed or contains its paint, and goes with the page then. A host
    /// draws it there as well (Broiler.HTML since 0.1.0-preview.36), so that is where the user presses it.
    /// </summary>
    [Theory]
    [InlineData("transform: translateX(0)", 150)]
    [InlineData("will-change: transform", 150)]
    [InlineData("contain: paint", 150)]
    [InlineData("position: relative", 250)]
    public void WhatIsFixedInTheRootGoesWithThePage(string style, int top)
    {
        using var page = Page("<button id=\"c\" style=\"position: fixed; left: 20px; top: 250px\">x</button>", "c 20,250,100,40");
        page.Do($"$('root').style.cssText += '; {style}'");

        page.Do("scrollTo(0, 100)");

        Assert.Equal($"20,{top},100,40 c", page.Ask($"rect('c') + ' ' + hit(30, {top + 10})"));
        Assert.Equal($"mousedown c 30,{top + 10},30,{top + 110},10,10", page.Press(30, top + 110).Notes());
    }

    /// <summary>In a frame a host draws it in the window of that all the same, and so that is where the user presses it.</summary>
    [Fact]
    public void WhatIsFixedInTheRootOfAFrame()
    {
        using var page = Page(
            "<iframe id=\"f\" srcdoc=\"<html id='in' style='transform: translateX(0)'><body style='margin: 0'><button id='c' style='position: fixed; left: 20px; top: 150px; width: 100px; height: 40px; margin: 0; border: 0; padding: 0'>x</button>" +
            "<div id='s' style='height: 1000px'></div></body></html>\"></iframe>",
            "f 20,100,300,200 in 20,100,300,1000 c 40,250,100,40 s 20,100,300,1000");
        page.Do("$('f').contentDocument.addEventListener('mousedown', function (e) { note(e.target.id); }); $('f').contentWindow.scrollTo(0, 100)");

        Assert.Equal("20,50,100,40 c", page.Ask("framed('c') + ' ' + hitFramed(30, 60)"));
        Assert.Equal("s c", page.Press(50, 170).Notes() + " " + page.Press(50, 260).Notes());
    }

    /// <summary>
    /// What is placed by an anchor that is fixed stays next to it when it is fixed itself, and goes with the page when it is
    /// <c>absolute</c>: the anchor has not moved away from it.
    /// </summary>
    [Theory]
    [InlineData("fixed", 640)]
    [InlineData("absolute", 140)]
    public void WhatIsPlacedByAFixedAnchor(string position, int expected)
    {
        using var page = Page("<button id=\"a\" style=\"position: fixed; anchor-name: --a\">x</button>" +
            $"<div id=\"c\" style=\"position: {position}; position-anchor: --a; left: auto; top: auto; position-area: bottom\"></div>", "a 120,600,100,40 c 120,640,100,40");

        page.Do("scrollTo(0, 500)");

        Assert.Equal($"120,600,100,40 120,{expected},100,40 c", page.Ask($"rect('a') + ' ' + rect('c') + ' ' + hit(130, {expected + 10})"));
        Assert.Equal($"mousedown c 130,{expected + 10},130,{expected + 510},10,10", page.Press(130, expected + 510).Notes());
    }

    /// <summary>
    /// What a view transition shows an element by is where the window has that, be it from before the transition or after,
    /// and what it shows the page by is all of the window.
    /// </summary>
    [Theory]
    [InlineData("scrollTo(10, 500); $('b').scrollTop = 250", "", "0,0 10,100 10,5 690,150")]
    [InlineData("scrollTo(0, 500)", "scrollTo(0, 700)", "0,0 20,100 10,5 700,400")]
    [InlineData("scrollTo(0, 500); $('c').style.viewTransitionName = 'none'", "$('c').style.viewTransitionName = 'c'", "0,0 20,100 10,5 700,400")]
    public void AViewTransitionOfAScrolledPage(string before, string update, string expected)
    {
        using var page = Page("<div id=\"c\" style=\"view-transition-name: c\"></div><div id=\"h\" style=\"position: fixed; view-transition-name: h\"></div>" +
            "<div id=\"b\" style=\"overflow: hidden\"><div id=\"d\" style=\"view-transition-name: d\"></div><div id=\"fill\"></div></div>",
            "c 20,600,100,40 h 10,5,300,50 b 700,600,200,100 d 700,900,50,20 fill 700,600,1,1200");

        page.Do(before);
        page.Do($"document.startViewTransition(function () {{ {update} }})");

        var groups = System.Text.RegularExpressions.Regex.Matches(page.Rendered, @"transform: ?translate\(([\d.-]+)px, ?([\d.-]+)px\)");
        Assert.Equal(expected, string.Join(' ', groups.Select(static group => $"{group.Groups[1].Value},{group.Groups[2].Value}")));
    }

    /// <summary>A click that no pointer made is at the corner of the window, which is as far down the page as that is scrolled.</summary>
    [Fact]
    public void AClickWithoutAPointer()
    {
        using var page = Page("<button id=\"c\">x</button>", "c 20,600,100,40", "click");
        page.Do("scrollTo(0, 500); $('c').focus({ preventScroll: true })");

        Assert.Equal("click c 0,0,0,500,0,0", page.Key("Enter").Notes());
        Assert.Equal("click c 0,0,0,500,0,0", page.Do("$('c').click()").Notes());
    }
}
