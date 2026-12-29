using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;
using static Broiler.HtmlBridge.Tests.AnchoredBoxVariableTests;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The insets of an anchored box count from what contains the box, which need not be what contains its anchor. A menu
/// that is <c>position: fixed</c> counts from the window, and its button is mostly in some positioned box: the menu was
/// off by as much as that box is from the corner of the window, and by as much as the page is scrolled.
/// </summary>
/// <remarks>
/// Chromium 159, measured over the same pages in a window of 1024 by 768 pixels: every box is where these values put
/// it, and as large. The anchor is 80 by 30 pixels, at 120,140 on the page and at 100,100 in the card that it is in.
/// </remarks>
public class AnchoredBoxContainerTests
{
    private const string Anchor = "<div id=\"anc\"></div>";
    private const string Box = "<div id=\"q\"><div id=\"in\"></div></div>";
    private const string Popover = "<div id=\"q\" popover=\"manual\"><div id=\"in\"></div></div>";
    private const string Tall = "<div id=\"tall\"></div>";

    /// <summary>Whether a style sheet says it or the <c>style</c> attribute, as of a menu that a script made.</summary>
    [Theory]
    [InlineData("top: anchor(--a bottom); left: anchor(--a right)", "top: 170px; left: 200px")]
    [InlineData("bottom: anchor(--a top); right: anchor(--a left)", "bottom: 628px; right: 904px")]
    [InlineData("top: calc(anchor(--a bottom) + 8px); right: calc(anchor(--a right) - 8px)", "top: calc(170px + 8px); right: calc(824px - 8px)")]
    [InlineData("inset: 7px; top: anchor(--a bottom)", "top: 170px; right: 7px; bottom: 7px; left: 7px")]
    [InlineData("top: anchor(--a bottom); left: anchor(--a left); width: 60px; height: 620px; position-try-fallbacks: --up", "top: 90px; left: 120px; width: 60px; height: 50px")]
    [InlineData("position-anchor: --a; position-area: bottom right; position-try-fallbacks: --up", "top: 170px; left: 200px; right: auto; bottom: auto")]
    [InlineData("inset-block-start: anchor(--a bottom); inset-inline-end: anchor(--a left)", "top: 170px; right: 904px")]
    [InlineData("--gap: 8px; top: calc(anchor(--a bottom) + var(--gap)); left: 5px", "top: calc(170px + 8px); left: 5px")]
    public void AFixedBoxCountsFromTheWindow(string declarations, string expected)
    {
        AssertDrawn(expected, Drawn($"#q {{ {declarations} }}", Card(Anchor + Box)));

        var drawn = Drawn("", Card(Anchor + Box.Replace("id=\"q\"", $"id=\"q\" style=\"{declarations}\"", StringComparison.Ordinal)));
        AssertDrawn(expected, drawn);
        Assert.DoesNotContain("anchor(", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("inset", drawn, StringComparison.Ordinal);
    }

    /// <summary>A side whose anchor is not there is <c>auto</c>, so the box stays where it is in the text. It was at the start of what contains it.</summary>
    [Theory]
    [InlineData("top: calc(anchor(--x bottom) + 8px); left: calc(anchor(--a right) + 8px)", "top: auto; left: calc(200px + 8px)")]
    [InlineData("top: calc(anchor(--x bottom, 5px) + 8px); left: anchor(left)", "top: calc(5px + 8px); left: auto")]
    public void ASideWithoutItsAnchorIsAuto(string declarations, string expected)
    {
        AssertDrawn(expected, Drawn($"#q {{ {declarations} }}", Card(Anchor + Box)));
        AssertDrawn(expected, Drawn("", Card(Anchor + Box.Replace("id=\"q\"", $"id=\"q\" style=\"{declarations}\"", StringComparison.Ordinal))));
    }

    /// <summary>What contains the box: a transformed box a fixed one, but nothing one in the top layer. An absolute box counts from further out than its anchor, too.</summary>
    [Theory]
    [InlineData("#card { position: static; transform: scale(1); border: 5px solid }", Anchor + Box, "", "200px", "180px")]
    [InlineData("#card { position: static; transform: scale(1) }", Anchor, Box, "628px", "200px")]
    [InlineData("#card { transform: scale(1) }", Anchor + Popover, "", "628px", "200px")]
    [InlineData("#q { position: absolute }", Anchor, Box, "628px", "200px")]
    [InlineData("#q { position: absolute } #card { padding: 10px }", Anchor + Box, "", "220px", "180px")]
    [InlineData("#q { position: absolute } #card { display: contents }", Anchor + Box, "", "628px", "200px")]
    public void TheContainerOfTheBoxCounts(string css, string inCard, string after, string bottom, string left)
    {
        var boxes = css.Contains("border") ? "card 20,40,410,310 card:inside 25,45,400,300 anc 125,145,80,30"
            : css.Contains("padding") ? "card 20,40,420,320"
            : css.Contains("contents") ? "card none"
            : "";

        AssertDrawn(
            $"bottom: calc({bottom} + 1px); left: calc({left} + 1px)",
            Drawn("#q { bottom: calc(anchor(--a top) + 1px); left: calc(anchor(--a right) + 1px) } " + css, Card(inCard) + after,
                css.Contains("transform") ? "if (q.popover) q.showPopover();" : "", boxes));
    }

    /// <summary>
    /// Of several anchors with one name, the last counts that is in what contains the box, and within the same
    /// <c>anchor-scope</c>. So the menu of a card is at the button of that card, with a button in each by the same name:
    /// an absolute one always, and a fixed one when the cards keep the name to themselves.
    /// </summary>
    [Theory]
    [InlineData("#q { position: absolute }", "", "calc(130px + 8px)", "100px")]
    [InlineData("", "", "calc(390px + 8px)", "60px")]
    [InlineData("#card, #card2 { anchor-scope: --other, --a }", "", "calc(170px + 8px)", "120px")]
    [InlineData("#card, #card2 { anchor-scope: all }", "", "calc(170px + 8px)", "120px")]
    [InlineData("#anc2 { anchor-name: none }", "anc2", "calc(390px + 8px)", "60px")]
    [InlineData("#anc { anchor-name: none }", "anc", "calc(390px + 8px)", "60px")]
    public void ACardsMenuIsAtTheButtonOfThatCard(string css, string namedByItsStyle, string top, string left)
    {
        var second = "<div id=\"card2\"><div id=\"anc2\"></div></div>";
        var body = (Card(Anchor + Box) + second).Replace($"id=\"{namedByItsStyle}\"", $"id=\"{namedByItsStyle}\" style=\"anchor-name: --a\"", StringComparison.Ordinal);

        AssertDrawn(
            $"top: {top}; left: {left}",
            Drawn(
                "#q { top: calc(anchor(--a bottom) + 8px); left: anchor(--a left) } #card2 { position: relative; margin-left: 50px; width: 300px; height: 200px }" +
                "#anc2 { position: absolute; left: 10px; top: 20px; width: 80px; height: 30px; anchor-name: --a } " + css,
                body, "", "card2 50,340,300,200 anc2 60,360,80,30"));
    }

    /// <summary>Of two buttons with one name, one that is not displayed does not count, as the one for another width of the window.</summary>
    [Theory]
    [InlineData("", "calc(90px + 8px)", "30px")]
    [InlineData("#anc2 { display: none }", "calc(170px + 8px)", "120px")]
    [InlineData("#wrap { display: none }", "calc(170px + 8px)", "120px")]
    [InlineData("#anc2 { visibility: hidden }", "calc(90px + 8px)", "30px")]
    [InlineData("#wrap { display: none } #anc { display: none }", "auto", "auto")]
    public void AnAnchorThatIsNotDisplayedIsNone(string css, string top, string left) =>
        AssertDrawn(
            $"top: {top}; left: {left}",
            Drawn(
                "#q { top: calc(anchor(--a bottom) + 8px); left: anchor(--a left) } #anc2 { position: absolute; left: 10px; top: 20px; width: 80px; height: 30px; anchor-name: --a } " + css,
                Card(Anchor + "<div id=\"wrap\"><div id=\"anc2\"></div></div>" + Box), "", "anc2 30,60,80,30"));

    /// <summary>
    /// A fixed box follows the anchor of its <c>position-anchor</c> to where that is scrolled, by the page and by the
    /// boxes that the anchor is laid out in. Any other anchor counts where it is laid out.
    /// </summary>
    [Theory]
    [InlineData("#q { position-anchor: --a }", "scrollTo(0, 60);", "110px")]
    [InlineData("", "scrollTo(0, 60);", "170px")]
    [InlineData("#q { position-anchor: --a } #card { position: fixed }", "scrollTo(0, 60);", "170px")]
    [InlineData("#q { position-anchor: --a } #card { overflow: auto }", "card.scrollTop = 35;", "135px")]
    [InlineData("#card { overflow: auto }", "card.scrollTop = 35;", "170px")]
    [InlineData("#q { position-anchor: --a } #card { overflow: auto; position: static }", "card.scrollTop = 35;", "170px")]
    [InlineData("#q { position-anchor: --a; bottom: 7px } #card { overflow: auto }", "card.scrollTop = 35;", "135px")]
    public void AFixedBoxFollowsItsOwnAnchor(string css, string scroll, string top)
    {
        var inCard = css.Contains("overflow");

        AssertDrawn(
            $"top: {top}; left: calc(120px + 1px)",
            Drawn("#q { top: anchor(--a bottom); left: calc(anchor(--a left) + 1px) } " + css, Card(Anchor + Box + (inCard ? Tall : "")) + (inCard ? "" : Tall), scroll,
                inCard ? "tall 20,40,400,900" : "tall 0,340,1024,3000"));
    }

    /// <summary>Another anchor than that of the <c>position-anchor</c> counts where it is scrolled to when the same box scrolls both.</summary>
    [Theory]
    [InlineData(true, "135px")]
    [InlineData(false, "170px")]
    public void AnotherAnchorIsFollowedWithTheSameScroller(bool inTheSame, string top)
    {
        const string other = "<div id=\"anc2\"></div>";

        AssertDrawn(
            $"top: {top}; left: 120px",
            Drawn(
                "#card { overflow: auto } #anc2 { position: absolute; left: 10px; top: 20px; width: 80px; height: 30px; anchor-name: --b }" +
                "#q { position-anchor: --b; top: anchor(--a bottom); left: anchor(--a left) }",
                inTheSame ? Card(Anchor + other + Box + Tall) : Card(Anchor + Box + Tall) + other,
                "card.scrollTop = 35;", "tall 20,40,400,900 anc2 " + (inTheSame ? "30,60,80,30" : "10,20,80,30")));
    }

    /// <summary>The button in a header that sticks to the window is where the header sticks.</summary>
    [Theory]
    [InlineData("top: anchor(--a bottom); left: anchor(--a left)", 60, "top: 130px; left: 120px")]
    [InlineData("top: anchor(--a bottom); left: anchor(--a left)", 30, "top: 140px; left: 120px")]
    [InlineData("position-area: bottom", 60, "top: 130px; left: 130px; right: auto; bottom: auto")]
    public void AFixedBoxFollowsAnAnchorThatSticks(string declarations, int scrolled, string expected) =>
        AssertDrawn(
            expected,
            Drawn($"#card {{ position: sticky; top: 0 }} #q {{ position-anchor: --a; {declarations} }}", Card(Anchor + Box) + Tall,
                $"scrollTo(0, {scrolled});", "root 0,0,1024,3340 body 0,0,1024,3340 tall 0,340,1024,3000"));

    private const string BelowWithAGap = "#q { position-anchor: --a; top: calc(anchor(--a bottom) + 8px); left: 20px } ";

    /// <summary>So does an absolute box, but it does not go along with an anchor that is fixed in the window.</summary>
    [Theory]
    [InlineData("position: sticky; top: 0", "calc(190px + 8px)")]
    [InlineData("position: fixed; top: 40px", "calc(170px + 8px)")]
    public void AnAbsoluteBoxFollowsAnAnchorThatSticks(string card, string top) =>
        AssertDrawn(
            $"top: {top}; left: 20px",
            Drawn(BelowWithAGap + $"#q {{ position: absolute }} #card {{ {card} }}", Card(Anchor) + Box + Tall, Scrolled,
                "root 0,0,1024,3340 body 0,0,1024,3340 tall 0,340,1024,3000"));

    /// <summary>
    /// The layout engine moves all that is in a scrolled box along with it, contained by it or not, and a fixed box not
    /// at all. A box that is placed at its anchor gets that made good, on both axes, like any other.
    /// </summary>
    [Theory]
    [InlineData("#q { position: absolute } #card { position: static } #anc { position: static }", "", Anchor + Box, "calc(calc(135px + 8px) + 35px) !important")]
    [InlineData("#q { position: absolute } #card { position: static }", Anchor, Box, "calc(calc(130px + 8px) + 35px) !important")]
    [InlineData("#q { position: absolute }", "", Anchor + Box, "calc(130px + 8px)")]
    [InlineData("#card { transform: scale(1) }", "", Anchor + Box, "calc(calc(130px + 8px) + -35px) !important")]
    public void ABoxInAScrolledBoxIsAtItsAnchor(string css, string before, string inCard, string top) =>
        AssertDrawn(
            $"top: {top}; left: 20px",
            Drawn(BelowWithAGap + "#card { overflow: auto } " + css, before + Card(inCard + Tall), "card.scrollTop = 35;",
                "tall 20,40,400,900" + (before.Length > 0 ? " anc 100,100,80,30" : "")));

    /// <summary>Of a page that a host draws once, nothing is made good, so the box is written where the engine moves it from.</summary>
    [Theory]
    [InlineData("#card { transform: scale(1) }", "calc(95px + 8px)")]
    [InlineData("#q { position: absolute } #card { position: static } #anc { position: static }", "calc(170px + 8px)")]
    public void ABoxInAScrolledBoxOfAPageDrawnOnce(string css, string top) =>
        AssertDrawn(
            $"top: {top}; left: 20px",
            StyleOf("q", Page(BelowWithAGap + "#card { overflow: auto } " + css, Card(Anchor + Box + Tall), "card.scrollTop = 35;", "tall 20,40,400,900", drawnOnce: true)));

    /// <summary>
    /// The layout engine centers a box where it has the anchor, and that is somewhere else on a page that is scrolled
    /// across or down. There the bridge does it: with the margins of the box, and as far as its insets leave room for it.
    /// </summary>
    [Theory]
    [InlineData("justify-self: anchor-center; top: anchor(--a bottom)", 60, "left: 100px; right: auto; top: 110px")]
    [InlineData("justify-self: anchor-center; top: anchor(--a bottom); margin-left: 20px", 60, "left: 90px; top: 110px")]
    [InlineData("justify-self: anchor-center; top: anchor(--a bottom); width: 400px", 400, "left: 0px; top: 110px")]
    [InlineData("justify-self: anchor-center; top: anchor(--a bottom); width: 400px; left: 10px; right: 10px", 400, "left: 10px; top: 110px")]
    [InlineData("justify-self: anchor-center; top: anchor(--a bottom); right: 900px", 60, "left: 64px; top: 110px")]
    [InlineData("align-self: anchor-center; left: anchor(--a right)", 60, "top: 85px; bottom: auto; left: 170px")]
    public void AFixedBoxIsCenteredOnItsAnchorOnAScrolledPage(string declarations, int width, string expected) =>
        AssertDrawn(
            expected + (declarations.StartsWith("justify", StringComparison.Ordinal) ? "; justify-self: auto" : "; align-self: auto"),
            Drawn($"#tall {{ width: 3000px }} #q {{ position-anchor: --a; {declarations} }}", Card(Anchor + Box) + Tall, "scrollTo(30, 60);",
                $"root 0,0,3000,3340 body 0,0,1024,3340 tall 0,340,3000,3000 q 0,0,{width},20"));

    /// <summary>Control: on an axis on which nothing is scrolled, the layout engine centers the box.</summary>
    [Fact]
    public void OnTheOtherAxisTheLayoutEngineCentersTheBox()
    {
        var drawn = Drawn("#q { position-anchor: --a; justify-self: anchor-center; top: anchor(--a bottom) }", Card(Anchor + Box) + Tall, Scrolled, "tall 0,340,1024,3000");

        AssertDrawn("top: 110px", drawn);
        Assert.DoesNotMatch("(^|; )(left: [0-9]|justify-self: auto)", drawn);
    }

    /// <summary>
    /// The default anchor is the one that the <c>style</c> attribute names, over the style sheets. Of a popover with a
    /// <c>position-anchor: auto</c> it is the button that showed it, for an <c>anchor()</c> as well.
    /// </summary>
    [Theory]
    [InlineData("#q { position-anchor: --b }", "<div id=\"q\" style=\"position-anchor: --a\"><div id=\"in\"></div></div>", "")]
    [InlineData("#q { position-anchor: auto } #anc { anchor-name: none }", Popover, "document.getElementById('anc').click();")]
    public void ABoxIsAtItsDefaultAnchor(string css, string box, string script) =>
        AssertDrawn(
            "top: calc(170px + 8px); left: 120px; width: 80px",
            Drawn(
                "#q { top: calc(anchor(bottom) + 8px); left: anchor(left); width: anchor-size(width) }" +
                "#anc2 { position: absolute; left: 10px; top: 20px; width: 50px; height: 30px; anchor-name: --b } " + css,
                Card("<button id=\"anc\" popovertarget=\"q\"></button><div id=\"anc2\"></div>" + box), script, "anc2 30,60,50,30"));

    /// <summary>The layout engine places a modal dialog by its anchor, and not where that is scrolled to either.</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("scrollTo(0, 60);", "top: 110px; left: 120px")]
    public void AModalDialogFollowsItsAnchor(string scroll, string expected)
    {
        var drawn = Drawn(
            "#q { position-anchor: --a; top: anchor(--a bottom); left: anchor(--a left) }",
            Card(Anchor + "<dialog id=\"q\"><div id=\"in\"></div></dialog>") + Tall, scroll + "q.showModal();", "tall 0,340,1024,3000");

        if (expected.Length > 0)
            AssertDrawn(expected, drawn);
        else
            Assert.DoesNotContain("left:", drawn, StringComparison.Ordinal);
    }

    private const string Scrolled = "scrollTo(0, 60);";

    /// <summary>
    /// The layout engine places a box by its area where nothing is scrolled, and so it does not know where on a
    /// scrolled page the anchor is. There the bridge places a fixed box, which keeps the size that it is laid out with:
    /// its own unless the area decides it.
    /// </summary>
    [Theory]
    [InlineData("bottom", "", "60,20", "top: 110px; left: 130px; right: auto; bottom: auto")]
    [InlineData("top", "margin-bottom: 0.5rem", "60,20", "top: 52px; left: 130px; right: auto; bottom: auto")]
    [InlineData("left", "width: 50px; box-sizing: border-box; padding: 5px", "50,30", "top: 80px; left: 70px; right: auto; bottom: auto")]
    [InlineData("bottom", "top: 8px", "60,20", "top: 118px; left: 130px; right: auto; bottom: auto")]
    [InlineData("top", "left: 8px", "60,20", "top: 60px; left: 8px; right: auto; bottom: auto")]
    [InlineData("center", "right: 8px", "60,20", "top: 85px; left: 132px; right: auto; bottom: auto")]
    [InlineData("left", "bottom: 8px", "60,20", "top: 740px; left: 60px; right: auto; bottom: auto")]
    [InlineData("center", "left: 8px; right: 4px", "60,20", "top: 85px; left: 132px; right: auto; bottom: auto")]
    [InlineData("bottom", "justify-self: start", "60,20", "top: 110px; left: 0px; right: auto; bottom: auto")]
    [InlineData("bottom", "justify-self: end; left: 8px", "60,20", "top: 110px; left: 964px; right: auto; bottom: auto")]
    [InlineData("bottom right", "place-self: end center", "60,20", "top: 748px; left: 582px; right: auto; bottom: auto")]
    [InlineData("top left", "place-self: stretch; width: 60px; height: 20px", "60,20", "top: 0px; left: 0px; right: auto; bottom: auto")]
    [InlineData("bottom", "justify-self: anchor-center", "60,20", "top: 110px; left: 130px; justify-self: auto")]
    [InlineData("right", "justify-self: anchor-center", "60,20", "top: 85px; left: 200px; justify-self: auto")]
    [InlineData("top left", "place-self: anchor-center", "60,20", "top: 60px; left: 60px; justify-self: auto; align-self: auto")]
    [InlineData("bottom right", "width: 50%; box-sizing: border-box; padding: 5px", "412,30", "top: 110px; left: 200px; width: 412px; bottom: auto")]
    [InlineData("top left", "width: 50%; margin: 5px", "60,20", "top: 50px; left: 50px; width: 60px; bottom: auto")]
    [InlineData("bottom right", "place-self: stretch; margin: 5px; padding: 3px", "66,26", "top: 110px; left: 200px; width: 808px; height: 642px")]
    [InlineData("bottom right", "place-self: stretch; box-sizing: border-box; padding: 3px", "66,26", "top: 110px; left: 200px; width: 824px; height: 658px")]
    [InlineData("bottom right", "place-self: start stretch", "60,20", "top: 110px; left: 200px; width: 824px; bottom: auto")]
    public void AFixedBoxIsPlacedByItsAreaOnAScrolledPage(string area, string declarations, string size, string expected) =>
        AssertDrawn(
            expected + "; position-area: none",
            Drawn($"#q {{ position-anchor: --a; position-area: {area}; {declarations} }}", Card(Anchor + Box) + Tall, Scrolled, $"tall 0,340,1024,3000 q 0,0,{size}"));

    /// <summary>A box that goes over the edge of the window with its anchor stays at that when no fallback fits better.</summary>
    [Theory]
    [InlineData("", "-5px")]
    [InlineData("top: 2px", "-8px")]
    public void ABoxGoesOverTheEdgeWithItsAnchor(string style, string top) =>
        AssertDrawn(
            $"top: {top}; left: 200px; right: auto; bottom: auto",
            Drawn("#q { position-anchor: --a; position-area: right; position-try-fallbacks: --none } @position-try --none { inset: 0 }",
                Card(Anchor + Box.Replace("id=\"q\"", $"id=\"q\" style=\"{style}\"", StringComparison.Ordinal)) + Tall, "scrollTo(0, 150);",
                "root 0,0,1024,3340 body 0,0,1024,3340 tall 0,340,1024,3000"));

    /// <summary>The user agent's size of a popover is <c>fit-content</c>, which is not stretched over an area.</summary>
    [Fact]
    public void APopoverIsNotStretchedOverItsArea() =>
        AssertDrawn(
            "top: 110px; left: 200px; right: auto; bottom: auto",
            Drawn("#q { position-anchor: --a; position-area: bottom right; place-self: stretch }", Card(Anchor + Popover) + Tall, Scrolled + "q.showPopover();", "tall 0,340,1024,3000"));

    /// <summary>Control: where nothing is scrolled the layout engine places a box next to its anchor, and nothing around it changes for that.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("#q { inset: 0; margin: 0 auto; place-self: normal }")]
    [InlineData("#q { padding: 5px }")]
    [InlineData("#q { position: absolute }")]
    public void WithoutAScrollTheAreaIsLeftToTheLayoutEngine(string css)
    {
        var html = Page("#q { position-anchor: --a; position-area: bottom } #card { overflow: auto; position: static } " + css, Card(Anchor + Box + Tall), "", "tall 20,40,400,900");

        Assert.Empty(StyleOf("q", html));
        Assert.Empty(StyleOf("card", html));
    }

    /// <summary>The layout engine places one without content by a percentage of its area, too.</summary>
    [Theory]
    [InlineData("margin: 10%")]
    [InlineData("top: 10%")]
    public void ABoxWithoutContentIsLeftToTheLayoutEngine(string declarations) =>
        Assert.Empty(StyleOf("q", Page($"#q {{ position-anchor: --a; position-area: bottom; {declarations} }}", Card(Anchor + "<div id=\"q\"></div>"), "", "")));

    /// <summary>
    /// The layout engine puts every box right next to its anchor. One with a gap to that, or that goes somewhere else in its
    /// area, the bridge places on any page, by what contains it, and not by a scrolled box that both happen to be in.
    /// </summary>
    [Theory]
    [InlineData("margin-top: 8px", "top: 170px; left: 130px; right: auto; bottom: auto")]
    [InlineData("top: 0.5rem", "top: 178px; left: 130px; right: auto; bottom: auto")]
    [InlineData("left: 0", "top: 170px; left: 0px; right: auto; bottom: auto")]
    [InlineData("inset: 8px", "top: 178px; left: 130px; right: auto; bottom: auto")]
    [InlineData("align-self: end", "top: 748px; left: 130px; right: auto; bottom: auto")]
    [InlineData("place-self: start center", "top: 170px; left: 482px; right: auto; bottom: auto")]
    [InlineData("position-area: bottom right; height: 50%", "top: 170px; left: 200px; height: 299px; right: auto")]
    [InlineData("position-area: bottom right; width: 50%", "top: 170px; left: 200px; width: 412px; bottom: auto")]
    public void ABoxThatIsNotRightNextToItsAnchor(string declarations, string expected)
    {
        foreach (var position in new[] { "fixed", "absolute" })
        {
            var html = Page(
                $"#q {{ position: {position}; position-anchor: --a; position-area: bottom; {declarations} }} #card {{ overflow: auto; position: static }}",
                Card(Anchor + Box + Tall), "", "tall 20,40,400,900");

            AssertDrawn(expected + "; position-area: none", StyleOf("q", html));
            Assert.Empty(StyleOf("card", html));
        }
    }

    /// <summary>
    /// The layout engine places what an inline box contains by where that is, so everything stays in it on a page that a host
    /// draws once, too. Absolute boxes were taken out there and put by a guess of how far the inline box is from the start of
    /// its line: 21 pixels away from where Chromium has them, after a line of text.
    /// </summary>
    [Theory]
    [InlineData("fixed", "top: anchor(--a bottom); left: anchor(--a right)", "top: 170px; left: 200px")]
    [InlineData("absolute", "top: anchor(--a bottom); left: anchor(--a right)", "")]
    [InlineData("absolute", "position-anchor: --a; position-area: bottom right; margin: 4px", "top: 130px; left: 180px")]
    [InlineData("absolute", "top: 5px; left: 6px", "")]
    public void ABoxStaysInTheInlineBoxThatItIsIn(string position, string declarations, string expected)
    {
        var html = Page(
            $"#card {{ display: inline; position: relative }} #q {{ position: {position}; {declarations} }}",
            "<div id=\"p\">some text <span id=\"card\">" + Anchor + Box + "</span></div>", "", "", drawnOnce: true);

        if (expected.Length > 0)
            AssertDrawn(expected, StyleOf("q", html));
        else
            Assert.Empty(StyleOf("q", html));
        Assert.Empty(StyleOf("anc", html));
        Assert.Empty(StyleOf("p", html));
        Assert.Matches("<span id=\"card\"[^>]*>.*id=\"anc\".*id=\"q\".*</span>", html);
    }

    /// <summary>
    /// The layout engine stretches a box without content over all of its area, and it is left to that. One with content it
    /// makes as large as that, so the bridge places it.
    /// </summary>
    [Theory]
    [InlineData("<div id=\"q\"></div>", "", true)]
    [InlineData("<div id=\"q\"></div>", "width: 60px", false)]
    [InlineData("<div id=\"q\"></div>", "margin: 4px", false)]
    [InlineData(Box, "", false)]
    public void AStretchedBoxWithoutContentIsLeftToTheEngine(string box, string declarations, bool isLeft)
    {
        var html = Page(
            $"#q {{ position: absolute; position-anchor: --a; position-area: bottom right; align-self: stretch; justify-self: stretch; {declarations} }}",
            Card(Anchor + box), "", "", drawnOnce: true);

        Assert.Equal(isLeft, !StyleOf("q", html).Contains("position-area: none", StringComparison.Ordinal));
    }

    /// <summary>
    /// The layout engine hides a box while its anchor is scrolled out of view, by default when it has a
    /// <c>position-area</c>. The bridge takes that away from one that it places itself, so it says so there. The box was
    /// drawn on a page that a host draws once. What the page says goes before that.
    /// </summary>
    [Theory]
    [InlineData("top: 0; left: 0", "position-visibility: anchors-visible")]
    [InlineData("margin: 4px", "position-visibility: anchors-visible")]
    [InlineData("margin: 4px; position-visibility: always", null)]
    public void ABoxIsHiddenWithItsAnchor(string declarations, string? expected)
    {
        var style = StyleOf("q", Page(
            $"#q {{ position: absolute; position-anchor: --a; position-area: bottom right; {declarations} }} #card {{ overflow: auto }}",
            Card(Anchor + Box + Tall), "card.scrollTop = 200;", "tall 20,40,400,900", drawnOnce: true));

        AssertDrawn("position-area: none", style);
        if (expected is not null)
            AssertDrawn(expected, style);
        else
            Assert.DoesNotContain("position-visibility", style, StringComparison.Ordinal);
    }

    private static string Card(string inside) => $"<div id=\"top\"></div><div id=\"card\">{inside}</div>";

    private static string Drawn(string css, string body, string script = "", string boxes = "") =>
        StyleOf("q", Page(css, body, script, boxes));

    private static string StyleOf(string id, string html)
    {
        var tag = System.Text.RegularExpressions.Regex.Match(html, $"<[a-z]+ id=\"{id}\"[^>]*>");
        Assert.True(tag.Success, html);
        return System.Text.RegularExpressions.Regex.Match(tag.Value, " style=\"([^\"]*)\"").Groups[1].Value;
    }

    /// <summary>The page as it is drawn after <paramref name="script"/>.</summary>
    /// <param name="css">What the style sheet says beside where the card and the anchor are.</param>
    /// <param name="body">What is in the page's body.</param>
    /// <param name="script">A script of the page.</param>
    /// <param name="boxes">Where the layout puts things, beside or instead of where they are on the plain page.</param>
    /// <param name="drawnOnce">Whether the host draws the page once, and has everything written into it.</param>
    private static string Page(string css, string body, string script, string boxes, bool drawnOnce = false)
    {
        var laidOut = ComponentPage.Boxes("root 0,0,1024,768 body 0,0,1024,768 card 20,40,400,300 anc 120,140,80,30 q 0,0,60,20");
        foreach (var (id, box) in ComponentPage.Boxes(boxes.Replace("card none", "", StringComparison.Ordinal)))
            laidOut[id] = box;
        if (boxes.Contains("card none", StringComparison.Ordinal))
            laidOut.Remove("card");

        var factory = new Factory(new DomBridgeSessionOptions { LayoutViewFactory = () => new DeclaredFrameLayoutView(laidOut) });
        using var session = new ScriptEngine(factory).ExecuteInteractive(
            ["var q = document.getElementById('q'), card = document.getElementById('card');" + script], [],
            "<!DOCTYPE html><html id=\"root\"><head><style>body { margin: 0 } #top { height: 40px }" +
            "#card { position: relative; margin-left: 20px; width: 400px; height: 300px }" +
            "#anc { position: absolute; left: 100px; top: 100px; width: 80px; height: 30px; anchor-name: --a }" +
            "#q { position: fixed; inset: auto; margin: 0; border: 0; padding: 0; overflow: visible } #in { width: 60px; height: 20px }" +
            "@position-try --up { inset: auto; bottom: anchor(--a top); left: anchor(--a left); height: 50px }" +
            css + "</style></head><body id=\"body\">" + body + "</body></html>",
            "https://example.test/anchored-box-containers");
        Assert.NotNull(session);

        if (drawnOnce)
            factory.Bridge!.ResolveAnchorPositions(1024, 768);

        return session!.CurrentHtml();
    }

    /// <summary>Hands the engine a bridge and keeps hold of it.</summary>
    private sealed class Factory(DomBridgeSessionOptions options) : IDomBridgeRuntimeFactory
    {
        internal DomBridge? Bridge { get; private set; }

        public IDomBridgeRuntime Create()
        {
            var bridge = new DomBridgeFactory(options).Create();
            Bridge = bridge as DomBridge;
            return bridge;
        }
    }
}
