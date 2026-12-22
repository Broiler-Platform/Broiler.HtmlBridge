namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What gets the focus comes into view: the page scrolls to it, and so do the boxes and frames it is in.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing scrolled.</b> A Tab to a field further down the page, a click on its label or a script's
/// <c>focus()</c> left the page where it was, and the user typed into a field they could not see.
/// </para>
/// <para>
/// Every position is Chromium's, measured over the same pages, in a window of 1024 by 768 pixels. A page is 5,000
/// pixels wide and high.
/// </para>
/// </remarks>
public class FocusScrollTests
{
    private static ComponentPage Page(string body, string boxes, string script = "", string head = "") =>
        new(body, boxes, script, head, size: "5000,5000");

    private const string Button = "<button id=\"c\">x</button>";

    /// <summary>
    /// A field 3,050 pixels down the page, in a window 600 high: however it gets the focus, it comes to the middle
    /// of the window. The host learns of it as it does of any scroll of the page's.
    /// </summary>
    [Fact]
    public void EveryWayToTheFocusScrollsToTheField()
    {
        Func<ComponentPage, ComponentPage>[] ways =
        [
            page => page.Do("$('c').focus()"),
            page => page.Do("$('l').click()"),
            page => page.Click(30, 10),
            page => page.Key("Tab"),
        ];

        foreach (var focus in ways)
        {
            using var page = Page("<label id=\"l\" for=\"c\">x</label><input id=\"c\">", "l 20,0,100,20 c 20,3050,200,22").Resize(800, 600);

            Assert.Equal("c 2761", focus(page).Ask("focused() + ' ' + at()"));
            Assert.Equal((0d, 2761d), page.Scrolled);
        }
    }

    /// <summary>
    /// Down the page, what is in view does not scroll it. What is partly in view comes in by the edge it is cut off
    /// at, and what is out of view comes to the middle, as far as the page goes, to a whole pixel. What is higher
    /// than the window shows as much as fits, and one that fills it already stays.
    /// </summary>
    [Theory]
    [InlineData(0, 300, 20, 0)]
    [InlineData(0, 748, 20, 0)]
    [InlineData(0, 749, 20, 1)]
    [InlineData(0, 760, 20, 12)]
    [InlineData(0, 760.4, 20.3, 13)]
    [InlineData(0, 767, 20, 19)]
    [InlineData(0, 768, 20, 394)]
    [InlineData(0, 3000, 20, 2626)]
    [InlineData(0, 3000.5, 20.3, 2627)]
    [InlineData(0, 4970, 20, 4232)]
    [InlineData(2000, 1990, 20, 1990)]
    [InlineData(2000, 1981, 20, 1981)]
    [InlineData(2000, 1980, 20, 1606)]
    [InlineData(2000, 1000, 20, 626)]
    [InlineData(2000, 100, 20, 0)]
    [InlineData(0, 500, 768, 500)]
    [InlineData(0, 500, 1000, 500)]
    [InlineData(0, 2000, 1000, 2116)]
    [InlineData(2000, 500, 1000, 616)]
    [InlineData(2000, 1500, 1000, 1732)]
    [InlineData(2000, 1500, 2000, 2000)]
    public void DownThePage(int from, double top, double height, int expected)
    {
        using var page = Page(Button, FormattableString.Invariant($"c 20,{top},100,{height}"));

        Assert.Equal($"{expected}", page.Do($"scrollTo(0, {from}); $('c').focus()").Ask("at()"));
    }

    /// <summary>Across the page, what is partly in view stays as it is, unless it is a text field.</summary>
    [Theory]
    [InlineData("<button id=\"c\">x</button>", 0, 964, 100, "0")]
    [InlineData("<button id=\"c\">x</button>", 0, 1000, 100, "0")]
    [InlineData("<button id=\"c\">x</button>", 0, 1014, 1500, "0")]
    [InlineData("<button id=\"c\">x</button>", 2000, 1910, 100, "0,2000")]
    [InlineData("<button id=\"c\">x</button>", 0, 1024, 100, "0,562")]
    [InlineData("<button id=\"c\">x</button>", 0, 3000, 100, "0,2538")]
    [InlineData("<button id=\"c\">x</button>", 2000, 1000, 100, "0,538")]
    [InlineData("<input id=\"c\">", 0, 964, 100, "0,40")]
    [InlineData("<input id=\"c\">", 0, 1000, 100, "0,76")]
    [InlineData("<input id=\"c\">", 0, 1014, 1500, "0,1014")]
    [InlineData("<input id=\"c\">", 2000, 1910, 100, "0,1910")]
    [InlineData("<input id=\"c\">", 0, 1024, 100, "0,562")]
    [InlineData("<input id=\"c\">", 2000, 1000, 100, "0,538")]
    public void AcrossThePage(string field, int from, int left, int width, string expected)
    {
        using var page = Page(field, $"c {left},100,{width},20");

        Assert.Equal(expected, page.Do($"scrollTo({from}, 0); $('c').focus()").Ask("at()"));
    }

    /// <summary>
    /// <c>preventScroll</c> keeps the page where it is. It is converted as Web IDL has it: anything true counts, and
    /// options that are no object throw before anything happens.
    /// </summary>
    [Theory]
    [InlineData("{ preventScroll: true }", "0 c")]
    [InlineData("{ preventScroll: 'no' }", "0 c")]
    [InlineData("Object.create({ preventScroll: true })", "0 c")]
    [InlineData("Object.assign(function () {}, { preventScroll: true })", "0 c")]
    [InlineData("{ preventScroll: false }", "2626 c")]
    [InlineData("{ preventScroll: '' }", "2626 c")]
    [InlineData("{ preventScroll: undefined }", "2626 c")]
    [InlineData("{}, { preventScroll: true }", "2626 c")]
    [InlineData("null", "2626 c")]
    [InlineData("undefined", "2626 c")]
    [InlineData("[]", "2626 c")]
    [InlineData("5", "TypeError: Failed to execute 'focus' on 'HTMLElement': The provided value is not of type 'FocusOptions'., 0 body")]
    [InlineData("true", "TypeError: Failed to execute 'focus' on 'HTMLElement': The provided value is not of type 'FocusOptions'., 0 body")]
    [InlineData("'x'", "TypeError: Failed to execute 'focus' on 'HTMLElement': The provided value is not of type 'FocusOptions'., 0 body")]
    [InlineData("{ get preventScroll() { throw new Error('mine'); } }", "Error: mine, 0 body")]
    public void AScriptCanKeepThePageWhereItIs(string argument, string expected)
    {
        using var page = Page(Button, "c 20,3000,100,20");

        page.Do($"try {{ $('c').focus({argument}); }} catch (e) {{ note(e.name + ': ' + e.message); }}");
        Assert.Equal(expected, page.Ask("at() + ' ' + focused()"));
    }

    /// <summary>The option is read once and before anything else, also for an element that cannot have the focus or has it.</summary>
    [Fact]
    public void PreventScrollIsReadFirst()
    {
        const string options = "{ get preventScroll() { note('read'); return true; } }";
        using var page = Page("<button id=\"a\">x</button><button id=\"c\">x</button><div id=\"d\">x</div>", "a 20,40,100,20 c 20,3000,100,20 d 20,80,100,20",
            "hear('focus blur', 'a c');");

        page.Do("$('a').focus()").Notes();
        Assert.Equal("read, blur a 0, focus c 0", page.Do($"$('c').focus({options})").Notes());
        Assert.Equal("read", page.Do($"$('c').focus({options})").Notes());
        Assert.Equal("read", page.Do($"$('d').focus({options})").Notes());
    }

    /// <summary>
    /// A press on something scrolls nothing, however much of it is out of view: the user sees where they press. What
    /// a component hands the focus on to need not be there, and is scrolled to.
    /// </summary>
    [Theory]
    [InlineData("<input id=\"c\">", "c 20,755,100,20", 762, "c 0")]
    [InlineData("<button id=\"c\">x</button>", "c 20,755,100,20", 762, "c 0")]
    [InlineData("<div id=\"c\" tabindex=\"0\"><i id=\"i\">x</i></div>", "c 20,100,200,1000 i 30,400,50,20", 410, "c 0")]
    [InlineData("<div id=\"c\" tabindex=\"0\"><i id=\"i\">x</i></div>", "c 20,3000,200,20 i 30,400,50,20", 410, "c 0")]
    [InlineData("<img id=\"i\" usemap=\"#m\"><map name=\"m\"><area id=\"c\" href=\"#x\" coords=\"0,0,200,100\"></map>", "i 20,740,200,100", 760, "c 0")]
    [InlineData("<div id=\"h\"><template shadowrootmode=\"open\" shadowrootdelegatesfocus><i id=\"i\">x</i><input id=\"c\"></template></div>",
        "h 20,100,200,20 i 20,100,100,20 c 30,2100,100,20", 110, "h>c 1726")]
    [InlineData("<div id=\"h\"><template shadowrootmode=\"open\" shadowrootdelegatesfocus><i id=\"i\">x</i><input id=\"c\"></template></div>",
        "h 20,100,200,20 i 20,100,100,20 c 30,755,100,20", 110, "h>c 7")]
    [InlineData("<div id=\"h\"><template shadowrootmode=\"open\" shadowrootdelegatesfocus><input id=\"c\"></template></div>",
        "h 20,100,200,20 c 30,755,100,20", 762, "h>c 0")]
    public void APressDoesNotScrollToWhatIsPressed(string body, string boxes, int y, string expected)
    {
        using var page = Page(body, boxes);

        Assert.Equal(expected, page.Click(40, y).Ask("focused() + ' ' + at()"));
    }

    /// <summary>
    /// The label's click comes first, then the field is scrolled to and gets the focus, and then its own click, as
    /// far as it has to be scrolled to.
    /// </summary>
    [Theory]
    [InlineData("<input id=\"c\">", 3000, "click l 0, focus c 2626, click c 2626")]
    [InlineData("<input type=\"checkbox\" id=\"c\">", 3000, "click l 0, focus c 2626, click c 2626")]
    [InlineData("<button id=\"c\">x</button>", 3000, "click l 0, focus c 2626, click c 2626")]
    [InlineData("<input id=\"c\">", 760, "click l 0, focus c 12, click c 12")]
    [InlineData("<input id=\"c\">", 300, "click l 0, focus c 0, click c 0")]
    [InlineData("<input id=\"c\" disabled>", 3000, "click l 0")]
    public void AClickOnALabelScrollsToItsControl(string control, int top, string expected)
    {
        using var page = Page("<label id=\"l\" for=\"c\">x</label>" + control, $"l 20,10,100,20 c 20,{top},100,20", "hear('click focus', 'l c');");

        Assert.Equal(expected, page.Click(30, 20).Notes());
        Assert.Equal(expected, page.Do("$('c').blur(); scrollTo(0, 0); $('l').click()").Notes());
    }

    /// <summary>What has the focus already is not scrolled to again, neither by <c>focus()</c> nor by its label's <c>click()</c>.</summary>
    [Fact]
    public void WhatHasTheFocusIsNotScrolledTo()
    {
        using var page = Page("<label id=\"l\" for=\"c\">x</label><input id=\"c\">", "l 20,10,100,20 c 20,3000,100,20", "hear('click focus blur', 'l c');");

        page.Do("$('c').focus({ preventScroll: true })").Notes();
        Assert.Equal("0", page.Do("$('c').focus()").Ask("at()"));
        Assert.Equal("click l 0, click c 0", page.Do("$('l').click()").Notes());

        // A press on the label takes the focus away first.
        Assert.Equal("blur c 0, click l 0, focus c 2626, click c 2626", page.Click(30, 20).Notes());
    }

    /// <summary>
    /// The page scrolls after what had the focus has lost it, and before the element hears that it has it. The page
    /// hears of the scroll itself with the next frame, once.
    /// </summary>
    [Fact]
    public void TheScrollComesBeforeTheFocusEvent()
    {
        using var page = Page("<button id=\"a\">x</button><button id=\"c\">x</button>", "a 20,40,100,20 c 20,3000,100,20",
            "hear('blur focusout focus focusin', 'a c'); hear('scroll scrollend', 'document');");

        page.Do("$('a').focus()").Notes();
        Assert.Equal(
            "blur a 0, focusout a 0, focus c 2626, focusin c 2626, after 2626, scroll document 2626, scrollend document 2626",
            page.Do("$('c').focus(); note('after ' + at())").Notes());
    }

    /// <summary>
    /// Where to is worked out when the listeners of what loses the focus have run, and what those have made
    /// unable to have it is not scrolled to and does not get it. A <c>focus</c> listener can scroll on.
    /// </summary>
    [Theory]
    [InlineData("$('a').onblur = function () { scrollTo(0, 2900); };", "blur a 0, focus c 2900, c 2900")]
    [InlineData("$('a').onblur = function () { $('d').focus(); };", "blur a 0, focus d 1626, d 1626")]
    [InlineData("$('a').onblur = function () { $('c').remove(); };", "blur a 0, body 0")]
    [InlineData("$('a').onblur = function () { $('c').style.display = 'none'; };", "blur a 0, body 0")]
    [InlineData("$('a').onblur = function () { $('c').disabled = true; };", "blur a 0, body 0")]
    [InlineData("$('c').onfocus = function () { scrollTo(0, 100); };", "blur a 0, focus c 2626, c 100")]
    public void AListenerCanChangeWhatIsScrolledTo(string script, string expected)
    {
        using var page = Page("<button id=\"a\">x</button><button id=\"c\">x</button><button id=\"d\">x</button>",
            "a 20,40,100,20 c 20,3000,100,20 d 20,2000,100,20", "hear('blur focus', 'a c d');" + script);

        page.Do("$('a').focus()").Notes();
        Assert.Equal(expected, page.Do("$('c').focus()").Ask("focused() + ' ' + at()"));
    }

    /// <summary>
    /// A box that scrolls what is in it, as the user can or only a script, scrolls to the element by the same rule,
    /// and the page then for as much of it as the box shows. One that only clips does not scroll.
    /// </summary>
    [Theory]
    [InlineData("overflow: auto", 100, 1000, 20, "0/910")]
    [InlineData("overflow: auto", 100, 190, 20, "0/10")]
    [InlineData("overflow: auto", 100, 50, 20, "0/0")]
    [InlineData("overflow: auto", 100, 1970, 20, "0/1800")]
    [InlineData("overflow: auto", 3000, 1000, 20, "2716/910")]
    [InlineData("overflow: auto", 3000, 50, 20, "2676/0")]
    [InlineData("overflow: auto", 700, 1000, 20, "416/910")]
    [InlineData("overflow: auto", 700, 50, 30, "12/0")]
    [InlineData("overflow: auto", 100, 1000, 400, "0/1100")]
    [InlineData("overflow: auto", 3000, 1000, 400, "2716/1100")]
    [InlineData("overflow: auto", 700, 0, 400, "132/0")]
    [InlineData("overflow: hidden", 100, 1000, 20, "0/910")]
    [InlineData("overflow-y: scroll", 100, 1000, 20, "0/910")]
    [InlineData("overflow: clip", 100, 1000, 20, "726/0")]
    [InlineData("overflow: auto; scroll-padding: 50px", 100, 170, 20, "0/80")]
    [InlineData("overflow: auto; scroll-padding: 50px", 100, 100, 20, "0/0")]
    [InlineData("overflow: auto; scroll-padding-top: 50px", 100, 1000, 20, "0/885")]
    public void InABoxThatScrolls(string style, int box, int top, int height, string expected)
    {
        using var page = Page($"<div id=\"b\" style=\"{style}\">{Button}<div id=\"fill\"></div></div>",
            $"b 20,{box},300,200 c 30,{box + top},100,{height} fill 20,{box},1,2000");

        Assert.Equal(expected, page.Do("$('c').focus()").Ask("at('b')"));
    }

    /// <summary>A box scrolls across as the page does: to a text field that is partly in view, and to anything out of view.</summary>
    [Theory]
    [InlineData("<button id=\"c\">x</button>", 250, "0/0")]
    [InlineData("<button id=\"c\">x</button>", 1000, "0/0,900")]
    [InlineData("<input id=\"c\">", 250, "0/0,50")]
    public void AcrossABoxThatScrolls(string field, int left, string expected)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: auto\">{field}<div id=\"fill\"></div></div>",
            $"b 20,100,300,200 c {20 + left},150,100,20 fill 20,100,2000,100");

        Assert.Equal(expected, page.Do("$('c').focus()").Ask("at('b')"));
    }

    /// <summary>Boxes in boxes scroll from the inside out, each to what the one in it shows. So does a Tab.</summary>
    [Fact]
    public void InBoxesInBoxes()
    {
        const string body = $"<button id=\"a\">x</button><div id=\"o\" style=\"overflow: auto\"><div id=\"b\" style=\"overflow: auto\">{Button}<div id=\"fillB\"></div></div><div id=\"fillO\"></div></div>";
        using var page = Page(body, "a 20,40,100,20 o 20,3000,400,300 b 30,4000,300,200 c 40,5000,100,20 fillB 30,4000,1,2000 fillO 20,3000,1,2000");

        Assert.Equal("2766/950/910", page.Do("$('c').focus()").Ask("at('o', 'b')"));
        Assert.Equal("a 0/950/910", page.Do("$('a').focus()").Ask("focused() + ' ' + at('o', 'b')"));
        Assert.Equal("c 2766/950/910", page.Do("$('o').scrollTop = $('b').scrollTop = 0").Key("Tab").Ask("focused() + ' ' + at('o', 'b')"));
    }

    /// <summary>
    /// A box scrolls what is laid out in it, which its children need not be: not one that is fixed, nor one placed
    /// absolutely in a box around it.
    /// </summary>
    [Theory]
    [InlineData("position: static", "position: static", "0/910")]
    [InlineData("position: static", "position: absolute", "626/0")]
    [InlineData("position: relative", "position: absolute", "0/910")]
    [InlineData("position: relative", "position: fixed", "0/0")]
    [InlineData("transform: translateX(0)", "position: fixed", "0/910")]
    [InlineData("position: fixed", "position: absolute", "0/910")]
    public void ABoxScrollsWhatIsLaidOutInIt(string box, string field, string expected)
    {
        using var page = Page($"<div id=\"b\" style=\"overflow: auto; {box}\"><div style=\"height: 1000px\"></div><button id=\"c\" style=\"display: block; {field}\">x</button><div style=\"height: 1000px\"></div><div id=\"fill\"></div></div>",
            "b 0,0,300,200 c 0,1000,100,20 fill 0,0,1,2000");

        Assert.Equal(expected, page.Do("$('c').focus()").Ask("at('b')"));
    }

    /// <summary>
    /// A box shows what is in it inside its border. When it gets the focus itself, it is that part of it that comes
    /// into view.
    /// </summary>
    [Fact]
    public void ABorderIsNotScrolledTo()
    {
        using var inside = Page($"<div id=\"b\" style=\"overflow: auto\">{Button}<div id=\"fill\"></div></div>",
            "b 20,100,300,200 b:inside 30,110,280,180 c 40,1110,100,20 fill 30,110,1,2000");
        Assert.Equal("0/920", inside.Do("$('c').focus()").Ask("at('b')"));

        using var itself = Page("<div id=\"c\" tabindex=\"0\" style=\"overflow: auto\"></div>", "c 20,748,100,60 c:inside 30,758,80,40");
        Assert.Equal("30", itself.Do("$('c').focus()").Ask("at()"));
    }

    /// <summary>What is in a frame is scrolled to in the frame, and the page to that, by a script of either and by the user.</summary>
    [Theory]
    [InlineData(100, 1000, "0/910")]
    [InlineData(3000, 1000, "2716/910")]
    [InlineData(3000, 50, "2676/0")]
    [InlineData(700, 1000, "416/910")]
    public void InAFrame(int frame, int top, string expected)
    {
        using var page = Page(
            "<button id=\"a\">x</button><iframe id=\"f\" srcdoc=\"<html id='in'><body><button id='c'>x</button>" +
            "<script>onmessage = function () { document.getElementById('c').focus(); }</script></body></html>\"></iframe>",
            $"a 20,40,100,20 f 20,{frame},300,200 in 20,{frame},300,3000 c 30,{frame + top},100,20");
        const string focused = "$('f').contentDocument.activeElement.id + ' ' + at('f')";
        const string again = "$('a').focus(); $('f').contentWindow.scrollTo(0, 0)";

        Assert.Equal("c " + expected, page.Do("$('f').contentDocument.getElementById('c').focus()").Ask(focused));
        Assert.Equal("c " + expected, page.Do(again).Do("$('f').contentWindow.postMessage('go', '*')").Ask(focused));
        Assert.Equal("c " + expected, page.Do(again).Key("Tab").Ask(focused));
        Assert.Equal("c 0/0", page.Do(again).Do("$('f').contentDocument.getElementById('c').focus({ preventScroll: true })").Ask(focused));
    }

    /// <summary>A label in a frame scrolls the frame, and a Tab out of the frame the page.</summary>
    [Fact]
    public void TheUserInAFrame()
    {
        using var page = Page(
            "<iframe id=\"f\" srcdoc=\"<html id='in'><body><label id='l' for='c'>x</label><input id='c'></body></html>\"></iframe><button id=\"a\">x</button>",
            "f 20,100,300,200 in 20,100,300,3000 l 30,110,100,20 c 30,1100,100,20 a 20,3000,100,20");

        Assert.Equal("f 0/910", page.Click(40, 120).Ask("focused() + ' ' + at('f')"));
        Assert.Equal("a 2626/910", page.Key("Tab").Ask("focused() + ' ' + at('f')"));
    }

    /// <summary>A frame that gets the focus itself is not scrolled to.</summary>
    [Fact]
    public void AFrameItselfIsNotScrolledTo()
    {
        using var page = Page("<iframe id=\"f\" srcdoc=\"<html id='in'><body>x</body></html>\"></iframe>", "f 20,3000,300,200 in 20,3000,300,3000");

        Assert.Equal("f 0/0", page.Do("$('f').focus()").Ask("focused() + ' ' + at('f')"));
    }

    /// <summary>
    /// What is fixed is where it is wherever the page is scrolled to, so nothing scrolls to it. A transform moves an
    /// element, and <c>scroll-margin</c> and <c>scroll-padding</c> leave room around it.
    /// </summary>
    [Theory]
    [InlineData("position: fixed", "", 1000, "1000")]
    [InlineData("position: fixed", "", 100, "1000")]
    [InlineData("transform: translateY(-1900px)", "", 3000, "1000")]
    [InlineData("transform: translateY(2700px)", "", 300, "2626")]
    [InlineData("scroll-margin: 30px", "", 1740, "1022")]
    [InlineData("scroll-margin: 30px", "", 1700, "1000")]
    [InlineData("scroll-margin-top: 100px", "", 3000, "2576")]
    [InlineData("", "html { scroll-padding: 50px }", 1740, "1366")]
    [InlineData("", "html { scroll-padding-top: 100px }", 3000, "2576")]
    public void WhereTheElementIs(string style, string sheet, int top, string expected)
    {
        using var page = Page($"<button id=\"c\" style=\"{style}\">x</button>", $"c 20,{top},100,20", head: $"<style>{sheet}</style>");

        Assert.Equal(expected, page.Do("scrollTo(0, 1000); $('c').focus()").Ask("at()"));
    }

    /// <summary>
    /// A text area is scrolled to by the line its caret is on, or the lines selected in it, and an editing host by its
    /// first: how much of the rest shows does not matter.
    /// </summary>
    [Theory]
    [InlineData("<textarea id=\"c\"></textarea>", "", "c 20,3000,200,100", "2626")]
    [InlineData("<textarea id=\"c\"></textarea>", "", "c 20,3000,200,1500", "2626")]
    [InlineData("<textarea id=\"c\"></textarea>", "", "c 20,740,200,100", "0")]
    [InlineData("<textarea id=\"c\"></textarea>", "", "c 20,768,200,100", "394")]
    [InlineData("<textarea id=\"c\"></textarea>", "", "c 984,300,100,100", "0")]
    [InlineData("<textarea id=\"c\"></textarea>", "", "c 1024,300,100,100", "0,513")]
    [InlineData("<textarea id=\"c\">1\n2\n3\n4\n5</textarea>", "$('c').setSelectionRange(4, 4)", "c 20,3000,200,200", "2666")]
    [InlineData("<textarea id=\"c\">1\n2\n3\n4\n5</textarea>", "$('c').setSelectionRange(4, 4)", "c 20,738,200,200", "404")]
    [InlineData("<textarea id=\"c\">1\n2\n3\n4\n5</textarea>", "$('c').setSelectionRange(2, 7)", "c 20,3000,200,200", "2666")]
    [InlineData("<textarea id=\"c\">1\n2\n3\n4\n5</textarea>", "$('c').setSelectionRange(2, 6)", "c 20,3000,200,200", "2656")]
    [InlineData("<textarea id=\"c\">1\n2\n3\n4\n5</textarea>", "$('c').setSelectionRange(0, 7)", "c 20,738,200,200", "50")]
    [InlineData("<div id=\"c\" contenteditable>1<br>2<br>3</div>", "", "c 20,3000,200,100", "2626")]
    [InlineData("<div id=\"c\" contenteditable>1<br>2<br>3</div>", "", "c 20,3000,200,1500", "2626")]
    [InlineData("<div id=\"c\" contenteditable>1<br>2<br>3</div>", "", "c 20,740,200,100", "0")]
    public void ByTheLineOfTheCaret(string field, string select, string box, string expected)
    {
        using var page = Page(field, box, head: "<style>#c { line-height: 20px }</style>");

        Assert.Equal(expected, page.Do($"{select}; $('c').focus()").Ask("at()"));
    }

    /// <summary>
    /// A row of a table has no box of its own in the layout, or an empty one at the top of the page: it is scrolled to
    /// where its cells are.
    /// </summary>
    [Theory]
    [InlineData("t 0,3050,100,50 d 0,3050,100,50")]
    [InlineData("t 0,3050,100,50 d 0,3050,100,50 c 0,0,0,0")]
    public void ARowIsWhereItsCellsAre(string boxes)
    {
        using var page = Page("<table id=\"t\" style=\"border-spacing: 0\"><tr id=\"c\" tabindex=\"0\" style=\"position: static\"><td id=\"d\" style=\"position: static\">x</td></tr></table>", boxes);

        Assert.Equal("c 2691", page.Do("$('c').focus()").Ask("focused() + ' ' + at()"));
    }

    /// <summary>
    /// An area of an image map has no box: it is scrolled to as its image is, with what scrolls that, wherever the area is on
    /// it and the map is in the page.
    /// </summary>
    [Theory]
    [InlineData("i 20,3000,200,100", "", "c 2666/0")]
    [InlineData("i 20,740,200,100", "", "c 72/0")]
    [InlineData("i 20,740,200,100", "scroll-margin: 30px", "c 102/0")]
    [InlineData("i 20,300,200,100", "", "c 0/0")]
    [InlineData("i 900,300,200,100", "", "c 0/0")]
    public void AnAreaIsWhereItsImageIs(string image, string style, string expected)
    {
        using var page = Page(
            "<button id=\"a\">x</button><div id=\"b\" style=\"overflow: auto\"><div id=\"fill\"></div><map name=\"m\"><area id=\"c\" href=\"#x\" coords=\"0,80,20,100\"></map></div>" +
            $"<img id=\"i\" usemap=\"#m\" style=\"{style}\">", "a 20,40,100,20 b 20,100,300,200 fill 20,100,1,2000 " + image);

        Assert.Equal(expected, page.Do("$('c').focus()").Ask("focused() + ' ' + at('b')"));
        page.Do("$('a').focus(); scrollTo(0, 0)");
        Assert.Equal(expected, page.Key("Tab").Ask("focused() + ' ' + at('b')"));
    }

    /// <summary>
    /// The control a form that is not valid shows the user comes to the nearest edge, not the middle, across too, and
    /// before anything loses the focus. It is shown when it has the focus already as well.
    /// </summary>
    [Theory]
    [InlineData("c 20,3000,100,20", 0, "blur a 2252, focus c 2252, c 2252")]
    [InlineData("c 20,760,100,20", 0, "blur a 12, focus c 12, c 12")]
    [InlineData("c 20,300,100,20", 0, "blur a 0, focus c 0, c 0")]
    [InlineData("c 20,1000,100,20", 2000, "blur a 1000, focus c 1000, c 1000")]
    [InlineData("c 20,1990,100,20", 2000, "blur a 1990, focus c 1990, c 1990")]
    [InlineData("c 20,1000,100,1000", 0, "blur a 1000, focus c 1000, c 1000")]
    [InlineData("c 990,300,100,20", 0, "blur a 0,66, focus c 0,66, c 0,66")]
    [InlineData("c 3000,3000,100,20", 0, "blur a 2252,2076, focus c 2252,2076, c 2252,2076")]
    public void AnInvalidControlIsScrolledTo(string box, int from, string expected)
    {
        using var page = Page("<button id=\"a\">x</button><form id=\"form\"><input id=\"c\" required><button id=\"s\">x</button></form>",
            "a 20,40,100,20 s 20,80,100,20 " + box, "hear('blur focus', 'a c');");

        foreach (var show in new[] { "$('form').reportValidity()", "$('c').reportValidity()", "$('form').requestSubmit()", "$('s').click()" })
        {
            page.Do($"$('a').focus(); scrollTo(0, {from})").Notes();
            Assert.Equal(expected, page.Do(show).Ask("focused() + ' ' + at()"));
        }
    }

    /// <summary>
    /// The control shown is the first that can have the focus and whose <c>invalid</c> was not cancelled: a hidden one
    /// was focused all the same before. A <c>checkValidity()</c> shows nothing.
    /// </summary>
    [Theory]
    [InlineData("$('form').reportValidity()", "", "c 2252")]
    [InlineData("$('form').reportValidity()", "$('c').focus({ preventScroll: true })", "c 2252")]
    [InlineData("$('form').reportValidity()", "$('c').style.display = 'none'", "d 3252")]
    [InlineData("$('form').reportValidity()", "$('c').addEventListener('invalid', function (e) { e.preventDefault(); })", "d 3252")]
    [InlineData("$('form').reportValidity()", "document.addEventListener('invalid', function (e) { e.preventDefault(); }, true)", "body 0")]
    [InlineData("$('c').reportValidity()", "$('c').style.display = 'none'", "body 0")]
    [InlineData("$('form').checkValidity()", "", "body 0")]
    public void WhichInvalidControlIsShown(string show, string before, string expected)
    {
        using var page = Page("<form id=\"form\"><input id=\"c\" required><input id=\"d\" required></form>", "c 20,3000,100,20 d 20,4000,100,20");

        Assert.Equal(expected, page.Do(before).Do($"note({show})").Ask("focused() + ' ' + at()").Replace("false, ", "", StringComparison.Ordinal));
    }

    /// <summary>The user who presses a form's button, or Enter in one of its fields, sees the field that is missing.</summary>
    [Fact]
    public void AFormThatIsNotSubmittedShowsWhy()
    {
        const string body = "<form id=\"form\"><input id=\"e\"><div id=\"b\" style=\"overflow: auto\"><input id=\"c\" required><div id=\"fill\"></div></div><button id=\"s\">x</button></form>";
        const string boxes = "e 20,40,100,20 s 20,80,100,20 b 20,3000,300,200 c 30,4000,100,20 fill 20,3000,1,2000";
        using var page = Page(body, boxes, "hear('submit', 'form');");

        Assert.Equal("c 2432/820", page.Click(30, 90).Ask("focused() + ' ' + at('b')"));
        page.Do("$('b').scrollTop = 0; scrollTo(0, 0)");
        Assert.Equal("c 2432/820", page.Click(30, 50).Key("Enter").Ask("focused() + ' ' + at('b')"));
    }

    /// <summary>
    /// What a dialog or a popover gives the focus back to as it closes is not scrolled to, by a script or by Escape: the
    /// page stays where the user is.
    /// </summary>
    [Theory]
    [InlineData("<dialog id=\"g\" style=\"position: fixed\"><button id=\"c\">x</button></dialog>", "$('g').showModal()", "$('g').close()")]
    [InlineData("<dialog id=\"g\" style=\"position: fixed\"><button id=\"c\">x</button></dialog>", "$('g').showModal()", null)]
    [InlineData("<dialog id=\"g\" style=\"position: fixed\"><button id=\"c\">x</button></dialog>", "$('g').show()", "$('g').close()")]
    [InlineData("<div id=\"g\" popover style=\"position: fixed\"><button id=\"c\" autofocus>x</button></div>", "$('g').showPopover()", "$('g').hidePopover()")]
    [InlineData("<div id=\"g\" popover style=\"position: fixed\"><button id=\"c\" autofocus>x</button></div>", "$('g').showPopover()", null)]
    public void ClosingADialogDoesNotScroll(string dialog, string open, string? close)
    {
        using var page = Page("<button id=\"a\">x</button>" + dialog, "a 20,40,100,20 g 300,100,200,200 c 310,110,100,20");

        Assert.Equal("c 2000", page.Do($"$('a').focus(); {open}; scrollTo(0, 2000)").Ask("focused() + ' ' + at()"));
        Assert.Equal("a 2000", (close is null ? page.Key("Escape") : page.Do(close)).Ask("focused() + ' ' + at()"));
    }

    /// <summary>
    /// What is in a modal dialog or a popover is laid out in the window, wherever that is in the page: neither the
    /// page nor a box around the dialog scrolls to it. A dialog that is not modal is a part of the page, and of a box
    /// around it only when that positions it. No position is declared for any of them: the user agent's sheet gives
    /// them theirs.
    /// </summary>
    [Theory]
    [InlineData("<dialog id=\"g\" STYLE>", "</dialog>", "$('g').showModal()", "position: relative", "position: static", "1000/0")]
    [InlineData("<dialog id=\"g\" STYLE>", "</dialog>", "$('g').showModal()", "position: relative", "position: absolute", "1000/0")]
    [InlineData("<div id=\"g\" popover STYLE>", "</div>", "$('g').showPopover()", "position: relative", "position: static", "1000/0")]
    [InlineData("<div id=\"g\" popover STYLE>", "</div>", "$('g').showPopover()", "position: relative", "position: absolute", "1000/0")]
    [InlineData("<dialog id=\"g\" STYLE>", "</dialog>", "$('g').show()", "position: static", "position: static", "2716/0")]
    [InlineData("<dialog id=\"g\" STYLE>", "</dialog>", "$('g').show()", "position: static", "position: absolute", "2716/0")]
    [InlineData("<dialog id=\"g\" STYLE>", "</dialog>", "$('g').show()", "position: relative", "position: absolute", "0/3000")]
    public void InADialog(string start, string end, string open, string box, string field, string expected)
    {
        using var page = Page(
            $"<div id=\"b\" style=\"overflow: auto; {box}\">{start.Replace("STYLE", "style=\"margin: 0; padding: 0; border: 0\"", StringComparison.Ordinal)}" +
            $"<div style=\"height: 3090px\"></div><button id=\"c\" style=\"display: block; {field}\">x</button>{end}<div id=\"fill\"></div></div>",
            "b 0,0,300,200 c 0,3090,100,20 fill 0,0,1,4000");

        Assert.Equal(expected, page.Do($"scrollTo(0, 1000); {open}; $('c').focus()").Ask("at('b')"));
    }

    /// <summary>
    /// A modal dialog and a popover scroll what does not fit in them by the user agent's sheet, so a Tab scrolls them to
    /// a button further down, and back, with the page behind them where it was.
    /// </summary>
    [Theory]
    [InlineData("<dialog id=\"g\" style=\"position: fixed\">", "</dialog>", "$('g').showModal()")]
    [InlineData("<div id=\"g\" popover style=\"position: fixed\">", "</div>", "$('g').showPopover(); $('a').focus()")]
    public void ADialogScrollsToWhatIsInIt(string start, string end, string open)
    {
        using var page = Page($"{start}<button id=\"a\">x</button>{Button}<div id=\"fill\"></div>{end}",
            "g 0,0,300,600 a 20,10,100,20 c 20,3000,100,20 fill 0,0,1,4000");

        Assert.Equal("a 1000/0", page.Do($"scrollTo(0, 1000); {open}").Ask("focused() + ' ' + at('g')"));
        Assert.Equal("c 1000/2710", page.Key("Tab").Ask("focused() + ' ' + at('g')"));
        Assert.Equal("a 1000/0", page.Key("Tab", shift: true).Ask("focused() + ' ' + at('g')"));
    }

    /// <summary>An input that says how wide it is by its <c>size</c> is no list box: it is scrolled to with its border, like any other.</summary>
    [Theory]
    [InlineData("<input id=\"c\">")]
    [InlineData("<input id=\"c\" size=\"20\">")]
    public void AnInputWithASize(string field)
    {
        using var page = Page(field, "c 20,760,200,40 c:inside 30,770,180,20");

        Assert.Equal("32", page.Do("$('c').focus()").Ask("at()"));
    }

    /// <summary>With <c>scroll-behavior: smooth</c> the page goes there over some frames, and arrives.</summary>
    [Fact]
    public void ASmoothScrollArrives()
    {
        using var page = Page(Button, "c 20,3000,100,20", "document.documentElement.style.scrollBehavior = 'smooth';");

        Assert.Equal("true", page.Ask("($('c').focus(), scrollY < 2626)"));
        page.Do("setTimeout(function () { note(at()); }, 2000)");
        Assert.Equal((0d, 2626d), page.Scrolled);
    }
}
