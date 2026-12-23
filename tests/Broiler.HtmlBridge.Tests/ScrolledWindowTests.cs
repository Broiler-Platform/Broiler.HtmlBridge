using System.Drawing;
using System.Globalization;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.HtmlBridge;
using Broiler.Layout;
using Broiler.Layout.Engine;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a press goes to on a page that the user has scrolled: a header that sticks to the window, and the menu of a button.
/// The host scrolls it without a new layout, and Broiler.HTML moves these boxes while it paints. The bridge goes by the
/// same objects of the layout engine as that does, so that a press goes to what is drawn.
/// </summary>
/// <remarks>
/// The boxes are declared, and the engine says what sticks and what an anchor places (<see cref="EngineLayoutView"/>). Where
/// they are then was measured in Chromium, in a window of 1024 by 768 pixels. A press on a header went to what is behind it:
/// the renderer had it go away with the page, and so had the bridge.
/// </remarks>
public class ScrolledWindowTests
{
    private const string Header = "<div id=\"k\"><div id=\"s\" style=\"position: sticky; top: 0\"><button id=\"b\">x</button></div><p id=\"e\">x</p></div><p id=\"q\">x</p>";
    private const string HeaderBoxes = "k 0,300,1024,2050 s 0,300,1024,50 b 200,300,100,40 e 0,350,1024,2000 q 0,2350,1024,3000";

    /// <summary>
    /// A press on a header goes to that where it is held in the window, until its block comes to an end, and one below it to
    /// the page. A script is told the same places.
    /// </summary>
    [Fact]
    public void APressOnAHeaderThatSticks()
    {
        using var page = new Page(Header, HeaderBoxes);

        Assert.Equal("s 5,10", page.PressAt(5, 310));
        Assert.Equal("b 5,10 | e 5,130", page.Scroll(400).PressAt(205, 10) + " | " + page.PressAt(5, 80));
        Assert.Equal("s 5,35 | q 5,30", page.Scroll(2320).PressAt(5, 15) + " | " + page.PressAt(5, 60));
        Assert.Equal("e 5,340", page.Scroll(400).PressAt(5, 290));

        Assert.Equal("0 s", page.Ask("$('s').getBoundingClientRect().top + ' ' + document.elementFromPoint(5, 10).id"));
        Assert.Equal("-20 q", page.Scroll(2320).Ask("$('s').getBoundingClientRect().top + ' ' + document.elementFromPoint(5, 40).id"));
    }

    /// <summary>
    /// One at the bottom of the window is pressed there, until the page has come to where it is, which the engine knows also
    /// after text. One that sticks in another one is where both have it.
    /// </summary>
    [Fact]
    public void APressOnWhatSticksToTheBottomOrInAnother()
    {
        using var afterText = new Page("<div id=\"k\">text<div id=\"s\" style=\"position: sticky; bottom: 0\"></div><p id=\"e\">x</p></div>", "k 0,0,1024,4000 s 0,2000,1024,50 e 0,2050,1024,1950");
        Assert.Equal("s 5,10 | s 5,10", afterText.Scroll(1000).PressAt(5, 728) + " | " + afterText.Scroll(1400).PressAt(5, 610));

        using var footer = new Page("<div id=\"k\"><p id=\"e\">x</p><div id=\"s\" style=\"position: sticky; bottom: 0\"></div></div>", "k 0,0,1024,3000 e 0,0,1024,2000 s 0,2000,1024,50");
        Assert.Equal("s 5,10 | s 5,10 | e 5,1210", footer.PressAt(5, 728) + " | " + footer.Scroll(400).PressAt(5, 728) + " | " + footer.Scroll(500).PressAt(5, 710));

        using var nested = new Page(
            "<div id=\"k\"><div id=\"s\" style=\"position: sticky; top: 0\"><div id=\"t\" style=\"position: sticky; top: 20px\"></div></div><p id=\"e\">x</p></div>",
            "k 0,300,1024,1400 s 0,300,1024,400 t 0,300,1024,50 e 0,700,1024,1000");
        Assert.Equal("s 5,10 | t 5,10", nested.Scroll(400).PressAt(5, 10) + " | " + nested.PressAt(5, 30));
        Assert.Equal("s 5,345 | t 5,10", nested.Scroll(1640).PressAt(5, 5) + " | " + nested.PressAt(5, 20));
    }

    /// <summary>The heading of a table is pressed where it is held in the window, be it a cell or a row that sticks.</summary>
    [Theory]
    [InlineData("style=\"position: sticky; top: 0\"", "")]
    [InlineData("", "style=\"position: sticky; top: 0\"")]
    public void APressOnTheHeadingOfATable(string ofRow, string ofCell)
    {
        using var page = new Page(
            $"<table id=\"t\"><tr id=\"r\" {ofRow}><th id=\"h\" {ofCell}>x</th></tr><tr><td id=\"d\">x</td></tr></table>",
            "t 0,300,600,2050 r 0,300,600,50 h 0,300,600,50 d 0,350,600,2000");

        Assert.Equal("h 5,10 | h 5,10 | d 5,110", page.PressAt(5, 310) + " | " + page.Scroll(400).PressAt(5, 10) + " | " + page.PressAt(5, 60));
        Assert.Equal("h 5,25", page.Scroll(2315).PressAt(5, 10));
        Assert.Equal("-15", page.Ask("$('h').getBoundingClientRect().top"));
    }

    private const string Button = "<p id=\"p\">x</p><button id=\"a\" popovertarget=\"m\">x</button>";

    /// <summary>
    /// The menu of a button is pressed at that, wherever the page is scrolled to: on each side of it, by an area or by a
    /// function, and where a style sheet has that as well.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom span-right", 0, 305, 650)]
    [InlineData("position-area: bottom span-right", 400, 305, 250)]
    [InlineData("position-area: right", 600, 405, 10)]
    [InlineData("position-area: right", 580, 405, 20)]
    [InlineData("position-anchor: auto; top: anchor(bottom); left: 100px", 400, 105, 250)]
    [InlineData("position-anchor: --other; top: anchor(--a bottom); left: 100px", 400, 105, 250)]
    [InlineData("top: 100px; left: 50px", 400, 55, 110)]
    [InlineData("position: absolute; top: 640px; left: 50px", 400, 55, 250)]
    public void APressOnTheMenuOfAButton(string style, double scroll, double x, double y)
    {
        using var page = new Page(
            $"{Button.Replace("<p ", "<p style=\"anchor-name: --other\" ")}<div id=\"m\" popover=\"manual\" style=\"{style}\"></div><p id=\"q\">x</p>",
            "p 0,0,1024,600 a 300,600,100,40 m 0,0,120,60 q 0,640,1024,3000",
            css: "#a { anchor-name: --a }");
        page.Do("$('a').click()").Scroll(scroll);

        Assert.Equal("m 5,10", page.PressAt(x, y));
        Assert.NotEqual("m", page.PressAt(x + 120, y).Split(' ')[0]);
        Assert.Equal($"{x - 5} {y - 10}", page.Ask("$('m').getBoundingClientRect().left + ' ' + $('m').getBoundingClientRect().top"));
    }

    /// <summary>
    /// The menu is on the page, and goes with a button in a header that sticks: to the edge of the window, but not on the axis
    /// that the button does not have it on. By a name alone, without a <c>position-anchor</c>, it does not.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom span-right", 250)]
    [InlineData("top: anchor(bottom); left: 250px", 250)]
    [InlineData("top: anchor(--a bottom); left: 250px; position-anchor: none", 0)]
    [InlineData("top: 340px; left: anchor(right)", 0)]
    public void AMenuOnThePageGoesWithAHeaderThatSticks(string style, double by)
    {
        using var page = new Page(
            $"<div id=\"k\"><div id=\"s\" style=\"position: sticky; top: 0\"><button id=\"a\" style=\"anchor-name: --a\">x</button></div><p id=\"e\">x</p></div><div id=\"m\" style=\"position: absolute; position-anchor: --a; {style}\">menu</div><p id=\"q\">x</p>",
            "k 0,300,1024,2050 s 0,300,1024,50 a 250,300,100,40 e 0,350,1024,2000 m 0,0,120,60 q 0,2350,1024,3000");
        var left = style.Contains("right)", StringComparison.Ordinal) ? 350 : 250;

        Assert.Equal("m 5,10", page.PressAt(left + 5, 350));
        Assert.Equal("m 5,10", page.Scroll(550).PressAt(left + 5, 350 - 550 + by));
        Assert.Equal($"{left} {340 - 550 + by} {340 + by}", page.Ask("$('m').getBoundingClientRect().left + ' ' + $('m').getBoundingClientRect().top + ' ' + $('m').offsetTop"));
    }

    /// <summary>
    /// The menu of a button that has been scrolled in a box goes to where that is then, for a script and for a press: next to
    /// it, or on the other side of it when there is no room there. Its offset says so, too.
    /// </summary>
    [Theory]
    [InlineData(250, "position-area: bottom span-right; position-try-fallbacks: flip-block", "50,270", "20,120")]
    [InlineData(250, "top: calc(anchor(bottom) + 5px); left: anchor(left); position-try-fallbacks: flip-block", "50,275", "20,125")]
    [InlineData(890, "top: anchor(bottom); left: anchor(left); position-try-fallbacks: flip-block", "50,830", "20,680")]
    public void AMenuOfAButtonInABoxThatIsScrolled(int down, string style, string atRest, string scrolled)
    {
        const string Asked = "[$('m').getBoundingClientRect().left, $('m').getBoundingClientRect().top] + ' ' + [$('m').offsetLeft, $('m').offsetTop]";
        using var page = new Page(
            $"<div id=\"b\" style=\"overflow: hidden\"><button id=\"a\" style=\"anchor-name: --a\">x</button><div id=\"w\"></div></div><div id=\"m\" style=\"position: fixed; position-anchor: --a; {style}\">menu</div>",
            $"b 0,100,400,900 a 50,{down},100,20 w 0,1000,900,1000 m 0,0,50,60");
        Assert.Equal($"{atRest} {atRest}", page.Ask(Asked));

        page.Do("$('b').scrollTo(30, 150)");

        Assert.Equal($"{scrolled} {scrolled}", page.Ask(Asked));
        var at = Array.ConvertAll(scrolled.Split(','), int.Parse);
        Assert.Equal("m 5,10", page.PressAt(at[0] + 5, at[1] + 10));
    }

    /// <summary>
    /// A page is drawn as its boxes are scrolled, and a menu that has no room next to its button is moved back into what
    /// contains it there. A press finds it there, also when the page is scrolled on.
    /// </summary>
    [Theory]
    [InlineData("position-area: right", 160, "120,200")]
    [InlineData("position-area: top", 60, "10,200")]
    [InlineData("position-area: top span-right; position-try-fallbacks: flip-block", 120, "20,290")]
    [InlineData("top: 0; bottom: 0; align-self: anchor-center; left: 320px", 160, "320,200")]
    public void AMenuIsMovedBackAsItIsDrawn(string style, int height, string expected)
    {
        using var page = Card(style, height);
        var at = Array.ConvertAll(expected.Split(','), int.Parse);

        Assert.Equal(expected, page.Ask("[$('m').getBoundingClientRect().left, $('m').getBoundingClientRect().top] + ''"));
        Assert.Equal("m 5,10", page.PressAt(at[0] + 5, at[1] + 10));
        Assert.Equal("m 5,10", page.Scroll(120).PressAt(at[0] + 5, at[1] - 110));
    }

    /// <summary>One that fills what there is between its button and the end of that is as large as the button leaves it room there.</summary>
    [Theory]
    [InlineData("top: anchor(bottom); bottom: 0; left: anchor(right); height: auto", "height: 210px")]
    [InlineData("top: 0; bottom: anchor(top); left: anchor(right); height: auto", "height: 50px")]
    [InlineData("top: anchor(bottom); left: anchor(left); right: 30px; width: auto", "width: 550px")]
    public void AMenuFillsTheRoomThatItsButtonLeaves(string style, string size)
    {
        using var page = Card(style, 60);

        Assert.Contains(size, page.StyleOf("m"), StringComparison.Ordinal);
    }

    // A box of 300 pixels with a list in it that has been scrolled, and with the menu of a button in the list.
    private static Page Card(string style, int height) => new Page(
        "<div id=\"k\" style=\"position: relative\"><div id=\"b\" style=\"overflow: hidden\"><button id=\"a\" style=\"anchor-name: --a\">x</button><div id=\"w\"></div></div>" +
        $"<div id=\"m\" style=\"position: absolute; position-anchor: --a; {style}\">menu</div></div><p id=\"q\">x</p>",
        $"k 0,200,600,300 b 0,200,300,260 a 40,450,100,40 w 0,490,900,1000 m 0,0,120,{height} q 0,500,1024,3000").Do("$('b').scrollTo(20, 200)");

    /// <summary>
    /// A menu that goes by several buttons is taken along by its own, and by another one if that is scrolled by the same box.
    /// Any other counts for where it is with nothing scrolled, and the menu stays in the window on the axis that it has it on.
    /// </summary>
    [Theory]
    [InlineData("fixed; position-anchor: --a; top: anchor(--d bottom); left: anchor(right)", "150,540", "150,540")]
    [InlineData("absolute; position-anchor: --a; top: anchor(--d bottom); left: anchor(right)", "150,540", "150,340")]
    [InlineData("fixed; position-anchor: --d; top: anchor(--a bottom); left: anchor(--c left)", "200,340", "200,340")]
    [InlineData("fixed; position-anchor: --a; top: anchor(--c bottom); left: anchor(--c right)", "300,440", "300,240")]
    public void AMenuOfSeveralButtons(string style, string atRest, string onScrolledPage)
    {
        using var page = new Page(
            "<button id=\"a\" style=\"anchor-name: --a\">x</button><button id=\"c\" style=\"anchor-name: --c\">x</button>" +
            "<div id=\"b\" style=\"overflow: hidden\"><button id=\"d\" style=\"anchor-name: --d\">x</button><div id=\"w\"></div></div>" +
            $"<div id=\"m\" style=\"position: {style}\">menu</div><p id=\"q\">x</p>",
            "a 50,300,100,40 c 200,400,100,40 b 20,440,400,300 d 100,500,100,40 w 20,540,400,1000 m 0,0,120,60 q 0,740,1024,3000");
        page.Do("$('b').scrollTo(0, 20)");

        AssertMenuAt(atRest);
        page.Scroll(200);
        AssertMenuAt(onScrolledPage);

        void AssertMenuAt(string expected)
        {
            var at = Array.ConvertAll(expected.Split(','), int.Parse);
            Assert.Equal(expected, page.Ask("[$('m').getBoundingClientRect().left, $('m').getBoundingClientRect().top] + ''"));
            Assert.Equal("m 5,10", page.PressAt(at[0] + 5, at[1] + 10));
        }
    }

    /// <summary>
    /// A menu is not there when its button is out of sight in a box that is scrolled: it is not drawn, and a press goes to what
    /// is behind it. It is there when the box is around both, or when its place has nothing to do with the button.
    /// </summary>
    [Theory]
    [InlineData("position: fixed; top: 100px; left: anchor(right)", false, true)]
    [InlineData("position: fixed; position-area: right", false, true)]
    [InlineData("position: fixed; top: 100px; left: 150px", false, false)]
    [InlineData("position: fixed; top: 100px; left: anchor(right); position-visibility: always", false, false)]
    [InlineData("position: absolute; top: 100px; left: anchor(right)", true, false)]
    public void AMenuIsNotThereWithoutItsButton(string style, bool isInBox, bool isHidden)
    {
        var menu = $"<div id=\"m\" style=\"position-anchor: --a; {style}\"><i id=\"i\">x</i></div>";
        using var page = new Page(
            $"<div id=\"b\" style=\"overflow: hidden; {(isInBox ? "position: relative" : "")}\"><button id=\"a\" style=\"anchor-name: --a\">x</button><div id=\"w\"></div>{(isInBox ? menu : "")}</div>{(isInBox ? "" : menu)}",
            "b 0,0,1000,700 a 50,90,100,40 w 0,700,1000,1000 m 0,0,120,60 i 0,0,50,20");
        Assert.StartsWith("m ", page.PressAt(260, 115), StringComparison.Ordinal);

        page.Do("$('b').scrollTo(0, 130)");

        Assert.Equal(isHidden, page.PressAt(260, isInBox || style.Contains("area", StringComparison.Ordinal) ? 5 : 115).Split(' ')[0] == "b");
    }

    /// <summary>
    /// One that a function with a name puts next to a button stays in the window there, unless that is its own anchor: the
    /// button that has shown it is so with a <c>position-area</c>, or with <c>position-anchor: auto</c>, and not without
    /// either.
    /// </summary>
    [Fact]
    public void AMenuWithoutAnAnchorOfItsOwnStaysInTheWindow()
    {
        using var page = new Page(
            $"{Button}<div id=\"m\" popover=\"manual\" style=\"top: anchor(--a bottom); left: anchor(--a left)\"></div><p id=\"q\">x</p>",
            "p 0,0,1024,600 a 300,600,100,40 m 0,0,120,60 q 0,640,1024,3000", css: "#a { anchor-name: --a }");
        page.Do("$('a').click()").Scroll(400);

        Assert.Equal("m 5,10", page.PressAt(305, 650));
        Assert.DoesNotContain("position-anchor", page.StyleOf("m"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A menu that has changed sides stays there when the page is scrolled back, for as long as it fits. So does it for a
    /// press, however the host has scrolled the page since it was drawn, and new markup says on which side it is.
    /// </summary>
    [Fact]
    public void AMenuStaysOnTheOtherSide()
    {
        using var page = new Page(
            $"{Button}<div id=\"m\" popover=\"manual\" style=\"position-area: top span-right; position-try-fallbacks: flip-block\"></div><p id=\"q\">x</p>",
            "p 0,0,1024,600 a 300,600,100,40 m 0,0,120,60 q 0,640,1024,3000");
        page.Do("$('a').click()");
        Assert.Equal("m 5,10", page.Scroll(400).PressAt(305, 150));
        Assert.DoesNotContain("data-broiler-position-option", page.Tag("m"), StringComparison.Ordinal);

        // Above the button there is no room at 560. Back at 400 there is, and it stays below, however long the page is drawn
        // at places where it could be on both sides.
        int layouts = page.Layouts;
        page.Scroll(500).Scroll(560);
        for (var i = 0; i < 2500; i++)
            page.Scroll(400 + i % 100);
        page.Scroll(400);
        Assert.Equal(layouts, page.Layouts);
        Assert.Equal("m 5,10 | p 305,550", page.PressAt(305, 250) + " | " + page.PressAt(305, 150));
        Assert.Contains("data-broiler-position-option=\"1\"", page.Tag("m"), StringComparison.Ordinal);
        Assert.Equal("240", page.Ask("$('m').getBoundingClientRect().top"));

        // Once it has been closed it begins again. At the top of the page it can be on the other side as well.
        page.Do("$('m').hidePopover()").Do("$('a').click()");
        Assert.Equal("m 5,10", page.PressAt(305, 150));
        Assert.DoesNotContain("data-broiler-position-option", page.Tag("m"), StringComparison.Ordinal);
        Assert.Equal("m 5,10", page.Scroll(560).Scroll(0).PressAt(305, 650));
    }

    /// <summary>
    /// The fallbacks of a menu can have it next to a button when its own style has not. It goes from one to the next of them
    /// while the page is scrolled, away from where it was laid out.
    /// </summary>
    [Fact]
    public void AMenuGoesByAnAnchorOfItsFallbacksAlone()
    {
        using var page = new Page(
            "<p id=\"p\">x</p><button id=\"a\" style=\"anchor-name: --a\">x</button>" +
            "<div id=\"m\" style=\"position: fixed; top: 740px; left: 20px; position-anchor: --a; position-try-fallbacks: --above, --below\">menu</div><p id=\"q\">x</p>",
            "p 0,0,1024,600 a 300,600,100,40 m 0,0,120,60 q 0,640,1024,3000",
            css: "@position-try --above { inset: auto; position-area: top span-right } @position-try --below { inset: auto; position-area: bottom span-right }");

        Assert.Equal("m 5,10", page.PressAt(305, 550));
        Assert.Equal("m 5,10", page.Scroll(400).PressAt(305, 150));
        Assert.Equal("m 5,10", page.Scroll(560).PressAt(305, 90));
        Assert.Equal("m 5,10", page.Scroll(400).PressAt(305, 250));
    }

    /// <summary>
    /// A turn of the wheel is for what is drawn under the pointer as well: for a long menu at its button, and for the page where
    /// that has been laid out.
    /// </summary>
    [Fact]
    public void ATurnOfTheWheelOverAMenu()
    {
        using var page = new Page(
            $"{Button}<div id=\"m\" popover=\"manual\" style=\"position-area: bottom span-right; overflow: auto\"><div id=\"w\"></div></div><p id=\"q\">x</p>",
            "p 0,0,1024,600 a 300,600,100,40 m 0,0,120,60 w 0,0,120,500 q 0,640,1024,3000");
        page.Do("$('a').click()").Scroll(400);

        Assert.Equal((0, "40"), (page.Wheel(305, 250, 40), page.Ask("$('m').scrollTop")));
        Assert.Equal((30, "40"), (page.Wheel(305, 650, 30), page.Ask("$('m').scrollTop")));
    }

    /// <summary>
    /// The markup leaves it to the renderer where a menu is, which places it anew when the page is scrolled. It says what
    /// that cannot know before it has laid the menu out: how large one with content is by its button.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom; width: anchor-size(width)", "width: 100px", null)]
    [InlineData("position-anchor: auto; top: anchor(bottom); left: anchor(left); right: anchor(right); width: auto", "width: 100px", null)]
    [InlineData("position-anchor: auto; top: anchor(bottom); left: anchor(left); right: 24px; width: auto; padding: 0 10px; border: 2px solid", "width: 676px", null)]
    [InlineData("position-anchor: auto; top: anchor(bottom); left: anchor(left); right: anchor(right)", null, "width")]
    [InlineData("position-anchor: auto; top: anchor(bottom); left: anchor(left)", null, "width")]
    // Down to the end of the window, and of the page, which is 6000 pixels long.
    [InlineData("position-anchor: auto; top: anchor(bottom); left: anchor(left); bottom: 20px; height: auto; box-sizing: border-box", "height: 508px", null)]
    [InlineData("position: absolute; position-anchor: auto; top: anchor(bottom); left: anchor(left); bottom: 20px; height: auto", "height: 5340px", null)]
    public void TheMarkupLeavesAMenusPlaceToTheRenderer(string style, string? said, string? notSaid)
    {
        foreach (var inSheet in new[] { true, false })
        {
            using var page = new Page(
                $"{Button}<div id=\"m\" popover=\"manual\"{(inSheet ? "" : $" style=\"{style}\"")}>menu</div>",
                "p 0,0,1024,600 a 300,600,100,40 m 0,0,120,60", css: inSheet ? $"#m {{ {style} }}" : "");
            page.Do("$('a').click()").Scroll(400);

            var written = page.StyleOf("m");
            Assert.DoesNotContain("0px; left:", written, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\b(top|left): -?[\d.]+px", written);
            Assert.Contains("position-anchor: --", written, StringComparison.Ordinal);
            if (said is not null)
                Assert.True(written.Contains(said, StringComparison.Ordinal), written);
            if (notSaid is not null)
                Assert.DoesNotContain(notSaid, written, StringComparison.Ordinal);
        }
    }

    /// <summary>A menu that is as wide as its button is so for a press as well: the next layout has the width that was drawn.</summary>
    [Fact]
    public void AMenuIsAsWideForAPressAsItIsDrawn()
    {
        using var page = new Page(
            $"{Button}<div id=\"m\" popover=\"manual\" style=\"position-area: bottom span-right; width: anchor-size(width)\">menu</div><p id=\"q\">x</p>",
            "p 0,0,1024,600 a 300,600,400,40 m 0,0,120,60 q 0,640,1024,3000");
        page.Do("$('a').click()").Scroll(400);

        Assert.Contains("width: 400px", page.StyleOf("m"), StringComparison.Ordinal);
        Assert.Equal("m 395,10", page.PressAt(695, 250));
    }

    /// <summary>A host puts its editor on the field with the focus, which is in the header where that is held.</summary>
    [Fact]
    public void TheFieldWithTheFocusIsWhereItIsDrawn()
    {
        using var page = new Page(Header.Replace("<button id=\"b\">x</button>", "<input id=\"b\">"), HeaderBoxes);

        page.Scroll(400).Do("$('b').focus({ preventScroll: true })");

        Assert.Equal((200d, 400d, 100d, 40d), (page.Field!.X, page.Field.Y, page.Field.Width, page.Field.Height));
    }

    /// <summary>A page in a window that the user scrolls, and presses.</summary>
    private sealed class Page : IDisposable
    {
        private const string Script =
            "function $(id) { return document.getElementById(id); }" +
            "addEventListener('mousedown', function (e) { $('out').textContent = e.target.id + ' ' + Math.round(e.offsetX) + ',' + Math.round(e.offsetY); });";

        private readonly InteractiveSession _session;
        private double _scroll;

        public Page(string body, string boxes, string css = "")
        {
            var declared = ComponentPage.Boxes(boxes + " root 0,0,1024,6000 body 0,0,1024,6000");
            var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
            {
                LayoutViewFactory = () => new EngineLayoutView(declared) { LaidOut = () => Layouts++ },
            }));
            var session = engine.ExecuteInteractive([Script], [],
                "<!DOCTYPE html><html id=\"root\"><head><style>body { margin: 0 } [popover] { inset: auto; margin: 0; border: 0; padding: 0 } #out { display: none } " +
                $"{css}</style></head><body id=\"body\">{body}<div id=\"out\"></div></body></html>", "https://example.test/window");
            Assert.NotNull(session);
            _session = session!;
            _session.SetViewport(1024, 768);
            _session.SettleLoadWindow();
        }

        public int Layouts { get; private set; }

        public FocusedTextField? Field => _session.FocusedTextField;

        /// <summary>The user scrolls the page, and the host draws it there, which it tells the bridge.</summary>
        public Page Scroll(double y)
        {
            _session.ScrollViewportTo(0, _scroll = y);
            return this;
        }

        /// <summary>What a press at a point of the window goes to, and where in that it is.</summary>
        public string PressAt(double x, double y)
        {
            _session.DispatchPointer(new PointerInput(PointerInputKind.Down, x, y + _scroll) { ScrollY = _scroll, Buttons = 1 });
            _session.DispatchPointer(new PointerInput(PointerInputKind.Up, x, y + _scroll) { ScrollY = _scroll });
            return PageProbe.OutOf(_session.CurrentHtml(), decode: true);
        }

        /// <summary>Turns the wheel at a point of the window, and answers how far that leaves the host to scroll the page.</summary>
        public double Wheel(double x, double y, double delta) =>
            _session.DispatchWheel(new WheelInput(x, y + _scroll, 0, delta) { ScrollY = _scroll }).PageDeltaY;

        public Page Do(string script)
        {
            _session.RunJavaScriptUrl("javascript:void((function () { " + Uri.EscapeDataString(script) + " })())");
            for (var i = 0; i < 100 && _session.HasWorkDueInLoadWindow; i++)
                _session.Step();
            return this;
        }

        public string Ask(string expression)
        {
            Do($"$('out').textContent = {expression}");
            return PageProbe.OutOf(_session.CurrentHtml(), decode: true);
        }

        /// <summary>The start tag of an element in the markup that the host draws from.</summary>
        public string Tag(string id)
        {
            var html = _session.CurrentHtml();
            var at = html.IndexOf($" id=\"{id}\"", StringComparison.Ordinal);
            return html[html.LastIndexOf('<', at)..html.IndexOf('>', at)];
        }

        public string StyleOf(string id) =>
            Tag(id) is var tag && tag.IndexOf(" style=\"", StringComparison.Ordinal) is >= 0 and var at ? tag[(at + 8)..tag.IndexOf('"', at + 8)] : "";

        public void Dispose() => _session.Dispose();
    }

    /// <summary>
    /// A layout view with each element where a test declares it, by its id, of which the layout engine then has those stick
    /// and has anchors place those that are to: by what the <c>style</c> attributes and the ids in the style sheet say. A
    /// width in one of these is that of the box.
    /// </summary>
    private sealed class EngineLayoutView(IReadOnlyDictionary<string, RectangleF> boxesById) : ILayoutView
    {
        public Action? LaidOut { get; init; }

        public IReadOnlyDictionary<DomElement, BoxGeometry> GetGeometry(
            DomDocument document, SizeF viewport, string baseUrl, Func<DomElement, DomDocument?>? contentDocumentResolver = null)
        {
            LaidOut?.Invoke();
            var boxes = new List<(DomElement Element, CssBox Box)>();
            var page = new CssBox(null!, null, new Uri(baseUrl)) { LayoutEnvironment = new Window(viewport), Display = "block", Size = new SizeF(1024, 6000) };
            var css = string.Concat(document.Descendants().OfType<DomElement>().Where(static element => element.LocalName == "style").Select(static element => element.TextContent));
            Add(document, page);
            try
            {
                NativeAnchorPlacement.Enabled = true;
                NativeAnchorPlacement.PositionTryRules = System.Text.RegularExpressions.Regex.Matches(css, @"@position-try (--[\w-]+) \{([^}]*)\}").ToDictionary(
                    static rule => rule.Groups[1].Value,
                    IReadOnlyDictionary<string, string> (rule) => Declarations(rule.Groups[2].Value).ToDictionary(static declared => declared.Property, static declared => declared.Value));
                CssBox.RunStickyPositioning(page);
                CssBox.RunNativeAnchorPlacement(page);
            }
            finally
            {
                NativeAnchorPlacement.Enabled = false;
                NativeAnchorPlacement.PositionTryRules = null;
            }

            return boxes.ToDictionary(static laidOut => laidOut.Element, static BoxGeometry (laidOut) =>
                new BoxGeometry(laidOut.Box.Bounds, laidOut.Box.Bounds, laidOut.Box.Bounds) { SticksToWindow = laidOut.Box.SticksToWindow, Anchored = laidOut.Box.Anchored });

            void Add(DomNode node, CssBox around)
            {
                foreach (var element in node.ChildElements)
                {
                    var box = around;
                    if (element.GetAttributeByQualifiedName("id") is { } id && boxesById.TryGetValue(id, out var declared) &&
                        (element.GetAttributeByQualifiedName("popover") is null || element.GetAttributeByQualifiedName("data-broiler-top-layer") is not null))
                    {
                        var attributes = element.Attributes.Values.ToDictionary(static attribute => attribute.QualifiedName, static attribute => attribute.Value, StringComparer.OrdinalIgnoreCase);
                        box = new CssBox(around, new HtmlTag(element.LocalName, false, attributes), page.BaseUrl) { Location = declared.Location, Size = declared.Size, Display = "block", SourceElement = element };
                        if (element.LocalName is "tr")
                        {
                            box.Display = "table-row";
                            box.PlaceRows(declared);
                        }

                        foreach (var (property, value) in StyleOf(id).Concat(Declarations(attributes.GetValueOrDefault("style") ?? "")))
                        {
                            CssUtils.SetPropertyValue(box, property, value);
                            if (!float.TryParse(value.Replace("px", ""), CultureInfo.InvariantCulture, out var pixels))
                                continue;

                            if (property == "width")
                                box.Size = box.Size with { Width = pixels };
                            else if (box.Position == "absolute" && property == "top")
                                box.Location = box.Location with { Y = pixels };
                            else if (box.Position == "absolute" && property == "left")
                                box.Location = box.Location with { X = pixels };
                        }

                        // Those with nothing in them are sized by their anchors.
                        if (element.GetAttributeByQualifiedName("popover") is not null || element.ChildNodes.Count > 0)
                            _ = new CssBox(box, null, page.BaseUrl) { Display = "block" };
                        boxes.Add((element, box));
                    }

                    Add(element, box);
                }
            }

            IEnumerable<(string Property, string Value)> StyleOf(string id) =>
                css.IndexOf($"#{id} {{", StringComparison.Ordinal) is >= 0 and var at ? Declarations(css[(css.IndexOf('{', at) + 1)..css.IndexOf('}', at)]) : [];

            static IEnumerable<(string Property, string Value)> Declarations(string style) =>
                style.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static declaration => declaration.Split(':', 2, StringSplitOptions.TrimEntries))
                    .Where(static parts => parts.Length == 2).Select(static parts => (parts[0], parts[1]));
        }

        public void Dispose()
        {
        }

        private sealed class Window(SizeF size) : ILayoutEnvironment
        {
            private static readonly Broiler.Graphics.Text.ILayoutFont TheFont = new Font();
            public Broiler.Graphics.Text.ILayoutFont GetFont(string family, double size, LayoutFontStyle style, string? fontFeatures = null) => TheFont;
            public SizeF MeasureText(Broiler.Graphics.Text.ILayoutFont font, string text) => SizeF.Empty;
            public void MeasureText(Broiler.Graphics.Text.ILayoutFont font, string text, double maxWidth, out int charFit, out double charFitWidth) => (charFit, charFitWidth) = (0, 0);
            public double GetWhitespaceWidth(Broiler.Graphics.Text.ILayoutFont font) => 0;
            public ImageIntrinsics GetImageIntrinsics(object imageHandle) => default;
            public Broiler.Graphics.Color.BColor ParseColor(string value) => default;
            public void RequestRefresh(bool relayout) { }
            public SizeF ViewportSize => size;
            public PointF RootLocation => PointF.Empty;
            public SizeF ActualSize { get; set; }
            public bool AvoidGeometryAntialias => false;
            public SizeF PageSize => new(99999, 99999);
            public int MarginTop => 0;
            public void ReportLayoutError(string message, Exception? exception = null) { }
            public bool AvoidAsyncImagesLoading => true;
            public bool AvoidImagesLateLoading => true;
            public ILayoutImageLoader CreateImageLoader(Action<object?, RectangleF, bool> onComplete) => null!;
            public string FormatListMarker(int number, string style) => string.Empty;
        }

        private sealed class Font : Broiler.Graphics.Text.ILayoutFont
        {
            public double Size => 12;
            public double Height => 16;
            public double UnderlineOffset => 0;
            public double LeftPadding => 0;
            public string? FontFeatures => null;
        }
    }
}
