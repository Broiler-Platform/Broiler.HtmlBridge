namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a turn of the user's wheel scrolls, and what a script hears of it.
/// </summary>
/// <remarks>
/// What these expect was measured in Chromium 159, with a wheel turned over the same page (<see cref="ComponentPage"/>),
/// and for the runs of turns with one that is turned by the system. <c>at('b', 'o')</c> says where the page, the box b
/// and the box o are scrolled to.
/// </remarks>
public class WheelTests
{
    // A box of 200 pixels with 800 in it, in a box of 300 with 900 in it, on a page of 3,000.
    private static ComponentPage Boxes(string inner = "", string outer = "", string script = "", string head = "", string content = "") => new(
        $"<div id=\"o\" style=\"overflow: auto; {outer}\"><div id=\"b\" style=\"overflow: auto; {inner}\"><div id=\"i\"></div>{content}</div><div id=\"j\"></div></div>",
        "o 0,0,300,300 b 0,0,200,200 i 0,0,200,800 j 0,0,1,900 c 20,20,100,100 a 400,0,10,10", script, head, size: "3000,3000");

    /// <summary>
    /// The innermost box that can go that way scrolls by all of the turn, or as far as it goes, and then one around it, and
    /// then the page.
    /// </summary>
    [Theory]
    [InlineData("", "0/100/0")]
    [InlineData("$('b').scrollTop = 570", "0/600/0")]
    [InlineData("$('b').scrollTop = 600", "0/600/100")]
    [InlineData("$('b').scrollTop = 600; $('o').scrollTop = 600; $('b').style.position = 'sticky'", "100/600/600")]
    [InlineData("$('i').style.height = '150px'; $('b').innerHTML = ''", "0/0/100")]
    [InlineData("$('b').style.overflow = 'hidden'", "0/0/100")]
    [InlineData("$('b').style.overflow = 'clip'", "0/0/100")]
    [InlineData("$('b').style.overflow = 'visible'", "0/0/100")]
    [InlineData("$('b').style.display = 'none'", "0/0/100")]
    public void TheInnermostBoxThatCanScrolls(string before, string expected)
    {
        using var page = Boxes();
        Assert.Equal(expected, page.Do(before).Turn(50, 50, 100).Ask("at('b', 'o')"));
    }

    /// <summary>Which axes the user scrolls a box on, and which of them a turn goes along: Shift has one that goes down go across.</summary>
    [Theory]
    [InlineData("", 0, 100, false, "0/0,100/0")]
    [InlineData("", 60, 100, false, "0/60,100/0")]
    [InlineData("", 100, 0, true, "0/0,100/0")]
    [InlineData("overflow-x: hidden", 0, 100, false, "0,100/0/0")]
    [InlineData("overflow-x: hidden", 60, 100, false, "0/60/0")]
    [InlineData("overflow-y: hidden", 60, 0, false, "0/0/60")]
    [InlineData("overflow-y: hidden", 60, 100, false, "0/0,100/0")]
    [InlineData("direction: rtl", 0, -100, false, "0/0,-100/0")]
    [InlineData("zoom: 2", 100, 0, false, "0/50/0")]
    public void ATurnGoesAlongTheAxesThatTheUserScrolls(string style, double down, double across, bool shift, string expected)
    {
        using var page = new ComponentPage(
            $"<div id=\"o\" style=\"overflow-y: auto; overflow-x: hidden\"><div id=\"b\" style=\"overflow: auto; {style}\"><div id=\"i\"></div></div><div id=\"j\"></div></div>",
            style switch
            {
                "direction: rtl" => "o 0,0,300,300 b 0,0,200,200 i -600,0,800,800 j 0,0,1,900",
                "zoom: 2" => "o 0,0,300,300 b 0,0,200,200 i 0,0,1600,1600 j 0,0,1,900",
                _ => "o 0,0,300,300 b 0,0,200,200 i 0,0,800,800 j 0,0,1,900",
            },
            style == "zoom: 2" ? "onload = function () { $('b').style.cssText += 'width: 100px; height: 100px'; $('i').style.cssText += 'width: 800px; height: 800px' };" : "",
            size: "3000,3000");
        Assert.Equal(expected, page.Turn(50, 50, down, across, shift).Ask("at('b', 'o')"));
    }

    /// <summary>A box that keeps what it has no room for from what is around it, with or without something to scroll.</summary>
    [Theory]
    [InlineData("overscroll-behavior: contain", "$('b').scrollTop = 600", 100, 0, "0/600/0")]
    [InlineData("overscroll-behavior: none", "$('b').scrollTop = 600", 100, 0, "0/600/0")]
    [InlineData("overscroll-behavior: contain", "$('b').innerHTML = ''", 100, 0, "0/0/0")]
    [InlineData("overscroll-behavior: contain; overflow: hidden", "", 100, 0, "0/0/0")]
    [InlineData("overscroll-behavior: contain; overflow: visible", "", 100, 0, "0/0/100")]
    [InlineData("overscroll-behavior: contain", "$('b').scrollTop = 600", -100, 0, "0/500/0")]
    [InlineData("overscroll-behavior-x: contain", "$('b').scrollTop = 600", 100, 0, "0/600/100")]
    [InlineData("overscroll-behavior-y: contain", "$('b').scrollTop = 600", 100, 0, "0/600/0")]
    [InlineData("overscroll-behavior: auto contain", "$('b').scrollTop = 600", 100, 0, "0/600/0")]
    [InlineData("overscroll-behavior: contain auto", "$('b').scrollTop = 600", 100, 0, "0/600/100")]
    public void ABoxCanKeepATurn(string style, string before, double down, double across, string expected)
    {
        using var page = Boxes(style);
        Assert.Equal(expected, page.Do(before).Turn(50, 50, down, across).Ask("at('b', 'o')"));
    }

    /// <summary>What scrolls for something in a box is what it is laid out in. Over the border of a box is not in it.</summary>
    [Theory]
    [InlineData("position: absolute; left: 20px; top: 20px", "0/100/0")]
    [InlineData("position: fixed; left: 20px; top: 20px", "100/0/0")]
    public void WhatScrollsIsWhatItIsLaidOutIn(string style, string expected)
    {
        using var page = Boxes(content: $"<div id=\"c\" style=\"{style}\"></div>");
        Assert.Equal(expected, page.Turn(50, 50, 100).Ask("at('b', 'o')"));
    }

    [Fact]
    public void TheBorderOfABoxIsNotInIt()
    {
        using var page = new ComponentPage("<div id=\"b\" style=\"overflow: auto\"><div id=\"i\"></div></div>",
            "b 0,0,200,200 b:inside 40,40,120,120 i 40,40,120,900", size: "3000,3000");
        Assert.Equal("100/0", page.Turn(20, 20, 100).Ask("at('b')"));
        Assert.Equal("100/100", page.Turn(60, 150, 100).Ask("at('b')"));
    }

    /// <summary>The page is left to its host, by as much as the page lets the user scroll it.</summary>
    [Theory]
    [InlineData("", 70, 50)]
    [InlineData("html { overflow: hidden }", 0, 0)]
    [InlineData("body { overflow: hidden }", 0, 0)]
    [InlineData("html { overflow-y: hidden }", 70, 0)]
    [InlineData("html { overflow: auto } body { overflow: hidden }", 70, 50)]
    public void ThePageIsTheHostsToScroll(string style, double across, double down)
    {
        using var page = new ComponentPage("", head: $"<style>{style}</style>", size: "3000,3000");
        Assert.Equal(down + (across == 0 ? "" : "," + across), page.Turn(50, 50, 50, 70).Ask("at()"));
        Assert.Equal(new WheelInputResult(true, false) { PageDeltaX = across, PageDeltaY = down }, page.Wheel);
    }

    private static ComponentPage Frame(string style = "", string attributes = "", string script = "") => new(
        $"<iframe id=\"f\" {attributes} srcdoc=\"<!DOCTYPE html><html id='in'><head><style>body {{ margin: 0 }} {style}</style></head><body><div id='r' style='height: 900px'></div></body></html>\"></iframe>",
        "f 10,100,200,150 in 10,100,200,900 r 10,100,200,900", script, size: "3000,3000");

    /// <summary>A frame scrolls as a box does, and then the page around it.</summary>
    [Theory]
    [InlineData("", "", "", "0/100")]
    [InlineData("", "", "$('f').contentWindow.scrollTo(0, 750)", "100/750")]
    [InlineData("html { overflow: hidden }", "", "", "100/0")]
    [InlineData("body { overflow: hidden }", "", "", "100/0")]
    [InlineData("", "scrolling=\"no\"", "", "100/0")]
    [InlineData("html { overscroll-behavior: contain }", "", "$('f').contentWindow.scrollTo(0, 750)", "0/750")]
    public void AFrameScrollsBeforeThePage(string style, string attributes, string before, string expected)
    {
        using var page = Frame(style, attributes);
        Assert.Equal(expected, page.Do("$('f').contentDocument;" + before).Turn(50, 150, 100).Ask("at('f')"));
    }

    /// <summary>
    /// A run of turns stays with what it began with: a box that comes to its end does not take the page along, and a page
    /// on its way is not held up by a box. The next run begins anew.
    /// </summary>
    [Fact]
    public void ARunStaysWithWhatItBeganWith()
    {
        using var page = new ComponentPage("<div id=\"b\" style=\"overflow: auto\"><div id=\"i\"></div></div>",
            "b 0,200,200,200 i 0,200,200,350", size: "3000,3000");
        page.Turn(50, 250, 120).Turn(50, 250, 120, goesOn: true).Turn(50, 250, 120, goesOn: true);
        Assert.Equal("0/150", page.Ask("at('b')"));
        Assert.Equal("0/30", page.Turn(50, 250, -120, goesOn: true).Ask("at('b')"));

        // Over the page, and then over the box.
        page.Turn(50, 100, 120).Turn(50, 220, 120, goesOn: true);
        Assert.Equal("240/30", page.Ask("at('b')"));
        Assert.Equal("240/150", page.Turn(50, 340, 120).Ask("at('b')"));
    }

    /// <summary>
    /// The turns of a run are heard where it began, though something else is there by now, and only the first can be
    /// cancelled. Once that was, each of them can be, and the next after one that was goes to what is there then.
    /// </summary>
    /// <param name="kept">Which of four turns are cancelled, and of one more once the wheel has rested.</param>
    [Theory]
    [InlineData("00000", "c yes, c no, c no, c no, 0/480, i yes, 0/600")]
    [InlineData("01000", "c yes, c no, c no, c no, 0/480, i yes, 0/600")]
    [InlineData("10000", "c yes kept, c yes, c yes, c yes, 0/360, i yes, 0/480")]
    [InlineData("10100", "c yes kept, c yes, c yes kept, i yes, 0/240, i yes, 0/360")]
    [InlineData("11010", "c yes kept, c yes kept, c yes, c yes kept, 0/120, i yes, 0/240")]
    public void WhichTurnsOfARunCanBeCancelled(string kept, string expected)
    {
        using var page = Boxes(content: "<div id=\"c\"></div>", script:
            $"var kept = '{kept}', turn = 0; $('b').addEventListener('wheel', function (e) {{ if (kept[turn++] === '1') e.preventDefault(); note(e.target.id + (e.cancelable ? ' yes' : ' no') + (e.defaultPrevented ? ' kept' : '')); }});");
        page.Turn(50, 50, 120).Turn(50, 50, 120, goesOn: true).Turn(50, 50, 120, goesOn: true).Turn(50, 50, 120, goesOn: true)
            .Do("note(at('b'))").Turn(50, 50, 120);
        Assert.Equal((expected, false), (page.Ask("at('b')"), page.Wheel.DefaultPrevented));
    }

    /// <summary>What a turn says of itself, over something in a box on a page that is scrolled.</summary>
    [Fact]
    public void WhatTheEventSays()
    {
        using var page = Boxes(content: "<div id=\"c\"></div>", script:
            "$('o').addEventListener('wheel', function (e) { note([e.type, e.target.id, e.isTrusted, e.bubbles, e.composed, e.deltaX, e.deltaY, e.deltaMode, e.wheelDeltaY," +
            " e.clientX, e.clientY, e.pageX, e.pageY, e.offsetX, e.offsetY, e.button, e.buttons, e.detail, e.shiftKey, e instanceof WheelEvent, e instanceof MouseEvent, e.DOM_DELTA_PIXEL, WheelEvent.DOM_DELTA_LINE, WheelEvent.DOM_DELTA_PAGE].join(' ')); });");
        page.Do("scrollTo(0, 10)");
        Assert.Equal("wheel c true true true 0 100 0 -120 50 40 50 50 30 30 0 0 0 false true true 0 1 2", page.Turn(50, 50, 100).Notes());
    }

    /// <summary>
    /// A listener at the window, the document, its root or its body cannot cancel a turn unless it says that it is not
    /// passive. Anywhere else it can.
    /// </summary>
    [Theory]
    [InlineData("window", "", "false", "0/100/0")]
    [InlineData("document", "", "false", "0/100/0")]
    [InlineData("document.documentElement", "", "false", "0/100/0")]
    [InlineData("document.body", "", "false", "0/100/0")]
    [InlineData("window", ", true", "false", "0/100/0")]
    [InlineData("window", ", { passive: undefined }", "false", "0/100/0")]
    [InlineData("window", ", { passive: false }", "true", "0/0/0")]
    [InlineData("document.body", ", { passive: false }", "true", "0/0/0")]
    [InlineData("$('o')", "", "true", "0/0/0")]
    [InlineData("$('o')", ", { passive: true }", "false", "0/100/0")]
    public void WhoCanCancelATurn(string target, string options, string cancelled, string expected)
    {
        using var page = Boxes(script: $"{target}.addEventListener('wheel', function (e) {{ e.preventDefault(); note(e.defaultPrevented); }}{options});");
        Assert.Equal($"{cancelled}, {expected}", page.Turn(50, 50, 100).Ask("at('b', 'o')"));
    }

    [Theory]
    [InlineData("window.onwheel", "0/100/0")]
    [InlineData("document.onwheel", "0/100/0")]
    [InlineData("document.body.onwheel", "0/100/0")]
    [InlineData("$('o').onwheel", "0/0/0")]
    public void AHandlerCanCancelATurnWhereAListenerCan(string handler, string expected)
    {
        using var page = Boxes(script: $"{handler} = function () {{ note('heard'); return false; }};");
        Assert.Equal("heard, " + expected, page.Turn(50, 50, 100).Ask("at('b', 'o')"));
    }

    /// <summary>
    /// So it is with an event of a script's own, and with a touch. What hears the end of a touch can cancel that, and any
    /// of them can be cancelled at an element of the page.
    /// </summary>
    [Theory]
    [InlineData("wheel", "0 0 0 0 1")]
    [InlineData("mousewheel", "0 0 0 0 1")]
    [InlineData("touchstart", "0 0 0 0 1")]
    [InlineData("touchmove", "0 0 0 0 1")]
    [InlineData("touchend", "1 1 1 1 1")]
    [InlineData("click", "1 1 1 1 1")]
    public void WhichListenersArePassive(string type, string expected)
    {
        using var page = Boxes();
        Assert.Equal(expected, page.Ask(
            "[window, document, document.documentElement, document.body, $('o')].map(function (target) {" +
            " function cancel(e) { e.preventDefault(); }" +
            $" target.addEventListener('{type}', cancel); var e = new Event('{type}', {{ bubbles: true, cancelable: true }}); $('i').dispatchEvent(e);" +
            $" target.removeEventListener('{type}', cancel); return e.defaultPrevented ? 1 : 0; }}).join(' ')"));
    }

    /// <summary>What listens for <c>mousewheel</c>, as the event was called once, hears it where nothing listens for <c>wheel</c>.</summary>
    [Fact]
    public void TheOldNameIsHeard()
    {
        using var page = Boxes(script:
            "function hears(id, type) { $(id).addEventListener(type, function (e) { note(id + ' ' + e.type + ' ' + e.wheelDelta); }); } hears('i', 'mousewheel'); hears('b', 'mousewheel'); hears('b', 'wheel'); hears('o', 'mousewheel');");
        Assert.Equal("i mousewheel -120, b wheel -120, o mousewheel -120", page.Turn(50, 50, 100).Notes());
    }

    /// <summary>In a frame it is the frame's: its listeners hear it, by its own coordinates, and the page's do not.</summary>
    [Fact]
    public void AFrameHearsWhatIsOverIt()
    {
        using var page = Frame(script: "listen('wheel', 'window document');");
        page.Do("var w = $('f').contentWindow; w.document.getElementById('r').addEventListener('wheel', function (e) { note([e.target.id, e.clientX, e.clientY, e.view === w, e instanceof w.WheelEvent].join(' ')); })");
        Assert.Equal("r 40 50 true true, 0/100", page.Turn(50, 150, 100).Ask("at('f')"));
    }

    /// <summary>A box hears that it was scrolled.</summary>
    [Fact]
    public void ABoxHearsThatItWasScrolled()
    {
        using var page = Boxes(script: "['scroll', 'scrollend'].forEach(function (type) { $('b').addEventListener(type, function (e) { note(type + ' ' + this.scrollTop + ' ' + e.bubbles + ' ' + e.isTrusted); }); });");
        Assert.Equal("scroll 100 false true, scrollend 100 false true", page.Turn(50, 50, 100).Notes());
    }

    /// <summary>
    /// A turn leaves a page something to do only when a script hears the scroll, or has started something for the wheel: its
    /// host hands the page to the renderer again after every step.
    /// </summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("$('b').onscroll = function () {};", true)]
    [InlineData("addEventListener('wheel', function () {});", false)]
    [InlineData("addEventListener('wheel', function () { setTimeout(function () {}, 10); });", true)]
    [InlineData("addEventListener('scroll', function () {});", false)]
    [InlineData("addEventListener('scroll', function () {}, true);", true)]
    public void OnlyWhatIsHeardIsWork(string script, bool isWork) => LaidOutPage.Run(
        "<div id=\"b\"><div id=\"i\"></div></div>", "root 0,0,1024,768 body 0,0,1024,768 b 0,0,200,200 i 0,0,200,900", script,
        "#b { width: 200px; height: 200px; overflow: auto } #i { height: 900px }", during: session =>
        {
            Assert.False(session.HasWorkDueInLoadWindow);
            Assert.NotNull(session.DispatchWheel(new WheelInput(50, 50, 0, 60)).Scrolled);
            Assert.Equal(isWork, session.HasWorkDueInLoadWindow);
        });

    /// <summary>
    /// What is under the pointer once the wheel has come to rest hears so, and nothing hears that the pointer moved. When
    /// that has left the page, nothing is under it.
    /// </summary>
    [Fact]
    public void WhatCameUnderThePointerHearsIt()
    {
        using var page = new ComponentPage("<div id=\"b\" style=\"overflow: auto\"><div id=\"c\"></div><div id=\"d\"></div></div>",
            "b 0,0,200,200 c 0,0,200,150 d 0,150,200,850", "listen('mouseover mouseout mousemove pointerover pointermove', 'b');", size: "3000,3000");
        page.Move(50, 100).Notes();
        Assert.Equal("", page.Turn(50, 100, 100).Notes());
        Assert.Equal("pointerover b:d<c, mouseout b:c<d, mouseover b:d<c", page.Rest(50, 100).Notes());
        Assert.Equal("", page.Rest(50, 100).Notes());

        page.Leave().Turn(50, 100, -100).Notes();
        Assert.Equal("", page.Rest(50, 100).Notes());
    }

    /// <summary>A turn moves on by one position at least in a box that snaps, or the user would not get away from the first.</summary>
    [Fact]
    public void ATurnMovesOnToTheNextPosition()
    {
        using var page = new ComponentPage(
            "<div id=\"b\" style=\"overflow: auto; scroll-snap-type: y mandatory\">" + string.Concat("cdeg".Select(static id => $"<div id=\"{id}\" style=\"scroll-snap-align: start\"></div>")) + "</div>",
            "b 0,0,300,300 c 0,0,300,300 d 0,300,300,300 e 0,600,300,300 g 0,900,300,300", size: "3000,3000");
        Assert.Equal("0/300", page.Turn(50, 50, 120).Ask("at('b')"));
        Assert.Equal("0/300", page.Turn(50, 50, 120, goesOn: true).Ask("at('b')"));
        Assert.Equal("0/600", page.Turn(50, 50, 120, goesOn: true).Ask("at('b')"));
        Assert.Equal("0/300", page.Turn(50, 50, -120).Ask("at('b')"));
    }

    // ── What a host is told to draw it at once ───────────────────────────────

    /// <summary>
    /// A host is told what part of the page moved, and by how much, when that is all that changed: it need not draw the page
    /// again for every turn.
    /// </summary>
    [Fact]
    public void AHostIsToldWhatMoved()
    {
        using var page = new ComponentPage("<div id=\"b\" style=\"overflow: auto\"><div id=\"i\"></div></div>",
            "b 20,100,200,200 b:inside 23,103,194,194 i 23,103,600,900", size: "3000,3000");
        Assert.Equal(new ScrolledPart(23, 103, 194, 194, 0, -100, false), page.Turn(50, 150, 100).Wheel.Scrolled);
        Assert.Equal(new ScrolledPart(23, 103, 194, 194, 0, -60, false), page.Turn(50, 150, 60, goesOn: true).Wheel.Scrolled);
        Assert.Equal(new ScrolledPart(23, 103, 194, 194, 0, 160, false), page.Turn(50, 150, -500).Wheel.Scrolled);
        Assert.Null(page.Turn(50, 150, -500, goesOn: true).Wheel.Scrolled);

        using var framed = Frame();
        framed.Do("$('f').contentDocument");
        Assert.Equal(new ScrolledPart(10, 100, 200, 150, 0, -100, true), framed.Turn(50, 150, 100).Wheel.Scrolled);
    }

    /// <summary>It is told nothing when that is not all, or something does not move with the rest: it draws the page again then.</summary>
    [Theory]
    [InlineData("<div id=\"c\" style=\"position: sticky; top: 0\"></div>", "", "")]
    [InlineData("<iframe id=\"c\"></iframe>", "", "")]
    [InlineData("", "transform: rotate(10deg)", "")]
    [InlineData("<div id=\"c\" style=\"anchor-name: --a\"></div>", "", "document.body.insertAdjacentHTML('beforeend', '<div id=\"a\" style=\"position: fixed; position-anchor: --a; top: anchor(top)\"></div>');")]
    [InlineData("", "", "$('b').addEventListener('wheel', function () { this.title = 'x'; });")]
    [InlineData("", "", "$('b').addEventListener('wheel', function () { Promise.resolve().then(function () { $('b').title = 'x'; }); });")]
    public void AHostIsToldNothingWhenItIsNotThatSimple(string content, string style, string script)
    {
        using var page = Boxes(style, content: content, script: script);
        Assert.Equal((null, "0/100/0"), (page.Turn(50, 50, 100).Wheel.Scrolled, page.Ask("at('b', 'o')")));
    }

    /// <summary>A turn that scrolls nothing leaves nothing to draw.</summary>
    [Fact]
    public void ATurnThatDoesNothingChangesNothing()
    {
        using var page = Boxes(outer: "overscroll-behavior: contain");
        page.Do("$('b').scrollTop = 600; $('o').scrollTop = 600; $('b').style.position = 'sticky'");
        var version = page.RenderVersion;
        page.Turn(50, 50, 100).Turn(50, 50, 100, goesOn: true);
        Assert.Equal((version, new WheelInputResult(true, false)), (page.RenderVersion, page.Wheel));
    }
}
