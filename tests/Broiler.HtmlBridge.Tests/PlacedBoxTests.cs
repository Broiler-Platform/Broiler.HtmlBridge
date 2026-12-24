using Broiler.Dom;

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

    // The button in a box of 400 by 200 pixels with overflow, at 300,480.
    private const string ButtonInBox =
        "<div id=\"b\" style=\"overflow: hidden\"><button id=\"a\" style=\"anchor-name: --a; left: 100px; top: 20px\"></button><div id=\"w\" style=\"left: 0; top: 0\"></div></div>";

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

    /// <summary>
    /// The layout engine centers a menu on its button where nothing is scrolled but a box, also one with a gap. It is drawn
    /// where the button has been scrolled to, and a press finds it there.
    /// </summary>
    [Fact]
    public void AMenuThatTheEngineCentersOnAScrolledButton()
    {
        using var page = Page(
            ButtonInBox + Menu("position: absolute; top: calc(anchor(bottom) + 8px); justify-self: anchor-center", inside: ""),
            "b 300,480,400,200 w 300,480,2000,10 k 400,0,100,60");
        Assert.Equal("400,548,100,60", page.Ask("told('k')"));

        page.Do("$('b').scrollLeft = 50");

        Assert.Equal("350,548,100,60", page.Ask("told('k')"));
        Assert.Equal("k 5,5", page.Click(355, 553).Notes());
        Assert.StartsWith("b ", page.Click(455, 553).Notes(), StringComparison.Ordinal);
    }

    /// <summary>On an axis on which its button does not place it a menu stays where it is, when that has been scrolled.</summary>
    [Theory]
    [InlineData("left: calc(anchor(right) + 8px)", "458,0,100,60")]
    [InlineData("top: calc(anchor(bottom) + 8px)", "0,518,100,60")]
    public void AMenuThatGoesAlongOnOneAxis(string placed, string at)
    {
        using var page = Page(ButtonInBox + Menu("position: absolute; " + placed, inside: ""), "b 300,480,400,200 w 300,480,2000,2000");
        page.Do("$('b').scrollTo(50, 30)");

        Assert.Equal(at, page.Ask("told('k')"));
        Assert.Equal("k 5,5", page.Click(int.Parse(at.Split(',')[0]) + 5, int.Parse(at.Split(',')[1]) + 5).Notes());
    }

    /// <summary>
    /// One right next to its button, which the engine places, is drawn by the bridge once that has been scrolled. How far that
    /// is from where the engine had it is counted in the card that both are in.
    /// </summary>
    [Theory]
    [InlineData("", 400, 540, "100,60")]
    [InlineData("margin: 8px", 408, 548, "100,60")]
    [InlineData("zoom: 2", 400, 540, "200,120")]
    public void AMenuInACard(string style, int left, int top, string size)
    {
        using var page = Page(
            $"<div id=\"c\">{ButtonInBox}{Menu("position: absolute; top: anchor(bottom); left: anchor(left); " + style, inside: "")}</div>",
            $"c 200,100,800,650 b 300,480,400,200 w 300,480,2000,2000 k {left},{top},100,60");
        page.Do("$('k').style.top = 'anchor(bottom)'; $('k').style.left = 'anchor(left)'");
        Assert.Equal($"{left},{top},{size}", page.Ask("told('k')"));

        page.Do("$('b').scrollTo(50, 30)");

        Assert.Equal($"{left - 50},{top - 30},{size}", page.Ask("told('k')"));
        Assert.Equal("k 5,5", page.Click(left - 45, top - 25).Notes());
    }

    /// <summary>A box that has only its size from its button is as large as that says for a script and for a press, wherever it is.</summary>
    [Fact]
    public void ABoxThatHasItsSizeFromItsButton()
    {
        using var page = Page(Button + Menu("position: absolute; top: 20px; left: 30px; width: calc(anchor-size(width) + 100px); height: anchor-size(height)"));

        Assert.Equal("30,20,200,40", page.Ask("told('k')"));
        Assert.Equal("k 195,35", page.Click(225, 55).Notes());
        Assert.Equal("30,20,150,40", page.Do("$('a').style.width = '50px'").Ask("told('k')"));

        // What is drawn has its zoom in its size.
        page.Do("$('k').style.zoom = 2");
        Assert.Equal("60,40,250,40", page.Ask("told('k')"));
        Assert.Matches("<div id=\"k\"[^>]*[^-]width: 250px", page.Rendered);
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

    /// <summary>So is one whose button is in a box, from which the layout counts that.</summary>
    [Fact]
    public void AZoomedMenuOfAButtonInABox()
    {
        using var page = Page(ButtonInBox + Menu(Below + "; zoom: 2", inside: ""), "b 300,480,400,200 w 300,480,10,2000");
        Assert.Equal("400,556,200,120", page.Ask("told('k')"));

        page.Do("$('b').scrollTop = 30");

        Assert.Equal("400,526,200,120", page.Ask("told('k')"));
        Assert.Equal("k 10,10", page.Click(410, 536).Notes());
    }

    /// <summary>
    /// The menu of an item is at that, in a menu that the bridge has placed as well, however deep they are. It takes no
    /// more layouts than one menu: what is in a box goes along with it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMenuOfAnItemInAMenu(bool isInThat)
    {
        const string beside = "top: anchor(top); left: calc(anchor(right) + 4px); position-anchor: ";
        var (item, second) = ("<div id=\"i\" style=\"anchor-name: --i\"></div>", Menu(beside + "--i" + (isInThat ? "; position: absolute" : ""), "m", "<div id=\"j\" style=\"anchor-name: --j\"></div>"));
        using var page = Page(
            Button + (isInThat ? Menu(Below, inside: item + second) : Menu(Below, inside: item) + second) + Menu(beside + "--j", "n", ""),
            "m 0,0,100,60 j 0,30,100,20 n 0,0,100,60");

        // What is in another box has been declared from there.
        page.Do("$('m').style.top = 'anchor(top)'; $('m').style.left = 'calc(anchor(right) + 4px)'");
        Assert.Equal("504,558,100,60 504,588,100,20 608,588,100,60", page.Ask("told('m', 'j', 'n')"));
        Assert.Equal("m 5,5, j 5,5, n 5,5", page.Click(509, 563).Click(509, 593).Click(613, 593).Notes());
        Assert.Equal("n 5,5", page.Do("scrollTo(0, 300)").Click(613, 593).Do("scrollTo(0, 0)").Notes());

        var layouts = page.Layouts;
        page.Do("$('a').style.top = '600px'; window.at = told('m', 'j', 'n')");
        Assert.Equal(layouts + 2, page.Layouts);
        Assert.Equal("504,658,100,60 504,688,100,20 608,688,100,60", page.Ask("window.at"));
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
    [InlineData("", "400,632,100,60", "top: 632px")]
    [InlineData("height: 80px;", "400,612,100,80", "top: 612px")]
    [InlineData("top: 5px; bottom: auto;", "400,5,100,60", "top: 5px")]
    public void AFallbackIsAsLargeAsTheMenu(string fallback, string at, string drawn)
    {
        using var page = Page(Button + Menu(Below + "; position-try-fallbacks: --up"), "a 400,700,100,40",
            $"@position-try --up {{ inset: auto; bottom: calc(anchor(top) + 8px); left: anchor(left); {fallback} }}");
        var top = int.Parse(at.Split(',')[1]);

        // Once from the layout that it is placed by, and then from the one before.
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(at, page.Ask("told('k')"));
            Assert.Matches($"<div id=\"k\"[^>]* left: 400px;[^>]* {drawn}", page.Rendered);
            Assert.Equal("k 5,55", page.Click(405, top + 55).Notes());
        }
    }

    /// <summary>
    /// A fallback has the menu in another area, with the margins of its own that it has, or by insets that count from the
    /// window. Those of one that leaves the menu in its area count from that. It was in the corner of the window.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom", "position-area: top", "400,640,100,60")]
    [InlineData("position-area: bottom; margin-top: 8px", "position-area: top; margin: 0 0 12px", "400,628,100,60")]
    [InlineData("position-area: bottom right; width: 50%", "position-area: none; bottom: calc(anchor(top) + 8px); left: anchor(left)", "400,632,512,60")]
    [InlineData("position-area: bottom", "position-area: top; align-self: start", "400,0,100,60")]
    [InlineData("position-area: bottom", "position-area: left; height: 30px", "300,705,100,30")]
    [InlineData("position-area: bottom", "height: 20px", "400,740,100,20")]
    [InlineData("top: calc(anchor(bottom) + 8px); left: anchor(left)", "inset: 5px 30px auto 20px", "20,5,100,60")]
    [InlineData("position-area: bottom", "position-area: none; bottom: calc(anchor(top) + 8px); left: anchor(left)", "400,632,100,60")]
    [InlineData("position-area: bottom", "bottom: calc(anchor(top) + 8px); left: anchor(left)", "400,740,100,60")]
    [InlineData("position-area: bottom", "position-area: top; bottom: calc(anchor(top) + 8px)", "400,632,100,60")]
    [InlineData("position-area: bottom; align-self: start; justify-self: start", "position-area: top; place-self: end center", "462,640,100,60")]
    [InlineData("position-area: bottom", "position-anchor: --b; position-area: right", "200,290,100,60")]
    [InlineData(Below, "position-anchor: --b; left: calc(anchor(left) + 5px)", "105,348,100,60")]
    [InlineData("top: calc(anchor(bottom) + 8px); left: anchor(left)", "inset: auto; position-area: top; margin-bottom: 4px", "400,636,100,60")]
    [InlineData("top: calc(anchor(bottom) + 8px); left: anchor(left)", "bottom: calc(anchor(top) + 8px); top: auto; margin-bottom: 4px", "400,628,100,60")]
    [InlineData("top: calc(anchor(bottom) + 8px); left: anchor(left); margin-top: 6px; box-sizing: content-box; padding: 3px", "bottom: calc(anchor(top) + 8px); top: auto", "400,626,106,66")]
    [InlineData("top: calc(anchor(bottom) + 8px); left: anchor(left)", "bottom: calc(anchor(top) + 8px); top: 20px; margin: 5px 0", "400,25,100,60")]
    [InlineData("position-area: bottom", "position-area: none; bottom: calc(anchor(top) + 10px); justify-self: anchor-center; width: 60px", "420,630,60,60")]
    [InlineData("position-area: bottom", "position-area: none; left: calc(anchor(right) + 10px); align-self: anchor-center; width: 100px", "510,690,100,60")]
    [InlineData("position-area: bottom", "position-area: top; width: calc(anchor-size(width) / 2); height: 2em", "425,668,50,32")]
    [InlineData("position-area: bottom", "position-area: top; max-height: 40px", "400,660,100,40")]
    [InlineData(Below, "top: auto; bottom: calc(anchor(top) + 8px); left: calc(anchor(left) + 50px); width: calc(anchor-size(width) * 2); height: 48px", "450,644,200,48")]
    public void AFallbackInAnotherArea(string placed, string fallback, string at)
    {
        // There is no room for the first one.
        using var page = Page("<button id=\"b\" style=\"anchor-name: --b\"></button>" + Button + Menu(placed + "; position-try-fallbacks: --x, --t"), "a 400,700,100,40 b 100,300,100,40",
            $"@position-try --x {{ position-area: bottom; height: 300px }} @position-try --t {{ {fallback} }}");
        Assert.Equal(at, page.Ask("told('k')"));
        var (left, top) = (int.Parse(at.Split(',')[0]), int.Parse(at.Split(',')[1]));
        Assert.EndsWith(" 5,3", page.Click(left + 5, top + 3).Notes(), StringComparison.Ordinal);

        // It is drawn there.
        page.Do("$('k').remove()");
        Assert.StartsWith("page", page.Click(left + 5, top + 3).Notes(), StringComparison.Ordinal);
    }

    /// <summary>Between two insets it is as high as they leave it, or goes to the side that it is aligned to.</summary>
    [Theory]
    [InlineData("top: 20px; bottom: calc(anchor(top) + 8px)", "400,20,100,672")]
    [InlineData("top: 20px; bottom: calc(anchor(top) + 8px); align-self: end", "400,632,100,60")]
    [InlineData("top: 20px; bottom: calc(anchor(top) + 8px); place-self: center start", "400,326,100,60")]
    [InlineData("top: 660px; bottom: calc(anchor(top) + 8px); align-self: end", "400,748,100,60")]
    [InlineData("top: 20px; bottom: calc(anchor(top) + 8px); align-self: end; max-height: 40px", "400,646,100,46")]
    [InlineData("top: auto; bottom: calc(anchor(top) + 8px); left: auto; right: calc(anchor(right) - 50px); width: max-content", "450,632,100,60")]
    [InlineData("top: auto; bottom: calc(anchor(top) + 8px); max-height: 40px", "400,646,100,46")]
    [InlineData("inset: auto; position-area: top; max-height: 40px", "400,654,100,46")]
    [InlineData("top: auto; bottom: calc(anchor(top) + 8px); height: 14px", "400,672,100,20")]
    public void AFallbackBetweenTwoInsets(string fallback, string at)
    {
        using var page = Page(
            Button + "<div id=\"k\" style=\"position: fixed; position-anchor: --a; " + Below + "; position-try-fallbacks: --t; width: auto; height: auto; box-sizing: content-box; padding: 3px\">" +
                "<div id=\"i\" style=\"position: static; width: 94px; height: 54px\"></div></div>",
            "a 400,700,100,40 i 3,3,94,54", $"@position-try --t {{ {fallback} }}");

        Assert.Equal(at, page.Ask("told('k')"));
        var (left, top) = (int.Parse(at.Split(',')[0]), int.Parse(at.Split(',')[1]));
        Assert.Matches("^[ki] ", page.Click(left + 5, top + 5).Notes());
        Assert.StartsWith("page", page.Click(left + 5, top - 3).Notes(), StringComparison.Ordinal);
    }

    /// <summary>One that is too wide for its place beside the button falls back to the other side of it.</summary>
    [Theory]
    [InlineData(800, "908,700,100,60")]
    [InlineData(900, "792,700,100,60")]
    public void AFallbackToTheOtherSide(int button, string at)
    {
        using var page = Page(
            Button + Menu("width: auto; height: auto; top: anchor(top); left: calc(anchor(right) + 8px); position-try-fallbacks: --t", inside: "<div id=\"i\" style=\"position: static; width: auto; min-width: 100px; height: 60px\"></div>"),
            $"a {button},700,100,40 i 0,0,100,60", "@position-try --t { left: auto; right: calc(anchor(left) + 8px) }");

        Assert.Equal(at, page.Ask("told('k')"));
        Assert.Equal("i 95,55", page.Click(int.Parse(at[..3]) + 95, 755).Notes());
    }

    /// <summary>
    /// A box from right to left scrolls to positions below zero, which moves its button to the right, until there is no room
    /// beside that. The menu is drawn on the other side of it then, and a press finds it there.
    /// </summary>
    [Fact]
    public void AFallbackThatEndsAtAScrolledButton()
    {
        using var page = Page(
            "<div id=\"b\" style=\"overflow: hidden; direction: rtl\"><button id=\"a\" style=\"anchor-name: --a; left: 300px; top: 20px\"></button><div id=\"w\" style=\"left: auto; right: 0; top: 0\"></div></div>" +
                Menu("display: none; position: absolute; width: auto; height: auto; top: anchor(top); left: calc(anchor(right) + 8px); position-try-fallbacks: --t", inside: "<div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div>"),
            "b 500,480,400,200 w 0,480,900,10 i 0,0,100,60", "body { width: 1024px; height: 768px; position: relative } @position-try --t { left: auto; right: calc(anchor(left) + 8px) }");
        page.Do("$('k').style.display = 'block'");
        Assert.Equal("908,500,100,60", page.Ask("told('k')"));

        page.Do("$('b').scrollLeft = -60");

        Assert.Equal("i 5,5", page.Click(757, 505).Notes());
    }

    /// <summary>
    /// Nor does it count there how wide the menu is in the layout for scripts, in which it goes from its button to the edge of
    /// the window.
    /// </summary>
    [Fact]
    public void AFallbackOfAMenuToTheEdge()
    {
        using var page = Page(
            "<div id=\"b\" style=\"overflow: hidden; direction: rtl\"><button id=\"a\" style=\"anchor-name: --a; left: 0; top: 20px\"></button><div id=\"w\" style=\"left: auto; right: 0; top: 0\"></div></div>" +
                Menu("display: none; position: absolute; width: auto; height: auto; top: anchor(top); left: calc(anchor(right) + 8px); right: 8px; position-try-fallbacks: --t", inside: "<div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div>"),
            "a 0,500,40,40 b 0,480,1024,200 w -1976,480,3000,10 i 0,0,100,60", "body { width: 1024px; height: 768px; position: relative } @position-try --t { left: auto; right: calc(anchor(left) + 8px) }");
        page.Do("$('k').style.display = 'block'");
        Assert.Equal("48,500,968,60", page.Ask("told('k')"));

        page.Do("$('b').scrollLeft = -970");

        Assert.Matches("<div id=\"k\"[^>]* left: auto;[^>]* right: 62px", page.Rendered);
    }

    /// <summary>A size of a fallback that goes by the content is not that which the menu has without it.</summary>
    [Fact]
    public void AFallbackAsWideAsItsContent()
    {
        using var page = Page(
            Button + Menu($"width: 300px; height: auto; {Below}; position-try-fallbacks: --t", inside: "<div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div>"),
            "a 400,700,100,40 i 0,0,100,60", "@position-try --t { top: auto; bottom: calc(anchor(top) + 8px); width: max-content }");

        Assert.Equal("400,632,100,60", page.Ask("told('k')"));
        Assert.Equal("i 95,5", page.Click(495, 637).Notes());
        Assert.StartsWith("page", page.Click(555, 637).Notes(), StringComparison.Ordinal);
    }

    /// <summary>One that is centered on its button is so with a fallback, too. The bridge has it there then, and the engine, which centers a box by itself, leaves it.</summary>
    [Fact]
    public void AFallbackThatIsCentered()
    {
        using var page = Page(Button + Menu("width: 60px; top: calc(anchor(bottom) + 8px); justify-self: anchor-center; position-try-fallbacks: --t"), "a 400,700,100,40",
            "@position-try --t { top: auto; bottom: calc(anchor(top) + 8px) }");

        Assert.Equal("420,632,60,60", page.Ask("told('k')"));
        Assert.Matches("<div id=\"k\"[^>]*justify-self: auto", page.Rendered);
        Assert.Equal("k 5,55", page.Click(425, 687).Notes());
    }

    /// <summary>
    /// A menu that nothing contains has as much room as the page, and one in a box that scrolls as much as there is in that.
    /// One that is fixed has that of the window. It does not matter that its button, and the menu with it, sticks out of that.
    /// </summary>
    [Theory]
    [InlineData("position: fixed; " + Below, 400, 700, "400,632,100,60")]
    [InlineData("position: absolute; " + Below, 400, 700, "400,748,100,60")]
    [InlineData("position: absolute; " + Below, 400, 4930, "400,4862,100,60")]
    [InlineData("position: absolute; top: anchor(bottom); left: anchor(left)", 400, 700, "400,740,100,60")]
    [InlineData("position: absolute; position-area: bottom; margin-top: 8px", 400, 700, "400,748,100,60")]
    [InlineData("position: absolute; position-area: bottom; align-self: end", 400, 700, "400,4940,100,60")]
    [InlineData("position: fixed; " + Below, -20, 300, "-20,348,100,60")]
    [InlineData("position: absolute; " + Below, -20, 300, "-20,348,100,60")]
    public void AFallbackOnlyWhereThereIsNoRoom(string placed, int left, int top, string at)
    {
        using var page = Page(Button + Menu(placed + "; position-try-fallbacks: --t"), $"a {left},{top},100,40",
            "@position-try --t { position-area: none; margin: 0; inset: auto; bottom: calc(anchor(top) + 8px); left: anchor(left) }");

        Assert.Equal(at, page.Ask("told('k')"));
    }

    /// <summary>The engine would have one without a gap above its button, as it goes by the window. So the bridge places it.</summary>
    [Fact]
    public void ASimpleMenuWithRoomFurtherDown()
    {
        using var page = Page(Button + Menu("position: absolute; top: anchor(bottom); left: anchor(left); position-try-fallbacks: --t"), "a 400,700,100,40", "@position-try --t { top: auto; bottom: anchor(top) }");

        Assert.Equal("400,740,100,60", page.Ask("told('k')"));
        Assert.Matches("<div id=\"k\"[^>]* top: 740px;[^>]*position-try-fallbacks: none", page.Rendered);
    }

    /// <summary>What is in the flow of a box that scrolls makes room in there, with its margin, and when it gets smaller there is less.</summary>
    [Theory]
    [InlineData("height: 258px", 678)]
    [InlineData("height: 257px", 562)]
    [InlineData("height: 250px; margin-bottom: 8px", 678)]
    [InlineData("height: 900px; position: absolute", 562)]
    public void AFallbackInABoxThatScrolls(string style, int top)
    {
        var high = int.Parse(style[8..11]);
        using var page = Page(
            $"<div id=\"b\" style=\"overflow: auto\"><div id=\"w\" style=\"position: static; {style}\"></div><button id=\"a\" style=\"anchor-name: --a; left: 100px; top: 150px\"></button>" +
                Menu("display: none; position: absolute; width: auto; height: auto; position-try-fallbacks: --t", inside: "<div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div>") + "</div>",
            $"b 300,480,400,200 w 300,480,400,{high} a 400,630,100,40 i 0,0,100,60", "@position-try --t { top: auto; bottom: calc(anchor(top) + 8px) }");
        page.Do("$('k').style.top = 'calc(anchor(bottom) + 8px)'; $('k').style.left = 'anchor(left)'; $('k').style.display = 'block'");
        Assert.Equal($"400,{top},100,60", page.Ask("told('k')"));

        page.Do("$('w').style.height = '100px'; $('w').style.margin = 0");
        Assert.Equal("400,562,100,60", page.Ask("told('k')"));
    }

    /// <summary>The engine goes by the window alone, so a menu that it would place gets its fallback from the bridge, and with all that a rule has.</summary>
    [Fact]
    public void AFallbackThatTheEngineDoesNotKnow()
    {
        using var page = Page($"<div id=\"c\">{Button}{Menu("position: absolute; top: anchor(bottom); left: anchor(left); position-try-fallbacks: --t")}</div>", "a 400,700,100,40 c 0,0,1024,768",
            "@position-try --t { inset: auto; position-area: top; margin-bottom: 8px }");

        Assert.Equal("400,632,100,60", page.Ask("told('k')"));
        Assert.Equal("k 5,55", page.Click(405, 687).Notes());
    }

    /// <summary>A fallback that has made the menu as high as there is room does not count for how high it is, once it has room at its button again.</summary>
    [Fact]
    public void AFallbackThatIsNoLongerNeeded()
    {
        using var page = Page(
            Button + $"<div id=\"k\" style=\"position: fixed; position-anchor: --a; width: auto; height: auto; {Below}; position-try-fallbacks: --t, --u\"><div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div></div>",
            "a 400,727,100,40 i 0,0,100,60", "@position-try --t { top: 5px; bottom: calc(anchor(top) + 8px) } @position-try --u { top: 0; left: 600px }");
        Assert.Equal("400,5,100,714", page.Ask("told('k')"));

        // How high it is by itself shows in a layout without that.
        var layouts = page.Layouts;
        page.Do("$('a').title = 1; window.at = told('k')");
        Assert.Equal(layouts + 2, page.Layouts);
        Assert.Equal("400,5,100,714", page.Ask("window.at"));

        page.Do("$('a').style.top = '10px'");

        Assert.Equal("400,58,100,60", page.Ask("told('k')"));
        Assert.Equal("i 5,55", page.Click(405, 113).Notes());
        Assert.StartsWith("page", page.Click(405, 123).Notes(), StringComparison.Ordinal);
    }

    /// <summary>What a <c>var()</c> in a rule comes to is not known. The menu is at its button then, and not in the corner of the window.</summary>
    [Fact]
    public void AFallbackWithAVariable()
    {
        using var page = Page(Button + Menu(Below + "; --gap: 8px; position-try-fallbacks: --t"), "a 400,700,100,40", "@position-try --t { top: auto; bottom: calc(anchor(top) + var(--gap)) }");

        Assert.Contains(page.Ask("told('k')"), (string[])["400,632,100,60", "400,748,100,60"]);
    }

    /// <summary>With a fallback the insets that the box has from elsewhere do not count, nor does how large it is between them.</summary>
    [Theory]
    [InlineData("top: calc(anchor(bottom) + 40px); left: anchor(left)", "right: 7px; bottom: 7px", 700, "400,632,100,60")]
    [InlineData("position-area: bottom", "top: 5px; bottom: 7px; left: 5px; right: 7px", 500, "400,545,100,60")]
    [InlineData("position-area: bottom", "top: 5px; bottom: 7px; left: 5px; right: 7px", 700, "400,745,100,60")]
    public void AFallbackOfABoxBetweenItsInsets(string placed, string insets, int button, string at)
    {
        using var page = Page(
            Button + "<div id=\"k\" style=\"position: fixed; width: auto; height: auto\"><div id=\"i\" style=\"position: static; height: 60px\"></div></div>",
            $"a 400,{button},100,40 i 0,0,100,60",
            $"#k {{ position-anchor: --a; {placed}; {insets}; position-try-fallbacks: --up }} @position-try --up {{ inset: auto; bottom: calc(anchor(top) + 8px); left: anchor(left) }}");
        page.Do("$('k').style.removeProperty('left'); $('k').style.removeProperty('top')");

        Assert.Equal(at, page.Ask("told('k')"));
        Assert.Equal("i 5,5", page.Click(405, int.Parse(at.Split(',')[1]) + 5).Notes());
    }

    /// <summary>
    /// The wheel scrolls the list of a menu, and a host is told where that is drawn, so that it need not draw all of it again.
    /// One that is as high as there is room for it where its button has been scrolled to it has to.
    /// </summary>
    [Theory]
    [InlineData("height: 60px", "div", 60, true)]
    [InlineData("height: auto; bottom: 8px", "div", 212, false)]
    [InlineData("height: auto; bottom: 8px", "list", 60, false)]
    public void TheWheelScrollsTheListOfAMenu(string style, string scroller, int high, bool isToldAnywhere)
    {
        var list = scroller == "list" ? "<div id=\"l\" style=\"overflow: auto\"><div id=\"i\"></div></div>" : "<div id=\"i\"></div>";
        using var page = Page(Button + Menu($"{Below}; {style}; {(scroller == "list" ? "" : "overflow: auto")}", inside: list), "l 0,0,100,60 i 0,0,100,900");

        Assert.Equal(new ScrolledPart(400, 548, 100, high, 0, -50, false), page.Wheel(420, 560, 0, 50).Turned.Scrolled);

        page.Do("scrollTo(0, 300)");
        var there = page.Wheel(420, 260, 0, 50);
        Assert.Equal(new WheelInputResult(true, false) { Scrolled = isToldAnywhere ? new ScrolledPart(400, 548, 100, high, 0, -50, false) : null }, there.Turned);
        Assert.Equal("100", page.Ask($"$('{(scroller == "list" ? "l" : "k")}').scrollTop"));
    }

    /// <summary>
    /// Between its own insets the layout has a menu higher than that is by itself, and so does its area when it is stretched
    /// over that. Neither counts for whether there is room for it, or for how high it is with a fallback.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom; top: 5px; bottom: 7px", 400, "height: 10px", "400,545,100,60")]
    [InlineData("position-area: bottom right; align-self: stretch; top: auto", 900, "position-area: none; top: calc(anchor(bottom) + 8px); right: anchor(right)", "900,548,100,60")]
    public void AMenuThatIsHigherWhereItIs(string placed, int button, string fallback, string at)
    {
        using var page = Page(
            Button + $"<div id=\"k\" style=\"position: fixed; left: auto; width: auto; height: auto; position-anchor: --a; {placed}; position-try-fallbacks: --t\"><div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div></div>",
            $"a {button},500,100,40 i 0,0,100,60", $"@position-try --t {{ {fallback} }}");

        Assert.Equal(at, page.Ask("told('k')"));
        Assert.Equal("i 5,55", page.Click(button + 5, int.Parse(at.Split(',')[1]) + 55).Notes());
    }

    /// <summary>
    /// A menu that ends at the edge of the window is as high as there is room for it where its button has been scrolled to.
    /// In the layout, of a page that is not scrolled, that is a long way down, and the menu has no height.
    /// </summary>
    [Theory]
    [InlineData("top: calc(anchor(bottom) + 8px); bottom: 8px; left: anchor(left)", 548, 760)]
    [InlineData("bottom: calc(anchor(top) + 8px); top: 8px; left: anchor(left)", 8, 492)]
    [InlineData("top: calc(anchor(bottom) + 8px); bottom: 8px; left: anchor(left); max-height: 100px", 548, 648)]
    [InlineData("top: calc(anchor(bottom) + 8px); bottom: 8px; left: anchor(left); max-height: 10vh", 548, 624)]
    [InlineData("position-area: bottom; align-self: stretch; margin-top: 8px", 548, 768)]
    public void AMenuToTheEdgeOfTheWindow(string placed, int top, int end)
    {
        using var page = Page(Button + Menu(placed + "; height: auto; overflow: auto"), "a 400,2000,100,40");
        page.Do("scrollTo(0, 1500)");
        _ = page.Rendered;

        Assert.Equal("i 5,5", page.Click(405, 1500 + top + 15).Notes());
        Assert.Equal($"k 5,{end - top - 5}", page.Click(405, 1500 + end - 5).Notes());
        Assert.DoesNotContain("k", page.Click(405, 1500 + end + 3).Notes(), StringComparison.Ordinal);
    }

    /// <summary>So is one for which another fallback fits than on a page that is not scrolled, which has another size.</summary>
    [Theory]
    [InlineData("height: 300px", 300)]
    [InlineData("height: auto", 60)]
    public void AMenuThatHasAnotherHeightThere(string height, int drawn)
    {
        using var page = Page(Button + Menu($"top: calc(anchor(bottom) + 8px); left: anchor(left); {height}; position-try-fallbacks: --up; display: none", inside: "<div id=\"i\" style=\"position: static; height: 60px\"></div>"),
            "a 400,700,100,40 i 0,0,100,60", "@position-try --up { inset: auto; bottom: calc(anchor(top) + 8px); left: anchor(left); height: 200px }");
        Assert.Equal("400,492,100,200", page.Do("$('k').style.display = 'block'").Ask("told('k')"));

        // Chromium keeps to a fallback that still fits, until it has drawn the page without the menu.
        page.Do("$('k').style.display = 'none'").Do("scrollTo(0, 400); $('k').style.display = 'block'");
        _ = page.Rendered;
        Assert.Equal(drawn > 60 ? $"k 5,{drawn - 5}" : "i 5,55", page.Click(405, 400 + 348 + drawn - 5).Notes());
        Assert.Matches("^page", page.Click(405, 400 + 348 + drawn + 3).Notes());
    }

    /// <summary>A popover has an inset of 0 on every side from the user agent, so one that says only where it ends starts at the edge of the window.</summary>
    [Fact]
    public void APopoverWithTheInsetsOfTheUserAgent()
    {
        using var page = Page(Button + "<div id=\"k\" popover=\"manual\" style=\"position: fixed; left: anchor(left); bottom: calc(anchor(top) + 8px); position-anchor: --a\"></div>");
        page.Do("$('k').style.removeProperty('top'); scrollTo(0, 300); $('k').showPopover()");
        _ = page.Rendered;

        Assert.Equal("k 5,5", page.Click(405, 305).Notes());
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
    [InlineData("position-area: right; align-self: end; margin-left: -100px", 1008)]
    [InlineData("position-area: right; align-self: end; margin-left: -100px; position-try-fallbacks: --t", 1008)]
    public void ABoxThatDoesNotGoAlongWithItsAnchor(string placed, int top)
    {
        using var page = Page(Button + Menu(placed, inside: ""), css: "@position-try --t { position-area: left }");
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
            "<div id=\"d\" style=\"position: static\"><div style=\"height: 100px\"></div><div id=\"c\" style=\"position: sticky; top: 0\"><button id=\"b\" style=\"anchor-name: --a\"></button></div></div>" +
            Menu(Below + "; position: absolute"),
            "d 0,0,3000,4000 c 0,100,3000,50 b 700,100,100,40");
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

    /// <summary>To see whether a box fits where it is takes a layout, but no other one when it does.</summary>
    [Fact]
    public void ABoxThatFitsTakesNoLayout()
    {
        using var page = Page(
            "<div id=\"k\" style=\"position: fixed; top: 20px; left: 30px; width: auto; height: auto; position-try-fallbacks: --up\"><div id=\"i\" style=\"position: static; width: 100px; height: 60px\"></div></div>",
            "i 0,0,100,60", "@position-try --up { top: 0 }");
        page.Do("window.at = told('k')");

        Assert.Equal(1, page.Layouts);
        page.Do("$('i').title = 1; window.at += ' ' + told('k')");
        Assert.Equal(2, page.Layouts);
        Assert.Equal("30,20,100,60 30,20,100,60", page.Ask("window.at"));
    }

    /// <summary>
    /// The layout for scripts has the anchor of a menu that the engine places, wherever its button is scrolled to, and no
    /// backdrop, which is only drawn.
    /// </summary>
    [Fact]
    public void WhatIsLaidOutForScripts()
    {
        var laidOut = new List<DomElement>();
        using var page = new ComponentPage(
            ButtonInBox + "<dialog id=\"d\"></dialog>" + Menu("position: absolute; top: anchor(bottom); left: anchor(left)", inside: "") + Menu(Below, "m", ""),
            Boxes + "b 300,480,400,200 w 300,480,10,2000 d 600,100,100,100 m 0,0,100,60", Helpers, size: "5000,5000", byInsets: true,
            laidOut: document => laidOut = [.. document.Descendants().OfType<DomElement>()]);

        page.Do("$('b').scrollTop = 30; $('d').showModal()");

        Assert.Equal("400,518,100,60", page.Ask("told('m')"));
        Assert.Contains("top: anchor(bottom)", laidOut.Single(static element => element.Id == "k").GetAttributeByQualifiedName("style"), StringComparison.Ordinal);
        Assert.DoesNotContain(laidOut, static element => element.GetAttributeByQualifiedName("data-broiler-backdrop") is not null);
        Assert.Contains("data-broiler-backdrop", page.Rendered, StringComparison.Ordinal);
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
