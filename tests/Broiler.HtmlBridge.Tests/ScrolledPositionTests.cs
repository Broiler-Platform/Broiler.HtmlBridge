namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Where a script is told that things are once something has scrolled: <c>getBoundingClientRect()</c>,
/// <c>elementFromPoint()</c> and what else goes by the same positions, and the scroll to something that sticks.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing ever scrolled, by what a script was told.</b> After <c>scrollTo(0, 400)</c> a button 500 pixels down the
/// page was still at 500, and <c>elementFromPoint()</c> found there what the user saw at 100. In a frame a script was
/// told where things are on the page around it, scrolled or not.
/// </para>
/// <para>
/// What a row expects was measured in Chromium over the same page (<see cref="LaidOutPage"/>). A rectangle is
/// <c>left,top,width,height</c>.
/// </para>
/// </remarks>
public class ScrolledPositionTests
{
    /// <summary>What is on a scrolled page moves with it, the root element and the body too, and what is fixed in the window does not.</summary>
    [Fact]
    public void OnAScrolledPage()
    {
        const string body = "<div id=\"p\" style=\"height: 500px\"></div><button id=\"c\">x</button><button id=\"a\" style=\"position: absolute; left: 200px; top: 700px\">y</button>" +
            "<div id=\"q\" style=\"width: 3000px; height: 3000px\"></div><div id=\"f\" style=\"position: fixed; left: 10px; top: 10px; width: 150px; height: 80px\"><button id=\"i\">z</button></div>";
        const string boxes = "root 0,0,1024,3520 body 0,0,1024,3520 p 0,0,1024,500 c 0,500,100,20 a 200,700,100,20 q 0,520,3000,3000 f 10,10,150,80 i 10,10,100,20";
        const string steps = "() => {}, () => scrollTo(0, 400), () => scrollTo(300, 400), () => $('c').scrollIntoView()";

        Assert.Equal(
            "0,500,100,20 200,700,100,20 10,10,150,80 10,10,100,20 0,0,1024,3520 0,0,1024,3520 | " +
            "0,100,100,20 200,300,100,20 10,10,150,80 10,10,100,20 0,-400,1024,3520 0,-400,1024,3520 | " +
            "-300,100,100,20 -100,300,100,20 10,10,150,80 10,10,100,20 -300,-400,1024,3520 -300,-400,1024,3520 | " +
            "0,0,100,20 200,200,100,20 10,10,150,80 10,10,100,20 0,-500,1024,3520 0,-500,1024,3520",
            LaidOutPage.Run(body, boxes, $"return each(() => [$('c'), $('a'), $('f'), $('i'), document.body, document.documentElement].map(rect).join(' '), {steps});"));
        Assert.Equal(
            "p c p i f p nothing | c q a i f p nothing | body q q i f p nothing | q q q i f body nothing",
            LaidOutPage.Run(body, boxes, $"return each(() => [[50, 110], [50, 510], [210, 310], [20, 15], [20, 80], [180, 5], [50, 768]].map(p => hit(p[0], p[1])).join(' '), {steps});"));
    }

    /// <summary>On a page with a <c>zoom</c> the rectangles are zoomed, and where the page is scrolled to is in the same pixels.</summary>
    [Theory]
    [InlineData("html { zoom: 2 }")]
    [InlineData("body { zoom: 2 }")]
    public void OnAZoomedPage(string css) =>
        Assert.Equal("0,1000,200,40 20,40,200,40 p f | 0,600,200,40 20,40,200,40 c f | 0,0,200,40 20,40,200,40 q f", LaidOutPage.Run(
            "<div id=\"p\" style=\"height: 500px\"></div><button id=\"c\">x</button><div id=\"q\" style=\"height: 3000px\"></div><button id=\"f\" style=\"position: fixed; left: 10px; top: 20px\">y</button>",
            "root 0,0,1024,7040 body 0,0,1024,7040 p 0,0,1024,1000 c 0,1000,200,40 q 0,1040,1024,6000 f 20,40,200,40",
            "return each(() => rect($('c')) + ' ' + rect($('f')) + ' ' + hit(50, 610) + ' ' + hit(30, 50), () => {}, () => scrollTo(0, 400), () => $('c').scrollIntoView());", css));

    /// <summary>What a box scrolls moves by as much as that comes to on the page: through its transforms and its zoom, and not at all in one that only clips. It cannot be hit where the box cuts it off.</summary>
    [Theory]
    [InlineData("", "b 0,100,300,200 w 0,100,2000,1000 c 500,400,100,20", "0,100,300,200 100,150,100,20 c p | 0,40,300,200 100,90,100,20 w c")]
    [InlineData("overflow: hidden", "b 0,100,300,200 w 0,100,2000,1000 c 500,400,100,20", "0,100,300,200 100,150,100,20 c p | 0,40,300,200 100,90,100,20 w c")]
    [InlineData("overflow: clip", "b 0,100,300,200 w 0,100,2000,1000 c 500,400,100,20", "0,100,300,200 500,400,100,20 w p | 0,40,300,200 500,340,100,20 w w")]
    [InlineData("border: 5px solid; padding: 10px", "b 0,100,330,230 b:inside 15,115,300,200 w 15,115,2000,1000 c 515,415,100,20", "0,100,330,230 115,165,100,20 w p | 0,40,330,230 115,105,100,20 w w")]
    [InlineData("transform: scale(2); transform-origin: 0 0", "b 0,100,300,200 w 0,100,2000,1000 c 500,400,100,20", "0,100,600,400 200,200,200,40 w p | 0,40,600,400 200,140,200,40 w w")]
    [InlineData("transform: rotate(90deg)", "b 0,100,300,200 w 0,100,2000,1000 c 500,400,100,20", "50,50,200,300 180,150,20,100 w w | 50,-10,200,300 180,90,20,100 w w")]
    [InlineData("zoom: 2", "b 0,100,600,400 w 0,100,4000,2000 c 1000,700,200,40", "0,100,600,400 200,200,200,40 w p | 0,40,600,400 200,140,200,40 w w")]
    [InlineData("position: fixed; left: 200px; top: 300px", "b 200,300,300,200 w 200,300,2000,1000 c 700,600,100,20", "200,300,300,200 300,350,100,20 q p | 200,300,300,200 300,350,100,20 q q")]
    public void InABoxThatIsScrolled(string style, string boxes, string expected)
    {
        var end = style.Contains("fixed", StringComparison.Ordinal) ? 100 : style.Contains("zoom", StringComparison.Ordinal) ? 500 : style.Contains("padding", StringComparison.Ordinal) ? 330 : 300;
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 100px\"></div><div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto; {style}\"><div id=\"w\" style=\"position: relative; width: 2000px; height: 1000px\">" +
            "<button id=\"c\" style=\"position: absolute; left: 500px; top: 300px\">x</button></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            $"root 0,0,1024,{end + 3000} body 0,0,1024,{end + 3000} p 0,0,1024,100 {boxes} q 0,{end},1024,3000",
            "var b = $('b'); return each(() => rect(b) + ' ' + rect($('c')) + ' ' + hit(120, 155) + ' ' + hit(120, 95), () => b.scrollTo(400, 250), () => { b.scrollTo(400, 250); scrollTo(0, 60); });"));
    }

    /// <summary>
    /// A box scrolls what is laid out in it, however deep that is in others, and not what is placed or fixed outside of
    /// it, unless a transform holds that.
    /// </summary>
    [Fact]
    public void WhatABoxScrolls()
    {
        const string body = "<div id=\"p\" style=\"height: 100px\"></div><div id=\"b\" style=\"width: 400px; height: 300px; overflow: auto\"><div id=\"d\" style=\"height: 50px\"></div>" +
            "<div id=\"e\" style=\"width: 200px; height: 150px; overflow: auto\"><div id=\"g\" style=\"height: 80px\"></div><button id=\"c\">x</button><div id=\"h\" style=\"height: 1000px\"></div></div>" +
            "<button id=\"a\" style=\"position: absolute; left: 250px; top: 150px\">x</button><button id=\"f\" style=\"position: fixed; left: 250px; top: 200px\">x</button>" +
            "<div id=\"t\" style=\"transform: translateX(5px); height: 40px\"><button id=\"i\" style=\"position: fixed; left: 250px; top: 10px\">x</button></div><div id=\"k\" style=\"height: 1000px\"></div></div><div id=\"q\" style=\"height: 3000px\"></div>";
        const string boxes = "root 0,0,1024,3400 body 0,0,1024,3400 p 0,0,1024,100 b 0,100,400,300 d 0,100,400,50 e 0,150,200,150 g 0,150,200,80 c 0,230,100,20 h 0,250,200,1000 a 250,150,100,20 f 250,200,100,20 " +
            "t 0,300,400,40 i 250,310,100,20 k 0,340,400,1000 q 0,400,1024,3000";

        Assert.Equal(
            "0,230,100,20 0,150,200,150 250,150,100,20 250,200,100,20 255,310,100,20 | 0,120,100,20 0,100,200,150 250,130,100,20 250,200,100,20 255,260,100,20",
            LaidOutPage.Run(body, boxes,
                "return each(() => ['c', 'e', 'a', 'f', 'i'].map(id => rect($(id))).join(' '), () => {}, () => { $('b').scrollTop = 30; $('e').scrollTop = 60; scrollTo(0, 20); });"));
    }

    /// <summary>What is in the top layer is where it is in the window, however the page is scrolled, and out of any transform around it. What it scrolls moves in it.</summary>
    [Theory]
    [InlineData("dialog", "$('g').showModal();")]
    [InlineData("div popover", "$('g').showPopover();")]
    public void InTheTopLayer(string tag, string open) =>
        Assert.Equal("50,60,300,200 50,60,100,20 50,280,100,20 i | 50,60,300,200 50,-90,100,20 50,130,100,20 d", LaidOutPage.Run(
            $"<div id=\"t\" style=\"transform: translate(500px, 100px); height: 100px\"><{tag} id=\"g\" style=\"margin: 0; padding: 0; border: 0; inset: auto; left: 50px; top: 60px; width: 300px; height: 200px\">" +
            $"<button id=\"i\">x</button><div id=\"d\" style=\"height: 200px\"></div><button id=\"c\">y</button><div id=\"e\" style=\"height: 500px\"></div></{tag.Split(' ')[0]}></div><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,3100 body 0,0,1024,3100 t 0,0,1024,100 g 50,60,300,200 i 50,60,100,20 d 50,80,300,200 c 50,280,100,20 e 50,300,300,500 q 0,100,1024,3000",
            open + "return each(() => ['g', 'i', 'c'].map(id => rect($(id))).join(' ') + ' ' + hit(60, 65), () => scrollTo(0, 400), () => { scrollTo(0, 400); $('g').scrollTop = 150; });"));

    /// <summary>
    /// A frame's script counts from the viewport of its own document, scrolled or not, and in its own pixels, whatever
    /// zooms the page. <c>offsetTop</c> of what is fixed in there does too.
    /// </summary>
    [Theory]
    [InlineData("", "", 1, 1, "0,100,100,20 270,0,30,20 0,0 270,0 0,0 p c x nothing | 0,40,100,20 270,0,30,20 0,-60 270,0 0,0 c q x nothing")]
    [InlineData("html { zoom: 2 }", "", 2, 1, "0,100,100,20 270,0,30,20 0,0 270,0 0,0 p c x nothing | 0,40,100,20 270,0,30,20 0,-60 270,0 0,0 c q x nothing")]
    [InlineData("", "html { zoom: 2 }", 1, 2, "0,200,200,40 240,0,60,40 0,0 120,0 0,0 p p x nothing | 0,140,200,40 240,0,60,40 0,-60 120,0 0,0 p p x nothing")]
    public void InAFrame(string css, string inner, int page, int zoom, string expected)
    {
        var document = "<!DOCTYPE html><html id='in'><head><style>body { margin: 0 } button { display: block; box-sizing: border-box; padding: 0; border: 0; width: 100px; height: 20px } " + inner + "</style></head><body id='ib'>" +
            "<div id='p' style='height: 100px'></div><button id='c'>x</button><div id='q' style='height: 2000px'></div><button id='x' style='position: fixed; right: 0; top: 0; width: 30px'>x</button></body></html>";
        var z = page * zoom;
        // The layout makes the root of a frame in a zoomed page twice as wide as the frame.
        var width = 300 * page * page;
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"o\" style=\"height: 300px\"></div><iframe id=\"f\" style=\"display: block; margin-left: 20px; border: 2px solid; width: 300px; height: 200px\" srcdoc=\"{document}\"></iframe><div id=\"r\" style=\"height: 3000px\"></div>",
            $"root 0,0,1024,{3504 * page} body 0,0,1024,{3504 * page} o 0,0,1024,{300 * page} f {20 * page},{300 * page},{304 * page},{204 * page} f:inside {22 * page},{302 * page},{300 * page},{200 * page} r 0,{504 * page},1024,{3000 * page} " +
            $"in {22 * page},{302 * page},{width},{2120 * z} ib {22 * page},{302 * page},{width},{2120 * z} p {22 * page},{302 * page},{width},{100 * z} c {22 * page},{302 * page + 100 * z},{100 * z},{20 * z} " +
            $"q {22 * page},{302 * page + 120 * z},{width},{2000 * z} x {322 * page - 30 * z},{302 * page},{30 * z},{20 * z}",
            "var w = $('f').contentWindow, d = w.document, of = id => d.getElementById(id), at = (x, y) => (d.elementFromPoint(x, y) || { id: 'nothing' }).id;" +
            "var told = () => [rect(of('c')), rect(of('x')), rect(d.documentElement).split(',').slice(0, 2), pair(of('x').offsetLeft, of('x').offsetTop), pair(d.body.offsetLeft, d.body.offsetTop), at(10, 45), at(10, 105), at(290, 5), at(5, 200)].join(' ');" +
            "var before = told(); w.scrollTo(0, 60); scrollTo(0, 150); return before + ' | ' + told();", css));
    }

    /// <summary>What is too wide for a page or a box that runs from right to left is where Chromium has it, and not where the layout does.</summary>
    [Fact]
    public void FromRightToLeft()
    {
        Assert.Equal("-700,0,100,20 -1700,0,2000,50 w | -500,0,100,20 -1500,0,2000,50 w | 0,0,100,20 -1000,0,2000,50 c", LaidOutPage.Run(
            "<div id=\"b\" style=\"direction: rtl; width: 300px; height: 100px; overflow: auto\"><div id=\"w\" style=\"width: 2000px; height: 50px\"><button id=\"c\" style=\"margin-right: 900px\">x</button></div></div>",
            "root 0,0,1024,100 body 0,0,1024,100 b 0,0,300,100 w 0,0,2000,50 c 1000,0,100,20",
            "return each(() => rect($('c')) + ' ' + rect($('w')) + ' ' + hit(50, 5), () => {}, () => $('b').scrollLeft = -200, () => $('c').scrollIntoView());"));

        // The margins at the right end are the wide ones.
        Assert.Equal("85,0,200,20 -135,0,200,20 -355,0,200,20 i j | 385,0,200,20 165,0,200,20 -55,0,200,20 b c", LaidOutPage.Run(
            "<div id=\"b\" style=\"direction: rtl; display: flex; width: 300px; height: 100px; overflow: auto\">" + string.Concat("ijc".Select(static id => $"<button id=\"{id}\" style=\"flex: none; width: 200px; margin: 0 15px 0 5px\">x</button>")) + "</div>",
            "root 0,0,1024,100 body 0,0,1024,100 b 0,0,300,100 i 5,0,200,20 j 225,0,200,20 c 445,0,200,20",
            "return each(() => ['i', 'j', 'c'].map(id => rect($(id))).join(' ') + ' ' + hit(150, 5) + ' ' + hit(50, 5), () => {}, () => $('b').scrollLeft = -300);"));
    }

    /// <summary>
    /// Shapes, ranges, the areas of an image and the marker of a list item are where the element is that they belong to.
    /// What is in a component is found from there as well.
    /// </summary>
    [Fact]
    public void WhatIsNoBoxOfItsOwn() =>
        Assert.Equal("20,110,50,30 0,200,100,20 e d area m i k", LaidOutPage.Run(
            "<div id=\"p\" style=\"height: 500px\"></div><svg id=\"v\" width=\"200\" height=\"100\" style=\"display: block\"><rect id=\"e\" x=\"20\" y=\"10\" width=\"50\" height=\"30\"/></svg><div id=\"d\" style=\"height: 20px\"><button id=\"j\">x</button></div>" +
            "<img id=\"m\" usemap=\"#map\" style=\"display: block; width: 100px; height: 100px\"><map name=\"map\"><area id=\"area\" shape=\"rect\" coords=\"10,10,50,50\" href=\"#\"></map>" +
            "<ul id=\"u\" style=\"margin: 0; padding: 0 0 0 40px\"><li id=\"i\" style=\"height: 20px\">x</li></ul><div id=\"h\" style=\"height: 20px\"></div><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,3760 body 0,0,1024,3760 p 0,0,1024,500 v 0,500,200,100 d 0,600,1024,20 j 0,600,100,20 m 0,620,100,100 u 0,720,1024,20 i 40,720,984,20 h 0,740,1024,20 k 0,740,100,20 q 0,760,1024,3000",
            "var tree = $('h').attachShadow({ mode: 'open' }), range = document.createRange(); tree.innerHTML = '<button id=\"k\" style=\"display: block; width: 100px; height: 20px; padding: 0; border: 0\">x</button>';" +
            "scrollTo(0, 400); range.selectNode($('j'));" +
            "return [rect($('e')), rect(range), hit(30, 120), hit(150, 210), hit(20, 240), hit(5, 225), hit(28, 330), tree.elementFromPoint(10, 350).id].join(' ');"));

    /// <summary>An element without a box is nowhere, wherever the page is scrolled to. A row of a table is around its cells.</summary>
    [Fact]
    public void WithoutABox() =>
        Assert.Equal("0,0,0,0 0 | 0,0,0,0 0 | 0,0,0,0 0 | 0,0,0,0 0 | 0,50,200,20 1 | 0,50,200,20 1", LaidOutPage.Run(
            "<div id=\"p\" style=\"height: 100px\"></div><div id=\"n\" style=\"display: none\"><i id=\"i\">x</i></div><div id=\"d\" style=\"display: contents\"></div>" +
            "<table id=\"t\" style=\"width: 200px; border-spacing: 0\"><tbody id=\"g\"><tr id=\"r\"><td id=\"j\" style=\"width: 100px; height: 20px; padding: 0\"></td><td id=\"k\" style=\"width: 100px; padding: 0\"></td></tr></tbody></table><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,3120 body 0,0,1024,3120 p 0,0,1024,100 n 0,0,0,100 i 0,0,0,0 t 0,100,200,20 g 0,0,0,0 r 0,0,0,0 j 0,100,100,20 k 100,100,100,20 q 0,120,1024,3000",
            "scrollTo(0, 50); return [$('n'), $('i'), $('d'), document.createElement('div'), $('r'), $('g')].map(e => rect(e) + ' ' + e.getClientRects().length).join(' | ');"));

    private const int Bar = 50;

    /// <summary>
    /// A sticky box keeps its inset from the edge of the window as long as what it is in is there, less its margins, and
    /// is found where it sticks. That is where the flow has it as soon as it does not stick, also when the page starts
    /// with it stuck to the bottom. <c>offsetTop</c> says how far it was moved.
    /// </summary>
    [Theory]
    [InlineData("top: 0", 300, "300/300 200/300 0/300 0/400 0/2249 -10/2250 -450/2250")]
    [InlineData("top: 10px", 300, "300/300 200/300 10/310 10/410 1/2250 -10/2250 -450/2250")]
    [InlineData("inset: 10px auto auto", 300, "300/300 200/300 10/310 10/410 1/2250 -10/2250 -450/2250")]
    [InlineData("top: 10%", 300, "300/300 200/300 77/377 77/477 1/2250 -10/2250 -450/2250")]
    [InlineData("top: 0; margin: 20px 0 30px", 320, "320/320 220/320 20/320 0/400 -9/2240 -20/2240 -460/2240")]
    [InlineData("bottom: 0", 300, "300/300 200/300 0/300 -100/300 -1949/300 -1960/300 -2400/300")]
    [InlineData("", 300, "300/300 200/300 0/300 -100/300 -1949/300 -1960/300 -2400/300")]
    public void WhatSticks(string style, int top, string expected)
    {
        var moved = top - 300;
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 300px\"></div><div id=\"k\" style=\"height: 2000px\"><div id=\"s\" style=\"position: sticky; width: 200px; height: {Bar}px; {style}\"><button id=\"c\">x</button></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            $"root 0,0,1024,{5300 + moved} body 0,0,1024,{5300 + moved} p 0,0,1024,300 k 0,{top},1024,2000 s 0,{top},200,{Bar} c 0,{top},100,20 q 0,{2300 + moved},1024,3000",
            "var s = $('s'), told = y => { scrollTo(0, y); var top = s.getBoundingClientRect().top; if (rect($('c')).split(',')[1] != Math.round(top)) return 'its button is elsewhere';" +
            " if (top > 0 && hit(150, top + 5) != 's') return 'it is not hit'; return Math.round(top) + '/' + Math.round(s.offsetTop); };" +
            "return [0, 100, 300, 400, 2249, 2260, 2700].map(told).join(' ');"));
    }

    /// <summary>What sticks in a box that scrolls does so inside of its padding, on both axes and in either direction.</summary>
    /// <param name="scrolls">Where the box is scrolled to, one after the other.</param>
    /// <param name="expected">Where <c>s</c> is then.</param>
    [Theory]
    [InlineData("", "<div id=\"d\" style=\"height: 60px\"></div><div id=\"s\" style=\"position: sticky; top: 5px; height: 30px\"></div><div id=\"e\" style=\"height: 700px\"></div>",
        "d 0,40,300,60 s 0,100,300,30 e 0,130,300,700", "[0, 0], [0, 50], [0, 60], [0, 400]", "0,100 0,50 0,45 0,45")]
    [InlineData("padding: 20px", "<div id=\"d\" style=\"height: 60px\"></div><div id=\"s\" style=\"position: sticky; top: 0; height: 30px\"></div><div id=\"e\" style=\"height: 700px\"></div>",
        "d 20,60,300,60 s 20,120,300,30 e 20,150,300,700", "[0, 0], [0, 50], [0, 60], [0, 400]", "20,120 20,70 20,60 20,60")]
    [InlineData("", "<div id=\"e\" style=\"width: 900px\"><div id=\"d\" style=\"width: 500px; height: 60px\"><div id=\"s\" style=\"position: sticky; left: 10px; width: 80px; height: 30px\"></div></div></div>",
        "e 0,40,900,60 d 0,40,500,60 s 10,40,80,30", "[0, 0], [100, 0], [410, 0], [420, 0], [600, 0]", "10,40 10,40 10,40 0,40 -180,40")]
    [InlineData("", "<div id=\"d\" style=\"height: 500px\"></div><div id=\"s\" style=\"position: sticky; bottom: 0; height: 40px\"></div><div id=\"e\" style=\"height: 300px\"></div>",
        "d 0,40,300,500 s 0,200,300,40 e 0,580,300,300", "[0, 0], [0, 300], [0, 340], [0, 400], [0, 640]", "0,200 0,200 0,200 0,140 0,-100")]
    [InlineData("", "<div id=\"k\" style=\"line-height: 490px\"><div id=\"d\" style=\"height: 10px\"></div>x<div id=\"s\" style=\"position: sticky; bottom: 0; height: 40px\"></div></div><div id=\"e\" style=\"height: 300px\"></div>",
        "k 0,40,300,540 d 0,40,300,10 s 0,200,300,40 e 0,580,300,300", "[0, 0], [0, 300], [0, 340], [0, 400]", "0,200 0,200 0,200 0,140")]
    [InlineData("display: flex; flex-direction: column; gap: 10px", "<div id=\"d\" style=\"flex: none; height: 500px\"></div><div id=\"s\" style=\"position: sticky; bottom: 0; flex: none; height: 40px; margin-top: 5px\"></div><div id=\"e\" style=\"flex: none; height: 300px\"></div>",
        "d 0,40,300,500 s 0,200,300,40 e 0,605,300,300", "[0, 0], [0, 355], [0, 400]", "0,200 0,200 0,155")]
    [InlineData("display: flex; align-items: flex-start", "<div id=\"s\" style=\"position: sticky; top: 0; flex: none; width: 80px; height: 350px\"></div><div id=\"d\" style=\"width: 50px; height: 900px\"></div>",
        "s 0,40,80,350 d 80,40,50,900", "[0, 0], [0, 300], [0, 700]", "0,40 0,40 0,-110")]
    [InlineData("direction: rtl", "<div id=\"e\" style=\"width: 900px\"><div id=\"d\" style=\"width: 500px; height: 60px\"><div id=\"s\" style=\"position: sticky; right: 10px; width: 80px; height: 30px\"></div></div></div>",
        "e 0,40,900,60 d 400,40,500,60 s 400,40,80,30", "[0, 0], [-100, 0], [-410, 0], [-420, 0], [-600, 0]", "210,40 210,40 210,40 220,40 400,40")]
    [InlineData("zoom: 2", "<div id=\"d\" style=\"height: 60px\"></div><div id=\"s\" style=\"position: sticky; top: 5px; height: 30px\"></div><div id=\"e\" style=\"height: 700px\"></div>",
        "d 0,40,600,120 s 0,160,600,60 e 0,220,600,1400", "[0, 0], [0, 50], [0, 60], [0, 400]", "0,160 0,60 0,50 0,50")]
    [InlineData("transform: scale(0.5); transform-origin: 0 0", "<div id=\"d\" style=\"height: 60px\"></div><div id=\"s\" style=\"position: sticky; top: 5px; height: 30px\"></div><div id=\"e\" style=\"height: 700px\"></div>",
        "d 0,40,300,60 s 0,100,300,30 e 0,130,300,700", "[0, 0], [0, 50], [0, 60], [0, 400]", "0,70 0,45 0,43 0,43")]
    public void WhatSticksInABox(string style, string inside, string boxes, string scrolls, string expected)
    {
        var padding = style.Contains("padding", StringComparison.Ordinal);
        var (width, height) = padding ? (340, 240) : style.Contains("zoom", StringComparison.Ordinal) ? (600, 400) : (300, 200);
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 40px\"></div><div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto; {style}\">{inside}</div>",
            $"root 0,0,1024,{40 + height} body 0,0,1024,{40 + height} p 0,0,1024,40 b 0,40,{width},{height} {(padding ? "b:inside 20,60,300,200" : "")} {boxes}",
            $"return [{scrolls}].map(to => {{ $('b').scrollTo(to[0], to[1]); return rect($('s')).split(',').slice(0, 2).join(','); }}).join(' ');"));
    }

    /// <summary>
    /// The headers of a table stick inside of it, whether its cells do, or the rows and groups that they are in: the
    /// layout has no boxes for these.
    /// </summary>
    [Fact]
    public void TheHeadersOfATable()
    {
        static string Table(string head, string first, string rest) =>
            "<div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto\"><table id=\"t\" style=\"width: 600px; border-spacing: 0\"><thead id=\"h\" " + head + "><tr id=\"r\">" +
            string.Concat(Enumerable.Range(0, 20).Select(row => (row == 0 ? "" : row == 1 ? "</tr></thead><tbody><tr>" : "</tr><tr>") +
                $"<td id=\"a{row}\" style=\"padding: 0; width: 200px; height: 30px; {(row == 0 ? first : rest)}\"></td><td id=\"c{row}\" style=\"padding: 0; width: 400px; {(row == 0 ? first.Replace("left: 0", "", StringComparison.Ordinal) : "")}\"></td>")) +
            "</tr></tbody></table></div><div id=\"q\" style=\"height: 3000px\"></div>";

        var boxes = "root 0,0,1024,3200 body 0,0,1024,3200 b 0,0,300,200 t 0,0,600,600 h 0,0,0,0 r 0,0,0,0 q 0,200,1024,3000 " +
            string.Join(" ", Enumerable.Range(0, 20).Select(static row => $"a{row} 0,{row * 30},200,30 c{row} 200,{row * 30},400,30"));

        Assert.Equal("0,0,200,30 200,0,400,30 0,150,200,30 200,150,400,30 a0 c5 | 0,-20,200,30 50,-20,400,30 0,30,200,30 50,30,400,30 a0 c9", LaidOutPage.Run(
            Table("", "position: sticky; top: 0; left: 0; z-index: 1", "position: sticky; left: 0"), boxes,
            "return each(() => ['a0', 'c0', 'a5', 'c5'].map(id => rect($(id))).join(' ') + ' ' + hit(10, 5) + ' ' + hit(210, 155), () => {}, () => { $('b').scrollTo(150, 100); scrollTo(0, 20); });"));

        foreach (var (head, first) in new[] { ("style=\"position: sticky; top: 0\"", ""), ("", "position: sticky; top: 0") })
        {
            Assert.Equal("0,0,600,30 0,0,600,30 0,0,200,30 a0 | 0,0,600,30 0,0,600,30 0,0,200,30 a0", LaidOutPage.Run(
                Table(head, first, ""), boxes,
                (first.Length > 0 ? "var around = e => rect(e).replace(/^0,-100/, '0,0');" : "var around = rect;") +
                "return each(() => around($('h')) + ' ' + around($('r')) + ' ' + rect($('a0')) + ' ' + hit(10, 5), () => {}, () => $('b').scrollTo(0, 100));"));
        }
    }

    /// <summary>What sticks in something that sticks is taken along by it, and sticks in its own box, however deep that is.</summary>
    [Fact]
    public void WhatSticksInWhatSticks()
    {
        Assert.Equal("0,10 0,10 0,70 | 0,10 0,10 0,70 | 0,10 0,10 0,10 | 0,10 0,10 0,10", LaidOutPage.Run(
            "<div id=\"k\" style=\"height: 3000px\"><div id=\"s\" style=\"position: sticky; top: 10px; height: 300px\"><div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto\"><div id=\"d\" style=\"height: 60px\"></div>" +
            "<div id=\"i\" style=\"position: sticky; top: 0; height: 30px\"></div><div id=\"e\" style=\"height: 700px\"></div></div></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,6000 body 0,0,1024,6000 k 0,0,1024,3000 s 0,10,1024,300 b 0,10,300,200 d 0,10,300,60 i 0,70,300,30 e 0,100,300,700 q 0,3000,1024,3000",
            "return each(() => ['s', 'b', 'i'].map(id => rect($(id)).split(',').slice(0, 2).join(',')).join(' '), () => {}, () => scrollTo(0, 500), () => $('b').scrollTop = 100, () => { scrollTo(0, 500); $('b').scrollTop = 100; });"));

        var ids = Enumerable.Range(0, 40).ToList();
        Assert.Equal("0,39 0,39 0,39", LaidOutPage.Run(
            "<div id=\"k\" style=\"height: 3000px\">" + string.Concat(ids.Select(static i => $"<div id=\"s{i}\" style=\"position: sticky; top: {i}px; height: {100 - i}px\">")) + "x" + string.Concat(ids.Select(static _ => "</div>")) + "</div><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,6000 body 0,0,1024,6000 k 0,0,1024,3000 q 0,3000,1024,3000 " + string.Join(" ", ids.Select(static i => $"s{i} 0,{i},1024,{100 - i}")),
            "return [0, 500, 1000].map(y => { scrollTo(0, y); return rect($('s39')).split(',').slice(0, 2).join(','); }).join(' ');"));
    }

    private const string Ways =
        "var c = $('c'), ways = { focus: () => c.focus(), start: () => c.scrollIntoView(), nearest: () => c.scrollIntoView({ block: 'nearest' }), center: () => c.scrollIntoView({ block: 'center' }), end: () => c.scrollIntoView(false) };";

    /// <summary>What sticks is scrolled to where it is now, not to where the flow has it: a focus in the header at the top of the window leaves the page where it is.</summary>
    [Theory]
    [InlineData("top: 0", 300, "0, 100, 700, 2280, 2600", "focus 0 100 700 1876 1876 | start 300 300 700 2250 2250 | nearest 0 100 700 2250 2250 | center 0 0 326 1876 1876 | end 0 0 0 1502 1502")]
    [InlineData("bottom: 0", 718, "0, 700, 2000", "focus 0 700 2000 | start 718 1418 2300 | nearest 0 700 2000 | center 344 1044 1926 | end 0 670 1552")]
    public void AScrollToWhatSticks(string style, int laidOutAt, string from, string expected)
    {
        // The one at the bottom follows 2,000 pixels of its block.
        var (before, after) = style.StartsWith("top", StringComparison.Ordinal) ? (0, 2000) : (2000, 1000);
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"p\" style=\"height: 300px\"></div><div id=\"k\" style=\"height: {before + after}px\"><div id=\"d\" style=\"height: {before}px\"></div><div id=\"s\" style=\"position: sticky; {style}; height: 50px\"><button id=\"c\">x</button></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            $"root 0,0,1024,{3300 + before + after} body 0,0,1024,{3300 + before + after} p 0,0,1024,300 k 0,300,1024,{before + after} d 0,300,1024,{before} s 0,{laidOutAt},1024,50 c 0,{laidOutAt},100,20 q 0,{300 + before + after},1024,3000",
            Ways + $"return Object.keys(ways).map(way => way + ' ' + [{from}].map(y => {{ document.activeElement.blur(); scrollTo(0, y); ways[way](); return Math.round(scrollY); }}).join(' ')).join(' | ');"));
    }

    /// <summary>The same with a box that scrolls: one that has something sticky in it, and one in a header that sticks.</summary>
    [Fact]
    public void AScrollToWhatSticksInABox()
    {
        const string ask = Ways + "return Object.keys(ways).map(way => { document.activeElement.blur(); scrollTo(0, FROM); $('b').scrollTop = 500; if (way == 'focus' || FROM) $('b').scrollTop = AT; ways[way](); return way + ' ' + at($('b')) + ' ' + page(); }).join(' | ');";
        Assert.Equal("focus 0,500 0,0 | start 0,500 0,100 | nearest 0,500 0,0 | center 0,410 0,0 | end 0,320 0,0", LaidOutPage.Run(
            "<div id=\"p\" style=\"height: 100px\"></div><div id=\"b\" style=\"width: 300px; height: 200px; overflow: auto\"><div id=\"d\" style=\"height: 100px\"></div><div id=\"s\" style=\"position: sticky; top: 0; height: 30px\"><button id=\"c\">x</button></div><div id=\"e\" style=\"height: 1000px\"></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,3300 body 0,0,1024,3300 p 0,0,1024,100 b 0,100,300,200 d 0,100,300,100 s 0,200,300,30 c 0,200,100,20 e 0,230,300,1000 q 0,300,1024,3000",
            ask.Replace("FROM", "0", StringComparison.Ordinal).Replace("AT", "500", StringComparison.Ordinal)));
        Assert.Equal("focus 0,170 0,700 | start 0,200 0,700 | nearest 0,140 0,700 | center 0,170 0,356 | end 0,140 0,12", LaidOutPage.Run(
            "<div id=\"p\" style=\"height: 300px\"></div><div id=\"k\" style=\"height: 2000px\"><div id=\"s\" style=\"position: sticky; top: 0; height: 100px\"><div id=\"b\" style=\"width: 300px; height: 80px; overflow: auto\"><div id=\"d\" style=\"height: 200px\"></div><button id=\"c\">x</button><div id=\"e\" style=\"height: 500px\"></div></div></div></div><div id=\"q\" style=\"height: 3000px\"></div>",
            "root 0,0,1024,5300 body 0,0,1024,5300 p 0,0,1024,300 k 0,300,1024,2000 s 0,300,1024,100 b 0,300,300,80 d 0,300,300,200 c 0,500,100,20 e 0,520,300,500 q 0,2300,1024,3000",
            ask.Replace("FROM", "700", StringComparison.Ordinal).Replace("AT", "0", StringComparison.Ordinal)));
    }

    // Notes a click: what it is on, where in the window, how far into that, by the event and by its rectangle, and what a script finds there.
    private const string Hear =
        "function hearIn(d) { d.addEventListener('click', function (e) { var r = e.target.getBoundingClientRect(), found = d.elementFromPoint(e.clientX, e.clientY);" +
        " (parent.note || note)([e.target.id, e.clientX + ',' + e.clientY, e.offsetX + ',' + e.offsetY, (e.clientX - r.left) + ',' + (e.clientY - r.top), found === e.target ? 'found' : 'not found'].join(' ')); }); } hearIn(document);";

    /// <summary>
    /// On a page that is scrolled a press reaches what is drawn there: what moves with the page, and what is fixed in the
    /// window, with all that is in it. What the event says of where it is, the rectangle of its target and
    /// <c>elementFromPoint()</c> agree.
    /// </summary>
    /// <remarks>
    /// <b>Nothing fixed could be pressed once the page was scrolled</b>, neither a header nor a dialog: the press went to
    /// what the page had behind it.
    /// </remarks>
    [Fact]
    public void APressOnAScrolledPage()
    {
        using var page = new ComponentPage(
            "<button id=\"c\">x</button><div id=\"q\"></div><div id=\"h\" style=\"position: fixed\"><button id=\"i\">y</button><input id=\"n\"></div>" +
            "<dialog id=\"g\" style=\"position: fixed\"><button id=\"o\" style=\"left: 10px; top: 10px\">z</button></dialog>",
            "c 10,600,100,20 q 0,800,1000,400 h 0,0,1024,60 i 20,10,100,20 n 200,10,100,20 g 100,100,300,200 o 110,110,100,20",
            Hear, size: "5000,5000");
        page.Do("scrollTo(30, 400)");

        // The user presses what is in the window. A host adds where the page is scrolled to.
        Assert.Equal("c 15,205 35,5 35,5 found", page.Click(45, 605).Notes());
        Assert.Equal("i 25,15 5,5 5,5 found", page.Click(55, 415).Notes());
        Assert.Equal("h 500,30 500,30 500,30 found", page.Click(530, 430).Notes());
        Assert.Equal("n 205,15 5,5 5,5 found, n", page.Click(235, 415).Notes() + ", " + page.Ask("focused()"));

        page.Do("$('g').showModal()");
        Assert.Equal("o 115,115 5,5 5,5 found", page.Click(145, 515).Notes());
        Assert.Equal("g 350,250 250,150 250,150 found", page.Click(380, 650).Notes());
    }
}
