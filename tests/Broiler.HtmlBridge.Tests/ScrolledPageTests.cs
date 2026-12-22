namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// On a page that is scrolled itself, what a script measures counts from the top of the window, and the user presses what
/// they see there: the part of the page that is scrolled to it, or what is fixed.
/// </summary>
/// <remarks>
/// <para>
/// <b>It all counted from the top of the page</b>, as a host does that delivers a pointer. A script that put a menu next to
/// a button put it where that had been before the page was scrolled, <c>elementFromPoint</c> of a click's own coordinates
/// was another element than the one clicked, and a press on a fixed header went to what the page has that far down.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages, in a window of 1024 by 768 pixels. A page is 5,000 pixels wide
/// and high, and the boxes declared are where things are with nothing scrolled. Points are the window's.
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
        "function rects() { return [].map.call(arguments, rect).join(' '); }" +
        "function hit(x, y) { return nameOf(document.elementFromPoint(x, y)); }" +
        "function framed(id) { return box($('f').contentDocument.getElementById(id)); }" +
        "function hitFramed(x, y) { return nameOf($('f').contentDocument.elementFromPoint(x, y)); }" +
        "function told(e) { note(e.type + ' ' + nameOf(e.target) + ' ' + [e.clientX, e.clientY, e.pageX, e.pageY, e.offsetX, e.offsetY].map(tenths).join()); }" +
        "function tell(types) { types.split(' ').forEach(function (type) { document.addEventListener(type, told, true); }); }";

    private const string Button = "<button id=\"c\">x</button>";
    private const string Header = "<button id=\"h\" style=\"position: fixed\">x</button>";
    private const string InFlow = "position: static";

    private static ComponentPage Page(string body, string boxes, string script = "tell('mousedown');") =>
        new(body, boxes, Measuring + script, size: "5000,5000");

    // What the page is told of a press at a point of the window, which the host says by the page, wherever that is.
    private static string Pressed(ComponentPage page, double x, double y)
    {
        page.Press(x + page.Scrolled.X, y + page.Scrolled.Y);
        var told = page.Notes();
        page.Release(x + page.Scrolled.X, y + page.Scrolled.Y);
        return told;
    }

    // ── The page, and what is fixed ──────────────────────────────────────────

    /// <summary>What is on the page goes up as far as that is scrolled, the root with it, and what is fixed does not.</summary>
    [Fact]
    public void APageIsMeasuredFromTheTopOfItsWindow()
    {
        using var page = Page(Button + Header, "c 20,600,100,40 h 0,0,300,50");
        const string measured = "rects('c', 'h') + ' ' + box(document.documentElement)";
        Assert.Equal("20,600,100,40 0,0,300,50 0,0,5000,5000", page.Ask(measured));

        page.Do("scrollTo(0, 500)");

        Assert.Equal("20,100,100,40 0,0,300,50 0,-500,5000,5000", page.Ask(measured));
        Assert.Equal("-500 -500 100", page.Ask("[document.body.getBoundingClientRect().top, document.documentElement.getClientRects()[0].top, $('c').getClientRects()[0].top].join(' ')"));

        // Where it is on the page is another matter.
        Assert.Equal("600", page.Ask("$('c').getBoundingClientRect().top + scrollY"));
    }

    /// <summary>A point is one of the window, and what is outside of that is nowhere.</summary>
    [Fact]
    public void APointIsOneOfTheWindow()
    {
        using var page = Page(Button + Header, "c 20,600,100,40 h 0,0,300,50");

        page.Do("scrollTo(0, 500)");

        Assert.Equal("c root h root", page.Ask("[hit(40, 110), hit(40, 610), hit(40, 20), hit(400, 20)].join(' ')"));
        Assert.Equal("root nothing nothing nothing", page.Ask("[hit(40, 767), hit(40, 768), hit(-1, 10), hit(1024, 10)].join(' ')"));
        Assert.Equal("c root/h root", page.Ask("[[40, 110], [40, 20]].map(function (p) { return document.elementsFromPoint(p[0], p[1]).map(nameOf).join(' '); }).join('/')"));
    }

    /// <summary>The user presses what they see, and a script finds what was pressed at the coordinates of the press.</summary>
    [Fact]
    public void APressIsOnWhatTheUserSeesThere()
    {
        using var page = Page(Button + Header, "c 20,600,100,40 h 0,0,300,50",
            "tell('mousedown'); document.addEventListener('mousedown', function (e) { note(hit(e.clientX, e.clientY)); });");

        page.Do("scrollTo(0, 500)");

        Assert.Equal("mousedown h 40,20,40,520,40,20, h", Pressed(page, 40, 20));
        Assert.Equal("mousedown c 40,110,40,610,20,10, c", Pressed(page, 40, 110));
        Assert.Equal("mousedown root 700,700,700,1200,700,1200, root", Pressed(page, 700, 700));
    }

    /// <summary>The page goes to the left as well, and what is fixed to the other corner of the window stays there.</summary>
    [Fact]
    public void APageThatIsScrolledAcrossAsWell()
    {
        using var page = Page(Button + "<button id=\"h\" style=\"position: fixed; left: auto; right: 10px; top: auto; bottom: 20px\">x</button>",
            "c 350,600,100,40 h 714,698,300,50");

        page.Do("scrollTo(300, 500)");

        Assert.Equal("50,100,100,40 714,698,300,50 c h", page.Ask("[rects('c', 'h'), hit(60, 110), hit(720, 700)].join(' ')"));
        Assert.Equal("mousedown c 60,110,360,610,10,10", Pressed(page, 60, 110));
        Assert.Equal("mousedown h 720,700,1020,1200,6,2", Pressed(page, 720, 700));
    }

    /// <summary>What is in something fixed stays with it, however it is placed, and so does what is scrolled there.</summary>
    [Fact]
    public void WhatIsInSomethingFixedStaysWithIt()
    {
        using var page = Page("<div id=\"m\" style=\"position: fixed\"><button id=\"c\">x</button><button id=\"d\" style=\"position: static; margin-left: 10px\">x</button>" +
            "<button id=\"e\" style=\"position: fixed\">x</button><div id=\"b\" style=\"overflow: hidden\"><button id=\"g\">x</button><div id=\"fill\"></div></div></div>",
            "m 100,50,400,300 c 120,250,100,40 d 110,50,100,40 e 700,60,100,40 b 250,60,200,150 g 250,1060,100,40 fill 250,1100,1,900");

        page.Do("$('b').scrollTop = 900; scrollTo(0, 500)");

        Assert.Equal("100,50,400,300 120,250,100,40 110,50,100,40 700,60,100,40 250,160,100,40", page.Ask("rects('m', 'c', 'd', 'e', 'g')"));
        Assert.Equal("c d e g b", page.Ask("[hit(130, 260), hit(120, 60), hit(710, 70), hit(260, 170), hit(260, 205)].join(' ')"));
        Assert.Equal("mousedown c 130,260,130,760,10,10", Pressed(page, 130, 260));
        Assert.Equal("mousedown d 120,60,120,560,10,10", Pressed(page, 120, 60));
        Assert.Equal("mousedown e 710,70,710,570,10,10", Pressed(page, 710, 70));
        Assert.Equal("mousedown g 260,170,260,670,10,10", Pressed(page, 260, 170));
    }

    /// <summary>
    /// What is fixed is so in an element that is transformed, or contains its layout or its paint, and goes with that: with
    /// the page when it is the root, too.
    /// </summary>
    [Theory]
    [InlineData("t", "transform: translateX(0)", true)]
    [InlineData("t", "will-change: transform", true)]
    [InlineData("t", "contain: layout", true)]
    [InlineData("t", "contain: paint", true)]
    [InlineData("t", "position: relative", false)]
    [InlineData("root", "transform: translateX(0)", true)]
    [InlineData("root", "will-change: transform", true)]
    [InlineData("root", "contain: paint", true)]
    [InlineData("root", "position: relative", false)]
    public void WhatIsFixedInSomethingElseGoesWithThat(string element, string style, bool goesWithIt)
    {
        using var page = Page("<div id=\"t\"><button id=\"c\" style=\"position: fixed; left: 20px; top: 250px\">x</button></div>", "t 0,0,400,1000 c 20,250,100,40");
        page.Do($"$('{element}').style.cssText += '; {style}'");

        page.Do("scrollTo(0, 100)");

        var top = goesWithIt ? 150 : 250;
        Assert.Equal($"20,{top},100,40 c", page.Ask($"rect('c') + ' ' + hit(30, {top + 10})"));
        Assert.Equal($"mousedown c 30,{top + 10},30,{top + 110},10,10", Pressed(page, 30, top + 10));
    }

    /// <summary>The edge of a fixed box cuts off what is in it, and that of a box that goes with the page nothing that is fixed.</summary>
    [Fact]
    public void WhatIsCutOffWhere()
    {
        using var page = Page("<div id=\"m\" style=\"position: fixed; overflow: hidden\"><button id=\"c\">x</button></div><div id=\"b\" style=\"overflow: hidden\"><button id=\"e\" style=\"position: fixed\">x</button></div>",
            "m 100,50,200,100 c 120,130,100,40 b 20,900,300,200 e 500,70,100,40");

        page.Do("scrollTo(0, 500)");

        Assert.Equal("c root e b", page.Ask("[hit(130, 140), hit(130, 155), hit(510, 80), hit(30, 410)].join(' ')"));
    }

    // ── What sticks ──────────────────────────────────────────────────────────

    /// <summary>
    /// What sticks stays at the edge of the window as long as the block it is in is there, and comes loose at the end of that
    /// or where its own place comes by.
    /// </summary>
    [Theory]
    [InlineData("top: 10px", 100, 100, 600, 50, 50)]
    [InlineData("top: 10px", 100, 100, 600, 300, 10)]
    [InlineData("top: 10px", 100, 100, 600, 640, 10)]
    [InlineData("top: 10px", 100, 100, 600, 700, -40)]
    [InlineData("top: 10px", 350, 350, 600, 300, 50)]
    [InlineData("top: 10px", 350, 350, 600, 345, 10)]
    [InlineData("top: 5%", 100, 100, 600, 300, 38.4)]
    [InlineData("top: -10px", 100, 100, 600, 300, -10)]
    [InlineData("bottom: 20px", 2060, 708, 2000, 500, 708)]
    [InlineData("bottom: 20px", 2060, 708, 2000, 1400, 660)]
    public void WhatSticksStaysAtTheEdgeOfTheWindow(string inset, int place, int atRest, int height, int scrolled, double expected)
    {
        using var page = StickyPage(inset, place, atRest, height);
        Assert.Equal($"0,{atRest},100,40", page.Ask("rect('c')"));

        page.Do($"scrollTo(0, {scrolled})");

        Assert.Equal(FormattableString.Invariant($"0,{expected},100,40 0,{100 - scrolled},300,{height}"), page.Ask("rects('c', 'k')"));
        if (expected < 0)
            return;

        Assert.Equal("c", page.Ask(FormattableString.Invariant($"hit(30, {expected} + 20)")));
        Assert.StartsWith("mousedown c 30,", Pressed(page, 30, expected + 20));
    }

    /// <summary>
    /// What sticks to the end of the window from the start comes loose where its own place comes by, which is by the margins
    /// around it, or is where it is already when it is the first in its block.
    /// </summary>
    [Theory]
    [InlineData(null, "", "margin-top: 20px", 800, 300, 500)]
    [InlineData("", "", "margin-top: 40px", 800, 200, 718)]
    [InlineData("", "", "margin-top: 40px", 800, 300, 700)]
    [InlineData("margin-bottom: 30px", "margin-top: 10px", null, 810, 200, 718)]
    [InlineData("margin-bottom: 30px", "margin-top: 10px", null, 810, 400, 630)]
    public void WhatSticksComesLooseAtItsPlace(string? before, string style, string? after, int atRest, int scrolled, int expected)
    {
        var place = before is null ? 800 : before.Length > 0 ? 1030 : 1000;
        using var page = Page($"<div id=\"above\" style=\"{InFlow}\"></div><div id=\"k\" style=\"{InFlow}\">{(before is null ? "" : $"<div id=\"before\" style=\"{InFlow}; {before}\"></div>")}" +
            $"<button id=\"c\" style=\"position: sticky; left: auto; top: auto; bottom: 0; display: block; {style}\">x</button>{(after is null ? "" : $"<div id=\"after\" style=\"{InFlow}; {after}\"></div>")}</div><div id=\"fill\" style=\"{InFlow}\"></div>",
            $"above 0,0,1,800 k 0,800,300,600 before 0,800,1,200 c 0,{atRest},100,50 after 0,{place + (before is null ? 70 : 90)},1,30 fill 0,1400,1,3000");
        Assert.Equal($"0,{atRest},100,50", page.Ask("rect('c')"));

        page.Do($"scrollTo(0, {scrolled})");

        Assert.Equal($"0,{expected},100,50 c", page.Ask($"rect('c') + ' ' + hit(30, {expected + 10})"));
    }

    /// <summary>What sticks in something that sticks goes along with that, and is held itself only when that has let it go too far.</summary>
    [Theory]
    [InlineData(200, 40, 240)]
    [InlineData(1500, 0, 200)]
    [InlineData(1700, -200, 20)]
    [InlineData(1900, -400, 20)]
    public void WhatSticksInWhatSticks(int scrolled, int around, int expected)
    {
        using var page = Page($"<div id=\"above\" style=\"{InFlow}\"></div><div id=\"k\" style=\"{InFlow}\"><div id=\"s\" style=\"position: sticky; left: auto; top: 40px\"><div id=\"before\" style=\"{InFlow}\"></div>" +
            $"<button id=\"c\" style=\"position: sticky; left: auto; top: 20px; display: block\">x</button></div></div><div id=\"fill\" style=\"{InFlow}\"></div>",
            "above 0,0,1,100 k 0,100,300,2000 s 0,100,300,600 before 0,100,1,200 c 0,300,100,50 fill 0,2100,1,3000");

        // Placed in one that has a box of its own, it has lost its inset to that.
        page.Do($"$('c').style.top = '20px'; scrollTo(0, {scrolled})");

        Assert.Equal($"0,{around},300,600 0,{expected},100,50 c", page.Ask($"rects('s', 'c') + ' ' + hit(30, {expected + 10})"));
    }

    /// <summary>The page has what sticks, and what is in it, where it is held: that is what an <c>offsetTop</c> counts.</summary>
    [Fact]
    public void WhatSticksIsWhereItIsHeldOnThePage()
    {
        using var page = StickyPage("top: 10px", 100, 100, 2000, "<b id=\"i\" style=\"left: 10px; top: 5px\"></b>", " i 10,105,20,20");
        page.Do("document.body.id = 'body'");

        Assert.Equal("100 5 100", page.Ask("[$('c').offsetTop, $('i').offsetTop, $('c').getBoundingClientRect().top + scrollY].join(' ')"));
        page.Do("scrollTo(0, 300)");
        Assert.Equal("310 5 310", page.Ask("[$('c').offsetTop, $('i').offsetTop, $('c').getBoundingClientRect().top + scrollY].join(' ')"));
        Assert.Equal("10,15,20,20 i", page.Ask("rect('i') + ' ' + hit(15, 20)"));
        Assert.Equal("mousedown i 15,20,15,320,5,5", Pressed(page, 15, 20));
    }

    /// <summary>As above, in a box that is scrolled.</summary>
    [Fact]
    public void WhatSticksIsWhereItIsHeldInABox()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden\"><div id=\"k\" style=\"{InFlow}\"><button id=\"c\" style=\"position: sticky; left: auto; display: block\">x</button></div></div>",
            "b 20,100,300,200 k 20,100,300,900 c 20,110,100,40");
        page.Do("$('c').style.top = '10px'");
        Assert.Equal("10 20,110,100,40", page.Ask("$('c').offsetTop + ' ' + rect('c')"));

        page.Do("$('b').scrollTop = 300");

        Assert.Equal("310 20,110,100,40", page.Ask("$('c').offsetTop + ' ' + rect('c')"));
    }

    /// <summary>What sticks across the page, which is scrolled to the right and down.</summary>
    [Fact]
    public void WhatSticksAcrossThePage()
    {
        using var page = Page($"<div id=\"k\" style=\"{InFlow}\"><button id=\"c\" style=\"position: sticky; left: 10px; top: auto; margin-left: 200px; display: block\">x</button></div><div id=\"fill\" style=\"{InFlow}\"></div>",
            "k 0,0,3000,100 c 200,0,100,40 fill 0,100,1,4000");

        Assert.Equal("100,0,100,40", page.Do("scrollTo(100, 0)").Ask("rect('c')"));
        Assert.Equal("10,-20,100,40 c", page.Do("scrollTo(300, 20)").Ask("rect('c') + ' ' + hit(30, 10)"));
        Assert.Equal("mousedown c 30,10,330,30,20,30", Pressed(page, 30, 10));
        Assert.Equal("-50,0,100,40", page.Do("scrollTo(2950, 0)").Ask("rect('c')"));
    }

    /// <summary>What sticks to a box goes where the page has that, and what sticks in a fixed one stays there.</summary>
    [Fact]
    public void WhatSticksToSomethingElse()
    {
        using var page = Page($"<div id=\"above\" style=\"{InFlow}\"></div><div id=\"b\" style=\"{InFlow}; overflow: hidden\"><div id=\"k\" style=\"{InFlow}\"><button id=\"c\" style=\"position: sticky; left: auto; top: 10px; display: block\">x</button></div></div><div id=\"fill\" style=\"{InFlow}\"></div>" +
            "<div id=\"m\" style=\"position: fixed\"><button id=\"d\" style=\"position: sticky; left: auto; top: 0; display: block\">x</button></div>",
            "above 0,0,1,600 b 0,600,300,200 k 0,600,300,2000 c 0,610,100,40 fill 0,800,1,4000 m 500,50,300,200 d 500,50,100,40");

        page.Do("$('b').scrollTop = 700; scrollTo(0, 500)");

        Assert.Equal("0,100,300,200 0,110,100,40 500,50,100,40", page.Ask("rects('b', 'c', 'd')"));
        Assert.Equal("mousedown c 30,120,30,620,30,10", Pressed(page, 30, 120));
        Assert.Equal("0,-100,300,200 0,-90,100,40", page.Do("scrollTo(0, 700)").Ask("rects('b', 'c')"));
    }

    // A block k that starts 100 pixels down the page, and in it c, which sticks. Its place there is the one it has when it
    // does not, and the layout has it at another with nothing scrolled when it sticks to the end of the window by then.
    private static ComponentPage StickyPage(string inset, int place, int atRest, int height, string inside = "x", string boxes = "") => Page(
        $"<div id=\"above\" style=\"{InFlow}\"></div><div id=\"k\" style=\"{InFlow}\"><div id=\"before\" style=\"{InFlow}\"></div>" +
        $"<button id=\"c\" style=\"position: sticky; left: auto; top: auto; display: block; {inset}\">{inside}</button></div><div id=\"fill\" style=\"{InFlow}\"></div>",
        $"body 0,0,5000,{4700 + height - 600} above 0,0,1,100 k 0,100,300,{height} before 0,100,1,{place - 100} c 0,{atRest},100,40 fill 0,{100 + height},1,4000{boxes}");

    // ── Boxes and frames ─────────────────────────────────────────────────────

    /// <summary>A scrolled box goes with the page, and moves what is in it further. The window cuts it off.</summary>
    [Fact]
    public void AScrolledBoxOnAScrolledPage()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: hidden\">{Button}<div id=\"fill\"></div></div>",
            "b 20,600,300,200 c 20,1600,100,40 fill 20,1700,1,900");

        page.Do("$('b').scrollTop = 900; scrollTo(0, 500)");

        Assert.Equal("900 20,100,300,200 20,200,100,40", page.Ask("$('b').scrollTop + ' ' + rects('b', 'c')"));
        Assert.Equal("c b b root", page.Ask("[hit(40, 210), hit(40, 190), hit(40, 290), hit(40, 305)].join(' ')"));
        Assert.Equal("mousedown c 40,210,40,710,20,10", Pressed(page, 40, 210));

        page.Do("scrollTo(0, 720)");

        Assert.Equal("20,-120,300,200 20,-20,100,40 c b", page.Ask("[rects('b', 'c'), hit(40, 5), hit(40, 45)].join(' ')"));
        Assert.Equal("mousedown c 40,5,40,725,20,25", Pressed(page, 40, 5));
    }

    private const string InFrame = "<html id='in'><body style='margin: 0'><div id='p' style='height: 1000px'></div><button id='c' style='display: block; width: 100px; height: 40px; margin: 0; border: 0; padding: 0'>x</button><div id='s' style='height: 1000px'></div></body></html>";

    private static string FrameBoxes(int left, int top) =>
        $"in {left},{top},300,2040 p {left},{top},300,1000 c {left},{top + 1000},100,40 s {left},{top + 1040},300,1000";

    private const string TellInFrame = "$('f').contentDocument.addEventListener('mousedown', told, true);";

    /// <summary>
    /// The page moves a frame, and a fixed one it does not. What is in it counts from its own viewport, wherever that is by
    /// then, and a press in the window comes to it there.
    /// </summary>
    [Theory]
    [InlineData("", 600)]
    [InlineData("position: fixed", 100)]
    public void AFrameOnAScrolledPage(string style, int top)
    {
        using var page = Page($"<iframe id=\"f\" style=\"{style}\" srcdoc=\"{InFrame}\"></iframe>", $"f 20,{top},300,200 {FrameBoxes(20, top)}");
        page.Do(TellInFrame + "scrollTo(0, 500)");

        Assert.Equal("20,100,300,200 0,1000,100,40 f p nothing", page.Ask("[rect('f'), framed('c'), hit(40, 110), hitFramed(10, 110), hitFramed(10, 200)].join(' ')"));
        Assert.Equal("mousedown p 20,10,20,10,20,10", Pressed(page, 40, 110));

        page.Do("$('f').contentWindow.scrollTo(0, 900)");

        Assert.Equal("20,100,300,200 0,100,100,40 f c", page.Ask("[rect('f'), framed('c'), hit(40, 210), hitFramed(10, 110)].join(' ')"));
        Assert.Equal("mousedown c 20,110,20,1010,20,10", Pressed(page, 40, 210));
    }

    /// <summary>What sticks and what is fixed in a frame do so there, and a frame in the frame goes with both pages.</summary>
    [Fact]
    public void WhatIsInAFrameOnAScrolledPage()
    {
        const string inner = "<html id=in2><body style=margin:0><button id=e style=display:block;width:100px;height:40px;margin:0;border:0;padding:0>x</button></body></html>";
        const string inFrame = "<html id='in'><body id='body' style='margin: 0'><button id='h' style='position: sticky; top: 0; display: block; width: 100px; height: 40px; margin: 0; border: 0; padding: 0'>x</button>" +
            "<button id='c' style='position: fixed; left: 150px; top: 20px; width: 100px; height: 40px; margin: 0; border: 0; padding: 0'>x</button><div id='s' style='height: 960px'></div>" +
            "<iframe id='g' style='display: block; width: 200px; height: 80px; border: 0' srcdoc='" + inner + "'></iframe><div id='t' style='height: 1000px'></div></body></html>";
        using var page = Page($"<iframe id=\"f\" srcdoc=\"{inFrame}\"></iframe>",
            "f 20,600,300,200 in 20,600,300,2080 body 20,600,300,2080 h 20,600,100,40 c 170,620,100,40 s 20,640,300,960 g 20,1600,200,80 t 20,1680,300,1000 in2 20,1600,200,80 e 20,1600,100,40");
        page.Do(TellInFrame + "$('f').contentDocument.getElementById('g').contentDocument.addEventListener('mousedown', told, true);" +
            "$('f').contentWindow.scrollTo(0, 900); scrollTo(0, 500)");

        Assert.Equal("0,0,100,40 150,20,100,40 0,100,200,80", page.Ask("[framed('h'), framed('c'), framed('g')].join(' ')"));
        Assert.Equal("h c g", page.Ask("[hitFramed(10, 10), hitFramed(160, 30), hitFramed(10, 110)].join(' ')"));
        Assert.Equal("mousedown h 10,10,10,910,10,10", Pressed(page, 30, 110));
        Assert.Equal("mousedown c 160,30,160,930,10,10", Pressed(page, 180, 130));
        Assert.Equal("mousedown e 10,15,10,15,10,15", Pressed(page, 30, 215));
    }

    // ── The top layer ────────────────────────────────────────────────────────

    /// <summary>
    /// An open modal dialog and a popover stay in the window, as fixed as they are by themselves, and one that a page has
    /// made <c>absolute</c> goes with the page. So does a dialog that is not modal.
    /// </summary>
    [Theory]
    [InlineData("dialog", "fixed", "showModal", 60)]
    [InlineData("dialog", "absolute", "showModal", 560)]
    [InlineData("dialog", "absolute", "show", 560)]
    [InlineData("div popover", "fixed", "showPopover", 60)]
    [InlineData("div popover", "absolute", "showPopover", 560)]
    public void AnOpenDialogAndAPopover(string element, string position, string show, int top)
    {
        var tag = element.Split(' ')[0];
        using var page = Page($"<div id=\"w\" style=\"{InFlow}\"><{element} id=\"d\" style=\"position: {position}; left: 100px; top: {top}px\"><button id=\"c\" style=\"left: 20px; top: 40px\">x</button></{tag}></div>",
            $"w 0,0,600,300 d 100,{top},300,200 c 120,{top + 40},100,40");

        page.Do($"$('d').{show}(); scrollTo(0, 500)");

        Assert.Equal("100,60,300,200 120,100,100,40 c d", page.Ask("[rects('d', 'c'), hit(130, 110), hit(110, 70)].join(' ')"));
        Assert.Equal("mousedown c 130,110,130,610,10,10", Pressed(page, 130, 110));
    }

    /// <summary>The backdrop of a modal dialog is all over the window, and takes what is pressed beside the dialog.</summary>
    [Fact]
    public void ABackdropOnAScrolledPage()
    {
        using var page = Page($"<dialog id=\"d\" style=\"position: fixed; left: 100px; top: 60px\"></dialog><button id=\"u\" style=\"z-index: 9\">x</button>",
            "d 100,60,300,200 u 20,700,100,40");

        page.Do("$('d').showModal(); scrollTo(0, 500)");

        Assert.Equal("20,200,100,40 d d", page.Ask("[rect('u'), hit(30, 210), hit(700, 700)].join(' ')"));
        Assert.Equal("mousedown d 30,210,30,710,-70,150", Pressed(page, 30, 210));
    }

    /// <summary>
    /// What is placed by an anchor is next to that wherever the page has it, be it fixed itself or a popover by its button.
    /// By one that is fixed, what is <c>absolute</c> goes with the page all the same.
    /// </summary>
    [Theory]
    [InlineData("static", "position: fixed; position-anchor: --a", 640, 140)]
    [InlineData("static", "position: absolute; position-anchor: --a", 640, 140)]
    [InlineData("static", "popover", 640, 140)]
    [InlineData("fixed", "position: fixed; position-anchor: --a", 640, 640)]
    [InlineData("fixed", "position: absolute; position-anchor: --a", 640, 140)]
    public void WhatIsPlacedByAnAnchor(string anchor, string placed, int atRest, int expected)
    {
        var popover = placed == "popover";
        var position = anchor == "fixed" ? "position: fixed; " : "";
        using var page = Page($"<button id=\"a\" {(popover ? "popovertarget=\"c\"" : "")} style=\"{position}{(popover ? "" : "anchor-name: --a")}\">x</button>" +
            $"<div id=\"c\" {(popover ? "popover" : "")} style=\"{(popover ? "position: fixed; right: auto; bottom: auto" : placed)}; left: auto; top: auto; position-area: bottom\"></div>",
            $"a 120,600,100,40 c 120,{atRest},100,40");

        page.Do($"{(popover ? "$('a').click();" : "")} scrollTo(0, 500)");

        Assert.Equal($"120,{(anchor == "fixed" ? 600 : 100)},100,40 120,{expected},100,40 c", page.Ask($"rects('a', 'c') + ' ' + hit(130, {expected + 10})"));
        Assert.Equal($"mousedown c 130,{expected + 10},130,{expected + 510},10,10", Pressed(page, 130, expected + 10));
    }

    // ── Ranges, shapes, maps, transforms ─────────────────────────────────────

    /// <summary>What a range is around is where the window has it.</summary>
    [Fact]
    public void ARangeIsMeasuredFromTheWindow()
    {
        using var page = Page($"<p id=\"p\">{Button}</p>{Header}", "p 20,600,300,60 c 30,610,100,40 h 0,0,300,50");

        page.Do("scrollTo(0, 500)");

        Assert.Equal("30,110,100,40 0,0,300,50 30,110,100,40", page.Ask("(function (r) { return [$('c'), $('h'), $('p')].map(function (e) {" +
            " if (e.id === 'p') r.selectNodeContents(e); else r.selectNode(e); return box(r); }).join(' '); })(document.createRange())"));
        Assert.Equal("110 0,0,0,0", page.Ask("(function (r) { r.selectNode($('c')); var top = r.getClientRects()[0].top; r.collapse(true); return top + ' ' + box(r); })(document.createRange())"));
    }

    /// <summary>A shape is in its drawing, and the area of a map in its image, wherever the page has those.</summary>
    [Fact]
    public void AShapeAndTheAreaOfAMap()
    {
        using var page = Page("<svg id=\"g\"><rect id=\"r\" x=\"10\" y=\"20\" width=\"50\" height=\"30\"></rect></svg><img id=\"i\" usemap=\"#m\"><img id=\"j\" usemap=\"#m\" style=\"position: fixed\"><map name=\"m\"><area id=\"a\" href=\"#x\" coords=\"50,10,90,30\"></map>",
            "g 20,600,100,100 i 200,600,100,40 j 400,60,100,40");

        page.Do("scrollTo(0, 500)");

        Assert.Equal("30,120,50,30 r g a i a j", page.Ask("[rect('r'), hit(40, 130), hit(40, 160), hit(260, 115), hit(210, 115), hit(460, 75), hit(410, 75)].join(' ')"));

        // In an area, an event counts from the corner of the page: it has no box of its own.
        Assert.Equal("mousedown a 260,115,260,615,260,615", Pressed(page, 260, 115));
        Assert.Equal("mousedown a 460,75,460,575,460,575", Pressed(page, 460, 75));
    }

    /// <summary>A transform draws what is on the page before the page is scrolled, that of the root as well.</summary>
    [Theory]
    [InlineData("t", "transform: scale(.5); transform-origin: 0 0", 0, 500, "10,-150,50,20")]
    [InlineData("t", "transform: rotate(90deg); transform-origin: 0 0", 0, 100, "-740,-80,40,100")]
    [InlineData("root", "transform: scale(.5); transform-origin: 0 0", 0, 300, "10,50,50,20")]
    [InlineData("root", "transform: scale(2); transform-origin: 0 0", 30, 1000, "10,400,200,80")]
    [InlineData("root", "transform: rotate(90deg); transform-origin: 400px 400px", 0, 100, "60,-80,40,100")]
    public void ATransformedPageIsScrolled(string element, string style, int left, int top, string expected)
    {
        using var page = Page($"<div id=\"t\">{Button}</div>", "t 0,0,1000,1000 c 20,700,100,40");
        page.Do($"$('{element}').style.cssText += '; {style}'");

        Assert.Equal(expected, page.Do($"scrollTo({left}, {top})").Ask("rect('c')"));
    }

    /// <summary>As above, in a frame.</summary>
    [Fact]
    public void TheTransformedDocumentOfAFrameIsScrolled()
    {
        using var page = Page($"<iframe id=\"f\" srcdoc=\"{InFrame.Replace("id='in'", "id='in' style='transform: scale(.5); transform-origin: 0 0'", StringComparison.Ordinal)}\"></iframe>",
            $"f 20,100,300,200 {FrameBoxes(20, 100)}");

        page.Do("$('f').contentWindow.scrollTo(0, 450)");

        Assert.Equal("0,50,50,20 c", page.Ask("framed('c') + ' ' + hitFramed(10, 60)"));
    }

    // ── Scrolling to something, and hovering ─────────────────────────────────

    /// <summary>What the page scrolls to, by <c>scrollIntoView()</c> or for the focus, is seen there. What is fixed is in view.</summary>
    [Fact]
    public void WhatIsScrolledToIsInTheWindow()
    {
        using var page = Page($"{Button}{Header}<div id=\"b\" style=\"overflow: hidden\"><button id=\"d\">x</button><div id=\"fill\"></div></div>",
            "c 20,1600,100,40 h 0,0,300,50 b 400,3000,300,200 d 400,3900,100,40 fill 400,4000,1,900");
        page.Do("scrollTo(0, 500)");

        Assert.Equal("1600 20,0,100,40", page.Do("$('c').scrollIntoView()").Ask("scrollY + ' ' + rect('c')"));
        Assert.Equal("872 20,728,100,40", page.Do("$('c').scrollIntoView({ block: 'end' })").Ask("scrollY + ' ' + rect('c')"));
        Assert.Equal("872 0,0,300,50", page.Do("$('h').scrollIntoView(); $('h').focus()").Ask("scrollY + ' ' + rect('h')"));
        Assert.Equal("1600 20,0,100,40", page.Do("scrollTo(0, 1700); $('c').scrollIntoView({ block: 'nearest' })").Ask("scrollY + ' ' + rect('c')"));
        Assert.Equal("1236 20,364,100,40", page.Do("scrollTo(0, 0); $('c').focus()").Ask("scrollY + ' ' + rect('c')"));
        Assert.Equal("2716 820 400,284,300,200 400,364,100,40", page.Do("$('d').focus()").Ask("[scrollY, $('b').scrollTop, rects('b', 'd')].join(' ')"));
    }

    /// <summary>
    /// The page can be scrolled under the pointer. What it was over is told so with where that is by then, in a frame that
    /// went away with the page as well.
    /// </summary>
    [Fact]
    public void WhatThePointerWasOverHasMoved()
    {
        using var page = Page($"<button id=\"a\">x</button><button id=\"d\">x</button>{Header}<iframe id=\"f\" srcdoc=\"{InFrame}\"></iframe>",
            $"a 20,100,100,40 d 20,600,100,40 h 400,0,100,50 f 600,100,300,200 {FrameBoxes(600, 100)}", "tell('mouseover mouseout');");
        page.Do("['mouseover', 'mouseout'].forEach(function (type) { $('f').contentDocument.addEventListener(type, told, true); })");

        page.Move(40, 110).Notes();
        page.Do("scrollTo(0, 500)").Move(40, 610);
        Assert.Equal("mouseout a 40,110,40,610,20,510, mouseover d 40,110,40,610,20,10", page.Notes());

        // Nor has a fixed one moved that the page is scrolled behind.
        page.Move(410, 510).Notes();
        page.Do("scrollTo(0, 0)").Move(610, 110);
        Assert.Equal("mouseout h 610,110,610,110,210,110, mouseover f 610,110,610,110,10,10, mouseover p 10,10,10,10,10,10", page.Notes());

        page.Do("scrollTo(0, 500)").Move(610, 610);
        Assert.Equal("mouseout p 10,510,10,510,10,510, mouseout f 610,110,610,610,10,510, mouseover root 610,110,610,610,610,610", page.Notes());
    }

    /// <summary>A pointer that something has captured is told to it with where that is in the window.</summary>
    [Fact]
    public void ACapturedPointerOnAScrolledPage()
    {
        using var page = Page(Button + Header, "c 20,600,100,40 h 0,0,300,50",
            "['c', 'h'].forEach(function (id) { $(id).addEventListener('pointerdown', function (e) { $(id).setPointerCapture(e.pointerId); }); $(id).addEventListener('pointerup', told); });");
        page.Do("scrollTo(0, 500)");

        Assert.Equal("pointerup h 400,300,400,800,400,300", page.Press(40, 520).Release(400, 800).Notes());
        Assert.Equal("pointerup c 400,300,400,800,380,200", page.Press(40, 610).Release(400, 800).Notes());
    }

    /// <summary>A click that no pointer made is at the corner of the window, which is as far down the page as that is scrolled.</summary>
    [Fact]
    public void AClickWithoutAPointer()
    {
        using var page = Page(Button, "c 20,600,100,40", "tell('click');");
        page.Do("scrollTo(0, 500); $('c').focus({ preventScroll: true })");

        Assert.Equal("click c 0,0,0,500,0,0", page.Key("Enter").Notes());
        Assert.Equal("click c 0,0,0,500,0,0", page.Do("$('c').click()").Notes());
    }

    // ── The host's side ──────────────────────────────────────────────────────

    /// <summary>
    /// The host is told where the field that has the focus is as it says itself where a pointer is: by the page, and so by as
    /// much as that is scrolled further down when it is fixed, or in a fixed frame.
    /// </summary>
    [Fact]
    public void TheFocusedFieldIsWhereTheHostLooksForIt()
    {
        const string inFrame = "<html id='in'><body style='margin: 0'><input id='i' style='position: absolute; left: 10px; top: 20px; width: 200px; height: 22px; box-sizing: border-box'></body></html>";
        using var page = Page($"<input id=\"c\"><input id=\"h\" style=\"position: fixed\"><iframe id=\"f\" style=\"position: fixed\" srcdoc=\"{inFrame}\"></iframe>",
            "c 20,600,200,22 h 20,60,200,22 f 400,100,300,200 in 400,100,300,200 i 410,120,200,22", script: "");
        page.Do("scrollTo(300, 500)");

        page.Do("$('c').focus({ preventScroll: true })");
        Assert.Equal((20d, 600d, 200d, 22d), page.FocusedField);

        page.Do("$('h').focus()");
        Assert.Equal((320d, 560d, 200d, 22d), page.FocusedField);
        Assert.Equal("h", page.Click(330, 570).Ask("focused()"));

        page.Do("$('f').contentDocument.getElementById('i').focus()");
        Assert.Equal((710d, 620d, 200d, 22d), page.FocusedField);
    }

    /// <summary>
    /// The user presses what they see, and that is by where the host shows the page: a script can have scrolled it since the
    /// host has drawn it, or a host not go along across. What a script measures is by what the page is scrolled to.
    /// </summary>
    [Fact]
    public void APressIsWhereTheHostShowsThePage()
    {
        using var session = Session("scrollTo(300, 900); addEventListener('mousedown', told);");
        Assert.Equal((300d, 900d), session.ViewportScroll);

        // The host still shows the page 500 pixels down.
        foreach (var y in (int[])[20, 110])
            session.DispatchPointer(new PointerInput(PointerInputKind.Down, 40, 500 + y) { ScrollY = 500, Buttons = 1 });

        Assert.Equal("mousedown h 40,20,40,520 40,20 c -300; mousedown c 40,110,40,610 20,10 c -300;", Told(session));
    }

    /// <summary>
    /// The user scrolls the host's view, which the page is told, and everything counts from there. The pointer that leaves
    /// the page then left what is not under it any more.
    /// </summary>
    [Fact]
    public void ThePageIsMeasuredWhereItsHostHasScrolledIt()
    {
        using var session = Session("addEventListener('mouseout', told);");
        session.DispatchPointer(new PointerInput(PointerInputKind.Move, 40, 610));

        session.ScrollViewportTo(0, 500);

        session.DispatchPointer(new PointerInput(PointerInputKind.Leave, 700, 610) { ScrollY = 500 });
        Assert.Equal("mouseout c 700,110,700,610 680,10 c 100;", Told(session));
    }

    // A page of 5,000 by 5,000 pixels for a test that is its host itself, and what it was told: with each event, where the
    // button c is by then.
    private static InteractiveSession Session(string script)
    {
        var boxes = new Dictionary<string, System.Drawing.RectangleF> { ["root"] = new(0, 0, 5000, 5000), ["c"] = new(20, 600, 100, 40), ["h"] = new(0, 0, 300, 50) };
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { LayoutViewFactory = () => new DeclaredFrameLayoutView(boxes) }));
        var session = engine.ExecuteInteractive(
            ["function told(e) { var c = document.getElementById('c'), top = c.getBoundingClientRect().top;" +
             " document.getElementById('out').textContent += [e.type, e.target.id, [e.clientX, e.clientY, e.pageX, e.pageY].join(), [e.offsetX, e.offsetY].join(), c.id, top].join(' ') + '; '; }" + script],
            [], $"<html id=\"root\"><body>{Button}{Header}<div id=\"out\"></div></body></html>", "https://example.test/scrolled");
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }

    private static string Told(InteractiveSession session) => PageProbe.OutOf(session.CurrentHtml()).Trim();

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
}
