using Broiler.Dom;
using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;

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

    /// <summary>Nor does the user with the wheel, in the box or on the page, whether a script hears of that or not.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("['wheel', 'scroll'].forEach(function (type) { $('b').addEventListener(type, function () {}); });")]
    public void ATurnOfTheWheelLaysNothingOut(string script)
    {
        using var page = Page();
        page.Do(script).Wheel(100, 200, 0, 60);
        var layouts = page.Layouts;

        page.Wheel(100, 200, 0, 60).Wheel(100, 200, 0, -20).Wheel(600, 200, 0, 60);

        Assert.Equal(layouts, page.Layouts);
        Assert.Equal("60/100", page.Ask("at('b')"));
    }

    /// <summary>
    /// The page is drawn over that layout as well, whatever changes, but for what is in the box or around it. That can
    /// leave the box further than its content goes, unless it only comes in: a list grows without another layout.
    /// </summary>
    [Theory]
    [InlineData("$('clock').firstChild.data = '1'; $('clock').style.color = 'red'", 0)]
    [InlineData("$('b').appendChild(document.createElement('p')).textContent = 'x'", 0)]
    [InlineData("$('fill').textContent = 'x'", 0)]
    [InlineData("$('clock').remove()", 1)]
    [InlineData("$('c').textContent = 'y'", 1)]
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

    /// <summary>
    /// A page that is drawn once says on each box where it is scrolled to. How far that is in a box from right to left
    /// takes the layout, and one does for all of them, though every box that is marked changes the page.
    /// </summary>
    [Fact]
    public void BoxesFromRightToLeftAreMarkedOverOneLayout()
    {
        const int Boxes = 5;
        var ids = Enumerable.Range(0, Boxes).ToArray();
        var layouts = 0;
        DomBridge? bridge = null;
        var factory = new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredFrameLayoutView(ComponentPage.Boxes("root 0,0,1024,768 body 0,0,1024,768 " +
                string.Join(' ', ids.Select(static id => $"b{id} 0,{id * 100},200,50 in{id} 0,{id * 100},500,50"))))
            {
                LaidOut = _ => layouts++,
            },
        });
        using var session = new ScriptEngine(new Keeping(factory, made => bridge = made)).ExecuteInteractive(
            ["document.querySelectorAll('.b').forEach(function (b) { b.scrollLeft = -100; })"], [],
            "<!DOCTYPE html><html id=\"root\"><head><style>body { margin: 0 } .b { direction: rtl; overflow: auto; width: 200px; height: 50px }" +
            ".b div { width: 500px; height: 50px }</style></head><body id=\"body\">" +
            string.Concat(ids.Select(static id => $"<div id=\"b{id}\" class=\"b\"><div id=\"in{id}\"></div></div>")) + "</body></html>",
            "https://example.test/right-to-left");
        Assert.NotNull(session);
        var before = layouts;

        bridge!.ResolveAnchorPositions(1024, 768);

        Assert.InRange(layouts - before, 0, 1);
        Assert.Equal(Boxes, session!.CurrentHtml().Split("data-broiler-scroll-left=\"200\"").Length - 1);
    }

    /// <summary>Makes bridges as <paramref name="inner"/> does, and shows them to the test.</summary>
    private sealed class Keeping(DomBridgeFactory inner, Action<DomBridge?> made) : IDomBridgeRuntimeFactory
    {
        public IDomBridgeRuntime Create()
        {
            var bridge = inner.Create();
            made(bridge as DomBridge);
            return bridge;
        }
    }
}
