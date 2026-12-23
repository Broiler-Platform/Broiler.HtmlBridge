namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A menu that the bridge places at its button, as the layout engine does not, is there for a script and for a press as
/// well. It was only drawn there: a script was told where it is without an anchor, and a press on it went to what is
/// behind it.
/// </summary>
/// <remarks>
/// The layout of these pages has a box where the markup has its insets (<see cref="InsetLayoutView"/>), and knows of no
/// anchor. The button <c>a</c> is 100 by 40 pixels, at 400,500 on the page, and the menu <c>k</c> with its item <c>i</c>
/// is at 0,0 without it. Some of them count the layouts, so they run apart from every other test
/// (<see cref="RetainedLayoutCollection"/>). Chromium 159 has every box where these tests have it.
/// </remarks>
[Collection(nameof(RetainedLayoutCollection))]
public class PlacedBoxTests
{
    private const string Button = "<button id=\"a\" style=\"anchor-name: --a\"></button>";
    private const string Boxes = "a 400,500,100,40 k 0,0,100,60 i 0,10,100,20 ";
    private const string Below = "top: calc(anchor(bottom) + 8px); left: anchor(left)";

    private const string Helpers =
        "function told() { return [].map.call(arguments, function (id) { var r = $(id).getBoundingClientRect(); return [r.left, r.top, r.width, r.height].join(); }).join(' '); }" +
        "function name(e) { return e === document.documentElement || e === document.body ? 'page' : nameOf(e); }" +
        "document.addEventListener('mousedown', function (e) { note(name(e.target) + ' ' + e.offsetX + ',' + e.offsetY); });";

    private static string Menu(string placed, string id = "k", string inside = "<div id=\"i\"></div>") =>
        $"<div id=\"{id}\" style=\"position: fixed; left: auto; top: auto; position-anchor: --a; {placed}\">{inside}</div>";

    private static ComponentPage Page(string body, string boxes = "", string css = "") =>
        new(body, Boxes + boxes, Helpers, $"<style>#out {{ pointer-events: none }} {css}</style>", size: "5000,5000", byInsets: true);

    /// <summary>
    /// Where the menu is drawn a script finds it, and its item, and a press goes to that, at the top of the page and on one
    /// that is scrolled.
    /// </summary>
    [Theory]
    [InlineData(Below, "400,548,100,60")]
    [InlineData("bottom: calc(anchor(top) + 8px); right: anchor(right)", "400,432,100,60")]
    [InlineData("top: calc(anchor(bottom) + 0.5rem); left: anchor(left)", "400,548,100,60")]
    [InlineData("top: anchor(bottom); left: anchor(left); width: calc(anchor-size(width) + 100px)", "400,540,200,60")]
    [InlineData("position-area: bottom; margin-top: 8px", "400,548,100,60")]
    [InlineData("position-area: right; margin-left: 8px", "508,490,100,60")]
    [InlineData("position-area: top; bottom: 8px", "400,432,100,60")]
    [InlineData("position-area: top; left: 0", "0,440,100,60")]
    [InlineData("position-area: bottom; justify-self: end", "924,540,100,60")]
    [InlineData("position-area: right; align-self: end", "500,708,100,60", false)]
    public void AMenuIsWhereItIsDrawn(string placed, string at, bool goesAlong = true)
    {
        using var page = Page(Button + Menu(placed));
        var (left, top) = (int.Parse(at.Split(',')[0]), int.Parse(at.Split(',')[1]));

        Assert.Equal($"{at} {left},{top + 10},100,20", page.Ask("told('k', 'i')"));
        Assert.Equal($"{left},{top} i page", page.Ask($"$('k').offsetLeft + ',' + $('k').offsetTop + ' ' + name(document.elementFromPoint({left + 5}, {top + 15})) + ' ' + name(document.elementFromPoint(5, 15))"));
        Assert.Equal("i 5,5, k 5,45, page 5,5", page.Click(left + 5, top + 15).Click(left + 5, top + 45).Click(5, 5).Notes());

        page.Do("scrollTo(0, 300)");
        top += goesAlong ? 0 : 300;
        Assert.Equal("i 5,5, k 5,45", page.Click(left + 5, top + 15).Click(left + 5, top + 45).Notes());
    }

    /// <summary>A box that has only its size from its button is as large as that says for a script and for a press, wherever it is.</summary>
    [Fact]
    public void ABoxThatHasItsSizeFromItsButton()
    {
        using var page = Page(Button + Menu("position: absolute; top: 20px; left: 30px; width: calc(anchor-size(width) + 100px); height: anchor-size(height)"));

        Assert.Equal("30,20,200,40", page.Ask("told('k')"));
        Assert.Equal("k 195,35", page.Click(225, 55).Notes());
        Assert.Equal("30,20,150,40", page.Do("$('a').style.width = '50px'").Ask("told('k')"));
    }

    /// <summary>
    /// A menu that is zoomed is at its button all the same, and its gap to that is zoomed with it: by itself, or with a card
    /// that both are in.
    /// </summary>
    [Theory]
    [InlineData("zoom: 2; line-height: 1.5", "", "400,556,200,120", "top: 256px; left: 100px; width: 200px; line-height: 1.5")]
    [InlineData("", "zoom: 2", "400,556,200,120", "top: 256px; left: 100px; width: 200px")]
    [InlineData("zoom: 2; bottom: calc(anchor(top) + 8px); top: auto", "", "400,364,200,120", "bottom: 584px; left: 100px")]
    [InlineData("zoom: 2; top: auto; left: auto; position-area: bottom; margin-top: 8px", "", "350,556,200,120", "top: 240px; margin-top: 16px; left: 50px")]
    [InlineData("zoom: 2; width: anchor-size(width)", "", "400,556,100,120", "top: 256px; left: 100px; width: 100px")]
    [InlineData("zoom: 2; justify-self: anchor-center; left: 0; right: 0", "", "350,556,200,120", "top: 256px; left: 50px", false)]
    public void AZoomedMenu(string placed, string card, string at, string drawn, bool isPlaced = true)
    {
        using var page = Page(Button + $"<div style=\"{card}\">{Menu(Below + "; " + placed, inside: "")}</div>");
        var (left, top) = (int.Parse(at.Split(',')[0]), int.Parse(at.Split(',')[1]));

        // The engine centers a box where nothing is scrolled.
        if (isPlaced)
        {
            Assert.Equal(at, page.Ask("told('k')"));
            Assert.Equal("k 10,10", page.Click(left + 10, top + 10).Notes());
        }

        page.Do("scrollTo(300, 300)");
        AnchoredBoxVariableTests.AssertDrawn(drawn, System.Text.RegularExpressions.Regex.Match(page.Rendered, "<div id=\"k\"[^>]* style=\"([^\"]*)").Groups[1].Value);
        Assert.Equal("k 10,10", page.Click(left + 10, top + 10).Notes());
    }

    /// <summary>
    /// The menu of an item is at that, in a menu that the bridge has placed as well, however deep they are. It takes no
    /// more layouts than one menu: what is in a box goes along with it.
    /// </summary>
    [Fact]
    public void AMenuOfAnItemInAMenu()
    {
        const string beside = "top: anchor(top); left: calc(anchor(right) + 4px); position-anchor: ";
        using var page = Page(
            Button + Menu(Below, inside: "<div id=\"i\" style=\"anchor-name: --i\"></div>") + Menu(beside + "--i", "m", "<div id=\"j\" style=\"anchor-name: --j\"></div>") + Menu(beside + "--j", "n", ""),
            "m 0,0,100,60 j 0,30,100,20 n 0,0,100,60");
        page.Do("told('a')");

        var layouts = page.Layouts;
        Assert.Equal("504,558,100,60 504,588,100,20 608,588,100,60", page.Ask("told('m', 'j', 'n')"));
        Assert.InRange(page.Layouts - layouts, 0, 2);
        Assert.Equal("m 5,5, j 5,5, n 5,5", page.Click(509, 563).Click(509, 593).Click(613, 593).Notes());
        Assert.Equal("n 5,5", page.Do("scrollTo(0, 300)").Click(613, 593).Notes());
    }

    /// <summary>Another layout shows where the item is of a menu that is placed only after the one at that, as one with a <c>position-area</c> is.</summary>
    [Fact]
    public void AMenuOfAnItemThatIsPlacedLater()
    {
        using var page = Page(
            Button + Menu("position-area: bottom; margin-top: 8px", inside: "<div id=\"i\" style=\"anchor-name: --i\"></div>") + Menu("top: anchor(top); left: calc(anchor(right) + 4px); position-anchor: --i", "m", ""),
            "m 0,0,100,60");

        Assert.Equal("504,558,100,60", page.Ask("told('m')"));
        Assert.Equal("m 5,5", page.Click(509, 563).Notes());
    }

    /// <summary>
    /// Of boxes that all have the name that they ask for, each is at the one before it. None is its own anchor, or that of
    /// what is in it, and the first has none.
    /// </summary>
    [Fact]
    public void EachIsAtTheOneBeforeIt()
    {
        static string Link(string id) => $"<div id=\"{id}\" style=\"position: fixed; top: 20px; left: calc(anchor(right) + 10px); position-anchor: --c; anchor-name: --c\"></div>";
        using var page = Page(Link("k") + Link("m") + Link("n") + Link("o") + Link("p") + Link("q"),
            "m 0,20,100,60 n 0,20,100,60 o 0,20,100,60 p 0,20,100,60 q 0,20,100,60");

        Assert.Equal("0 110 220 330 440 550", page.Ask("['k', 'm', 'n', 'o', 'p', 'q'].map(function (id) { return $(id).getBoundingClientRect().left; }).join(' ')"));
        Assert.Equal("q 5,5", page.Click(555, 25).Notes());
    }

    /// <summary>
    /// A button after its menu counts as well, unless that is out of the flow in the same container, or in something that
    /// is.
    /// </summary>
    [Theory]
    [InlineData("static", "fixed", 0)]
    [InlineData("static", "absolute", 0)]
    [InlineData("static", "static", 48)]
    [InlineData("relative", "static", 48)]
    [InlineData("absolute", "static", 0)]
    [InlineData("fixed", "static", 0)]
    [InlineData("absolute", "relative", 48)]
    public void AButtonAfterItsMenu(string button, string card, int top)
    {
        using var page = Page(
            Menu(Below) + $"<div id=\"c\" style=\"position: {card}\"><div id=\"b\" style=\"anchor-name: --a; position: {button}\"></div></div>",
            "c 0,0,300,200 b 0,0,100,40");

        Assert.Equal(top, int.Parse(page.Ask("$('k').offsetTop")));
    }

    /// <summary>Each card has its own button and its own menu at that, by the same name, in what is drawn as well.</summary>
    [Fact]
    public void TheMenuOfEachCard()
    {
        static string Card(string id, string button, string menu) => $"<div id=\"{id}\" style=\"anchor-scope: --a\"><button id=\"{button}\" style=\"anchor-name: --a\"></button>{Menu(Below, menu, "")}</div>";
        using var page = Page(Card("c", "e", "k") + Card("d", "b", "m"), "c 300,400,300,200 e 400,500,100,40 d 700,100,300,200 b 800,200,100,40 m 0,0,100,60");

        Assert.Matches("<div id=\"k\"[^>]* top: calc\\(540px \\+ 8px\\).*<div id=\"m\"[^>]* top: calc\\(240px \\+ 8px\\)", page.Rendered);
        Assert.Equal("400,548,100,60 800,248,100,60", page.Ask("told('k', 'm')"));
        Assert.Equal("k 5,5, m 5,5", page.Click(405, 553).Click(805, 253).Notes());
    }

    /// <summary>A menu with no room below its button is above that, as large as it is by itself, and can be pressed there. It had no width.</summary>
    [Theory]
    [InlineData("", "400,632,100,60")]
    [InlineData("height: 80px;", "400,612,100,80")]
    [InlineData("top: 5px; bottom: auto;", "400,5,100,60")]
    public void AFallbackIsAsLargeAsTheMenu(string fallback, string at)
    {
        using var page = Page(Button + Menu(Below + "; position-try-fallbacks: --up"), "a 400,700,100,40",
            $"@position-try --up {{ inset: auto; bottom: calc(anchor(top) + 8px); left: anchor(left); {fallback} }}");
        var top = int.Parse(at.Split(',')[1]);

        // Once from the layout that it is placed by, and then from the one before.
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(at, page.Ask("told('k')"));
            Assert.Matches($"<div id=\"k\"[^>]* left: 400px; top: {top}px", page.Rendered);
            Assert.Equal("k 5,55", page.Click(405, top + 55).Notes());
        }
    }

    /// <summary>A menu that opens on a scrolled page has room below its button where it had none before. A press finds it there.</summary>
    [Fact]
    public void AMenuThatOpensOnAScrolledPageGoesWhereThereIsRoom()
    {
        using var page = Page(Button + Menu(Below + "; position-try-fallbacks: --up; display: none"), "a 400,700,100,40",
            "@position-try --up { inset: auto; bottom: calc(anchor(top) + 8px); left: anchor(left) }");
        page.Do("scrollTo(0, 100); $('k').style.display = 'block'");

        Assert.Matches("<div id=\"k\"[^>]* top: calc\\(640px \\+ 8px\\)", page.Rendered);
        Assert.Equal("k 5,5", page.Click(405, 753).Notes());
    }

    /// <summary>A box goes along with its anchor only as far as that places it, for a press on a scrolled page.</summary>
    [Theory]
    [InlineData("top: anchor(bottom); bottom: 0; left: anchor(left)", 540)]
    [InlineData("top: 20px; bottom: anchor(top); left: anchor(left)", 320)]
    public void ABoxThatDoesNotGoAlongWithItsAnchor(string placed, int top)
    {
        using var page = Page(Button + Menu(placed, inside: ""));
        page.Do("scrollTo(0, 300)");
        _ = page.Rendered;

        Assert.Equal("k 5,5", page.Click(405, top + 5).Notes());
    }

    /// <summary>
    /// A menu on the page, whose button is in a header that sticks to the window. It is drawn where a browser has it, also
    /// where the host does not let the header stick, and is found there.
    /// </summary>
    [Fact]
    public void AMenuOfAButtonThatSticks()
    {
        using var page = Page(
            "<div id=\"d\" style=\"position: static\"><div id=\"c\" style=\"position: sticky; top: 0\"><button id=\"b\" style=\"anchor-name: --a\"></button></div></div>" +
            Menu(Below + "; position: absolute"),
            "d 0,0,3000,4000 c 0,0,3000,50 b 700,0,100,40");
        page.Do("scrollTo(0, 300)");

        Assert.Equal("700,48,100,60", page.Ask("told('k')"));
        Assert.Matches("<div id=\"k\"[^>]* top: calc\\(340px \\+ 8px\\)", page.Rendered);
        Assert.Equal("i 5,5", page.Click(705, 363).Notes());
    }

    /// <summary>
    /// A page on which no such menu is open is laid out as often as one without any: once for a script, and not at all to
    /// be drawn. That took one for the buttons.
    /// </summary>
    [Theory]
    [InlineData(Below, "display: none")]
    [InlineData("position-area: bottom; margin-top: 8px", "display: none")]
    [InlineData("justify-self: anchor-center; align-self: anchor-center", "display: none")]
    [InlineData("left: 20px; top: 760px; position-try-fallbacks: --up", "display: none")]
    [InlineData("position-area: bottom", "")]
    [InlineData("top: anchor(bottom); left: anchor(left); position: absolute", "")]
    public void AClosedMenuTakesNoLayout(string placed, string style)
    {
        using var page = Page(Button + Menu(placed + "; " + style) + "<div id=\"t\"></div>", "t 0,900,100,20", "@position-try --up { inset: auto; bottom: anchor(top) }");
        page.Do("told('a')");

        var layouts = page.Layouts;
        _ = page.Do("$('t').textContent = 1").Rendered;
        Assert.Equal(layouts, page.Layouts);

        page.Do("$('t').textContent = told('t')");
        Assert.Equal(layouts + 1, page.Layouts);

        // On a scrolled page the engine does not know where the button is for a menu that is fixed, if one is open.
        _ = page.Do("scrollTo(0, 300)").Rendered;
        layouts = page.Layouts;
        _ = page.Do("$('t').textContent = 2").Rendered;
        Assert.Equal(layouts + (style.Length > 0 || placed.Contains("absolute", StringComparison.Ordinal) ? 0 : 1), page.Layouts);
    }

    /// <summary>
    /// Nor does an open one take another, as long as its button stays where it is: it is placed by the layout before then.
    /// When that has moved, it is placed again. To open it takes another one when it matters how large it is, which the
    /// layout before does not tell.
    /// </summary>
    [Theory]
    [InlineData(Below, 548, 1)]
    [InlineData("position-area: bottom; margin-top: 8px", 548, 2)]
    [InlineData("position-area: top; margin-bottom: 8px", 432, 2)]
    public void AnOpenMenuTakesAnotherLayoutOnceItsButtonHasMoved(string placed, int top, int toOpen)
    {
        using var page = Page(Button + Menu(placed) + "<div id=\"t\"></div>", "t 0,900,100,20");
        Assert.Equal($"400,{top},100,60", page.Ask("told('k')"));

        int LayoutsFor(string expected, string change)
        {
            // Notes change the page as well.
            var before = page.Layouts;
            page.Do($"{change}; window.at = told('k');");
            var layouts = page.Layouts - before;
            Assert.Equal(expected, page.Ask("window.at"));
            _ = page.Ask("told('k')");
            return layouts;
        }

        Assert.Equal(1, LayoutsFor($"400,{top},100,60", "$('t').textContent = 1"));
        Assert.Equal(2, LayoutsFor($"400,{top + 50},100,60", "$('a').style.top = '550px'"));
        Assert.Equal(1, LayoutsFor($"400,{top + 50},100,60", "$('t').textContent = 2"));
        Assert.Equal(1, LayoutsFor($"400,{top + 50},100,60", "$('i').style.color = 'red'"));
        Assert.Equal(1, LayoutsFor("0,0,0,0", "$('k').hidden = true; $('k').style.display = 'none'"));
        Assert.Equal(toOpen, LayoutsFor($"400,{top + 50},100,60", "$('k').hidden = false; $('k').style.display = 'block'"));
    }

    /// <summary>What a menu above its button is as high as decides where it is, and shows only in the layout with what it says now.</summary>
    [Fact]
    public void AMenuThatGrows()
    {
        using var page = Page(Button + Menu("position-area: top; margin-bottom: 8px"));

        Assert.Equal("400,432,100,60", page.Ask("told('k')"));
        Assert.Equal("400,392,100,100", page.Do("$('k').style.height = '100px'").Ask("told('k')"));
        Assert.Equal("k 5,95", page.Click(405, 487).Notes());
        Assert.Equal("425,472,50,20", page.Do("$('k').style.height = '20px'; $('k').style.width = '50px'").Ask("told('k')"));
    }

    /// <summary>
    /// How wide a menu is that ends where its button does shows only where there is room for it. Where it was before what is
    /// in it has grown, there is as much as it took then.
    /// </summary>
    [Fact]
    public void AMenuThatGrowsAtTheEdgeOfTheWindow()
    {
        using var page = Page(Button + Menu("position-area: bottom span-left; margin-top: 8px; width: auto", inside: "<div id=\"i\" style=\"position: static\"></div>"), "a 914,500,100,40 i 0,0,100,20");

        Assert.Equal("914,548,100,60", page.Ask("told('k')"));
        Assert.Equal("814,548,200,60", page.Do("$('i').style.width = '200px'").Ask("told('k')"));
        Assert.Equal("964,548,50,60", page.Do("$('i').style.width = '50px'").Ask("told('k')"));
    }

    /// <summary>
    /// A box that has lost its button is where it is without one, for a script and a press as in what is drawn, and at
    /// another as soon as there is one.
    /// </summary>
    [Fact]
    public void AMenuWithoutItsButton()
    {
        using var page = Page(Button + "<button id=\"b\"></button>" + Menu("top: calc(anchor(bottom) + 8px); left: 30px"), "b 700,100,100,40");

        Assert.Equal("30,548,100,60", page.Ask("told('k')"));
        Assert.Equal("30,0,100,60", page.Do("$('a').style.display = 'none'").Ask("told('k')"));
        Assert.Equal("k 5,45", page.Click(35, 45).Notes());
        Assert.Equal("30,148,100,60", page.Do("$('b').style.setProperty('anchor-name', '--a')").Ask("told('k')"));
        Assert.Equal("k 5,45", page.Click(35, 193).Notes());
    }
}
