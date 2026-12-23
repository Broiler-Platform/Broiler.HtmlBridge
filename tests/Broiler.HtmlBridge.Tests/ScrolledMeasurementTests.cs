using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Where a script is told that things are once something has scrolled: the cases in which it was told that everything is
/// where it was before, and those in which it matters in which pixels a scroll counts.
/// </summary>
/// <remarks>
/// <para>
/// A page is in the pixels of its window wherever it is scrolled to, also with a <c>zoom</c> on its root; a box that
/// scrolls is in its own; and the document of a frame is in its own as well, which a <c>zoom</c> on the frame or around it
/// makes bigger. What scrolls at all is <see cref="ScrollRuleTests"/>'s, and what a scroll moves
/// <see cref="ScrolledBoxTests"/>' and <see cref="ScrolledPageTests"/>'.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same page in a window of 1024 by 768 pixels. The boxes declared are
/// where the layout engine has things with nothing scrolled, in its own pixels, into which every <c>zoom</c> is
/// multiplied.
/// </para>
/// </remarks>
public class ScrolledMeasurementTests
{
    // Where an element is, what is at a point, and a range over what is in an element: of the page, or of the document d.
    private const string Measuring =
        "function box(r) { return [r.left, r.top, r.width, r.height].map(function (n) { return Math.round(n) + 0; }).join(); }" +
        "function rect(id, d) { return box((d || document).getElementById(id).getBoundingClientRect()); }" +
        "function nameOf(e) { return e ? e.id : 'nothing'; }" +
        "function hit(x, y, d) { return nameOf((d || document).elementFromPoint(x, y)); }" +
        "function hits(x, y) { return [].map.call(document.elementsFromPoint(x, y), nameOf).join('>'); }" +
        "function over(id) { var r = document.createRange(); r.selectNodeContents($(id)); return r; }";

    private const string Content = "<div id=\"above\" style=\"height: 500px\"></div><button id=\"b\">x</button><div id=\"below\" style=\"height: 2000px\"></div>";

    private static string Run(string body, string boxes, string script, string css = "") =>
        LaidOutPage.Run(body, boxes, Measuring + script, css);

    // ── What it began with ───────────────────────────────────────────────────

    /// <summary>A button 500 pixels down a page that is scrolled by 400 is 100 pixels down the window.</summary>
    [Fact]
    public void AButtonOnAScrolledPage()
    {
        const string measured = "[rect('b'), box($('b').getClientRects()[0]), hit(50, 110), hits(50, 110), hit(50, 510)].join(' ')";
        Assert.Equal("0,500,100,20 0,500,100,20 above above>body>root b | 0,100,100,20 0,100,100,20 b b>body>root below", Run(Content,
            "root 0,0,1024,2520 body 0,0,1024,2520 above 0,0,1024,500 b 0,500,100,20 below 0,520,1024,2000",
            $"var before = {measured}; scrollTo(0, 400); return before + ' | ' + {measured};"));
    }

    /// <summary>It is there as well when it is a box that has scrolled, and what the box cuts off is nowhere.</summary>
    [Fact]
    public void AButtonInAScrolledBox() =>
        Assert.Equal("0,100,100,20 0,100,100,20 b b>box>body>root root 400", Run($"<div id=\"box\" style=\"width: 300px; height: 200px; overflow: auto\">{Content}</div>",
            "root 0,0,1024,200 body 0,0,1024,200 box 0,0,300,200 above 0,0,300,500 b 0,500,100,20 below 0,520,300,2000",
            "$('box').scrollTop = 400; return [rect('b'), box($('b').getClientRects()[0]), hit(50, 110), hits(50, 110), hit(50, 510), $('box').scrollTop].join(' ');"));

    /// <summary>A range is where what it is over is.</summary>
    [Fact]
    public void ARangeOnAScrolledPage() =>
        Assert.Equal("500 | 100 100", Run("<div id=\"above\" style=\"height: 500px\"></div><p id=\"p\" style=\"font: 16px/20px monospace\">some text</p><div id=\"below\" style=\"height: 2000px\"></div>",
            "root 0,0,1024,2520 body 0,0,1024,2520 above 0,0,1024,500 p 0,500,1024,20 below 0,520,1024,2000",
            "function top(r) { return Math.round(r.top); } var before = top(over('p').getBoundingClientRect()); scrollTo(0, 400);" +
            "return before + ' | ' + top(over('p').getBoundingClientRect()) + ' ' + top(over('p').getClientRects()[0]);"));

    /// <summary>A page that is zoomed is scrolled by the pixels of the window, and measured in them.</summary>
    [Fact]
    public void AZoomedPageThatIsScrolled() =>
        Assert.Equal("1800,4000,200,40 | 1800,3000,200,40 1000 | 1800,100,200,40 3900 | 1800,-3232,200,40 7232",
            Run("<div id=\"a\" style=\"position: absolute; left: 900px; top: 2000px\"><button id=\"b\">x</button></div><div id=\"below\" style=\"height: 4000px\"></div>",
                "root 0,0,1024,8000 body 0,0,1024,8000 a 1800,4000,200,40 b 1800,4000,200,40 below 0,0,1024,8000",
                "return [0, 1000, 3900, 99999].map(function (y) { scrollTo(0, y); return rect('b') + (y ? ' ' + scrollY : ''); }).join(' | ');",
                css: "html { zoom: 2 }"));

    // ── In which pixels ──────────────────────────────────────────────────────

    /// <summary>What is on a page that is zoomed is found where it is seen, what is fixed there and what sticks as well.</summary>
    [Fact]
    public void WhatIsFixedAndWhatSticksOnAZoomedPage() =>
        Assert.Equal("0,20,400,60 600,60,200,40 0,-700,2048,400 k x below", Run(
            "<div id=\"above\" style=\"width: 1024px; height: 200px\"></div><div id=\"k\" style=\"position: sticky; top: 10px; width: 200px; height: 30px\"></div>" +
            "<div id=\"x\" style=\"position: fixed; left: 300px; top: 30px; width: 100px; height: 20px\"></div><div id=\"below\" style=\"height: 2000px\"></div>",
            "root 0,0,1024,4460 body 0,0,1024,4460 above 0,0,2048,400 k 0,400,400,60 x 600,60,200,40 below 0,460,1024,4000",
            "scrollTo(0, 700); return [rect('k'), rect('x'), rect('above'), hit(30, 30), hit(620, 70), hit(30, 90)].join(' ');",
            css: "html { zoom: 2 }"));

    /// <summary>A box that is zoomed scrolls by its own pixels, each of which is two of the window's, and so is what is in it.</summary>
    [Fact]
    public void AZoomedBoxThatIsScrolled() =>
        Assert.Equal("0,0,300,200 0,100,200,40 b below 450", Run($"<div id=\"box\" style=\"zoom: 2; width: 150px; height: 100px; overflow: auto\">{Content}</div>",
            "root 0,0,1024,200 body 0,0,1024,200 box 0,0,300,200 above 0,0,300,1000 b 0,1000,200,40 below 0,1040,300,4000",
            "$('box').scrollTop = 450; return [rect('box'), rect('b'), hit(50, 110), hit(50, 150), $('box').scrollTop].join(' ');"));

    /// <summary>
    /// The document of a frame has its own pixels, however big a <c>zoom</c> on the frame or around it makes them. A script
    /// there was told those of the page's layout, and found nothing at the place of anything.
    /// </summary>
    [Theory]
    [InlineData("#z { zoom: 2 }", 0, "0,0,620,420")]
    [InlineData("html { zoom: 2 }", 40, "0,-40,620,420")]
    public void AFrameThatIsZoomed(string css, int scrolled, string frame) =>
        Assert.Equal($"0,500,100,20 | 0,50,100,20 f-b f-below 450 0,-450,300,2520 {frame}", Run(
            $"<div id=\"z\"><iframe id=\"f\" style=\"display: block; border: 5px solid; width: 300px; height: 200px\" srcdoc=\"{InFrame}\"></iframe></div><div id=\"below\" style=\"height: 2000px\"></div>",
            "root 0,0,1024,4420 body 0,0,1024,4420 z 0,0,1024,420 f 0,0,620,420 f:inside 10,10,600,400 below 0,420,1024,4000 " +
            "f-root 10,10,600,5040 f-body 10,10,600,5040 f-above 10,10,600,1000 f-b 10,1010,200,40 f-below 10,1050,600,4000",
            "var w = $('f').contentWindow, d = $('f').contentDocument, before = rect('f-b', d); w.scrollTo(0, 450);" +
            $"scrollTo(0, {scrolled}); return before + ' | ' + [rect('f-b', d), hit(50, 60, d), hit(50, 80, d), w.scrollY, rect('f-root', d), rect('f')].join(' ');", css));

    // The document of a frame, whose boxes are the page's with an f- before their names.
    private const string InFrame = "<!DOCTYPE html><html id='f-root'><head><style>body, button { margin: 0 } button { display: block; box-sizing: border-box; width: 100px; height: 20px; padding: 0; border: 0 }</style></head>" +
        "<body id='f-body'><div id='f-above' style='height: 500px'></div><button id='f-b'>x</button><div id='f-below' style='height: 2000px'></div></body></html>";

    /// <summary>
    /// The user's pointer is told to each document in its own pixels: over a frame that is zoomed, to the page and to the
    /// frame.
    /// </summary>
    [Fact]
    public void APressInAZoomedFrame() =>
        Assert.Equal("f-b,30,60,30,510,30,10 f-below,30,100,30,550,30,30", Pressed(
            $"<div id=\"z\" style=\"zoom: 2\"><iframe id=\"f\" style=\"display: block; border: 5px solid; width: 300px; height: 200px\" srcdoc=\"{InFrame}\"></iframe></div><div id=\"below\" style=\"height: 2000px\"></div>",
            "root 0,0,1024,2420 body 0,0,1024,2420 z 0,0,1024,420 f 0,0,620,420 f:inside 10,10,600,400 below 0,420,1024,2000 " +
            "f-root 10,10,600,5040 f-body 10,10,600,5040 f-above 10,10,600,1000 f-b 10,1010,200,40 f-below 10,1050,600,4000",
            TellPresses + "tellPresses($('f').contentDocument); $('f').contentWindow.scrollTo(0, 450);", (70, 130), (70, 210)));

    /// <summary>
    /// The host is told where the field with the focus is on the page as that is laid out, to put its editor there: in a
    /// frame that is zoomed, where the frame has moved it, and as big as it is seen.
    /// </summary>
    [Fact]
    public void TheFocusedFieldInAZoomedFrame()
    {
        FocusedTextField? focused = null;
        LaidOutPage.Run("<iframe id=\"f\" style=\"zoom: 2; display: block; border: 5px solid; width: 300px; height: 200px\" srcdoc=\"<!DOCTYPE html><html id='f-root'><body id='f-body' style='margin: 0; height: 2000px'>" +
            "<input id='f-i' style='position: absolute; left: 20px; top: 500px; width: 100px; height: 20px; box-sizing: border-box'></body></html>\"></iframe>",
            "root 0,0,1024,420 body 0,0,1024,420 f 0,0,620,420 f:inside 10,10,600,400 f-root 10,10,600,4000 f-body 10,10,600,4000 f-i 50,1010,200,40",
            "$('f').contentWindow.scrollTo(0, 450); $('f').contentDocument.getElementById('f-i').focus({ preventScroll: true }); return '';",
            during: session => focused = session.FocusedTextField);

        Assert.Equal((50d, 110d, 200d, 40d), focused is { } field ? (field.X, field.Y, field.Width, field.Height) : default);
    }

    /// <summary>The user presses what they see on a page that is zoomed and scrolled.</summary>
    [Fact]
    public void APressOnAZoomedPage() =>
        Assert.Equal("b,50,120,50,1020,50,20 below,50,150,50,1050,50,10", Pressed(Content,
            "root 0,0,1024,5040 body 0,0,1024,5040 above 0,0,1024,1000 b 0,1000,200,40 below 0,1040,1024,4000",
            TellPresses + "tellPresses(document); scrollTo(0, 900);", css: "html { zoom: 2 }", (50, 120), (50, 150)));

    // Notes each press that the document d is told of. In a listener there, document is that one.
    private const string TellPresses = "function tellPresses(d) { var out = $('out'); d.addEventListener('mousedown', function (e) {" +
        " out.textContent += [e.target.id, e.clientX, e.clientY, e.pageX, e.pageY, e.offsetX, e.offsetY].join() + ' '; }); }";

    // What a page notes of the user's presses at points of its window.
    private static string Pressed(string body, string boxes, string script, params (double X, double Y)[] points) => Pressed(body, boxes, script, "", points);

    private static string Pressed(string body, string boxes, string script, string css, params (double X, double Y)[] points) =>
        LaidOutPage.Run(body, boxes, script + " return '';", css, during: session =>
        {
            foreach (var (x, y) in points)
            {
                var (scrollX, scrollY) = session.ViewportScroll;
                var press = new PointerInput(PointerInputKind.Down, x + scrollX, y + scrollY) { ScrollX = scrollX, ScrollY = scrollY, Buttons = 1 };
                session.DispatchPointer(press);
                session.DispatchPointer(press with { Kind = PointerInputKind.Up, Buttons = 0 });
            }
        }).Trim();

    // ── What scrolls by other rules than the page's own overflow ─────────────

    /// <summary>
    /// A modal dialog that does not fit in the window scrolls what is in it by the user agent's sheet, and stays where it
    /// is when the page scrolls.
    /// </summary>
    [Fact]
    public void AModalDialogThatIsScrolledItself() =>
        Assert.Equal("362,284,300,200 362,334,100,20 b | 362,284,300,200 362,334,100,20 b 0,-100,1024,2000", Run(
            $"<dialog id=\"d\" style=\"box-sizing: border-box; margin: auto; padding: 0; border: 0; width: 300px; height: 200px\">{Content}</dialog><div id=\"page\" style=\"height: 2000px\"></div>",
            "root 0,0,1024,2000 body 0,0,1024,2000 page 0,0,1024,2000 d 362,284,300,200 above 362,284,300,500 b 362,784,100,20 below 362,804,300,2000",
            "$('d').showModal(); $('d').scrollTop = 450; var before = [rect('d'), rect('b'), hit(370, 340)].join(' ');" +
            "scrollTo(0, 100); return before + ' | ' + [rect('d'), rect('b'), hit(370, 340), rect('page')].join(' ');"));

    /// <summary>
    /// A box that hides what is too wide scrolls down as well, and so does a body whose <c>overflow</c> is not the window's.
    /// Neither did, and what is in them does not stay where it was now that they do.
    /// </summary>
    [Theory]
    [InlineData("box", "#box { width: 300px; height: 200px; overflow-x: hidden }", 300, 200, "b>box>body>root")]
    [InlineData("body", "html { overflow: hidden; height: 100% } body { height: 100%; overflow: auto }", 1024, 768, "b>box>body>root")]
    public void WhatScrollsByItsOwnOverflow(string scroller, string css, int width, int height, string expected)
    {
        // The box is as high as what is in it when it is the body that scrolls.
        var box = scroller == "box" ? $"{width},{height}" : $"{width},2520";
        Assert.Equal($"0,50,100,20 {expected} 450 0", Run($"<div id=\"box\">{Content}</div>",
            $"root 0,0,1024,{height} body 0,0,1024,{height} box 0,0,{box} above 0,0,{width},500 b 0,500,100,20 below 0,520,{width},2000",
            $"$('{scroller}').scrollTop = 450; return [rect('b'), hits(50, 60), $('{scroller}').scrollTop, scrollY].join(' ');", css));
    }

    // ── How long it takes ────────────────────────────────────────────────────

    /// <summary>
    /// Many that stick in one another, each a pixel further down than the one around it. Every one more took twice as long
    /// as those before it, so that forty never came to an end.
    /// </summary>
    [Fact]
    public async Task ManyThatStickInOneAnother()
    {
        var all = Enumerable.Range(0, 40).ToList();
        var body = "<div id=\"above\" style=\"height: 100px\"></div><div id=\"k\" style=\"height: 3000px\">" +
            string.Concat(all.Select(static i => $"<div id=\"s{i}\" style=\"position: sticky; top: {i}px; height: {400 - i}px\">")) + string.Concat(all.Select(static _ => "</div>")) + "</div>";
        var boxes = "root 0,0,1024,3100 body 0,0,1024,3100 above 0,0,1024,100 k 0,100,1024,3000 " + string.Join(" ", all.Select(static i => $"s{i} 0,100,1024,{400 - i}"));

        var answer = Task.Run(() => Run(body, boxes, "scrollTo(0, 500); return [rect('s0'), rect('s39'), hit(50, 10), hit(50, 50), $('s39').offsetTop].join(' ');"));

        Assert.Equal("0,0,1024,400 0,39,1024,361 s10 s39 1", await answer.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
    }
}
