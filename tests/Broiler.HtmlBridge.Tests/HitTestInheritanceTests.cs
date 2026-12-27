using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What an element inherits decides whether it is hit: its <c>pointer-events</c>, and its <c>visibility</c>, which
/// decides whether it can have the focus too. It inherits them from what it is drawn in, also through a component.
/// </summary>
/// <remarks>
/// <b>Only an element's own <c>pointer-events</c> counted</b>, so what is in a layer that lets the pointer through
/// still caught it. <b>And anything hidden around an element hid it</b>, also when it was made visible itself.
/// </remarks>
public class HitTestInheritanceTests
{
    private const string Clicks = "document.addEventListener('click', function (e) { note(nameOf(e.composedPath()[0])); });";

    /// <summary>
    /// The places to be in something that is styled: on a page; in a component that is, in one that is in something that
    /// is, and in such a part of one; and in the slot of a component that is.
    /// </summary>
    private static readonly string[] Places =
    [
        "<div id=\"w\" STYLE>INNER</div>",
        $"<x-c id=\"w\" STYLE>{Tree("INNER")}</x-c>",
        $"<div id=\"w\" STYLE><x-c id=\"h\">{Tree("<div style=\"visibility: inherit; pointer-events: inherit\">INNER</div>")}</x-c></div>",
        $"<x-c id=\"h\">{Tree("<div id=\"w\" STYLE>INNER</div>")}</x-c>",
        $"<x-c id=\"w\" STYLE>{Tree("<slot></slot>")}INNER</x-c>",
    ];

    /// <summary><paramref name="inner"/> in each of the places, with <paramref name="style"/> around it.</summary>
    private static IEnumerable<string> InEachPlace(string style, string inner) =>
        Places.Select(place => place.Replace("STYLE", $"style=\"{style}\"", StringComparison.Ordinal).Replace("INNER", inner, StringComparison.Ordinal));

    /// <summary>
    /// In something that lets the pointer through, or that is hidden, an element is hit when it has another value of its
    /// own, an <c>initial</c> too, and not when that says to inherit. Nothing brings it back in what is not displayed.
    /// </summary>
    /// <param name="around">The style of what the elements are in, which lies half over a paragraph.</param>
    /// <param name="own">Their own styles, separated by bars.</param>
    /// <param name="hit">What is hit where each of them is over the paragraph: that, or the element, by its number.</param>
    [Theory]
    [InlineData("pointer-events: none", "|pointer-events: auto|pointer-events: initial !important|pointer-events: ALL|pointer-events: inherit|pointer-events: unset", "p 1 2 3 p p")]
    [InlineData("visibility: hidden", "|visibility: visible !important|visibility: initial|visibility: collapse|visibility: inherit|visibility: unset", "p 1 2 p p p")]
    [InlineData("visibility: collapse", "|visibility: visible", "p 1")]
    [InlineData("visibility: Hidden; pointer-events: None", "visibility: visible|pointer-events: auto|visibility: visible; pointer-events: auto", "p p 2")]
    [InlineData("display: none", "|visibility: visible; pointer-events: auto", "p p")]
    public void WhatIsInheritedDecidesWhatIsHit(string around, string own, string hit)
    {
        var elements = own.Split('|').Select(static (style, i) => (Html: $"<b id=\"{i}\" style=\"{style}\">x</b>", Box: $"{i} {i * 50},0,50,200")).ToList();
        var expected = string.Join(", ", hit.Split(' ').Append("p").Select(static what => what == "p" ? "p, html" : $"{what}, {what}"));
        foreach (var body in InEachPlace(around, string.Concat(elements.Select(static element => element.Html))))
        {
            using var page = new ComponentPage($"<p id=\"p\">x</p>{body}", "p 0,0,500,100 w 0,0,400,200 " + string.Join(' ', elements.Select(static element => element.Box)), Clicks);

            // Over the paragraph and below it, where only the root is behind them, and at last beside them all.
            for (var i = 0; i <= elements.Count; i++)
                page.Click(i * 50 + 10, 10).Click(i * 50 + 10, 150);
            Assert.Equal((body, expected), (body, page.Notes()));
        }
    }

    /// <summary>
    /// The nearest value counts, wherever it comes from: a rule, a <c>style</c>, a script that changes one. The pointer
    /// hovers what it hits, with all that is in, and nothing of what it goes through.
    /// </summary>
    [Fact]
    public void TheNearestValueCounts()
    {
        using var page = new ComponentPage(
            "<p id=\"p\">x</p><div id=\"a\" class=\"off\"><div id=\"b\" class=\"on\"><div id=\"c\" class=\"off\"><i id=\"i\">x</i></div></div></div>",
            "p 0,0,500,200 a 0,0,200,100 b 0,0,150,100 c 0,0,100,100 i 0,0,50,50",
            Clicks + "function hovered() { return ['p', 'a', 'b', 'c', 'i'].filter(function (id) { return $(id).matches(':hover'); }).join(' '); }",
            "<style>.off { pointer-events: none; visibility: hidden } .on { pointer-events: initial; visibility: initial }</style>");

        Assert.Equal("a b", page.Move(10, 10).Ask("hovered()"));
        Assert.Equal("p", page.Move(170, 10).Ask("hovered()"));
        Assert.Equal("b, b, p", page.Click(10, 10).Click(70, 10).Click(170, 10).Notes());

        page.Do("$('i').style.visibility = 'visible'");
        Assert.Equal("b", page.Click(10, 10).Notes());
        page.Do("$('i').style.pointerEvents = 'auto'");
        Assert.Equal("i, a b c i", page.Click(10, 10).Ask("hovered()"));
        page.Do("$('b').className = ''; $('i').style.pointerEvents = ''");
        Assert.Equal("p, p", page.Click(10, 10).Click(120, 10).Notes());
    }

    /// <summary>
    /// The root is hit where nothing else is, whatever it is given itself, and hands that on like anything else.
    /// </summary>
    [Theory]
    [InlineData("pointer-events: none", "pointer-events: auto")]
    [InlineData("visibility: hidden", "visibility: visible")]
    public void TheRootIsHitWhateverItIsGiven(string root, string own)
    {
        using var page = new ComponentPage($"<b id=\"a\">x</b><b id=\"b\" style=\"{own}\">x</b>", "a 0,0,50,50 b 50,0,50,50",
            Clicks + $"document.documentElement.setAttribute('style', '{root}');" +
            "function at(x, y) { return nameOf(document.elementFromPoint(x, y)) + '=' + document.elementsFromPoint(x, y).map(nameOf).join('<'); }");

        Assert.Equal("html, html=html", page.Click(10, 10).Ask("at(10, 10)"));
        Assert.Equal("b, b=b<html", page.Click(60, 10).Ask("at(60, 10)"));
        Assert.Equal("html, html=html", page.Click(200, 200).Ask("at(200, 200)"));
    }

    /// <summary>
    /// The backdrop of a modal dialog inherits from the dialog: when that lets the pointer through, a press beside it does
    /// not come to the dialog, nor to the page, which is still blocked.
    /// </summary>
    [Fact]
    public void ABackdropLetsThePointerThroughWithItsDialog()
    {
        using var page = new ComponentPage(
            "<button id=\"o\">x</button><div id=\"w\" style=\"pointer-events: none\"><dialog id=\"d\"><button id=\"a\">x</button><button id=\"b\" style=\"pointer-events: auto\">x</button></dialog></div>",
            "o 0,200,50,50 d 0,0,200,100 a 0,0,50,50 b 60,0,50,50", Clicks);

        page.Do("$('d').showModal()");
        Assert.Equal("html, b, html, html", page.Click(10, 10).Click(70, 10).Click(150, 10).Click(10, 210).Notes());
        page.Do("$('w').style.pointerEvents = ''");
        Assert.Equal("a, b, d, d", page.Click(10, 10).Click(70, 10).Click(150, 10).Click(10, 210).Notes());
    }

    /// <summary>The text of a component inherits from the slot that shows it. When that is not hit the component is.</summary>
    [Theory]
    [InlineData("", "s")]
    [InlineData("pointer-events: none", "h")]
    [InlineData("visibility: hidden", "h")]
    [InlineData("display: none", "h")]
    public void TheTextOfAComponentInheritsFromItsSlot(string around, string hit)
    {
        using var page = new ComponentPage($"<x-c id=\"h\">{Tree($"<div style=\"{around}\"><slot id=\"s\"></slot></div>")}Text</x-c>", "h 0,0,40,20", Clicks);

        Assert.Equal(hit, page.Click(10, 10).Notes());
    }

    /// <summary>In SVG an attribute sets <c>pointer-events</c>, on a group for what is in it. A style wins over it.</summary>
    [Theory]
    [InlineData("<g><rect id=\"r\" width=\"50\" height=\"50\"/></g>", "r")]
    [InlineData("<g pointer-events=\"none\"><rect id=\"r\" width=\"50\" height=\"50\"/></g>", "s")]
    [InlineData("<g pointer-events=\"none\"><rect id=\"r\" width=\"50\" height=\"50\" pointer-events=\"all\"/></g>", "r")]
    [InlineData("<g style=\"pointer-events: none\"><rect id=\"r\" width=\"50\" height=\"50\" pointer-events=\"all\"/></g>", "r")]
    [InlineData("<g pointer-events=\"none\" style=\"pointer-events: auto\"><rect id=\"r\" width=\"50\" height=\"50\"/></g>", "r")]
    public void InSvgAnAttributeSetsPointerEvents(string shapes, string hit)
    {
        using var page = new ComponentPage($"<svg id=\"s\" width=\"200\" height=\"100\">{shapes}</svg>", "s 0,0,200,100", Clicks);

        Assert.Equal(hit, page.Click(10, 10).Notes());
    }

    /// <summary>
    /// In something hidden a field can have the focus when it is visible itself, from a script, a press and a key, and
    /// one that is not cannot.
    /// </summary>
    [Fact]
    public void AVisibleFieldInSomethingHiddenCanHaveTheFocus()
    {
        foreach (var body in InEachPlace("visibility: hidden", "<input id=\"a\"><input id=\"b\" style=\"visibility: visible\"><input id=\"c\" style=\"visibility: inherit\">"))
        {
            using var page = new ComponentPage($"<input id=\"o\">{body}<input id=\"e\">", "o 0,200,50,50 a 0,0,50,50 b 60,0,50,50 c 120,0,50,50 e 0,300,50,50",
                "function innermost() { return focused().split('>').pop(); }" +
                "function focusEach() { return ['a', 'b', 'c'].map(function (id) { $('o').focus(); $(id).focus(); return innermost(); }).join(' '); }");

            Assert.Equal((body, "o b o"), (body, page.Ask("focusEach()")));
            Assert.Equal((body, "b"), (body, page.Click(10, 210).Click(70, 10).Ask("innermost()")));

            page.Do("$('o').focus()");
            Assert.Equal((body, "b, e"), (body, page.Key("Tab").Ask("innermost()") + ", " + page.Key("Tab").Ask("innermost()")));
            Assert.Equal((body, "b, o"), (body, page.Key("Tab", shift: true).Ask("innermost()") + ", " + page.Key("Tab", shift: true).Ask("innermost()")));
        }
    }

    /// <summary>When something is hidden, what has the focus in it loses it, unless it is visible itself.</summary>
    [Fact]
    public void WhatStaysVisibleKeepsTheFocus()
    {
        // The bridge is not told yet of a change in the tree of a component that is written in the page.
        foreach (var body in InEachPlace("", "<input id=\"a\"><input id=\"b\" style=\"visibility: visible\">").Where(static body => !body.StartsWith("<x-c id=\"h\"", StringComparison.Ordinal)))
        {
            using var page = new ComponentPage(body, script: "listen('blur', 'a b'); function innermost() { return focused().split('>').pop(); }");

            page.Do("$('b').focus(); $('w').style.visibility = 'hidden'");
            Assert.Equal((body, "b"), (body, page.Ask("innermost()")));
            page.Do("$('w').style.visibility = ''; $('a').focus(); $('w').style.visibility = 'hidden'");
            Assert.Equal((body, "blur b:b<a, blur a:a, body"), (body, page.Ask("innermost()")));
        }
    }

    /// <summary>
    /// The <c>tabindex</c> of a hidden host says nothing about what is visible in it, which comes where the host is on the
    /// page. That of one that delegates its focus still does.
    /// </summary>
    [Theory]
    [InlineData("tabindex=\"-1\"", "", "h>b, e")]
    [InlineData("tabindex=\"2\"", "", "h>b, e")]
    [InlineData("tabindex=\"-1\"", "shadowrootdelegatesfocus", "e, body")]
    [InlineData("tabindex=\"2\"", "shadowrootdelegatesfocus", "e, body")]
    public void ATabindexOfAHiddenHostDoesNotCount(string tabindex, string attributes, string stops)
    {
        using var page = new ComponentPage(
            $"<input id=\"o\"><x-c id=\"h\" {tabindex} style=\"visibility: hidden\">{Tree("<input id=\"a\"><input id=\"b\" style=\"visibility: visible\">", attributes)}</x-c><input id=\"e\">");

        page.Do("$('o').focus()");
        Assert.Equal(stops, page.Key("Tab").Ask("focused()") + ", " + page.Key("Tab").Ask("focused()"));
    }
}
