using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A <c>&lt;details&gt;</c>, opened and closed at its <c>&lt;summary&gt;</c>, by a click, a key or a script, and told of.
/// </summary>
/// <remarks>
/// <b>It could not be opened.</b> A click on the summary fired its events and did nothing else, and no
/// <c>toggle</c> was ever fired, whoever opened one.
/// </remarks>
public class DetailsTests
{
    private const string Boxes = "s 0,0,100,50 x 50,0,40,40 d 0,0,300,100 p 0,60,100,30 t 0,100,100,50";

    private const string Told = "document.addEventListener('toggle', function (e) { note(nameOf(e.target) + ' ' + e.oldState + '>' + e.newState); }, true);";

    private static string Details(string summary = "x", string attributes = "") =>
        $"<details id=\"d\" {attributes}><summary id=\"s\">{summary}</summary><p id=\"p\">x</p></details>";

    /// <summary>A click on the summary opens it once its listeners have run, and the next one closes it. The change is told in a task.</summary>
    [Fact]
    public void AClickOpensAndClosesIt()
    {
        using var page = new ComponentPage(Details(), Boxes,
            "['s', 'd'].forEach(function (id) { $(id).addEventListener('click', function () { note('click ' + id + ' ' + $('d').open); }); });" +
            "$('d').addEventListener('toggle', function (e) { note([e.constructor.name, e.oldState, e.newState, e.bubbles, e.cancelable, e.composed, e.isTrusted].join(' ')); });");

        Assert.Equal("click s false, click d false, ToggleEvent closed open false false false true, true s", page.Click(10, 45).Ask("$('d').open + ' ' + focused()"));
        Assert.Equal("click s true, click d true, ToggleEvent open closed false false false true, false null", page.Click(10, 45).Ask("$('d').open + ' ' + $('d').getAttribute('open')"));
        Assert.Equal("click s false, click d false, true, ToggleEvent closed open false false false true", page.Do("$('s').click(); note($('d').open)").Notes());

        // On what it shows, no click does anything to it.
        Assert.Equal("click d true, true", page.Click(10, 70).Ask("$('d').open"));
    }

    /// <summary>Enter and the space bar click a focused summary.</summary>
    [Fact]
    public void KeysOpenItToo()
    {
        using var page = new ComponentPage(Details(), Boxes, "listen('click', 's');" + Told);

        Assert.Equal("click s:s, d closed>open", page.Do("$('s').focus()").Key("Enter").Notes());
        Assert.Equal("click s:s, d open>closed", page.Key(" ").Notes());
        Assert.Equal("false", page.Do("$('s').addEventListener('keydown', function (e) { e.preventDefault(); })").Key("Enter").Ask("$('d').open"));
    }

    /// <summary>
    /// What a click in the summary does something to itself, or takes text, keeps it, and so does a label, for something
    /// or for nothing. Anything else in the summary is a part of it, also when it can have the focus.
    /// </summary>
    [Theory]
    [InlineData("<button id=\"x\">x</button>", false)]
    [InlineData("<button><b id=\"x\">x</b></button>", false)]
    [InlineData("<a id=\"x\" href=\"#a\">x</a>", false)]
    [InlineData("<input type=\"checkbox\" id=\"x\">", false)]
    [InlineData("<input id=\"x\">", false)]
    [InlineData("<select id=\"x\"><option>1</select>", false)]
    [InlineData("<textarea id=\"x\"></textarea>", false)]
    [InlineData("<label id=\"x\">x</label>", false)]
    [InlineData("<summary id=\"x\">x</summary>", false)]
    [InlineData("<b id=\"x\">x</b>", true)]
    [InlineData("<b id=\"x\" tabindex=\"0\">x</b>", true)]
    [InlineData("<h2 id=\"x\">x</h2>", true)]
    [InlineData("<a id=\"x\">x</a>", true)]
    [InlineData("<meter id=\"x\"></meter>", true)]
    public void WhatIsInASummaryCanKeepItsClick(string inner, bool opens)
    {
        using var page = new ComponentPage(Details(inner), Boxes);

        Assert.Equal(opens ? "true" : "false", page.Click(60, 10).Ask("$('d').open"));
    }

    /// <summary>The first summary among the children is the one, wherever it is among them, and no other opens anything.</summary>
    [Theory]
    [InlineData("<details id=\"d\"><p>x</p><summary id=\"s\">x</summary></details>", true)]
    [InlineData("<details id=\"d\"><summary>x</summary><summary id=\"s\">x</summary></details>", false)]
    [InlineData("<details id=\"d\"><div><summary id=\"s\">x</summary></div></details>", false)]
    [InlineData("<details id=\"d\"></details><summary id=\"s\">x</summary>", false)]
    public void TheFirstSummaryOpensIt(string body, bool opens)
    {
        using var page = new ComponentPage(body);

        Assert.Equal(opens ? "true" : "false", page.Do("$('s').click()").Ask("$('d').open"));
        Assert.Equal(opens ? "s" : "body", page.Do("$('s').focus()").Ask("focused()"));
    }

    /// <summary>
    /// A cancelled click opens nothing. What a listener does comes first: one that opens it has the click close it again,
    /// and one that takes the summary away leaves nothing to open.
    /// </summary>
    [Fact]
    public void AListenerComesFirst()
    {
        using (var page = new ComponentPage(Details(), Boxes, Told + "$('s').addEventListener('click', function (e) { e.preventDefault(); });"))
            Assert.Equal("false", page.Click(10, 45).Ask("$('d').open"));

        using (var page = new ComponentPage(Details(), Boxes, Told + "$('s').addEventListener('click', function (e) { $('d').open = true; });"))
            Assert.Equal("d closed>closed, false", page.Click(10, 45).Ask("$('d').open"));

        using (var page = new ComponentPage(Details(), Boxes, Told + "$('s').addEventListener('click', function (e) { $('s').remove(); });"))
            Assert.Equal("false", page.Click(10, 45).Ask("$('d').open"));

        using (var page = new ComponentPage(Details("<b id=\"x\">x</b>"), Boxes, Told))
        {
            Assert.Equal("false", page.Do("$('s').dispatchEvent(new Event('click', { bubbles: true })); $('x').dispatchEvent(new MouseEvent('click')); $('d').click()").Ask("$('d').open"));
            Assert.Equal("d closed>open, true", page.Do("$('x').dispatchEvent(new MouseEvent('click', { bubbles: true }))").Ask("$('d').open"));
        }
    }

    /// <summary>
    /// Every change is told, whoever made it, once for those made in one go: from what it was before them to what it is
    /// after. Another value of the attribute is no change.
    /// </summary>
    [Fact]
    public void EveryChangeIsTold()
    {
        using var page = new ComponentPage(Details() + "<div id=\"w\"></div>", Boxes, Told);

        Assert.Equal("d closed>open", page.Do("$('d').open = true").Notes());
        Assert.Equal(string.Empty, page.Do("$('d').open = true; $('d').setAttribute('open', 'open')").Notes());
        Assert.Equal("d open>closed", page.Do("$('d').removeAttribute('open')").Notes());
        Assert.Equal("d closed>closed", page.Do("$('d').open = true; $('d').open = false").Notes());
        Assert.Equal("d closed>open", page.Do("$('d').open = true; $('d').open = false; $('d').toggleAttribute('open')").Notes());

        // One that comes open is told of once, and not again when it is moved.
        Assert.Equal("e closed>open", page.Do("$('w').innerHTML = '<div><details id=\"e\" open><summary>x</summary></details></div>'").Notes());
        Assert.Equal(string.Empty, page.Do("$('w').append($('e'))").Notes());

        // Nor is one a script opened before it put it in.
        page.Do("made = document.createElement('details'); made.open = true").Notes();
        Assert.Equal(string.Empty, page.Do("$('w').append(made)").Notes());
    }

    /// <summary>One that is open in the page is told of as well, also to the handler it has there.</summary>
    [Fact]
    public void OneOpenInThePageIsTold()
    {
        using var page = new ComponentPage(
            "<details id=\"d\" open ontoggle=\"told = (window.told || '') + event.oldState + '>' + event.newState + ' '\"><summary>x</summary></details><details><summary>x</summary></details>");

        Assert.Equal("closed>open", page.Ask("told.trim()"));
        Assert.Equal("closed>open open>closed", page.Do("$('d').open = false").Ask("told.trim()"));
        Assert.Equal("handler", page.Do("$('d').ontoggle = function () { note('handler'); }; $('d').open = true").Notes());
    }

    /// <summary>
    /// Of those with one name the last one opened is open, at once, and the others are told of after it. A name is one
    /// for its tree and its letter case, and an empty one is none.
    /// </summary>
    [Fact]
    public void OneOfAGroupIsOpen()
    {
        static string Member(string id, string name, string open = "") => $"<details id=\"{id}\" name=\"{name}\" {open}><summary id=\"{id}s\">x</summary></details>";
        const string script = Told + "function open() { return ['a', 'b', 'c', 'e', 'f', 'k', 'i'].filter(function (id) { return $(id) && $(id).open; }).join(' '); }";

        using var page = new ComponentPage(
            Member("a", "g") + Member("b", "g", "open") + Member("c", "g") + Member("e", "G", "open") + Member("f", "", "open") + Member("k", "") + $"<x-c id=\"h\">{Tree(Member("i", "g", "open"))}</x-c>",
            "as 0,0,50,50 cs 60,0,50,50", script);
        page.Notes();

        Assert.Equal("a closed>open, b open>closed, a e f i", page.Click(10, 10).Ask("open()"));
        Assert.Equal("c e f i, c closed>open, a open>closed", page.Do("$('c').setAttribute('open', ''); note(open())").Notes());
        Assert.Equal("c open>closed, e f i", page.Click(70, 10).Ask("open()"));
        Assert.Equal("k closed>open, e f k i", page.Do("$('k').open = true").Ask("open()"));
        page.Do("$('k').remove()").Notes();
        Assert.Equal("a e f i, c e f i, b e f i, a closed>closed, b closed>open, c closed>closed",
            page.Do("['a', 'c', 'b'].forEach(function (id) { $(id).open = true; note(open()); })").Notes());
    }

    /// <summary>One that comes into a group open, or into the page, closes itself when another one is.</summary>
    [Fact]
    public void OneThatComesIntoAGroupClosesItself()
    {
        using (var page = new ComponentPage("<details id=\"a\" name=\"g\" open></details><details id=\"b\" name=\"g\" open></details><details id=\"c\" open></details><div id=\"w\"></div>", script:
            "function open() { return ['a', 'b', 'c', 'e', 'f'].filter(function (id) { return $(id) && $(id).open; }).join(' '); }"))
        {
            Assert.Equal("a c", page.Ask("open()"));
            Assert.Equal("a", page.Do("$('c').setAttribute('name', 'g')").Ask("open()"));
            Assert.Equal("a", page.Do("var e = document.createElement('details'); e.id = 'e'; e.setAttribute('name', 'g'); e.open = true; $('w').append(e)").Ask("open()"));
            Assert.Equal("a e", page.Do("$('w').innerHTML = '<details id=\"e\" name=\"k\" open></details><details id=\"f\" name=\"k\" open></details>'").Ask("open()"));
        }
    }

    /// <summary>
    /// What a closed one hides takes no focus, by a script or by Tab, however deep it is, and loses it when it closes. Its
    /// summary keeps it.
    /// </summary>
    [Fact]
    public void WhatItHidesTakesNoFocus()
    {
        using var page = new ComponentPage(
            "<input id=\"o\"><details id=\"d\"><summary id=\"s\">x</summary><input id=\"a\"><details id=\"e\" open><summary id=\"t\">x</summary><input id=\"b\"></details></details><input id=\"q\">");

        Assert.Equal("o", page.Do("$('o').focus(); $('a').focus(); $('b').focus(); $('t').focus()").Ask("focused()"));
        foreach (var stop in new[] { "s", "q" })
            Assert.Equal(stop, page.Key("Tab").Ask("focused()"));

        page.Do("$('d').open = true; $('s').focus()");
        foreach (var stop in new[] { "a", "t", "b", "q" })
            Assert.Equal(stop, page.Key("Tab").Ask("focused()"));

        Assert.Equal("blur b:b, body", page.Do("$('b').focus(); listen('blur', 'b')").Do("$('d').open = false").Ask("focused()"));
    }

    /// <summary>The page is drawn again when one opens and when it closes, in a component as well, and what it looks like then follows.</summary>
    [Fact]
    public void ThePageIsDrawnAgain()
    {
        const string head = "<style>#p { color: rgb(0, 0, 255) } details[open] #p { color: rgb(255, 0, 0) }</style>";
        using (var page = new ComponentPage(Details(), Boxes, head: head))
        {
            Assert.Equal("rgb(0, 0, 255)", page.Ask("getComputedStyle($('p')).color"));
            Assert.Equal("rgb(255, 0, 0)", page.Click(10, 45).Ask("getComputedStyle($('p')).color"));
            Assert.Matches("<details id=\"d\"[^>]* open", page.Rendered);
            Assert.Equal("rgb(0, 0, 255)", page.Click(10, 45).Ask("getComputedStyle($('p')).color"));
        }

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree(Details($"<x-i id=\"x\">{Tree("<b id=\"i\">x</b>")}</x-i>"))}</x-c>", Boxes + " h 0,0,300,100 i 50,0,40,40"))
        {
            page.Click(60, 10);
            Assert.Matches("<details id=\"d\"[^>]* open", page.Rendered);

            // The first click moved the focus too. The second one closes it and does nothing else.
            var open = page.RenderVersion;
            page.Click(60, 10);
            Assert.NotEqual(open, page.RenderVersion);
            Assert.DoesNotMatch("<details id=\"d\"[^>]* open", page.Rendered);
        }
    }
}
