namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What of a page scrolls, which way, how far and in which pixels, as in Chromium: the same whether a script scrolls
/// it, by <c>scrollTop</c>, <c>scrollLeft</c>, <c>scrollTo()</c> or <c>scrollIntoView()</c>, or something in it gets
/// the focus.
/// </summary>
/// <remarks>
/// <para>
/// <b>Some boxes and pages did not scroll.</b> <c>direction: rtl</c> counted beside a <c>writing-mode</c> alone, and a
/// <c>dir</c> attribute not at all; <c>overflow-x: hidden</c> scrolled across and not down; <c>overflow: clip</c> on
/// the root held the page; a page with a <c>zoom</c> scrolled half of the way; and a modal dialog higher than the
/// window, which only the user agent's sheet lets scroll, did not.
/// </para>
/// <para>
/// What a row expects is what the page answers after each of its scrolls, every one from a page where nothing is
/// scrolled, measured in Chromium over the same page (<see cref="LaidOutPage"/>).
/// </para>
/// </remarks>
public class ScrollRuleTests
{
    /// <summary>A box of 300 by 200 pixels with 2,000 by 1,000 in it, and a button of 100 by 20 at 900,500 of that.</summary>
    private static string Box(string style, string attributes = "") =>
        $"<div id=\"b\" {attributes} style=\"width: 300px; height: 200px; {style}\"><div id=\"w\" style=\"width: 2000px; height: 1000px; position: relative\">" +
        "<button id=\"c\" style=\"position: absolute; left: 900px; top: 500px\">x</button></div></div>";

    private const string InTheBox = "root 0,0,1024,200 body 0,0,1024,200 b 0,0,300,200 w 0,0,2000,1000 c 900,500,100,20";

    // The same in something that runs from right to left, which has the box at its right end.
    private const string InTheBoxAtTheRight = "root 0,0,1024,200 body 0,0,1024,200 b 724,0,300,200 w 724,0,2000,1000 c 1624,500,100,20";

    /// <summary>
    /// <c>visible</c> beside an axis that scrolls is <c>auto</c>, so a box that scrolls on one axis scrolls on both.
    /// <c>clip</c> is not: it holds its axis beside one that scrolls, and a box that only clips does not scroll at all.
    /// </summary>
    [Theory]
    [InlineData("overflow-x: hidden", "500,0 0,0 | 0,500 0,0 | 500,100 0,0 | 700,500 0,0 | 800,410 0,0")]
    [InlineData("overflow-y: hidden", "500,0 0,0 | 0,500 0,0 | 500,100 0,0 | 700,500 0,0 | 800,410 0,0")]
    [InlineData("overflow-x: hidden; overflow-y: visible", "500,0 0,0 | 0,500 0,0 | 500,100 0,0 | 700,500 0,0 | 800,410 0,0")]
    [InlineData("overflow-x: scroll", "500,0 0,0 | 0,500 0,0 | 500,100 0,0 | 700,500 0,0 | 800,410 0,0")]
    [InlineData("overflow: visible auto", "500,0 0,0 | 0,500 0,0 | 500,100 0,0 | 700,500 0,0 | 800,410 0,0")]
    [InlineData("overflow: hidden", "500,0 0,0 | 0,500 0,0 | 500,100 0,0 | 700,500 0,0 | 800,410 0,0")]
    [InlineData("overflow-x: clip; overflow-y: hidden", "0,0 0,0 | 0,500 0,0 | 0,100 0,0 | 0,500 0,0 | 0,410 0,0")]
    [InlineData("overflow: auto clip", "500,0 0,0 | 0,0 0,0 | 500,0 0,0 | 700,0 0,0 | 800,0 0,0")]
    [InlineData("overflow-x: clip", "0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,232 | 0,0 0,0")]
    [InlineData("overflow: clip", "0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,0")]
    [InlineData("overflow: visible", "0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,232 | 0,0 0,0")]
    public void OverflowOnOneAxis(string style, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(Box(style), InTheBox,
            "var b = $('b'), c = $('c'); return each(() => at(b) + ' ' + page()," +
            " () => b.scrollLeft = 500, () => b.scrollTop = 500, () => b.scrollTo(500, 100), () => c.scrollIntoView(), () => c.focus());"));

    /// <summary><c>overflow</c> makes no box of an inline element. One that is out of the flow, floated or an item of a flex box is a block, and scrolls.</summary>
    [Theory]
    [InlineData("", "position: relative", "root 0,0,1024,1220 body 0,0,1024,1220 i 0,0,1024,1000 c 0,1000,100,20 j 0,1020,300,1000", "0,0 0,0 | 0,0 0,626")]
    [InlineData("", "position: absolute", "root 0,0,1024,0 body 0,0,1024,0 b 0,0,300,200 i 0,0,1024,1000 c 0,1000,100,20 j 0,1020,1024,1000", "0,500 0,0 | 0,910 0,0")]
    [InlineData("", "float: left", "root 0,0,1024,0 body 0,0,1024,0 b 0,0,300,200 i 0,0,300,1000 c 0,1000,100,20 j 0,1020,300,1000", "0,500 0,0 | 0,910 0,0")]
    [InlineData("display: flex", "", "root 0,0,1024,200 body 0,0,1024,200 b 0,0,300,200 i 0,0,300,1000 c 0,1000,100,20 j 0,1020,300,1000", "0,500 0,0 | 0,910 0,0")]
    public void AnInlineElementThatScrolls(string around, string style, string boxes, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div style=\"{around}\"><span id=\"b\" style=\"overflow: auto; width: 300px; height: 200px; {style}\"><i id=\"i\" style=\"display: block; height: 1000px\"></i><button id=\"c\">x</button><i id=\"j\" style=\"display: block; height: 1000px\"></i></span></div>",
            boxes, "var b = $('b'), c = $('c'); return each(() => at(b) + ' ' + page(), () => b.scrollTop = 500, () => c.focus());"));

    /// <summary>
    /// A box runs from right to left by its own <c>direction</c>, by its <c>dir</c> attribute or by those of what it is
    /// in, the nearest first, with a <c>writing-mode</c> beside it or none: it starts at its right end, and the
    /// positions to the left of that are negative.
    /// </summary>
    [Theory]
    [InlineData("", "", "direction: rtl", true)]
    [InlineData("", "", "direction: rtl; writing-mode: horizontal-tb", true)]
    [InlineData("", "dir=\"rtl\"", "", true)]
    [InlineData("", "dir=\"RTL\"", "", true)]
    [InlineData("", "class=\"r\"", "", true)]
    [InlineData("dir=\"rtl\"", "", "", true)]
    [InlineData("dir=\"rtl\"", "dir=\"nonsense\"", "", true)]
    [InlineData("style=\"direction: rtl\"", "", "", true)]
    [InlineData("dir=\"rtl\"", "dir=\"ltr\"", "", false)]
    [InlineData("style=\"direction: rtl\"", "dir=\"ltr\"", "", false)]
    [InlineData("", "dir=\"rtl\"", "direction: ltr", false)]
    [InlineData("", "", "", false)]
    public void WhichWayABoxRuns(string around, string attributes, string style, bool rightToLeft) =>
        Assert.Equal(
            rightToLeft
                ? "rtl 2000,300/1000,200 -500,0 | 0,0 | -1700,0 | -500,100 | -800,500 | -900,410"
                : "ltr 2000,300/1000,200 0,0 | 500,0 | 0,0 | 0,100 | 700,500 | 800,410",
            LaidOutPage.Run($"<section {around}>{Box("overflow: auto; " + style, attributes)}</section>", around.Length > 0 ? InTheBoxAtTheRight : InTheBox,
                "var b = $('b'), c = $('c'); return getComputedStyle(b).direction + ' ' + sizes(b) + ' ' + each(() => at(b)," +
                " () => b.scrollLeft = -500, () => b.scrollLeft = 500, () => b.scrollLeft = -99999, () => b.scrollTo(-500, 100), () => c.scrollIntoView(), () => c.focus());",
                ".r { direction: rtl }"));

    /// <summary><c>dir="auto"</c> goes by the first letter in the element, and a <c>dir</c> or a <c>direction</c> can change.</summary>
    [Fact]
    public void ADirectionCanChange() =>
        Assert.Equal("ltr ltr | rtl rtl | ltr rtl | rtl rtl | ltr rtl | rtl ltr | 500,0 -500,0", LaidOutPage.Run(
            Box("overflow: auto") + "<p id=\"p\" dir=\"auto\"><i id=\"i\">\u05d0</i>bc</p>", InTheBox.Replace("1024,200", "1024,219", StringComparison.Ordinal) + " p 0,200,1024,19 i 0,200,8,19",
            "var b = $('b'), c = $('c'), p = $('p'), i = $('i'), of = (...all) => all.map(e => getComputedStyle(e).direction).join(' '), said = [];" +
            "said.push(of(b, c));" +
            "said.push(of(p, i));" +
            "i.textContent = 'a'; said.push(of(p, c).split(' ')[0] + ' ' + (b.dir = 'rtl', of(c)));" +
            "said.push(of(b, c));" +
            "b.style.direction = 'ltr'; c.dir = 'rtl'; said.push(of(b, c));" +
            "b.style.direction = ''; c.style.direction = 'ltr'; said.push(of(b, c));" +
            "b.dir = ''; b.scrollLeft = 500; var before = at(b); document.dir = 'rtl'; b.scrollLeft = -500; said.push(before + ' ' + at(b));" +
            "return said.join(' | ');"));

    /// <summary>
    /// What is too wide for a box that runs from right to left sticks out of it to the left, wherever the layout has
    /// it, and what is not is in view with it unscrolled. A float to the left, and what is placed to the right, is out of reach.
    /// </summary>
    [Theory]
    [InlineData("a block at the right end of a wide one", "", "<div id=\"w\" style=\"width: 2000px; height: 50px\"><button id=\"c\">x</button></div>",
        "w 0,0,2000,50 c 1900,0,100,20", "2000,300 0 0 0 0")]
    [InlineData("one in the middle of it", "", "<div id=\"w\" style=\"width: 2000px; height: 50px\"><button id=\"c\" style=\"margin-right: 900px\">x</button></div>",
        "w 0,0,2000,50 c 1000,0,100,20", "2000,300 -800 -900 -800 -700")]
    [InlineData("one beside a wide one", "", "<div id=\"w\" style=\"width: 2000px; height: 50px\"></div><button id=\"c\">x</button>",
        "w 0,0,2000,50 c 200,50,100,20", "2000,300 0 0 0 0")]
    [InlineData("one in a wide one in another", "", "<div id=\"w\" style=\"width: 2000px\"><div id=\"v\" style=\"width: 2500px; height: 50px\"><button id=\"c\" style=\"margin-right: 2200px\">x</button></div></div>",
        "w 0,0,2000,50 v 0,0,2500,50 c 200,0,100,20", "2500,300 -2100 -2200 -2100 -2000")]
    [InlineData("one in a wide one that runs from left to right", "", "<div id=\"w\" style=\"direction: ltr; width: 2000px; height: 50px\"><button id=\"c\" style=\"margin-left: 900px\">x</button></div>",
        "w 0,0,2000,50 c 900,0,100,20", "2000,300 -900 -800 -900 -1000")]
    [InlineData("one that is placed in a wide one", "", "<div id=\"w\" style=\"position: relative; width: 2000px; height: 50px\"><button id=\"c\" style=\"position: absolute; left: 900px\">x</button></div>",
        "w 0,0,2000,50 c 900,0,100,20", "2000,300 -900 -1000 -900 -800")]
    [InlineData("the last item of a flex box", "display: flex", "<button id=\"i\" style=\"flex: none; width: 200px\">x</button><button id=\"j\" style=\"flex: none; width: 200px\">x</button><button id=\"c\" style=\"flex: none; width: 200px\">x</button>",
        "i 0,0,200,20 j 200,0,200,20 c 400,0,200,20", "600,300 -300 -300 -300 -300")]
    [InlineData("the first item", "display: flex", "<button id=\"c\" style=\"flex: none; width: 200px\">x</button><button id=\"i\" style=\"flex: none; width: 200px\">x</button><button id=\"j\" style=\"flex: none; width: 200px\">x</button>",
        "c 0,0,200,20 i 200,0,200,20 j 400,0,200,20", "600,300 0 0 0 0")]
    [InlineData("the middle of a line that does not break", "white-space: nowrap; font-size: 0", "<button id=\"i\" style=\"display: inline-block; width: 200px\">x</button><button id=\"c\" style=\"display: inline-block; width: 200px\">x</button><button id=\"j\" style=\"display: inline-block; width: 200px\">x</button>",
        "i 0,0,200,20 c 200,0,200,20 j 400,0,200,20", "600,300 0 -200 -150 -100")]
    [InlineData("a cell of a wide table", "", "<table id=\"w\" style=\"width: 900px; border-spacing: 0\"><tr id=\"r\"><td id=\"i\" style=\"width: 300px; padding: 0\"></td><td id=\"c\" tabindex=\"0\" style=\"width: 300px; height: 20px; padding: 0\"></td><td id=\"j\" style=\"width: 300px; padding: 0\"></td></tr></table>",
        "w 0,0,900,20 r 0,0,0,0 i 0,0,300,20 c 300,0,300,20 j 600,0,300,20", "900,300 -300 -300 -300 -300")]
    [InlineData("a row of one", "", "<table id=\"w\" style=\"width: 900px; border-spacing: 0\"><tr id=\"c\" tabindex=\"0\"><td id=\"i\" style=\"width: 300px; padding: 0; height: 20px\"></td></tr></table>",
        "w 0,0,900,20 c 0,0,0,0 i 0,0,900,20", "900,300 0 0 -300 -600")]
    [InlineData("a float to the left", "", "<div id=\"w\" style=\"float: left; width: 2000px; height: 50px\"><button id=\"c\" style=\"margin-right: 900px\">x</button></div>",
        "w 0,0,2000,50 c 1000,0,100,20", "300,300 0 0 0 0")]
    [InlineData("a float to the right", "", "<div id=\"w\" style=\"float: right; width: 2000px; height: 50px\"><button id=\"c\" style=\"margin-right: 900px\">x</button></div>",
        "w -1700,0,2000,50 c -700,0,100,20", "2000,300 -800 -900 -800 -700")]
    [InlineData("a box that is placed to the left", "position: relative", "<button id=\"c\" style=\"position: absolute; left: -900px\">x</button>",
        "c -900,0,100,20", "1200,300 -900 -900 -900 -900")]
    [InlineData("a box that is placed to the right", "position: relative", "<button id=\"c\" style=\"position: absolute; left: 900px\">x</button>",
        "c 900,0,100,20", "300,300 0 0 0 0")]
    public void WhereThingsAreInABoxThatRunsFromRightToLeft(string what, string style, string inside, string boxes, string expected) =>
        Assert.Equal((what, expected), (what, LaidOutPage.Run(
            $"<div id=\"b\" style=\"direction: rtl; width: 300px; height: 200px; overflow: auto; {style}\">{inside}</div>",
            "root 0,0,1024,200 body 0,0,1024,200 b 0,0,300,200 " + boxes,
            "var b = $('b'), c = $('c'); return sizes(b).split('/')[0] + ' ' + each(() => Math.round(b.scrollLeft), () => c.focus()," +
            " () => c.scrollIntoView({ inline: 'start' }), () => c.scrollIntoView({ inline: 'center' }), () => c.scrollIntoView({ inline: 'end' })).split(' | ').join(' ');")));

    private const string WidePage = "<div id=\"w\" style=\"width: 3000px; height: 5000px; position: relative\"><button id=\"c\" style=\"position: absolute; left: 900px; top: 2000px\">x</button></div>";

    private const string OnTheWidePage = "root 0,0,1024,5000 body 0,0,1024,5000 w 0,0,3000,5000 c 900,2000,100,20";

    /// <summary>The page runs as its body does: by the direction of that, which it can have from the root element.</summary>
    [Theory]
    [InlineData("dir=\"rtl\"", "", true)]
    [InlineData("", "html { direction: rtl }", true)]
    [InlineData("", "body { direction: rtl }", true)]
    [InlineData("", "html { direction: rtl; overflow: hidden }", true)]
    [InlineData("dir=\"rtl\"", "body { direction: ltr }", false)]
    public void WhichWayThePageRuns(string html, string css, bool rightToLeft) =>
        Assert.Equal(
            rightToLeft
                ? "3000,1024/5000,768 -500,0 | 0,0 | -1976,4232 | -300,300 | -1076,2000 | -1538,1626 | -1538,1626"
                : "3000,1024/5000,768 0,0 | 500,0 | 0,4232 | 0,300 | 0,2000 | 438,1626 | 0,1626",
            LaidOutPage.Run(WidePage, OnTheWidePage,
                "var c = $('c'); return sizes(document.documentElement) + ' ' + each(page, () => scrollTo(-500, 0), () => scrollTo(500, 0), () => scrollTo(-99999, 99999)," +
                " () => scrollBy(-300, 300), () => c.scrollIntoView(), () => c.scrollIntoView({ block: 'center', inline: 'center' }), () => c.focus());", css, html));

    /// <summary>
    /// The page scrolls whatever <c>overflow</c> its root and its body have: <c>clip</c> goes to the viewport as
    /// <c>hidden</c>, which holds the user alone. What a body with an <c>overflow</c> of its own cuts off is not on the
    /// page, on that axis; what goes to the viewport cuts off nothing, however high the body is.
    /// </summary>
    [Theory]
    [InlineData("", true, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    [InlineData("html { overflow: clip }", true, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    [InlineData("body { overflow: clip }", true, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    [InlineData("html { overflow-x: clip }", true, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    [InlineData("body { overflow-x: clip; overflow-y: visible }", true, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    [InlineData("body { overflow: hidden }", true, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    [InlineData("html, body { overflow-x: clip }", true, "1024,1024/5000,768 0,1000 | 0,4232 | 0,1000 | 0,2000 | 0,1626 | 0,1626")]
    [InlineData("html, body { overflow: clip }", true, "1024,1024/5000,768 0,1000 | 0,4232 | 0,1000 | 0,2000 | 0,1626 | 0,1626")]
    [InlineData("html, body { height: 100%; overflow-x: clip }", false, "1024,1024/5000,768 0,1000 | 0,4232 | 0,1000 | 0,2000 | 0,1626 | 0,1626")]
    [InlineData("html, body { height: 100% } body { overflow-x: hidden }", false, "3000,1024/5000,768 0,1000 | 1976,4232 | 0,1000 | 0,2000 | 438,1626 | 0,1626")]
    public void ThePageScrollsWhateverItsOverflow(string css, bool asHighAsItsContent, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(WidePage, asHighAsItsContent ? OnTheWidePage : "root 0,0,1024,768 body 0,0,1024,768 w 0,0,3000,5000 c 900,2000,100,20",
            "var c = $('c'), html = document.documentElement; return sizes(html) + ' ' + each(page, () => scrollTo(0, 1000), () => scrollTo(99999, 99999)," +
            " () => html.scrollTop = 1000, () => c.scrollIntoView(), () => c.scrollIntoView({ block: 'center', inline: 'center' }), () => c.focus());", css));

    /// <summary>
    /// A body with an <c>overflow</c> that is not the viewport's is a box like any other, and it is what scrolls the
    /// page's content when it is cut off at the window. One without does not scroll, and a position it is given counts
    /// for nothing.
    /// </summary>
    [Theory]
    [InlineData("html, body { height: 100%; overflow: auto }", 768, "3000,1024/5000,768 | 0,0 0,1000 | 0,0 0,4232 | 0,0 0,2000 | 0,0 0,1626")]
    [InlineData("html, body { height: 100%; overflow-x: hidden }", 768, "3000,1024/5000,768 | 0,0 0,1000 | 0,0 0,4232 | 0,0 0,2000 | 0,0 0,1626")]
    [InlineData("html { overflow: clip } body { overflow: auto; height: 600px }", 600, "3000,1024/5000,600 | 0,0 0,1000 | 0,0 0,4400 | 0,0 0,2000 | 0,0 0,1710")]
    [InlineData("html, body { height: 100% }", 768, "3000,1024/5000,768 | 0,1000 0,0 | 0,4232 0,0 | 0,2000 0,0 | 0,1626 0,0")]
    public void TheBodyIsABox(string css, int height, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(WidePage, $"root 0,0,1024,{(height == 600 ? 600 : 768)} body 0,0,1024,{height} w 0,0,3000,5000 c 900,2000,100,20",
            "var c = $('c'), body = document.body, html = document.documentElement, both = y => body.scrollTop = html.scrollTop = y;" +
            "return sizes(body) + ' | ' + each(() => page() + ' ' + at(body), () => both(1000), () => both(99999), () => { both(700); c.scrollIntoView(); }, () => { both(700); c.focus(); });", css));

    /// <summary>What is fixed in the window is no part of the page, however high it is, and neither is a modal dialog or a popover. A dialog that is not modal is one.</summary>
    [Theory]
    [InlineData("<div id=\"g\" style=\"position: fixed; top: 0; width: 50px; height: 3000px\"></div>", "", "g 0,0,50,3000", "768 0,0")]
    [InlineData("<div id=\"g\" popover style=\"inset: 0; margin: 0; padding: 0; border: 0; width: 50px; height: 3000px\"></div>", "$('g').showPopover();", "g 0,0,50,3000", "768 0,0")]
    [InlineData("<dialog id=\"g\" style=\"inset: 0; margin: 0; padding: 0; border: 0; width: 50px; height: 3000px; max-height: none\"></dialog>", "$('g').showModal();", "g 0,0,50,3000", "768 0,0")]
    [InlineData("<dialog id=\"g\" style=\"inset: 0; margin: 0; padding: 0; border: 0; width: 50px; height: 3000px\"></dialog>", "$('g').show();", "g 0,0,50,3000", "3000 0,1000")]
    public void WhatIsFixedIsNoPartOfThePage(string element, string open, string box, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run("<div id=\"p\" style=\"height: 100px\"></div>" + element, "root 0,0,1024,100 body 0,0,1024,100 p 0,0,1024,100 " + box,
            open + "scrollTo(0, 1000); return document.documentElement.scrollHeight + ' ' + page();"));

    /// <summary>
    /// The page's scroll position is not zoomed with it: a page twice as big scrolls twice as far, as the host shows it.
    /// The lengths of a <c>scroll-margin</c> and a <c>scroll-padding</c> are, by the element that has them, and a
    /// percentage is one of the window.
    /// </summary>
    [Theory]
    [InlineData("html { zoom: 2 }", 2, "6000,1024/10000,768 0,1000 | 4976,9232 | 976,4000 | 1388,3636 | 1388,3636")]
    [InlineData("body { zoom: 2 }", 2, "6000,1024/10000,768 0,1000 | 4976,9232 | 976,4000 | 1388,3636 | 1388,3636")]
    [InlineData("html { zoom: 0.5 }", 0.5, "1500,1024/2500,768 0,1000 | 476,1732 | 0,1000 | 0,621 | 0,621")]
    [InlineData("html { zoom: 2; direction: rtl }", 2, "6000,1024/10000,768 0,1000 | 0,9232 | -3176,4000 | -3588,3636 | -3588,3636")]
    [InlineData("html { zoom: 2 } #c { scroll-margin: 30px }", 2, "6000,1024/10000,768 0,1000 | 4976,9232 | 1036,3940 | 1388,3636 | 1388,3636")]
    [InlineData("html { zoom: 2; scroll-padding-top: 30px }", 2, "6000,1024/10000,768 0,1000 | 4976,9232 | 976,3940 | 1388,3606 | 1388,3606")]
    [InlineData("body { zoom: 2 } html { scroll-padding-top: 30px }", 2, "6000,1024/10000,768 0,1000 | 4976,9232 | 976,3970 | 1388,3621 | 1388,3621")]
    [InlineData("html { zoom: 2; scroll-padding: 10% }", 2, "6000,1024/10000,768 0,1000 | 4976,9232 | 1078,3923 | 1388,3636 | 1388,3636")]
    public void AZoomedPage(string css, double zoom, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(WidePage,
            FormattableString.Invariant($"root 0,0,1024,{5000 * zoom} body 0,0,1024,{5000 * zoom} w 0,0,{3000 * zoom},{5000 * zoom} c {900 * zoom},{2000 * zoom},{100 * zoom},{20 * zoom}"),
            "var c = $('c'), html = document.documentElement; return sizes(html) + ' ' + each(page, () => html.scrollTop = 1000, () => scrollTo(99999, 99999)," +
            " () => c.scrollIntoView(), () => c.scrollIntoView({ block: 'center', inline: 'center' }), () => c.focus());", css));

    /// <summary>A box counts its positions in its own pixels, whatever zooms it, and the page around it in its own.</summary>
    [Theory]
    [InlineData("#b { zoom: 2 }", 1, 2, "2000,300/1000,200 | 1700,800 0,0 | 700,500 0,300 | 800,410 0,116 | 800,410 0,0")]
    [InlineData("html { zoom: 2 }", 2, 2, "2000,300/1000,200 | 1700,800 0,0 | 700,500 0,600 | 800,410 0,416 | 800,410 0,416")]
    [InlineData("html { zoom: 2 } #b { zoom: 1.5 }", 2, 3, "2000,300/1000,200 | 1700,800 0,0 | 700,500 0,600 | 800,410 0,516 | 800,410 0,516")]
    public void AZoomedBox(string css, double page, double box, string expected)
    {
        var (top, end) = (300 * page, 300 * page + 200 * box);
        Assert.Equal(expected, LaidOutPage.Run($"<div id=\"p\" style=\"height: 300px\"></div>{Box("overflow: auto")}<div id=\"q\" style=\"height: 5000px\"></div>",
            FormattableString.Invariant($"root 0,0,1024,{end + 5000 * page} body 0,0,1024,{end + 5000 * page} p 0,0,1024,{top} b 0,{top},{300 * box},{200 * box} ") +
            FormattableString.Invariant($"w 0,{top},{2000 * box},{1000 * box} c {900 * box},{top + 500 * box},{100 * box},{20 * box} q 0,{end},1024,{5000 * page}"),
            "var b = $('b'), c = $('c'); return sizes(b) + ' | ' + each(() => at(b) + ' ' + page(), () => b.scrollTo(99999, 99999)," +
            " () => c.scrollIntoView(), () => c.scrollIntoView({ block: 'center', inline: 'center' }), () => c.focus());", css));
    }

    /// <summary>
    /// While the user has zoomed in to twice the size, the visual viewport shows half of the window each way, and
    /// what is scrolled to comes into that: it moves in the window first, and the page scrolls by what is left. To
    /// what is fixed it moves alone, and the page's <c>scroll-padding</c> does not count.
    /// </summary>
    /// <remarks>
    /// Where the visual viewport is on the page, and where the page is scrolled to. No script can zoom in in Chromium:
    /// what it answers was measured with <c>Emulation.setPageScaleFactor</c> of the DevTools protocol. The layout has
    /// this zoom in its boxes.
    /// </remarks>
    [Theory]
    [InlineData("", "", "0,2000 0,1616 | 0,1636 0,1252 | 0,1818 0,1434")]
    [InlineData("html { scroll-padding: 30px }", "", "0,1970 0,1586 | 0,1666 0,1282 | 0,1818 0,1434")]
    [InlineData("", "position: fixed; left: 500px; top: 600px", "88,384 0,0 | 88,236 0,0 | 0,384 0,0")]
    [InlineData("html { scroll-padding: 30px }", "position: fixed; left: 500px; top: 600px", "88,384 0,0 | 88,236 0,0 | 0,384 0,0")]
    [InlineData("", "position: fixed; left: 500px; top: 600px; scroll-margin: 30px", "118,384 0,0 | 118,266 0,0 | 0,384 0,0")]
    public void APageTheUserHasZoomedInOn(string css, string style, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 2000px\"></div><button id=\"c\" style=\"{style}\">x</button><div id=\"q\" style=\"height: 3000px\"></div>",
            style.Length == 0
                ? "root 0,0,2048,10040 body 0,0,2048,10040 p 0,0,2048,4000 c 0,4000,200,40 q 0,4040,2048,6000"
                : "root 0,0,2048,10000 body 0,0,2048,10000 p 0,0,2048,4000 c 1000,1200,200,40 q 0,4000,2048,6000",
            "var c = $('c'), zoomedIn = go => () => { visualViewport.scale = 1; visualViewport.scale = 2; go(); };" +
            "return each(() => pair(visualViewport.pageLeft, visualViewport.pageTop) + ' ' + page()," +
            " zoomedIn(() => c.scrollIntoView()), zoomedIn(() => c.scrollIntoView(false)), zoomedIn(() => c.focus()));", css));

    /// <summary>The page is as high as the window at least, and not as the part of it that the user sees.</summary>
    [Fact]
    public void AShortPageTheUserHasZoomedInOn() =>
        Assert.Equal("1024,1024/768,768", LaidOutPage.Run("<div id=\"p\" style=\"height: 100px\"></div>", "root 0,0,2048,200 body 0,0,2048,200 p 0,0,2048,200",
            "visualViewport.scale = 2; return sizes(document.documentElement);"));

    /// <summary>
    /// A modal dialog scrolls what does not fit in it by the user agent's sheet, which also keeps it inside the window,
    /// and so does a popover with a height to keep. The page behind them does not scroll to what is in them. Neither
    /// does as soon as the page gives it an <c>overflow</c> that does not, nor a popover that is as high as its
    /// content, higher than the window or not, or a dialog that is not modal.
    /// </summary>
    [Theory]
    [InlineData("dialog", "$('g').showModal();", "", "462,19,100,730", "4020,730 0,500 0,0 | 0,3290 0,0 | 0,3000 0,0 | 0,2645 0,0")]
    [InlineData("dialog", "$('g').showModal();", "overflow-x: hidden", "462,19,100,730", "4020,730 0,500 0,0 | 0,3290 0,0 | 0,3000 0,0 | 0,2645 0,0")]
    [InlineData("dialog", "$('g').showModal();", "overflow: visible", "462,19,100,730", "4020,730 0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,0")]
    [InlineData("dialog", "$('g').showModal();", "overflow: clip", "462,19,100,730", "4020,730 0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,0")]
    [InlineData("div popover", "$('g').showPopover();", "max-height: 300px", "462,234,100,300", "4020,300 0,500 0,0 | 0,3720 0,0 | 0,3000 0,0 | 0,2860 0,0")]
    [InlineData("div popover", "$('g').showPopover();", "max-height: 300px; overflow: visible", "462,234,100,300", "4020,300 0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,0")]
    [InlineData("div popover", "$('g').showPopover();", "", "462,0,100,4020", "4020,4020 0,0 0,0 | 0,0 0,0 | 0,0 0,0 | 0,0 0,0")]
    [InlineData("dialog", "$('g').show();", "", "462,0,100,4020", "4020,4020 0,0 0,0 | 0,0 0,0 | 0,0 0,3000 | 0,0 0,2626")]
    public void ADialogThatIsHigherThanTheWindow(string tag, string open, string style, string box, string expected)
    {
        var top = int.Parse(box.Split(',')[1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, LaidOutPage.Run(
            $"<{tag} id=\"g\" style=\"padding: 0; border: 0; {style}\"><button id=\"a\">x</button><div id=\"d\" style=\"height: 2980px\"></div><button id=\"c\">x</button><div id=\"e\" style=\"height: 1000px\"></div></{tag.Split(' ')[0]}><div id=\"p\" style=\"height: 5000px\"></div>",
            $"root 0,0,1024,5000 body 0,0,1024,5000 p 0,0,1024,5000 g {box} a 462,{top},100,20 d 462,{top + 20},100,2980 c 462,{top + 3000},100,20 e 462,{top + 3020},100,1000",
            open + "var g = $('g'), c = $('c'); return sizes(g).split('/')[1] + ' ' + each(() => at(g) + ' ' + page()," +
            " () => g.scrollTop = 500, () => g.scrollTo(0, 99999), () => c.scrollIntoView(), () => c.focus());"));
    }

    /// <summary>
    /// Where <c>scrollIntoView()</c> puts an element in a box 200 pixels high, from where that is scrolled to: at its
    /// start, in its middle, at its end or at the nearest edge, with its <c>scroll-margin</c> and its border, where a
    /// transform draws it, and to a whole pixel.
    /// </summary>
    [Theory]
    [InlineData(1000, 20, 0, "", "1000 | 910 | 820 | 820")]
    [InlineData(50, 20, 0, "", "50 | 0 | 0 | 0")]
    [InlineData(100, 20, 110, "", "100 | 10 | 0 | 100")]
    [InlineData(1000, 400, 0, "", "1000 | 1100 | 1200 | 1000")]
    [InlineData(100, 400, 150, "", "100 | 200 | 300 | 150")]
    [InlineData(100, 400, 350, "", "100 | 200 | 300 | 300")]
    [InlineData(1000.5, 20.3, 0, "", "1001 | 911 | 821 | 821")]
    [InlineData(1000, 20, 0, "scroll-margin: 30px", "970 | 910 | 850 | 850")]
    [InlineData(1000, 20, 0, "scroll-margin-top: 30px", "970 | 895 | 820 | 820")]
    [InlineData(1000, 40, 0, "border: 10px solid; overflow: auto", "1000 | 920 | 840 | 840")]
    [InlineData(1000, 20, 0, "transform: translateY(300px)", "1300 | 1210 | 1120 | 1120")]
    [InlineData(1000, 20, 0, "transform: scale(2)", "990 | 910 | 830 | 830")]
    public void WhereScrollIntoViewPutsAnElement(double top, double height, int from, string style, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            FormattableString.Invariant($"<div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto; position: relative\"><div id=\"w\" style=\"height: 2000px\"></div><div id=\"c\" style=\"position: absolute; left: 20px; top: {top}px; box-sizing: border-box; width: 50px; height: {height}px; {style}\"></div></div>"),
            FormattableString.Invariant($"root 0,0,1024,200 body 0,0,1024,200 b 0,0,300,200 w 0,0,300,2000 c 20,{top},50,{height}"),
            $"var b = $('b'), to = block => () => {{ b.scrollTop = {from}; $('c').scrollIntoView({{ block: block }}); }};" +
            "return each(() => b.scrollTop, to('start'), to('center'), to('end'), to('nearest'));"));

    /// <summary>
    /// The start and the end of an element are those of its own direction and writing mode, not of the box it is
    /// scrolled in. Nothing scrolls to an element without a box, and to the root or the body does the page.
    /// </summary>
    [Fact]
    public void WhichWayScrollIntoViewGoes()
    {
        const string box = "<div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto; position: relative\"><div id=\"w\" style=\"width: 2000px; height: 2000px\"></div>" +
            "<div id=\"c\" style=\"position: absolute; left: 900px; top: 900px; width: 50px; height: 20px\"></div><p id=\"n\" style=\"display: none\">x</p><p id=\"m\" style=\"display: contents\"></p></div>" +
            "<div id=\"p\" style=\"height: 5000px\"></div>";
        const string boxes = "root 0,0,1024,5200 body 0,0,1024,5200 b 0,0,300,200 w 0,0,2000,2000 c 900,900,50,20 p 0,200,1024,5000";

        Assert.Equal("900,900 | 650,720 | 650,900 | 900,900 | 650,900 | 900,720 | 650,900 | 650,720", LaidOutPage.Run(box, boxes,
            "var c = $('c'), to = (style, options) => () => { c.style.cssText += style; c.scrollIntoView(options); c.style.direction = c.style.writingMode = ''; };" +
            "return each(() => at($('b')), to('', { inline: 'start' }), to('', { block: 'end', inline: 'end' })," +
            " to(';direction: rtl', { inline: 'start' }), to(';direction: rtl', { inline: 'end' })," +
            " to(';writing-mode: vertical-rl', { block: 'start', inline: 'start' }), to(';writing-mode: vertical-rl', { block: 'end', inline: 'end' })," +
            " to('', undefined), to('', false));"));

        Assert.Equal("100,100 0,300 | 100,100 0,300 | 100,100 0,0 | 100,100 0,4432 | 100,100 0,0", LaidOutPage.Run(box, boxes,
            "var html = document.documentElement, from = go => () => { $('b').scrollTo(100, 100); scrollTo(0, 300); go(); };" +
            "return each(() => at($('b')) + ' ' + page(), from(() => $('n').scrollIntoView()), from(() => $('m').scrollIntoView())," +
            " from(() => html.scrollIntoView()), from(() => html.scrollIntoView(false)), from(() => document.body.scrollIntoView()));"));
    }

    /// <summary>A script scrolls the boxes an element is laid out in to it, as the focus does: not one around those, nor the page to what is fixed in the window.</summary>
    [Theory]
    [InlineData("", "", "0,1000 0,1500 | 0,910 0,1216")]
    [InlineData("", "position: absolute", "0,0 0,2500 | 0,0 0,2126")]
    [InlineData("position: relative", "position: absolute", "0,1000 0,1500 | 0,910 0,1216")]
    [InlineData("", "position: fixed", "0,0 0,0 | 0,0 0,0")]
    [InlineData("overflow: clip", "", "0,0 0,2500 | 0,0 0,2126")]
    public void WhatScrollIntoViewScrolls(string box, string element, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 1500px\"></div><div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto; {box}\"><div id=\"d\" style=\"height: 1000px\"></div><button id=\"c\" style=\"{element}\">x</button><div id=\"e\" style=\"height: 1000px\"></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            $"root 0,0,1024,4700 body 0,0,1024,4700 p 0,0,1024,1500 b 0,1500,300,200 d 0,1500,300,1000 c 0,2500,100,20 e 0,{(element.Length > 0 ? 2500 : 2520)},300,1000 q 0,1700,1024,3000",
            "var b = $('b'), c = $('c'); return each(() => at(b) + ' ' + page(), () => c.scrollIntoView(), () => c.scrollIntoView({ block: 'center' }));"));

    /// <summary>A frame's page scrolls by the same rules, in pixels that a <c>zoom</c> of the page it is in does not change and one of its own does not either.</summary>
    [Theory]
    [InlineData("", "", 1, 1, "3000,300/5000,200 0,500 | 400,2000 0,1000 | 500,1910 0,716")]
    [InlineData("", "html { direction: rtl }", 1, 1, "3000,300/5000,200 -100,500 | -2100,2000 0,1000 | -2200,1910 0,716")]
    [InlineData("", "html { overflow: clip }", 1, 1, "3000,300/5000,200 0,500 | 400,2000 0,1000 | 500,1910 0,716")]
    [InlineData("", "html { zoom: 2 }", 1, 2, "6000,300/10000,200 0,500 | 1100,4000 0,1000 | 1150,3920 0,716")]
    [InlineData("html { zoom: 2 }", "", 2, 1, "3000,300/5000,200 0,500 | 400,2000 0,2000 | 500,1910 0,1816")]
    public void InAFrame(string css, string inner, int page, int zoom, string expected)
    {
        var z = page * zoom;
        var document = $"<!DOCTYPE html><html id='in'><head><style>body {{ margin: 0 }} {inner}</style></head><body><div id='w' style='width: 3000px; height: 5000px; position: relative'>" +
            "<button id='c' style='box-sizing: border-box; padding: 0; border: 0; position: absolute; left: 600px; top: 2000px; width: 100px; height: 20px'>x</button></div></body></html>";
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 1000px\"></div><iframe id=\"f\" style=\"display: block; width: 300px; height: 200px; border: 0\" srcdoc=\"{document}\"></iframe><div id=\"q\" style=\"height: 3000px\"></div>",
            $"root 0,0,1024,{4200 * page} body 0,0,1024,{4200 * page} p 0,0,1024,{1000 * page} f 0,{1000 * page},{300 * page},{200 * page} q 0,{1200 * page},1024,{3000 * page} " +
            $"in 0,{1000 * page},{300 * page * page},{5000 * z} w 0,{1000 * page},{3000 * z},{5000 * z} c {600 * z},{1000 * page + 2000 * z},{100 * z},{20 * z}",
            "var f = $('f').contentWindow, c = f.document.getElementById('c'), where = () => pair(f.scrollX, f.scrollY);" +
            $"f.scrollTo({(inner.Contains("rtl", StringComparison.Ordinal) ? -100 : 0)}, 500); var first = sizes(f.document.documentElement) + ' ' + where();" +
            "c.scrollIntoView(); var second = where() + ' ' + page(); f.scrollTo(0, 0); scrollTo(0, 0); c.focus(); return [first, second, where() + ' ' + page()].join(' | ');", css));
    }

    /// <summary>What snaps comes to rest where its boxes are, on a page and in a box that runs from right to left.</summary>
    [Fact]
    public void WhereAScrollSnapsTo()
    {
        Assert.Equal("0,700 | 0,1366 | 0,1366", LaidOutPage.Run(
            "<div id=\"i\" style=\"scroll-snap-align: start; height: 700px\"></div><div id=\"j\" style=\"scroll-snap-align: start; height: 700px\"></div><div id=\"k\" style=\"scroll-snap-align: center; height: 700px\"></div><div id=\"l\" style=\"height: 900px\"></div>",
            "root 0,0,1024,3000 body 0,0,1024,3000 i 0,0,1024,700 j 0,700,1024,700 k 0,1400,1024,700 l 0,2100,1024,900",
            "return each(page, () => scrollTo(0, 600), () => scrollTo(0, 1300), () => scrollTo(0, 2500));", "html { scroll-snap-type: y mandatory }"));

        Assert.Equal("0,0 | -300,0 | -600,0", LaidOutPage.Run(
            "<div id=\"b\" style=\"direction: rtl; width: 300px; height: 200px; overflow: auto; scroll-snap-type: x mandatory\"><div id=\"w\" style=\"display: flex; width: 900px\">" +
            string.Concat("ijk".Select(static id => $"<div id=\"{id}\" style=\"scroll-snap-align: start; flex: none; width: 300px; height: 50px\"></div>")) + "</div></div>",
            "root 0,0,1024,200 body 0,0,1024,200 b 0,0,300,200 w 0,0,900,50 i 0,0,300,50 j 300,0,300,50 k 600,0,300,50",
            "var b = $('b'); return each(() => at(b), () => b.scrollLeft = -100, () => b.scrollLeft = -200, () => b.scrollLeft = -700);"));
    }

    /// <summary>
    /// A flex box whose items follow each other backwards has the first of them at the other end, and is scrolled from there:
    /// a chat with <c>column-reverse</c> shows the last thing said. It could not be scrolled at all.
    /// </summary>
    [Theory]
    [InlineData("flex-direction: column-reverse", "0,-250,120,400", "200,200/400,150 0,-250 0,-190 0,0")]
    [InlineData("flex-flow: column-reverse nowrap", "0,-250,120,400", "200,200/400,150 0,-250 0,-190 0,0")]
    [InlineData("flex-direction: row-reverse", "-400,0,600,100", "600,200/150,150 -400,0 -340,0 0,0")]
    [InlineData("flex-direction: column", "0,0,120,400", "200,200/400,150 0,0 0,0 0,250")]
    public void AFlexBoxCanRunBackwards(string flow, string item, string expected)
    {
        var size = item.Split(',');
        Assert.Equal(expected, LaidOutPage.Run("<div id=\"b\"><div id=\"i\"></div></div>",
            $"root 0,0,1024,150 body 0,0,1024,150 b 0,0,200,150 i {item}",
            "var b = $('b'), said = [sizes(b)]; b.scrollTo(-9999, -9999); said.push(at(b)); b.scrollTo(0, 0); b.scrollBy(-60, -60); said.push(rect($('i')).split(',').slice(0, 2)); b.scrollTo(9999, 9999); said.push(at(b)); return said.join(' ');",
            $"#b {{ display: flex; {flow}; width: 200px; height: 150px; overflow: auto }} #i {{ flex: none; width: {size[2]}px; height: {size[3]}px }}"));
    }
}
