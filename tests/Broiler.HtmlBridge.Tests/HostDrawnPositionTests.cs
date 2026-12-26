namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Where things are for the user, on a page of which a script is told where they are in Chromium
/// (<see cref="ScrolledPositionTests"/>): where a host draws them.
/// </summary>
/// <remarks>
/// A host scrolls the page as a whole, and draws from markup that says where the boxes and the frames in it are scrolled
/// to (<see cref="ScrolledMarkupTests"/>). It leaves what is fixed in the window where that is, and what sticks to the window
/// or goes with an anchor is where Chromium has it (<see cref="StuckAndAnchoredPressTests"/>). A press has to go to what the
/// user sees. One of these counts the layouts, so they run apart from every other test
/// (<see cref="RetainedLayoutCollection"/>).
/// </remarks>
[Collection(nameof(RetainedLayoutCollection))]
public class HostDrawnPositionTests
{
    /// <summary>
    /// A press on something in a box or a frame that a script has scrolled goes to what is drawn there, which is what that
    /// is scrolled to, and says where in it it is. So does one on what sticks to the window.
    /// </summary>
    [Fact]
    public void APressGoesToWhatIsDrawn()
    {
        using var page = new ComponentPage(
            "<div id=\"k\"><button id=\"s\" style=\"position: sticky; top: 0\">x</button></div><div id=\"b\" style=\"overflow: auto\"><button id=\"c\">x</button><div id=\"d\"></div></div>" +
            "<iframe id=\"f\" srcdoc=\"<html id='in'><body><button id='i'>x</button><div id='j'></div></body></html>\"></iframe>",
            "k 10,300,300,2000 s 10,300,100,20 b 10,500,300,200 c 10,510,100,20 d 10,530,100,900 f 10,800,300,200 in 10,800,300,900 i 10,810,100,20 j 10,830,100,800",
            // The global document is the frame's while an event in that is heard.
            "var out = $('out'); function hear(d) { d.addEventListener('click', function (e) { notes.push(e.target.id + ' ' + e.offsetX + ',' + e.offsetY); out.textContent = notes.join('\\n'); }); }" +
            "function top(e) { return e.id + ' ' + Math.round(e.getBoundingClientRect().top); } hear(document);",
            size: "5000,5000");
        page.Do("hear($('f').contentDocument); scrollTo(0, 400); $('b').scrollTop = 150; $('f').contentWindow.scrollTo(0, 100)");

        Assert.Equal("s 0 c -40 i -90", page.Ask("top($('s')) + ' ' + top($('c')) + ' ' + top($('f').contentDocument.getElementById('i'))"));
        Assert.Equal("d 5,135", page.Click(15, 515).Notes());
        Assert.Equal("j 5,85", page.Click(15, 815).Notes());
        Assert.Equal("d j", page.Ask("nameOf(document.elementFromPoint(15, 115)) + ' ' + nameOf($('f').contentDocument.elementFromPoint(5, 15))"));
        Assert.Equal("s 5,5", page.Click(15, 405).Notes());

        // The user scrolls back up, and the button is where the page has it.
        page.Do("scrollTo(0, 200)");
        Assert.Equal("s 5,5 s 100", page.Click(15, 305).Notes() + " " + page.Ask("top($('s'))"));
    }

    /// <summary>
    /// A panel that is fixed in the window is drawn there however the page is scrolled, and what a list in it is scrolled to
    /// is in it. A script is told the same places.
    /// </summary>
    [Fact]
    public void AScrolledListInAFixedPanel()
    {
        using var page = new ComponentPage(
            "<div id=\"k\" style=\"position: fixed; left: 50px; top: 60px\"><div id=\"b\" style=\"left: 10px; top: 10px; overflow: hidden\"><button id=\"c\" style=\"left: 0; top: 900px\">x</button><div id=\"d\" style=\"left: 0; top: 0\"></div></div></div>",
            "k 50,60,320,220 b 60,70,300,200 c 60,970,100,20 d 60,70,1,2000", size: "5000,5000");
        page.Do("scrollTo(0, 400); $('b').scrollTop = 850");

        Assert.Equal("120 c", page.Ask("$('c').getBoundingClientRect().top + ' ' + nameOf(document.elementFromPoint(70, 125))"));
        Assert.Equal("c", page.Click(70, 525).Ask("focused()"));
    }

    private const string NotePresses = "['k', 'm'].forEach(function (id) { if ($(id)) $(id).addEventListener('mousedown', function (e) { note(nameOf(e.target) + ' ' + e.offsetX + ',' + e.offsetY); }); });";

    /// <summary>
    /// The menu of a button is at the button wherever the page is scrolled: a script is told so, as in Chromium, and a
    /// host draws it there. While the user scrolls it stays where it is in the window, until the page is drawn again.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom", 400, 200)]
    [InlineData("top: anchor(bottom); left: anchor(left)", 400, 200)]
    [InlineData("top: anchor(bottom); left: 0; right: 0; justify-self: anchor-center", 400, 200)]
    [InlineData("top: anchor(bottom); left: 20px", 20, 20)]
    public void AMenuOnAScrolledPage(string placed, int laidOut, int left)
    {
        using var page = new ComponentPage(
            $"<button id=\"a\" popovertarget=\"k\">x</button><div id=\"k\" popover style=\"position: fixed; position-anchor: auto; left: auto; top: auto; right: auto; bottom: auto; {placed}\"></div>",
            $"a 400,500,100,40 k {laidOut},540,100,60", size: "5000,5000");
        page.Do("$('a').click(); scrollTo(200, 400);" + NotePresses);

        Assert.Equal($"200,100 {left},140", page.Ask("['a', 'k'].map(function (id) { var r = $(id).getBoundingClientRect(); return r.left + ',' + r.top; }).join(' ')"));
        Assert.Matches("<div id=\"k\"[^>]* top: 140px", page.Rendered);
        Assert.Matches($"<div id=\"k\"[^>]* left: {left}px", page.Rendered);
        Assert.Equal("k 5,10", page.Click(left + 205, 550).Notes());

        Assert.Equal("k 5,10", page.ScrollByUser(200, 300).Click(left + 205, 450).Notes());
        Assert.Equal("k 5,10", page.Click(left + 205, 550).Notes());
        Assert.Equal("k 5,10", page.ScrollByUser(0, 0).Click(left + 5, 250).Notes());

        // At the top of the page the layout engine places it, but for one with an anchor().
        Assert.Equal("k 5,10", page.Do("scrollTo(0, 0)").Click(laidOut + 5, 550).Notes());
    }

    /// <summary>The menu of an item in a menu is at that item, which is where its own menu is.</summary>
    [Fact]
    public void AMenuOfAnItemInAMenu()
    {
        const string placed = "position: fixed; left: auto; top: auto;";
        using var page = new ComponentPage(
            $"<button id=\"a\" style=\"anchor-name: --a\">x</button><div id=\"k\" style=\"{placed} position-anchor: --a; position-area: bottom\"><div id=\"i\" style=\"anchor-name: --i\"></div></div>" +
            $"<div id=\"m\" style=\"{placed} position-anchor: --i; top: anchor(top); left: anchor(right)\"></div>",
            "a 100,500,100,40 k 100,540,100,60 i 100,550,100,20 m 200,550,100,60", size: "5000,5000");
        page.Do("scrollTo(0, 400);" + NotePresses);

        Assert.Equal("140 150 150", page.Ask("['k', 'i', 'm'].map(function (id) { return $(id).getBoundingClientRect().top; }).join(' ')"));
        Assert.Matches("<div id=\"m\"[^>]* left: 200px; top: 150px", page.Rendered);
        Assert.Equal("m 5,10, i 5,10", page.Click(205, 560).Click(105, 560).Notes());
    }

    /// <summary>A host puts its editor on the field with the focus. One that is fixed in the window is as far down the page as that is scrolled.</summary>
    [Fact]
    public void TheFieldWithTheFocusIsWhereItIsDrawn()
    {
        using var page = new ComponentPage("<input id=\"a\"><input id=\"c\" style=\"position: fixed\">", "a 50,600,200,20 c 300,50,200,22", size: "5000,5000");
        page.Do("scrollTo(30, 400)");

        page.Do("$('a').focus()");
        Assert.Equal((50d, 600d, 200d, 20d), (page.Field!.X, page.Field.Y, page.Field.Width, page.Field.Height));

        page.Do("$('c').focus()");
        Assert.Equal((330d, 450d, 200d, 22d), (page.Field!.X, page.Field.Y, page.Field.Width, page.Field.Height));
    }

    /// <summary>
    /// A layout is of the page as if nothing in it were scrolled, and holds however it is: a script that scrolls and asks
    /// where things are, again and again, has the page laid out no more often than one that asks once.
    /// </summary>
    [Fact]
    public void WhereThingsAreAfterAScrollTakesNoOtherLayout()
    {
        using var page = new ComponentPage(
            "<div id=\"k\"><button id=\"s\" style=\"position: sticky; top: 0\">x</button></div><div id=\"b\" style=\"overflow: auto\"><button id=\"c\">x</button><div id=\"d\"></div></div>",
            "k 0,300,300,2000 s 0,300,100,20 b 0,500,300,200 c 0,600,100,20 d 0,620,100,900",
            "function told() { return $('s').getBoundingClientRect().top + '/' + $('c').getBoundingClientRect().top + '/' + nameOf(document.elementFromPoint(5, 5)); }",
            size: "5000,5000");
        int LayoutsFor(string expected, string expression)
        {
            var before = page.Layouts;
            Assert.Equal(expected, page.Ask(expression));
            return page.Layouts - before;
        }

        page.Ask("told()");
        Assert.Equal(
            LayoutsFor("300/600/root", "told()"),
            LayoutsFor("100/390/root 0/180/s 0/-30/d", "[1, 2, 3].map(function (i) { scrollTo(0, i * 200); $('b').scrollTop = i * 10; return told(); }).join(' ')"));
    }
}
