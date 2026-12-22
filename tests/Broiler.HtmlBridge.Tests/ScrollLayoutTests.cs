using Broiler.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page is laid out as if no box or frame in it was scrolled, and so not again when one is.
/// </summary>
/// <remarks>
/// A script that scrolls in a loop measures over the one layout, and what a scroll moves comes off that. The markup that
/// is drawn asks for a layout only when a box can have come further than its content goes: it is made with every change
/// to a page, and with one box scrolled a clock that ticks would have the whole page laid out each second. The layouts
/// are counted, so these run apart from every other test (<see cref="RetainedLayoutCollection"/>).
/// </remarks>
[Collection(nameof(RetainedLayoutCollection))]
public class ScrollLayoutTests
{
    private static ComponentPage Page(Action<DomDocument>? laidOut = null) => new(
        "<div id=\"b\" style=\"overflow: auto\"><button id=\"c\">x</button><div id=\"fill\"></div></div><input id=\"i\"><p id=\"clock\">0</p>",
        "b 20,100,300,200 c 20,1100,100,40 fill 20,1200,1,900 i 20,400,100,20 clock 20,500,100,20",
        "function down() { return $('c').getBoundingClientRect().top; }", size: "5000,5000", laidOut: laidOut);

    /// <summary>A script scrolls and measures all it likes over one layout.</summary>
    [Fact]
    public void AScrollLaysNothingOut()
    {
        using var page = Page();
        Assert.Equal("1100", page.Ask("down()"));
        var layouts = page.Do("down()").Layouts;

        page.Do("var sum = 0; for (var i = 1; i <= 50; i++) { $('b').scrollTop = i * 10; sum += down(); } note(sum + ' ' + down())");

        Assert.Equal("42250 600", page.Notes());
        Assert.Equal(layouts, page.Layouts);

        // Nor does it to say where it is, though the page has changed.
        Assert.Equal("500", page.Do("$('clock').firstChild.data = '1'").Ask("$('b').scrollTop"));
        Assert.Equal(layouts, page.Layouts);
    }

    /// <summary>
    /// Nor does a scroll of the page itself, which moves all that is measured on it. It is drawn as it was: its host is what
    /// scrolls it, and not told to draw it again.
    /// </summary>
    [Fact]
    public void NorDoesAScrollOfThePage()
    {
        using var page = Page();
        Assert.Equal("200", page.Do("$('b').scrollTop = 900").Ask("down()"));
        var layouts = page.Do("down()").Layouts;
        var (version, drawn) = (page.RenderVersion, page.Rendered);

        page.Do("scrollTo(0, 100)");

        Assert.Equal((0d, 100d), page.Scrolled);
        Assert.Equal((version, drawn), (page.RenderVersion, page.Rendered));

        page.Do("window.seen = 0; for (var i = 1; i <= 50; i++) { scrollTo(0, i * 2); if (down() === 200 - i * 2 && document.elementFromPoint(30, 210 - i * 2) === $('c')) seen++; }");
        page.Press(30, 210);

        Assert.Equal(layouts, page.Layouts);
        Assert.Equal("50 c", page.Ask("seen + ' ' + focused()"));

        // Of a page that has changed elsewhere, a layout is made for what is measured, and none for what is drawn.
        layouts = page.Layouts;
        Assert.Contains("data-broiler-scroll-top=\"900\"", page.Do("$('clock').firstChild.data = '1'").Rendered);
        Assert.Equal(layouts, page.Layouts);
        Assert.Equal("100", page.Ask("down()"));
        Assert.Equal(layouts + 1, page.Layouts);
    }

    /// <summary>
    /// The page is drawn over that layout as well, whatever changes, but for what is in the box or around it. That can
    /// leave the box further than its content goes.
    /// </summary>
    [Theory]
    [InlineData("$('clock').firstChild.data = '1'; $('clock').style.color = 'red'", 0)]
    [InlineData("$('clock').remove()", 1)]
    [InlineData("$('fill').textContent = 'x'", 1)]
    [InlineData("$('fill').remove()", 1)]
    [InlineData("$('b').style.height = '300px'", 1)]
    [InlineData("document.body.style.zoom = 1", 1)]
    public void APageIsDrawnWithoutOne(string change, int expected)
    {
        using var page = Page();
        page.Do("$('b').scrollTop = 500; down()");
        Assert.Contains("data-broiler-scroll-top=\"500\"", page.Rendered);
        var layouts = page.Layouts;

        Assert.Contains("data-broiler-scroll-top=\"500\"", page.Do(change).Rendered);
        Assert.Equal(expected, page.Layouts - layouts);
    }

    /// <summary>What is typed into a field is no such change: only the first key is, by which it can match <c>:user-valid</c>.</summary>
    [Fact]
    public void NorIsOneLaidOutForWhatIsTyped()
    {
        using var page = Page();
        page.Do("$('b').scrollTop = 500; $('i').focus({ preventScroll: true })").Key("a");
        _ = page.Rendered;
        var layouts = page.Layouts;

        Assert.Contains("data-broiler-scroll-top=\"500\"", page.Key("b").Rendered);
        Assert.Equal(layouts, page.Layouts);
        Assert.Equal("ab", page.Ask("$('i').value"));
    }

    /// <summary>What is laid out is a page that does not say where anything is scrolled to, or it would all come off twice.</summary>
    [Fact]
    public void TheLayoutIsTheOneOfAPageThatIsNotScrolled()
    {
        var marked = 0;
        using var page = Page(document => marked += document.Descendants().OfType<DomElement>()
            .Count(static element => element.GetAttributeByQualifiedName("data-broiler-scroll-top") is not null));

        page.Do("$('b').scrollTop = 900");
        Assert.Contains("data-broiler-scroll-top=\"900\"", page.Rendered);

        var layouts = page.Layouts;
        Assert.Equal("200", page.Do("$('fill').title = 'changed'").Ask("down()"));
        Assert.True(page.Layouts > layouts);
        Assert.Equal(0, marked);
    }
}
