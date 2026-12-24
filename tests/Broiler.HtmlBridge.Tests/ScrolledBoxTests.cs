namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What is in a scrolled box or frame is measured and hit where that has moved it, and not where it is laid out.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing took the scroll offsets off.</b> <c>scrollTop</c> read what it was set to, and the button that a box was
/// scrolled to was measured, and hit, a thousand pixels further down.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages, in a window of 1024 by 768 pixels. A page is 5,000 pixels
/// wide and high, and the boxes declared are where things are with nothing scrolled.
/// </para>
/// </remarks>
public class ScrolledBoxTests
{
    // Where an element is, to a tenth of a pixel, and what is at a point: of the page, or of the document in its frame f.
    private const string Measuring =
        "function box(e) { var r = e.getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(function (n) { return Math.round(n * 10) / 10; }).join(); }" +
        "function rect(id) { return box($(id)); }" +
        "function hit(x, y) { return nameOf(document.elementFromPoint(x, y)); }" +
        "function framed(id) { return box($('f').contentDocument.getElementById(id)); }" +
        "function hitFramed(x, y) { return nameOf($('f').contentDocument.elementFromPoint(x, y)); }" +
        "function told(e) { note(e.type + ' ' + nameOf(e.target) + ' ' + [e.clientX, e.clientY, e.pageX, e.pageY].join()); }";

    private const string Button = "<button id=\"c\" style=\"border: 0; padding: 0\">x</button>";

    private static ComponentPage Page(string body, string boxes, string script = "", string head = "") =>
        new(body, boxes, Measuring + script, head, size: "5000,5000");

    // ── Boxes ────────────────────────────────────────────────────────────────

    /// <summary>The user presses the button they see in a box, which a script has scrolled to it.</summary>
    [Theory]
    [InlineData("auto")]
    [InlineData("scroll")]
    [InlineData("hidden")]
    public void AButtonInAScrolledBoxIsWhereItIsSeen(string overflow)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: {overflow}; scrollbar-width: none\">{Button}<div id=\"fill\"></div></div>",
            "b 20,100,300,200 c 20,1100,100,40 fill 20,1200,1,900", "listen('mousedown focus click', 'c');");
        Assert.Equal("20,1100,100,40 b", page.Ask("rect('c') + ' ' + hit(40, 210)"));

        page.Do("$('b').scrollTop = 900");

        Assert.Equal("900 20,200,100,40 c 20,100,300,200", page.Ask("[$('b').scrollTop, rect('c'), hit(40, 210), rect('b')].join(' ')"));
        Assert.Equal("mousedown c:c, focus c:c, click c:c", page.Click(40, 210).Notes());
        Assert.Equal("", page.Click(40, 150).Notes());

        // Its place in the flow is another matter, and every way of asking for the other one answers the same.
        Assert.Equal("1000 200 200", page.Ask("(function () { var r = document.createRange(); r.selectNode($('c'));" +
            " return [$('c').offsetTop, $('c').getClientRects()[0].top, r.getBoundingClientRect().top].join(' '); })()"));
    }

    /// <summary>The <c>scroll</c> of a box and that of the page are trusted events of the page's own kind. They were plain objects.</summary>
    [Fact]
    public void AScrollIsHeardAsAnEvent()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div></div>", "b 20,100,300,200 c 20,100,100,900",
            "[$('b'), document].forEach(function (target) { ['scroll', 'scrollend'].forEach(function (type) { target.addEventListener(type, function (e) {" +
            " note([e.type, nameOf(e.target), e instanceof Event, e.isTrusted, e.bubbles, e.cancelable].join(' ')); }); }); });");

        Assert.Equal("scroll b true true false false, scrollend b true true false false", page.Do("$('b').scrollTop = 50").Notes());
        Assert.Equal("scroll document true true true false, scrollend document true true true false", page.Do("scrollTo(0, 50)").Notes());
    }

    /// <summary>A box in a box is moved by the one around it, and moves what is in it further.</summary>
    [Fact]
    public void BoxesInBoxesAddUp()
    {
        using var page = Page($"<div id=\"o\" style=\"overflow: hidden\"><div id=\"b\" style=\"overflow: hidden\">{Button}<div id=\"fill\"></div></div><div id=\"tall\"></div><div id=\"wide\"></div></div>",
            "o 20,100,400,300 b 20,700,300,200 c 30,1150,100,40 fill 20,700,1,1500 tall 20,700,1,1800 wide 20,700,900,1");

        page.Do("$('o').scrollTop = 500; $('o').scrollLeft = 30; $('b').scrollTop = 400");

        Assert.Equal("-10,200,300,200 0,250,100,40", page.Ask("rect('b') + ' ' + rect('c')"));
        Assert.Equal("c b o", page.Ask("[hit(30, 260), hit(30, 210), hit(30, 190)].join(' ')"));
        Assert.Equal("c", page.Click(30, 260).Ask("focused()"));
    }

    /// <summary>
    /// A box moves what is laid out in it, which its children need not be: not one that is fixed, nor one placed
    /// absolutely in something around the box, which the box does not cut off either. A box that is transformed is what
    /// both are placed in.
    /// </summary>
    [Theory]
    [InlineData("position: static", "position: static", 100)]
    [InlineData("position: static", "position: absolute", 220)]
    [InlineData("position: relative", "position: absolute", 100)]
    [InlineData("position: relative", "position: fixed", 220)]
    [InlineData("transform: translateX(0)", "position: absolute", 100)]
    [InlineData("transform: translateX(0)", "position: fixed", 100)]
    public void ABoxMovesWhatIsLaidOutInIt(string box, string field, int expected)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; {box}\"><div id=\"above\" style=\"position: static\"></div><button id=\"c\" style=\"display: block; {field}\">x</button><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 above 0,0,1,220 c 0,220,100,40 fill 0,220,1,2000");
        Assert.Equal("0,220,100,40", page.Ask("rect('c')"));

        page.Do("$('b').scrollTop = 120");

        Assert.Equal($"0,{expected},100,40 c", page.Ask($"rect('c') + ' ' + hit(50, {expected + 10})"));
        Assert.Equal("c", page.Click(50, expected + 10).Ask("focused()"));
    }

    /// <summary>What is in something that stays where it is stays with it.</summary>
    [Fact]
    public void WhatIsInSomethingThatStaysDoesToo()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; position: static\"><div id=\"m\">{Button}</div><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 m 20,50,200,100 c 30,60,100,40 fill 0,0,1,2000");

        page.Do("$('b').scrollTop = 120");

        Assert.Equal("20,50,200,100 30,60,100,40 c", page.Ask("[rect('m'), rect('c'), hit(40, 70)].join(' ')"));
    }

    /// <summary>A box shows what is in it inside its border, and nothing of it is hit beyond that, wherever it is scrolled to.</summary>
    [Theory]
    [InlineData(105, "b")]
    [InlineData(109, "b")]
    [InlineData(110, "c")]
    [InlineData(129, "c")]
    [InlineData(130, "s")]
    [InlineData(289, "s")]
    [InlineData(290, "b")]
    [InlineData(300, "root")]
    public void TheEdgeOfTheBoxCutsItOff(int y, string expected)
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden\"><button id=\"c\">x</button><div id=\"s\"></div></div>",
            "b 20,100,300,200 b:inside 30,110,280,180 c 30,110,100,40 s 30,150,280,1000");

        page.Do("$('b').scrollTop = 20");

        Assert.Equal($"30,90,100,40 {expected}", page.Ask($"rect('c') + ' ' + hit(50, {y})"));
        Assert.Equal($"mousedown {expected}", page.Do("document.addEventListener('mousedown', function (e) { note('mousedown ' + nameOf(e.target)); }, true)").Press(50, y).Notes());
    }

    /// <summary>A box moves what is in it before its transform draws it, and those around it after.</summary>
    [Theory]
    [InlineData("transform: scale(.5); transform-origin: 0 0", "", "20,150,50,20", 30, 160)]
    [InlineData("transform: scale(2); transform-origin: 0 0", "", "20,300,200,80", 30, 370)]
    [InlineData("transform: translate(50px, 30px)", "", "70,230,100,40", 80, 240)]
    [InlineData("transform: rotate(90deg)", "", "130,50,40,100", 160, 60)]
    [InlineData("", "transform: scale(.5)", "45,210,50,20", 70, 220)]
    [InlineData("transform: scale(.5); transform-origin: 0 0", "transform: translateX(40px)", "40,150,50,20", 50, 160)]
    public void ATransformDrawsWhatIsScrolled(string box, string button, string expected, int x, int y)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; {box}\"><button id=\"c\" style=\"{button}\">x</button><div id=\"fill\"></div></div>",
            "b 20,100,300,200 c 20,1100,100,40 fill 20,1200,1,900");

        page.Do("$('b').scrollTop = 900");

        Assert.Equal($"{expected} c", page.Ask($"rect('c') + ' ' + hit({x}, {y})"));
        Assert.Equal("c", page.Click(x, y).Ask("focused()"));
    }

    /// <summary>A scrolled box in a transformed one that is scrolled as well.</summary>
    [Fact]
    public void ATransformBetweenTwoScrolledBoxes()
    {
        using var page = Page($"<div id=\"o\" style=\"overflow: hidden; transform: scale(.5); transform-origin: 0 0\"><div id=\"b\" style=\"overflow: hidden\">{Button}<div id=\"fillB\"></div></div><div id=\"fillO\"></div></div>",
            "o 20,100,400,300 b 20,600,300,200 c 20,1600,100,40 fillB 20,1700,1,900 fillO 20,600,1,1200");

        page.Do("$('o').scrollTop = 450; $('b').scrollTop = 900");

        Assert.Equal("20,125,150,100 20,175,50,20 c", page.Ask("[rect('b'), rect('c'), hit(30, 180)].join(' ')"));
        Assert.Equal("c", page.Click(30, 180).Ask("focused()"));
    }

    /// <summary>A shape has no box of its own: it is in its drawing, wherever a box has that.</summary>
    [Fact]
    public void AShapeScrollsWithItsDrawing()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden\"><svg id=\"g\" style=\"left: 0; top: 1000px\"><rect id=\"r\" x=\"10\" y=\"20\" width=\"50\" height=\"30\"></rect></svg><div id=\"fill\"></div></div>",
            "b 20,100,300,200 g 20,1100,100,100 fill 20,1200,1,900");

        page.Do("$('b').scrollTop = 900");

        Assert.Equal("30,220,50,30 r g", page.Ask("[rect('r'), hit(40, 230), hit(40, 260)].join(' ')"));
    }

    /// <summary>The area of an image map is in its image, wherever a box has that.</summary>
    [Fact]
    public void AnImageMapScrollsWithItsImage()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden\"><img id=\"i\" usemap=\"#m\"><div id=\"fill\"></div></div><map name=\"m\"><area id=\"a\" href=\"#\" coords=\"50,10,90,30\"></map>",
            "b 20,100,300,200 i 20,1100,100,40 fill 20,1200,1,900");

        page.Do("$('b').scrollTop = 900");

        Assert.Equal("a i", page.Ask("hit(80, 215) + ' ' + hit(30, 215)"));
    }

    // ── Right to left ────────────────────────────────────────────────────────

    /// <summary>
    /// What a right-to-left box holds starts at its right edge, and it is scrolled to the rest by less than 0. The box
    /// can be one by its <c>direction</c> or a <c>dir</c> around it, and need not write its <c>writing-mode</c>.
    /// </summary>
    [Theory]
    [InlineData("", "direction: rtl")]
    [InlineData("", "direction: rtl; writing-mode: horizontal-tb")]
    [InlineData("dir=\"rtl\"", "")]
    public void ARightToLeftBoxIsScrolledByLessThanNothing(string attributes, string style)
    {
        using var page = Page($"<div {attributes}><div id=\"b\" style=\"overflow: hidden; {style}\"><div id=\"p\">{Button}</div></div></div>",
            "b 20,100,300,200 p -680,100,1000,150 c -380,120,100,40");

        page.Do("$('b').scrollLeft = -500");

        Assert.Equal("-500 -180,100,1000,150 120,120,100,40 c", page.Ask("[$('b').scrollLeft, rect('p'), rect('c'), hit(130, 130)].join(' ')"));
        Assert.Equal("c", page.Click(130, 130).Ask("focused()"));
        Assert.Equal("-700 0", page.Ask("[-9999, 9999].map(function (x) { $('b').scrollLeft = x; return $('b').scrollLeft; }).join(' ')"));

        // What gets the focus comes into view there as well, to the middle.
        Assert.Equal("0,-500", page.Do("$('c').blur(); $('c').focus()").Ask("[$('b').scrollTop, $('b').scrollLeft].join()"));
    }

    /// <summary>
    /// The layout engine has what is too wide for such a box go over on its right. Once the box is scrolled, it is where
    /// Chromium has it by then, which has it go over on the left. What fits beside it is where it belongs already.
    /// </summary>
    [Fact]
    public void WhatIsLaidOutOnTheWrongSideOfARightToLeftBox()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden; direction: rtl\"><div id=\"n\" style=\"position: static\"></div>" +
            "<div id=\"p\" style=\"position: static\"><button id=\"c\" style=\"position: static; display: block; margin-right: 600px\">x</button></div></div>",
            "b 20,100,300,200 n 120,100,200,50 p 20,150,1000,150 c 320,150,100,40");

        page.Do("$('b').scrollLeft = -500");

        Assert.Equal("620,100,200,50 -180,150,1000,150 120,150,100,40 c", page.Ask("[rect('n'), rect('p'), rect('c'), hit(130, 160)].join(' ')"));
        Assert.Equal("-500", page.Do("$('b').scrollLeft = 0; $('c').focus()").Ask("$('b').scrollLeft"));
    }

    /// <summary>The items of a row the engine has from left to right as well, and each belongs as far from the right.</summary>
    [Fact]
    public void WhatIsLaidOutInTheWrongOrderInARightToLeftBox()
    {
        const string item = "position: static; flex: none";
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden; direction: rtl\"><div id=\"r\" style=\"position: static; display: flex\"><div id=\"i\" style=\"{item}\"></div><div id=\"j\" style=\"{item}\"></div><div id=\"k\" style=\"{item}\"></div></div></div>",
            "b 20,100,300,200 r 20,100,300,50 i 20,100,200,50 j 220,100,200,50 k 420,100,200,50");

        page.Do("$('b').scrollLeft = -250");

        Assert.Equal("370,100,200,50 170,100,200,50 -30,100,200,50 k j", page.Ask("[rect('i'), rect('j'), rect('k'), hit(100, 110), hit(300, 110)].join(' ')"));
    }

    // ── What stays at an edge, or goes with something else ───────────────────

    /// <summary>
    /// What sticks to a box stays at its edge until the block it is in ends; what sticks to the end of one comes loose
    /// when its own place comes by.
    /// </summary>
    [Theory]
    [InlineData("top: 10px", 100, 110, 300, 110)]
    [InlineData("top: 10px", 100, 110, 580, 80)]
    [InlineData("top: 10px", 350, 350, 100, 250)]
    [InlineData("top: 10px", 350, 350, 300, 110)]
    [InlineData("top: 5%", 100, 110, 300, 110)]
    [InlineData("bottom: 0", 350, 260, 30, 260)]
    [InlineData("bottom: 0", 350, 260, 100, 250)]
    public void WhatSticksStaysAtTheEdge(string inset, int place, int atRest, int scrolled, int expected)
    {
        using var page = StickyPage(inset, "",
            $"b 20,100,300,200 k 20,100,300,600 above 20,100,1,{place - 100} c 20,{atRest},100,40 s 20,{place + 40},1,200 fill 20,700,1,1000");
        Assert.Equal($"20,{atRest},100,40", page.Ask("rect('c')"));

        page.Do($"$('b').scrollTop = {scrolled}");

        Assert.Equal($"20,{expected},100,40", page.Ask("rect('c')"));
        if (expected >= 100)
            Assert.Equal("c", page.Click(30, expected + 20).Ask("focused()"));
    }

    /// <summary>The edge is that of what is in the box, inside its padding.</summary>
    [Fact]
    public void WhatSticksKeepsClearOfThePadding()
    {
        using var page = StickyPage("top: 10px", "border: 0; padding: 20px",
            "b 20,100,300,200 b:inside 40,120,260,160 k 40,120,260,600 above 40,120,1,0 c 40,130,100,40 s 40,160,1,200 fill 40,720,1,1000");

        page.Do("$('b').scrollTop = 300");

        Assert.Equal("40,130,100,40", page.Ask("rect('c')"));
    }

    // Where it sticks is its own to say, so the page has no size: there, an element is placed by its insets.
    private static ComponentPage StickyPage(string inset, string box, string boxes) => new(
        $"<div id=\"b\" style=\"overflow: hidden; {box}\"><div id=\"k\" style=\"position: static\"><div id=\"above\" style=\"position: static\"></div>" +
        $"<button id=\"c\" style=\"position: sticky; left: auto; top: auto; display: block; {inset}\">x</button><div id=\"s\" style=\"position: static\"></div></div><div id=\"fill\" style=\"position: static\"></div></div>",
        boxes, Measuring);

    /// <summary>
    /// What is placed by an anchor goes where the anchor goes, in a box that it is not in itself, on each axis that it is
    /// placed by it on; a popover by the button that shows it, too.
    /// </summary>
    [Theory]
    [InlineData("left: auto; top: auto; position-area: bottom", 120, 70, 240)]
    [InlineData("top: anchor(bottom); left: anchor(left)", 120, 70, 240)]
    [InlineData("top: anchor(--a bottom)", 20, 20, 240)]
    [InlineData("left: auto; right: anchor(right)", 120, 70, 440)]
    [InlineData("left: 0; right: 0; justify-self: anchor-center", 120, 70, 440)]
    [InlineData("", 20, 20, 440)]
    [InlineData("left: auto; top: auto; right: auto; bottom: auto; position-area: bottom", 120, 70, 240, true)]
    public void WhatIsAnchoredGoesWithItsAnchor(string placed, int atRest, int left, int top, bool popover = false)
    {
        var (anchor, anchored) = popover ? ("popovertarget=\"c\"", "popover") : ("style=\"anchor-name: --a\"", "");
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden\"><button id=\"a\" {anchor}>x</button><div id=\"tall\"></div><div id=\"wide\"></div></div>" +
            $"<div id=\"c\" {anchored} style=\"position: absolute; {(popover ? "" : "position-anchor: --a; ")}{placed}\"></div>",
            $"b 20,100,300,200 a 120,400,100,40 c {atRest},440,100,40 tall 20,400,1,1000 wide 20,100,900,1");

        page.Do($"{(popover ? "$('a').click();" : "")} $('b').scrollTop = 200; $('b').scrollLeft = 50");

        Assert.Equal($"70,200,100,40 {left},{top},100,40 c", page.Ask($"[rect('a'), rect('c'), hit({left + 50}, {top + 10})].join(' ')"));
    }

    /// <summary>It is offset by where it is, too.</summary>
    [Fact]
    public void WhatIsAnchoredIsOffsetByWhereItIs()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden\"><div id=\"s\"></div><button id=\"a\" style=\"anchor-name: --a\">x</button></div>" +
            "<div id=\"c\" style=\"position: fixed; position-anchor: --a; left: anchor(right); top: anchor(top)\"></div>",
            "b 10,10,300,200 s 10,10,900,900 a 220,150,60,20 c 280,150,100,60");
        Assert.Equal("280,150", page.Ask("$('c').offsetLeft + ',' + $('c').offsetTop"));

        page.Do("$('b').scrollTo(40, 100)");

        Assert.Equal("240,50", page.Ask("$('c').offsetLeft + ',' + $('c').offsetTop"));
    }

    /// <summary>
    /// What is placed by another anchor than that of its <c>position-anchor</c> goes along with it when the same box
    /// scrolls both, and is left behind otherwise.
    /// </summary>
    [Theory]
    [InlineData("--d", true, "70,240,100,40")]
    [InlineData("--d", false, "120,440,100,40")]
    [InlineData("auto", true, "120,440,100,40")]
    public void AnotherAnchorIsLeftBehind(string anchor, bool inTheSameBox, string expected)
    {
        const string other = "<div id=\"d\" style=\"anchor-name: --d\"></div>";
        using var page = Page(
            $"{(inTheSameBox ? "" : other)}<div id=\"b\" style=\"overflow: hidden\">{(inTheSameBox ? other : "")}<button id=\"a\" style=\"anchor-name: --a\">x</button><div id=\"tall\"></div><div id=\"wide\"></div></div>" +
            $"<div id=\"c\" style=\"position: absolute; position-anchor: {anchor}; top: anchor(--a bottom); left: anchor(--a left)\"></div>",
            "b 20,100,300,200 d 120,350,10,10 a 120,400,100,40 c 120,440,100,40 tall 20,400,1,1000 wide 20,100,900,1");

        page.Do("$('b').scrollTop = 200; $('b').scrollLeft = 50");

        Assert.Equal("70,200,100,40 " + expected, page.Ask("rect('a') + ' ' + rect('c')"));
    }

    /// <summary>What gets the focus is scrolled to where its anchor has taken it, and not to where it is laid out.</summary>
    [Fact]
    public void TheFocusGoesToWhereTheAnchorIs()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden\"><div id=\"a\" style=\"anchor-name: --a\"></div><div id=\"tall\"></div></div>" +
            "<button id=\"c\" style=\"position: absolute; position-anchor: --a; left: auto; top: auto; position-area: bottom\">x</button>",
            "b 20,1100,300,200 a 120,1400,100,40 c 120,1440,100,40 tall 20,1400,1,1000");

        // Chromium has it follow the anchor with the next frame.
        page.Do("$('b').scrollTop = 200; scrollTo(0, 3000)").Do("$('c').focus()");

        // From 1240 to 1280 pixels down the page, and in the middle of the window.
        Assert.Equal("876 120,364,100,40", page.Ask("scrollY + ' ' + rect('c')"));
    }

    /// <summary>A modal dialog is laid out in the viewport: what is around it does not scroll it, nor draw it smaller.</summary>
    [Fact]
    public void AModalDialogStaysWhereItIs()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden; transform: scale(.5)\"><dialog id=\"d\" style=\"position: fixed; left: 50px; top: 60px\"><button id=\"c\" style=\"left: 10px; top: 10px\">x</button></dialog><div id=\"fill\"></div></div>",
            "b 20,100,300,200 d 50,60,200,100 c 60,70,100,40 fill 20,100,1,2000");

        page.Do("$('b').scrollTop = 300; $('d').showModal()");

        Assert.Equal("50,60,200,100 60,70,100,40 c", page.Ask("[rect('d'), rect('c'), hit(70, 80)].join(' ')"));
    }

    // ── Frames ───────────────────────────────────────────────────────────────

    private const string InFrame = "<html id='in'><body style='margin: 0'><div id='p' style='height: 1000px'></div><button id='c' style='display: block; width: 100px; height: 40px; margin: 0'>x</button><div id='s' style='height: 1000px'></div></body></html>";

    private static string FrameBoxes(int left, int top) =>
        $"in {left},{top},300,2040 p {left},{top},300,1000 c {left},{top + 1000},100,40 s {left},{top + 1040},300,1000";

    private const string ListenInFrame = "['mousedown', 'focus', 'click'].forEach(function (type) { $('f').contentDocument.addEventListener(type, type === 'focus' ? function (e) { note('focus ' + nameOf(e.target)); } : told, true); });";

    /// <summary>
    /// In a frame everything is counted from the frame's viewport, wherever the page has the frame and whether it is
    /// scrolled or not. <c>pageX</c> and <c>pageY</c> count what it is scrolled by.
    /// </summary>
    [Fact]
    public void AScrolledFrameHasItsOwnCoordinates()
    {
        using var page = Page($"<iframe id=\"f\" srcdoc=\"{InFrame}\"></iframe>", $"f 20,100,300,200 {FrameBoxes(20, 100)}");
        page.Do(ListenInFrame);
        Assert.Equal("0,1000,100,40 p nothing", page.Ask("[framed('c'), hitFramed(10, 110), hitFramed(10, 200)].join(' ')"));

        page.Do("$('f').contentWindow.scrollTo(0, 900)");

        Assert.Equal("900 0,100,100,40 0,-900,300,1000 c p", page.Ask("[$('f').contentWindow.scrollY, framed('c'), framed('p'), hitFramed(10, 110), hitFramed(10, 90)].join(' ')"));
        Assert.Equal("0,-900", page.Ask("(function (r) { return [r.left, r.top].join(); })($('f').contentDocument.documentElement.getBoundingClientRect())"));
        Assert.Equal("f 20,100,300,200", page.Ask("hit(40, 210) + ' ' + rect('f')"));
        Assert.Equal("mousedown c 20,110,20,1010, focus c, click c 20,110,20,1010", page.Click(40, 210).Notes());
        Assert.Equal("mousedown p 20,90,20,990, click p 20,90,20,990", page.Click(40, 190).Notes());
    }

    /// <summary>What a frame shows is inside its border and its padding.</summary>
    [Fact]
    public void AFrameWithABorder()
    {
        using var page = Page($"<iframe id=\"f\" style=\"padding: 0\" srcdoc=\"{InFrame}\"></iframe>", $"f 20,100,310,210 f:inside 25,105,300,200 {FrameBoxes(25, 105)}");
        page.Do(ListenInFrame + "$('f').contentWindow.scrollTo(0, 900)");

        Assert.Equal("0,100,100,40", page.Ask("framed('c')"));
        Assert.Equal("mousedown c 15,105,15,1005, focus c, click c 15,105,15,1005", page.Click(40, 210).Notes());
        Assert.Equal("", page.Click(40, 102).Notes());
    }

    /// <summary>A scrolled frame in a scrolled box: the box moves the frame, and cuts off what is in it.</summary>
    [Fact]
    public void AScrolledFrameInAScrolledBox()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden\"><iframe id=\"f\" srcdoc=\"{InFrame}\"></iframe><div id=\"fill\"></div></div>",
            $"b 20,100,400,300 f 20,800,300,200 {FrameBoxes(20, 800)} fill 20,1000,1,1000");
        page.Do(ListenInFrame + "$('b').scrollTop = 650; $('f').contentWindow.scrollTo(0, 900)");

        Assert.Equal("20,150,300,200 0,100,100,40 c", page.Ask("[rect('f'), framed('c'), hitFramed(10, 110)].join(' ')"));
        Assert.Equal("mousedown c 20,110,20,1010, focus c, click c 20,110,20,1010", page.Click(40, 260).Notes());

        page.Do("$('b').scrollTop = 820");

        Assert.Equal("20,-20,300,200 root f c", page.Ask("[rect('f'), hit(40, 85), hit(40, 105), hitFramed(10, 110)].join(' ')"));
        Assert.Equal("", page.Click(40, 85).Notes());
        Assert.Equal("mousedown c 20,130,20,1030, focus c, click c 20,130,20,1030", page.Click(40, 110).Notes());
    }

    /// <summary>A box in a frame is scrolled, and so is the frame.</summary>
    [Fact]
    public void AScrolledBoxInAScrolledFrame()
    {
        const string inFrame = "<html id='in'><body style='margin: 0'><div id='p' style='height: 600px'></div><div id='b' style='width: 200px; height: 100px; overflow: hidden'>" +
            "<div id='q' style='height: 400px'></div><button id='c' style='display: block; width: 100px; height: 40px; margin: 0'>x</button><div id='r' style='height: 900px'></div></div><div id='s' style='height: 1000px'></div></body></html>";
        using var page = Page($"<iframe id=\"f\" srcdoc=\"{inFrame}\"></iframe>",
            "f 20,100,300,200 in 20,100,300,1700 p 20,100,300,600 b 20,700,200,100 q 20,700,200,400 c 20,1100,100,40 r 20,1140,200,900 s 20,800,300,1000");
        page.Do(ListenInFrame + "$('f').contentWindow.scrollTo(0, 550); $('f').contentDocument.getElementById('b').scrollTop = 380");

        Assert.Equal("0,50,200,100 0,70,100,40 c", page.Ask("[framed('b'), framed('c'), hitFramed(10, 75)].join(' ')"));
        Assert.Equal("mousedown c 10,75,10,625, focus c, click c 10,75,10,625", page.Click(30, 175).Notes());
    }

    /// <summary>A point goes into a frame the way that is drawn, and what is fixed there stays in its viewport.</summary>
    [Theory]
    [InlineData("transform: scale(.5); transform-origin: 0 0", "", "0,100,100,40", 25, 155, "c 10,110,10,1010")]
    [InlineData("", "position: fixed; left: 10px; top: 20px", "10,20,100,40", 35, 125, "c 15,25,15,925")]
    public void AFrameThatIsTransformedAndWhatIsFixedInOne(string frame, string button, string expected, int x, int y, string pressed)
    {
        var fixedThere = button.Length > 0;
        using var page = Page($"<iframe id=\"f\" style=\"{frame}\" srcdoc=\"{InFrame.Replace("margin: 0'>x", $"margin: 0; {button}'>x", StringComparison.Ordinal)}\"></iframe>",
            fixedThere ? "f 20,100,300,200 in 20,100,300,2000 p 20,100,300,1000 c 30,120,100,40 s 20,1100,300,1000" : $"f 20,100,300,200 {FrameBoxes(20, 100)}");
        page.Do(ListenInFrame + "$('f').contentWindow.scrollTo(0, 900)");

        Assert.Equal(expected, page.Ask("framed('c')"));
        Assert.Equal($"mousedown {pressed}, focus c, click {pressed}", page.Click(x, y).Notes());
    }

    // ── Where a box can be scrolled to ───────────────────────────────────────

    /// <summary>
    /// A box whose content goes is scrolled back as far as there is some left, and hears of it as of any scroll. It
    /// stays there when the content comes back.
    /// </summary>
    [Fact]
    public void ABoxIsScrolledBackWhenItsContentGoes()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden\"><button id=\"c\">x</button><div id=\"s\"></div></div>",
            "b 20,100,300,200 c 20,100,100,40 s 20,1300,1,800");
        page.Do("$('b').scrollTop = 1500; ['scroll', 'scrollend'].forEach(function (type) { $('b').addEventListener(type, function () { note(type + ' ' + $('b').scrollTop); }); })").Notes();

        page.Do("$('s').remove(); note($('b').scrollTop + ' ' + rect('c'))");

        Assert.Equal("0 20,100,100,40, scroll 0, scrollend 0", page.Notes());
        Assert.DoesNotContain("data-broiler-scroll", page.Rendered);
    }

    /// <summary>A frame goes no further than its document does, however far a script sends it.</summary>
    [Fact]
    public void AFrameIsScrolledNoFurtherThanItsDocumentGoes()
    {
        using var page = Page($"<iframe id=\"f\" style=\"width: 100%; height: 100%; max-width: 300px; max-height: 200px\" srcdoc=\"{InFrame}\"></iframe>", $"f 20,100,300,200 {FrameBoxes(20, 100)}");

        page.Do("$('f').contentWindow.scrollTo(0, 99999)");

        Assert.Equal("1840 0,-840,100,40", page.Ask("$('f').contentWindow.scrollY + ' ' + framed('c')"));
        Assert.Contains("data-broiler-scroll-top=&quot;1840&quot;", page.Rendered);
    }

    /// <summary>
    /// A box that is not displayed, or in something that is not, keeps its place for when it is, whatever a script has it
    /// scrolled to by then. Until then it says that it is at the top.
    /// </summary>
    [Theory]
    [InlineData("b", "")]
    [InlineData("w", "")]
    [InlineData("b", "$('b').scrollTop = 50; $('b').scrollBy(0, 50); $('b').scrollTo({ top: 0, behavior: 'smooth' }); $('c').scrollIntoView();")]
    public void WhatIsHiddenKeepsItsPlace(string hidden, string meanwhile)
    {
        using var page = Page($"<div id=\"w\"><div id=\"b\" style=\"overflow: hidden\">{Button}<div id=\"fill\"></div></div></div>",
            "w 0,0,400,400 b 20,100,300,200 c 20,1100,100,40 fill 20,1200,1,900");

        page.Do($"$('b').scrollTop = 900; $('{hidden}').hidden = true; rect('c')");

        Assert.Equal("0 0", page.Ask($"(function (at) {{ {meanwhile} return at + ' ' + $('b').scrollTop; }})($('b').scrollTop)"));
        Assert.Equal("900 20,200,100,40", page.Do($"$('{hidden}').hidden = false").Ask("$('b').scrollTop + ' ' + rect('c')"));
    }

    /// <summary>One that is taken out of the page starts over, and a clone of one starts at the top.</summary>
    [Fact]
    public void WhatBecomesOfTheOffset()
    {
        using var page = Page($"<div id=\"w\"><div id=\"b\" style=\"overflow: hidden\">{Button}<div id=\"fill\"></div></div></div>",
            "w 0,0,400,400 b 20,100,300,200 c 20,1100,100,40 fill 20,1200,1,900");
        const string scrolled = "$('b').scrollTop = 900;";

        Assert.Equal("0", page.Do(scrolled + "var out = $('b'); out.remove(); $('w').appendChild(out)").Ask("$('b').scrollTop"));
        Assert.Equal("0", page.Do(scrolled + "$('w').appendChild($('b'))").Ask("$('b').scrollTop"));
        Assert.Equal("0 900", page.Do(scrolled).Ask("$('b').cloneNode(true).scrollTop + ' ' + $('b').scrollTop"));
        Assert.Equal("0 0 0", page.Ask("[NaN, Infinity, 'x'].map(function (to) { $('b').scrollTop = 900; $('b').scrollTop = to; return $('b').scrollTop; }).join(' ')"));
        Assert.Equal("900", page.Do(scrolled + "$('b').scrollBy(0, Infinity)").Ask("$('b').scrollTop"));
    }

    // ── The host's side ──────────────────────────────────────────────────────

    /// <summary>The field that has the focus is where the host draws it, for the host to put its editor there: in a box, a frame, or both.</summary>
    [Theory]
    [InlineData("overflow: hidden", "", 20, 200, 200, 22)]
    [InlineData("overflow: hidden; transform: scale(.5); transform-origin: 0 0", "", 20, 150, 100, 11)]
    [InlineData("overflow: hidden", "position: fixed; left: 40px; top: 30px", 40, 30, 200, 22)]
    public void TheFocusedFieldIsWhereItIsDrawn(string box, string field, double x, double y, double width, double height)
    {
        using var page = Page($"<div id=\"b\" style=\"{box}\"><input id=\"c\" style=\"{field}\"><div id=\"fill\"></div></div>",
            $"b 20,100,300,200 c {(field.Length > 0 ? "40,30" : "20,1100")},200,22 fill 20,1200,1,900");

        page.Do("$('b').scrollTop = 900; $('c').focus({ preventScroll: true })");

        Assert.Equal((x, y, width, height), (page.Field!.X, page.Field.Y, page.Field.Width, page.Field.Height));
    }

    /// <summary>As above, in a scrolled frame, in a scrolled box.</summary>
    [Fact]
    public void TheFocusedFieldInAFrameIsWhereItIsDrawn()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: hidden\"><iframe id=\"f\" srcdoc=\"<html id='in'><body style='margin: 0; height: 2000px'><input id='c' style='position: absolute; left: 10px; top: 1000px; width: 200px; height: 22px; box-sizing: border-box'></body></html>\"></iframe><div id=\"fill\"></div></div>",
            "b 20,100,400,300 f 20,800,300,200 in 20,800,300,2000 c 30,1800,200,22 fill 20,1000,1,1000");

        page.Do("$('b').scrollTop = 650; $('f').contentWindow.scrollTo(0, 900); $('f').contentDocument.getElementById('c').focus({ preventScroll: true })");

        Assert.Equal((30d, 250d, 200d, 22d), (page.Field!.X, page.Field.Y, page.Field.Width, page.Field.Height));
    }

    /// <summary>What a script's capture sends a pointer's events to in a frame counts them from there, too.</summary>
    [Fact]
    public void ACapturedPointerIsInTheCoordinatesOfItsFrame()
    {
        using var page = Page($"<iframe id=\"f\" srcdoc=\"{InFrame}\"></iframe>", $"f 20,100,300,200 {FrameBoxes(20, 100)}");
        page.Do("var c = $('f').contentDocument.getElementById('c'); c.addEventListener('pointerdown', function (e) { c.setPointerCapture(e.pointerId); }); c.addEventListener('pointermove', told); $('f').contentWindow.scrollTo(0, 900)");

        Assert.Equal("pointermove c 380,310,380,1210", page.Press(40, 210).Move(400, 410).Notes());
    }

    /// <summary>
    /// The page's own viewport is another matter: the host scrolls it, and a point it delivers is one of the page. A box
    /// that is scrolled in it is so as well.
    /// </summary>
    [Fact]
    public void ABoxOnAPageThatIsScrolled()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden\">{Button}<div id=\"fill\"></div></div>",
            "b 20,600,300,200 c 20,1600,100,40 fill 20,1700,1,900", "document.addEventListener('mousedown', told, true);");

        page.Do("$('b').scrollTop = 900; scrollTo(0, 500)");

        // 200 pixels down the window.
        Assert.Equal("mousedown c 40,210,40,710", page.Press(40, 710).Notes());
    }
}
