using Broiler.HtmlBridge.Dom;
using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The wheel scrolls the box or the frame that it is turned over, and the page once that goes no further, unless a script
/// cancels it.
/// </summary>
/// <remarks>
/// <para>
/// <b>It scrolled the page alone</b>, whatever it was turned over: a host had no way to do anything else.
/// </para>
/// <para>
/// Every answer is Chromium's, measured with Playwright's <c>page.mouse.wheel</c> over the same pages, in a window of 1024
/// by 768 pixels, but where a test says otherwise. A page is 5,000 pixels wide and high.
/// </para>
/// </remarks>
public class WheelScrollTests
{
    private static ComponentPage Page(string body, string boxes, string script = "", string head = "") =>
        new(body, boxes, script, head, size: "5000,5000");

    // A box b of 300 by 200 pixels with c in it.
    private static ComponentPage Box(string style = "", string content = "c 20,100,900,900", string script = "", string attributes = "") =>
        Page($"<div id=\"b\" style=\"overflow: auto; {style}\" {attributes}><div id=\"c\"></div></div>", $"b 20,100,300,200 {content}", script);

    // Where things are scrolled to after each turn over a point.
    private static string Turns(ComponentPage page, string where, double x, double y, params (double X, double Y)[] turns) =>
        string.Join(" | ", turns.Select(turn => page.Wheel(x, y, turn.X, turn.Y).Ask(where)));

    // ── What is scrolled ─────────────────────────────────────────────────────

    /// <summary>
    /// A turn is for the innermost box that has some way to go, as far as it goes, and the next one for what is around that.
    /// </summary>
    [Fact]
    public void ABoxIsScrolledToItsEndAndThenWhatIsAroundIt()
    {
        using var page = Page("<div id=\"o\" style=\"overflow: auto\"><div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div></div><div id=\"fill\"></div></div>",
            "o 20,100,400,300 b 40,120,300,200 c 40,120,100,230 fill 20,400,1,50");

        Assert.Equal("0/30/0 | 0/30/50 | 100/30/50 | 200/30/50", Turns(page, "at('b', 'o')", 100, 200, (0, 100), (0, 100), (0, 100), (0, 100)));
    }

    /// <summary>It goes back the same way, and a box that is at its top leaves the turn to what is around it.</summary>
    [Fact]
    public void ABoxIsScrolledBackToItsTop()
    {
        using var page = Page("<div id=\"o\" style=\"overflow: auto\"><div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div></div><div id=\"fill\"></div></div>",
            "o 20,100,400,300 b 40,120,300,200 c 40,120,100,230 fill 20,400,1,50", "$('b').scrollTop = 30; $('o').scrollTop = 50;");

        Assert.Equal("0/10/50 | 0/0/50 | 0/0/30 | 0/0/0 | 0/0/0", Turns(page, "at('b', 'o')", 100, 150, (0, -20), (0, -20), (0, -20), (0, -100), (0, -20)));
    }

    /// <summary>
    /// On an axis that is <c>hidden</c> a box is not the user's to scroll. A turn that goes both ways scrolls it on the axis
    /// that it has.
    /// </summary>
    [Theory]
    [InlineData("overflow: scroll", 0, 60, "0/60")]
    [InlineData("overflow: hidden", 0, 60, "60/0")]
    [InlineData("overflow: clip", 0, 60, "60/0")]
    [InlineData("overflow: visible", 0, 60, "60/0")]
    [InlineData("overflow-y: hidden", 0, 60, "60/0")]
    [InlineData("overflow-y: hidden", 60, 0, "0/0,60")]
    [InlineData("overflow-y: hidden", 60, 60, "0/0,60")]
    [InlineData("overflow-x: hidden", 60, 60, "0/60")]
    [InlineData("overflow-x: hidden", 60, 0, "0,60/0")]
    [InlineData("overflow: auto", 60, 60, "0/60,60")]
    public void AnAxisThatIsHiddenIsNotTheUsers(string style, double x, double y, string expected)
    {
        using var page = Box(style);

        Assert.Equal(expected, Turns(page, "at('b')", 100, 200, (x, y)));
    }

    /// <summary>
    /// A box with an <c>overscroll-behavior</c> keeps what goes no further in it, on the axes that this is for; also when it
    /// has nothing to scroll or is <c>hidden</c>, but not when it does not scroll at all.
    /// </summary>
    [Theory]
    [InlineData("overscroll-behavior: contain", "c 20,100,900,200", 0, 60, "0/0")]
    [InlineData("overscroll-behavior: none", "c 20,100,900,200", 0, 60, "0/0")]
    [InlineData("overscroll-behavior-y: contain", "c 20,100,900,200", 0, 60, "0/0")]
    [InlineData("overscroll-behavior-x: contain", "c 20,100,900,200", 0, 60, "60/0")]
    [InlineData("overscroll-behavior: auto contain", "c 20,100,900,200", 0, 60, "0/0")]
    [InlineData("overscroll-behavior: contain auto", "c 20,100,900,200", 0, 60, "60/0")]
    [InlineData("overscroll-behavior: contain", "c 20,100,900,200", 60, 60, "0/0,60")]
    [InlineData("overscroll-behavior: contain", "c 20,100,100,100", 0, 60, "0/0")]
    [InlineData("overscroll-behavior: contain; overflow: hidden", "c 20,100,900,900", 0, 60, "0/0")]
    [InlineData("overscroll-behavior: contain; overflow: visible", "c 20,100,900,900", 0, 60, "60/0")]
    public void ABoxCanKeepTheTurnToItself(string style, string content, double x, double y, string expected)
    {
        using var page = Box(style, content);

        Assert.Equal(expected, Turns(page, "at('b')", 100, 200, (x, y)));
    }

    /// <summary>What is laid out in something around a box is not over the box, though it is in it.</summary>
    [Theory]
    [InlineData("position: static", "position: absolute", "60/0")]
    [InlineData("position: relative", "position: absolute", "0/60")]
    [InlineData("position: static", "position: fixed", "60/0")]
    [InlineData("transform: translateX(0)", "position: fixed", "0/60")]
    [InlineData("position: relative", "position: static", "0/60")]
    public void ItGoesByWhatThingsAreLaidOutIn(string box, string button, string expected)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: auto; {box}\"><button id=\"c\" style=\"{button}\">x</button><div id=\"fill\" style=\"position: static\"></div></div>",
            "b 0,0,300,200 c 0,0,100,40 fill 0,0,1,2000");

        Assert.Equal(expected, Turns(page, "at('b')", 50, 20, (0, 60)));
    }

    /// <summary>What is fixed in the window is over the page, and a box that is scrolls first.</summary>
    [Fact]
    public void ABoxThatIsFixedIsOverThePage()
    {
        using var page = Box("position: fixed", "c 20,100,100,230");

        Assert.Equal("0/30 | 60/30", Turns(page, "at('b')", 100, 200, (0, 60), (0, 60)));
    }

    /// <summary>So is a modal dialog, whatever box it is in, and what is beside it is inert.</summary>
    [Fact]
    public void AModalDialogIsOverThePage()
    {
        using var page = Page("<div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div><dialog id=\"d\" style=\"position: fixed; overflow: auto\"><div id=\"e\"></div></dialog></div>",
            "b 20,100,300,200 c 20,100,1,900 d 50,150,200,100 e 50,150,1,130", "$('d').showModal();");

        Assert.Equal("0/0/30 | 60/0/30", Turns(page, "at('b', 'd')", 60, 160, (0, 60), (0, 60)));
        Assert.Equal("120/0/30", Turns(page, "at('b', 'd')", 30, 110, (0, 60)));
    }

    /// <summary>A box in a component is one like any other, and the page is told of the component alone.</summary>
    [Fact]
    public void ABoxOfAComponentIsScrolled()
    {
        using var page = Page($"<div id=\"h\">{Tree("<div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div></div>")}</div>",
            "h 20,100,300,200 b 20,100,300,200 c 20,100,300,230", "listen('wheel', 'b h window');");

        Assert.Equal("wheel b:c, wheel h:h, wheel window:h, 0/30", page.Wheel(100, 150, 0, 60).Ask("at('b')"));
        Assert.Equal("wheel b:c, wheel h:h, wheel window:h, 60/30", page.Wheel(100, 150, 0, 60).Ask("at('b')"));
    }

    /// <summary>What runs from right to left is scrolled to the left, by less than nothing.</summary>
    [Fact]
    public void ABoxThatRunsFromRightToLeft()
    {
        using var page = Box("direction: rtl", "c -680,100,1000,50");

        Assert.Equal("0/0,-60 | 0/0,-700 | 0/0,-640", Turns(page, "at('b')", 100, 200, (-60, 0), (-900, 0), (60, 0)));
        Assert.Equal("0,60/0", Turns(Box("direction: rtl", "c -680,100,1000,50"), "at('b')", 100, 200, (60, 0)));
    }

    /// <summary>A box counts in its own pixels, which a <c>zoom</c> makes bigger and a transform does not.</summary>
    [Theory]
    [InlineData("zoom: 2", "", "b 20,100,300,200 c 20,100,900,900", "0/30")]
    [InlineData("", "transform: scale(2); transform-origin: 0 0", "b 20,100,300,200 c 20,100,900,900", "0/60")]
    [InlineData("", "transform: rotate(90deg)", "b 20,100,300,200 c 20,100,900,900", "0/60")]
    public void ABoxIsScrolledInItsOwnPixels(string around, string box, string boxes, string expected)
    {
        using var page = Page($"<div style=\"{around}\"><div id=\"b\" style=\"overflow: auto; {box}\"><div id=\"c\"></div></div></div>", boxes);

        Assert.Equal(expected, Turns(page, "at('b')", 170, 270, (0, 60)));
    }

    /// <summary>
    /// A page that does not let the user scroll it says so to its host, by the <c>overflow</c> of its root, or of its body
    /// when that has none.
    /// </summary>
    [Theory]
    [InlineData("html { overflow: hidden }", "0")]
    [InlineData("body { overflow: hidden }", "0")]
    [InlineData("html { overflow: clip }", "0")]
    [InlineData("html { overflow-y: hidden }", "0,60")]
    [InlineData("html { overflow-x: hidden }", "60")]
    [InlineData("body { overflow-y: hidden }", "0,60")]
    [InlineData("html { overflow: auto } body { overflow: hidden }", "60,60")]
    public void APageCanKeepTheUserFromScrollingIt(string css, string expected)
    {
        using var page = Page("<div id=\"b\"></div>", "b 20,100,300,200", head: $"<style>{css}</style>");

        Assert.Equal(expected, Turns(page, "at()", 100, 200, (60, 60)));
    }

    /// <summary>A body is a box like any other when the overflow of the page is that of its root, as in many an app.</summary>
    [Fact]
    public void ABodyCanScrollInItsPage()
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { LayoutViewFactory = () => new DeclaredFrameLayoutView(Boxes("root 0,0,1024,768 body 0,0,1024,768 c 0,0,100,3000")) }));
        using var session = engine.ExecuteInteractive(["document.body.addEventListener('scroll', function () { document.getElementById('out').textContent = scrollY + '/' + document.body.scrollTop; });"], [],
            "<!DOCTYPE html><html id=\"root\" style=\"overflow: hidden\"><body id=\"body\" style=\"overflow: auto\"><div id=\"c\"></div><div id=\"out\"></div></body></html>", "https://example.test/")!;
        session.SettleLoadWindow();

        Assert.Equal(new WheelInputResult(true, false), session.DispatchWheel(new WheelInput(60, 100, 0, 60)) with { Scrolled = null });
        Assert.Equal("0/60", PageProbe.OutOf(session.SettleLoadWindow()));
    }

    /// <summary>
    /// With Shift a turn down goes across, whatever its event says, and with Control nothing is scrolled: a browser zooms
    /// (both measured with a wheel turned by hand, which <c>page.mouse.wheel</c> does not count Control for).
    /// </summary>
    [Theory]
    [InlineData("Shift", "0,60 S, 0/0,60")]
    [InlineData("Control", "0,60 C, 0/0")]
    [InlineData("Alt", "0,60 A, 0/60")]
    [InlineData("Meta", "0,60 M, 0/60")]
    public void WithAKeyHeld(string key, string expected)
    {
        using var page = Box(script: "$('b').addEventListener('wheel', function (e) { note(e.deltaX + ',' + e.deltaY + ' ' + (e.shiftKey ? 'S' : '') + (e.ctrlKey ? 'C' : '') + (e.altKey ? 'A' : '') + (e.metaKey ? 'M' : '')); });");

        Assert.Equal(expected, page.Wheel(100, 200, 0, 60, key).Ask("at('b')"));
        Assert.Equal((0, 0), (page.Turned.PageDeltaX, page.Turned.PageDeltaY));

        // Over the page it is for the host to do the same.
        page.Wheel(600, 200, 0, 60, key);
        Assert.Equal(key switch { "Shift" => (60d, 0d), "Control" => (0d, 0d), _ => (0d, 60d) }, (page.Turned.PageDeltaX, page.Turned.PageDeltaY));
    }

    /// <summary>A list box leaves the turn to the page, where Chromium scrolls it: its options are not drawn as scrolled.</summary>
    [Fact]
    public void AListBoxIsNotScrolledYet()
    {
        using var page = Page("<select id=\"b\" size=\"4\">" + string.Concat(Enumerable.Repeat("<option>x</option>", 20)) + "</select>", "b 20,100,100,60");

        Assert.Equal("60/0", Turns(page, "at('b')", 60, 120, (0, 60)));
    }

    // ── Frames ───────────────────────────────────────────────────────────────

    private static string Frame(string root = "", string body = "", string attributes = "", string inner = "<div id='p' style='height: 230px'></div>") =>
        $"<iframe id=\"f\" {attributes} srcdoc=\"<html id='in' style='{root}'><body style='margin: 0; {body}'>{inner}</body></html>\"></iframe>";

    private const string FrameBoxes = "f 20,100,300,200 in 20,100,300,230 p 20,100,300,230";

    /// <summary>
    /// A frame is scrolled like a box, and the page once it goes no further. Its document can keep the user from scrolling
    /// it, and so can the frame; and it can keep the turn to itself by its root element, but not by its body.
    /// </summary>
    [Theory]
    [InlineData("", "", "", "0/30 | 60/30")]
    [InlineData("overflow: hidden", "", "", "60/0 | 120/0")]
    [InlineData("overflow-x: hidden", "", "", "0/30 | 60/30")]
    [InlineData("", "overflow: hidden", "", "60/0 | 120/0")]
    [InlineData("", "", "scrolling=\"no\"", "60/0 | 120/0")]
    [InlineData("", "", "scrolling=\"auto\"", "0/30 | 60/30")]
    [InlineData("overscroll-behavior: contain", "", "", "0/30 | 0/30")]
    [InlineData("", "overscroll-behavior: contain", "", "0/30 | 60/30")]
    public void AFrameIsScrolledAndThenThePage(string root, string body, string attributes, string expected)
    {
        using var page = Page(Frame(root, body, attributes), FrameBoxes);

        Assert.Equal(expected, Turns(page, "at('f')", 100, 200, (0, 60), (0, 60)));
    }

    /// <summary>
    /// On a page in quirks mode the layout has the root and the body of a frame's document as high as the window of the page,
    /// when they are not higher and no height is set. The frame goes no further for that than what is in them.
    /// </summary>
    [Theory]
    [InlineData("", "", "<div id='p' style='height: 230px'></div>", "0/30 | 60/30")]
    [InlineData("", "", "", "60/0 | 120/0")]
    [InlineData("height: 768px", "", "", "0/60 | 0/120")]
    [InlineData("", "height: 768px", "", "0/60 | 0/120")]
    public void AFrameOnAPageInQuirksModeGoesAsFarAsItsDocument(string root, string body, string inner, string expected)
    {
        using var page = new ComponentPage($"<iframe id=\"f\" srcdoc=\"<html id='in' style='{root}'><body id='all' style='margin: 0; {body}'>{inner}</body></html>\"></iframe>",
            "f 20,100,300,200 in 20,100,300,768 all 20,100,300,768 p 20,100,300,230", size: "5000,5000", doctype: "");

        Assert.Equal(expected, Turns(page, "at('f')", 100, 200, (0, 60), (0, 60)));
    }

    /// <summary>
    /// A layout is in the mode of the page, not in that of what was laid out last on the thread: a window draws a frame there,
    /// and after one in quirks mode each frame of a page was as high as the window.
    /// </summary>
    [Theory]
    [InlineData("<!DOCTYPE html>", true)]
    [InlineData("", false)]
    public void TheLayoutIsInTheModeOfThePage(string doctype, bool other)
    {
        var modes = new List<bool>();
        using var page = new ComponentPage(Frame(), FrameBoxes, size: "5000,5000", doctype: doctype,
            laidOut: _ => modes.Add(Broiler.Layout.DocumentModeContext.CurrentQuirksMode));
        var before = Broiler.Layout.DocumentModeContext.CurrentQuirksMode;
        try
        {
            modes.Clear();
            Broiler.Layout.DocumentModeContext.CurrentQuirksMode = other;
            page.Do("document.body.appendChild(document.createElement('p'));").Wheel(100, 200, 0, 60);

            Assert.NotEmpty(modes);
            Assert.DoesNotContain(other, modes);
            Assert.Equal(other, Broiler.Layout.DocumentModeContext.CurrentQuirksMode);
        }
        finally
        {
            Broiler.Layout.DocumentModeContext.CurrentQuirksMode = before;
        }
    }

    [Fact]
    public void AFrameInABoxIsScrolledAndThenTheBox()
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: auto\">{Frame()}<div id=\"fill\"></div></div>", $"b 20,100,400,250 {FrameBoxes} fill 20,300,1,90");

        Assert.Equal("0/0/30 | 0/40/30 | 60/40/30", Turns(page, "at('b', 'f')", 100, 150, (0, 60), (0, 60), (0, 60)));
    }

    [Fact]
    public void ABoxInAFrameIsScrolledAndThenTheFrame()
    {
        const string inner = "<div id='q' style='width: 200px; height: 100px; overflow: auto'><div id='c' style='height: 130px'></div></div><div id='s' style='height: 150px'></div>";
        using var page = Page(Frame(inner: inner), "f 20,100,300,200 in 20,100,300,250 q 20,100,200,100 c 20,100,200,130 s 20,200,300,150");

        Assert.Equal("0/0/30 | 0/50/30 | 60/50/30",
            Turns(page, "at('f') + '/' + $('f').contentDocument.getElementById('q').scrollTop", 60, 140, (0, 60), (0, 60), (0, 60)));
    }

    // A frame g of 200 by 100 pixels in the frame f.
    private static ComponentPage FrameInAFrame(string root = "", string inner = "", string source = "srcdoc='") =>
        Page(Frame(inner: $"<iframe id='g' style='display: block; width: 200px; height: 100px; border: 0' {source}<html id=deep style=&quot;{root}&quot;><body style=margin:0><div id=p style=height:130px></div>{inner}</body></html>'></iframe><div id='s' style='height: 150px'></div>"),
            "f 20,100,300,200 in 20,100,300,250 g 20,100,200,100 deep 20,100,200,130 p 20,100,200,130 s 20,200,300,150");

    private const string AtFrameInAFrame = "at('f') + '/' + $('f').contentDocument.getElementById('g').contentWindow.scrollY";

    [Theory]
    [InlineData("", "0/0/30 | 0/50/30 | 60/50/30")]
    [InlineData("overscroll-behavior: contain", "0/0/30 | 0/0/30 | 0/0/30")]
    public void AFrameInAFrameIsScrolledAndThenTheOneAroundIt(string root, string expected)
    {
        using var page = FrameInAFrame(root);

        Assert.Equal(expected, Turns(page, AtFrameInAFrame, 60, 140, (0, 60), (0, 60), (0, 60)));
    }

    /// <summary>
    /// The document of a frame in a frame loads once something reaches it, which the first turn over it does, so that its
    /// own script hears that.
    /// </summary>
    [Fact]
    public void ATurnOverAFrameInAFrameLoadsIt()
    {
        using var page = FrameInAFrame(inner: "<script>addEventListener(&quot;wheel&quot;, function (e) { parent.parent.note(&quot;turned &quot; + e.deltaY); setTimeout(function () { parent.parent.note(&quot;later&quot;); }, 100); });</script>");

        Assert.Equal("turned 20, later, 0/0/20", page.Wheel(60, 140, 0, 20).Ask(AtFrameInAFrame));
        Assert.Equal("turned 5, later, 0/0/25", page.Wheel(60, 140, 0, 5).Ask(AtFrameInAFrame));
    }

    /// <summary>
    /// Without a <c>srcdoc</c>, a frame in a frame is not drawn as it is scrolled, so the turn is for what is around it. In
    /// Chromium it scrolls like any other.
    /// </summary>
    [Fact]
    public void AFrameInAFrameThatIsNotDrawnAsItIsIsNotScrolledYet()
    {
        using var page = FrameInAFrame(source: "src='data:text/html,");
        page.Do("$('f').contentDocument.getElementById('g').contentDocument.addEventListener('wheel', function (e) { note('heard'); });");

        Assert.Equal("heard, 0/50/0", page.Wheel(60, 140, 0, 60).Ask(AtFrameInAFrame));
        Assert.Equal("heard, 60/50/0", page.Wheel(60, 140, 0, 60).Ask(AtFrameInAFrame));
    }

    [Fact]
    public void ATurnOverAFrameInAFrameIsHeardThereAlone()
    {
        using var page = FrameInAFrame();
        page.Do("addEventListener('wheel', function () { note('page'); }, true); $('f').contentDocument.addEventListener('wheel', function () { note('around'); }, true);" +
                "$('f').contentDocument.getElementById('g').contentDocument.addEventListener('wheel', function (e) { note([nameOf(e.target), e.deltaY, e.clientX, e.clientY].join()); if (e.deltaY > 20) e.preventDefault(); }, { passive: false });");

        Assert.Equal("p,20,40,40, 0/0/20", page.Wheel(60, 140, 0, 20).Ask(AtFrameInAFrame));
        Assert.Equal("p,60,40,40, 0/0/20", page.Wheel(60, 140, 0, 60).Ask(AtFrameInAFrame));
    }

    /// <summary>The scripts of the frame hear of it, in the coordinates of that, and those of the page do not.</summary>
    [Fact]
    public void ATurnOverAFrameIsHeardThere()
    {
        using var page = Page(Frame(), FrameBoxes, "addEventListener('wheel', function () { note('page'); }, true);");
        page.Do("var view = $('f').contentWindow; $('f').contentDocument.addEventListener('wheel', function (e) { note([nameOf(e.target), e.deltaY, e.clientX, e.clientY, e.pageX, e.pageY, e.view === view].join()); });");

        Assert.Equal("p,20,80,100,80,100,true, 0/20", page.Wheel(100, 200, 0, 20).Ask("at('f')"));
        Assert.Equal("p,20,80,100,80,120,true, 0/30", page.Wheel(100, 200, 0, 20).Ask("at('f')"));
    }

    /// <summary>In a frame that is zoomed there are fewer pixels to scroll, and its scripts are told of as many.</summary>
    [Fact]
    public void AFrameThatIsZoomedCountsInItsOwnPixels()
    {
        using var page = Page($"<div style=\"zoom: 2\">{Frame()}</div>", "f 20,100,600,400 in 20,100,600,1800 p 20,100,600,1800");
        page.Do("$('f').contentDocument.addEventListener('wheel', function (e) { note([e.deltaY, e.clientX, e.clientY].join()); });");

        Assert.Equal("30,40,50, 0/30", page.Wheel(100, 200, 0, 60).Ask("at('f')"));
    }

    // ── What the scripts hear ────────────────────────────────────────────────

    /// <summary>
    /// The event is a trusted <c>WheelEvent</c> with all that a mouse event has. <c>wheelDelta</c> counts 120 for each notch
    /// and the other way round.
    /// </summary>
    [Fact]
    public void TheEventSaysWhatWasTurned()
    {
        using var page = Box(script:
            "$('b').addEventListener('wheel', function (e) { note(Object.prototype.toString.call(e.view) !== '' && e.view === window);" +
            " note([e instanceof WheelEvent, e instanceof MouseEvent, e.isTrusted, e.bubbles, e.cancelable, e.composed].join(' '));" +
            " note(['type', 'detail', 'button', 'buttons', 'deltaX', 'deltaY', 'deltaZ', 'deltaMode', 'clientX', 'clientY', 'pageX', 'pageY', 'offsetX', 'offsetY', 'relatedTarget', 'wheelDelta', 'wheelDeltaX', 'wheelDeltaY'].map(function (n) { return e[n]; }).join(' '));" +
            " note([nameOf(e.target), WheelEvent.DOM_DELTA_PIXEL, WheelEvent.DOM_DELTA_LINE, e.DOM_DELTA_PAGE].join(' ')); });");
        page.Do("scrollTo(0, 50)");

        Assert.Equal(
            "true, true true true true true true, wheel 0 0 0 100 -200 0 0 100 150 100 200 80 100  240 -120 240, c 0 1 2",
            page.Wheel(100, 150, 100, -200).Notes());
    }

    private const string Cancel = "function cancel(e) { e.preventDefault(); note('heard ' + e.cancelable + ' ' + e.defaultPrevented); }";

    /// <summary>A script that cancels the turn keeps everything where it is.</summary>
    [Theory]
    [InlineData("$('b').addEventListener('wheel', cancel)")]
    [InlineData("$('b').addEventListener('wheel', cancel, true)")]
    [InlineData("$('b').onwheel = cancel")]
    [InlineData("window.addEventListener('wheel', cancel, { passive: false })")]
    [InlineData("document.addEventListener('wheel', cancel, { passive: false })")]
    [InlineData("document.body.addEventListener('wheel', cancel, { passive: null })")]
    public void ATurnThatIsCancelledScrollsNothing(string listen)
    {
        using var page = Box(script: $"{Cancel} {listen};");

        Assert.Equal("heard true true, 0/0", page.Wheel(100, 200, 0, 60).Ask("at('b')"));
        Assert.Equal(new WheelInputResult(true, true), page.Turned);
        if (listen.StartsWith("window", StringComparison.Ordinal) || listen.StartsWith("document.add", StringComparison.Ordinal))
            Assert.Equal("heard true true, 0/0", page.Wheel(600, 200, 0, 60).Ask("at('b')"));
    }

    /// <summary>
    /// A listener on the window, the document, its root or its body cancels nothing unless it asks to: pages have them there
    /// that only watch. It is told so by <c>cancelable</c>. The same goes for a handler that a script sets there.
    /// </summary>
    [Theory]
    [InlineData("window")]
    [InlineData("document")]
    [InlineData("document.documentElement")]
    [InlineData("document.body")]
    public void AListenerOnThePageOnlyWatches(string target)
    {
        foreach (var listen in (string[])[".addEventListener('wheel', cancel)", ".addEventListener('wheel', cancel, true)", ".addEventListener('wheel', cancel, { passive: undefined })", ".onwheel = cancel"])
        {
            using var page = Box(script: $"{Cancel} {target}{listen};");

            Assert.Equal("heard false false, 0/60", page.Wheel(100, 200, 0, 60).Ask("at('b')"));
            Assert.Equal(new WheelInputResult(true, false), page.Turned);
        }
    }

    /// <summary>Where a listener could have cancelled it, one that only watches is told that it can be.</summary>
    [Fact]
    public void WhatCanBeCancelledSaysSoEverywhere()
    {
        using var page = Box(script: "window.addEventListener('wheel', function (e) { note(e.cancelable); }); $('b').addEventListener('wheel', function () {});");

        Assert.Equal("true, false", page.Wheel(100, 200, 0, 60).Wheel(600, 200, 0, 60).Notes());
    }

    /// <summary>The parser gives a body its handler before that is the body of the page, and so it cancels the turn.</summary>
    [Fact]
    public void ABodysHandlerInTheMarkupCancelsTheTurn()
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { LayoutViewFactory = () => new DeclaredFrameLayoutView(Boxes("body 0,0,1024,768")) }));
        using var session = engine.ExecuteInteractive([";"], [], "<!DOCTYPE html><html><body id=\"body\" onwheel=\"return false\"></body></html>", "https://example.test/")!;

        Assert.Equal(new WheelInputResult(true, true), session.DispatchWheel(new WheelInput(10, 10, 0, 60)));
    }

    /// <summary>A listener for touches on the window is passive, too, and one for anything else is not.</summary>
    [Theory]
    [InlineData("touchstart", "false")]
    [InlineData("touchmove", "false")]
    [InlineData("mousewheel", "false")]
    [InlineData("touchend", "true")]
    [InlineData("click", "true")]
    public void WhatElseIsPassiveByDefault(string type, string cancelled)
    {
        using var page = Box(script: $"addEventListener('{type}', function (e) {{ e.preventDefault(); }}); var e = new Event('{type}', {{ bubbles: true, cancelable: true }}); $('b').dispatchEvent(e); note(e.defaultPrevented);");

        Assert.Equal(cancelled, page.Notes());
    }

    /// <summary>What the listeners do to the page is done before anything scrolls.</summary>
    [Theory]
    [InlineData("$('b').scrollTop += 10", "0/0/70")]
    [InlineData("$('b').scrollTop = 9999", "0/60/700")]
    [InlineData("$('b').style.overflow = 'hidden'", "0/60/0")]
    [InlineData("$('b').style.display = 'none'", "0/60/0")]
    [InlineData("$('c').remove(); $('b').remove()", "0/60/gone")]
    public void AListenerChangesWhatThereIsToScroll(string change, string expected)
    {
        using var page = Page("<div id=\"o\" style=\"overflow: auto\"><div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div></div><div id=\"fill\"></div></div>",
            "o 20,100,400,300 b 40,120,300,200 c 40,120,100,900 fill 20,400,1,900", $"$('b').addEventListener('wheel', function () {{ {change}; }});");

        Assert.Equal(expected, Turns(page, "[scrollY, $('o').scrollTop, $('b') ? $('b').scrollTop : 'gone'].join('/')", 100, 200, (0, 60)));
    }

    /// <summary>
    /// A box that has scrolled is drawn again, and what listens for that hears of it in the next frame. A page that does not
    /// listen has nothing to do.
    /// </summary>
    [Theory]
    [InlineData("", false, "")]
    [InlineData("$('b').addEventListener('click', note); addEventListener('scroll', note);", false, "")]
    [InlineData("$('b').addEventListener('scrollend', function () { note('end ' + $('b').scrollTop); });", true, "end 60")]
    [InlineData("$('b').onscroll = function () { note('on ' + $('b').scrollTop); };", true, "on 60")]
    [InlineData("['wheel', 'scroll', 'scrollend'].forEach(function (type) { addEventListener(type, function (e) { note(type + ' ' + nameOf(e.target) + ' ' + $('b').scrollTop); }, true); });", true, "wheel c 0, scroll b 60, scrollend b 60")]
    public void WhatHearsOfTheScroll(string script, bool work, string notes)
    {
        using var page = Box(script: script);
        var version = page.RenderVersion;

        page.Wheel(100, 200, 0, 60);

        Assert.NotEqual(version, page.RenderVersion);
        Assert.Equal(work, page.TurnLeftWork);
        Assert.Equal(notes, page.Notes());
        Assert.Contains("data-broiler-scroll-top=\"60\"", page.Rendered);
    }

    /// <summary>A turn that is for the page is the host's alone: nothing is drawn again, and there is nothing to do.</summary>
    [Fact]
    public void ATurnOverThePageIsTheHosts()
    {
        using var page = Box();
        page.Wheel(600, 200, 0, 0);
        var version = page.RenderVersion;

        page.Wheel(600, 200, 0, 60).Wheel(600, 200, 0, 60);

        Assert.Equal(new WheelInputResult(true, false) { PageDeltaY = 60 }, page.Turned);
        Assert.False(page.TurnLeftWork);
        Assert.Equal(version, page.RenderVersion);
        Assert.Equal((0d, 120d), page.Scrolled);
    }

    /// <summary>
    /// What listens for <c>mousewheel</c>, as the event was called once, hears the turn by that name where nothing listens
    /// for <c>wheel</c>, and can cancel it. An event of a script's own has the name that it has.
    /// </summary>
    [Fact]
    public void TheTurnIsHeardByItsOldName()
    {
        using var page = Page("<div id=\"o\"><div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div></div></div>", "o 20,100,300,200 b 20,100,300,200 c 20,100,900,900",
            "function hears(target, type) { target.addEventListener(type, function (e) { note(nameOf(this) + ' ' + e.type + ' ' + e.wheelDelta); if (window.held) e.preventDefault(); }); }" +
            "hears($('b'), 'mousewheel'); hears($('o'), 'wheel'); hears($('o'), 'mousewheel'); document.onmousewheel = function (e) { note('document ' + e.type); }; hears(window, 'wheel');");

        Assert.Equal("b mousewheel -72, o wheel -72, document mousewheel, window wheel -72, 0/60", page.Wheel(100, 200, 0, 60).Ask("at('b')"));
        Assert.Equal("o wheel undefined, window wheel undefined", page.Do("$('b').dispatchEvent(new Event('wheel', { bubbles: true }))").Notes());

        page.Do("held = true").Wheel(100, 200, 0, 60);
        Assert.True(page.Turned.DefaultPrevented);
    }

    // ── Where a box comes to rest ────────────────────────────────────────────

    /// <summary>
    /// The <c>scroll-behavior</c> of a box is for scripts, and what one of them still scrolls smoothly stops where the user
    /// scrolls it.
    /// </summary>
    [Fact]
    public void TheUserScrollsAtOnce()
    {
        using var page = Box("scroll-behavior: smooth", script: "$('b').addEventListener('wheel', function () { note($('b').scrollTop); });");

        Assert.Equal("0, 0/60", page.Wheel(100, 200, 0, 60).Ask("at('b')"));
        Assert.Equal("60, 0/120", page.Wheel(100, 200, 0, 60).Ask("at('b')"));
    }

    private static ComponentPage Snapping(int height, string align = "start") => Page(
        $"<div id=\"b\" style=\"overflow: auto; scroll-snap-type: y mandatory\">{string.Concat("ijklmnop".Select(id => $"<div id=\"{id}\" style=\"scroll-snap-align: {align}\"></div>"))}</div>",
        $"b 20,100,300,300 {string.Join(' ', "ijklmnop".Select((id, i) => $"{id} 20,{100 + i * height},300,{height}"))}");

    /// <summary>
    /// A box that snaps goes on to its next place the way that the wheel is turned, however little that is (measured with a
    /// wheel turned by hand): by the closest one, a turn that was less than half of the way was taken back.
    /// </summary>
    [Theory]
    [InlineData(300, "start", "0/300 | 0/600 | 0/300 | 0/900")]
    [InlineData(100, "start", "0/100 | 0/200 | 0/100 | 0/500")]
    [InlineData(250, "center", "0/225 | 0/475 | 0/225 | 0/725")]
    public void ABoxThatSnapsGoesOnToTheNextPlace(int height, string align, string expected)
    {
        using var page = Snapping(height, align);

        Assert.Equal(expected, Turns(page, "at('b')", 100, 200, (0, 60), (0, 60), (0, -60), (0, 360)));
    }

    /// <summary>
    /// What is bigger than the box is read from its start to its end before the next one comes, and a script leaves the box
    /// where that fills it, too.
    /// </summary>
    [Fact]
    public void WhatIsBiggerThanTheBoxIsScrolledThrough()
    {
        using var page = Snapping(600);

        Assert.Equal("0/60 | 0/260 | 0/600 | 0/660 | 0/600 | 0/300", Turns(page, "at('b')", 100, 200, (0, 60), (0, 200), (0, 60), (0, 60), (0, -60), (0, -60)));
        Assert.Equal("100 250 299 300 300 600 700", page.Ask("[100, 250, 299, 310, 400, 500, 700].map(function (y) { $('b').scrollTop = y; return $('b').scrollTop; }).join(' ')"));
    }

    // ── Hosts ────────────────────────────────────────────────────────────────

    /// <summary>The event says how many notches were turned, whatever the host scrolls for one.</summary>
    [Theory]
    [InlineData(100, 100, -120)]
    [InlineData(60, 60, -120)]
    [InlineData(7.5, 60, -15)]
    [InlineData(-120, 60, 240)]
    [InlineData(60, 0, 0)]
    public void TheHostSaysHowFarANotchGoes(double delta, double pixels, double expected)
    {
        using var session = new ScriptEngine().ExecuteInteractive(["addEventListener('wheel', function (e) { document.getElementById('out').textContent = e.deltaY + ' ' + e.wheelDelta; });"],
            [], "<!DOCTYPE html><html><body><div id=\"out\"></div></body></html>", "https://example.test/")!;

        session.DispatchWheel(new WheelInput(10, 10, 0, delta) { PixelsPerNotch = pixels });

        Assert.Equal(FormattableString.Invariant($"{delta} {expected}"), PageProbe.OutOf(session.CurrentHtml()));
    }
}
