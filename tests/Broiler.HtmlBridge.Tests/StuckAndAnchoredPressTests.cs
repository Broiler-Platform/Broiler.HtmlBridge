using System.Drawing;
using System.Globalization;

using Broiler.CSS;
using Broiler.Layout;
using Broiler.Layout.IR;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// On a page that the user has scrolled, a press goes to what is drawn there. So it does where that does not simply go with
/// the page: a header that sticks to the window, and a menu that goes with its button.
/// </summary>
/// <remarks>
/// <para>
/// The layout says how such a box goes (<see cref="StickyPosition"/>, <see cref="AnchoredPosition"/>). Broiler.HTML asks that
/// to draw it and the bridge to find it, so that both have it in the same place. A script is told that place, too.
/// </para>
/// <para>
/// All places are Chromium's, measured over the same pages in a window of 1024 by 768 pixels. Broiler.HTML's
/// <c>ScrolledPageTests</c> has the same cases for what is drawn. The boxes declared are where the layout has things while
/// nothing is scrolled, and points and places are the window's.
/// </para>
/// </remarks>
[Collection(nameof(RetainedLayoutCollection))]
public class StuckAndAnchoredPressTests
{
    private const string Listening =
        "function rect(id) { var r = $(id).getBoundingClientRect(); return [r.left, r.top, r.width, r.height].join(); }" +
        "document.addEventListener('mousedown', function (e) { note(nameOf(e.target) + ' ' + e.offsetX + ',' + e.offsetY); });";

    private static readonly RectangleF Window = new(0, 0, 1024, 768);

    private static ComponentPage Page(string body, string boxes, Func<string, BoxGeometry, BoxGeometry> says, string script = "") =>
        new(body, boxes, Listening + script, size: "5000,5000", says: says);

    private static RectangleF Rect(string declared) => ComponentPage.Boxes("box " + declared)["box"];

    private static string Declared(RectangleF rect) => FormattableString.Invariant($"{rect.X},{rect.Y},{rect.Width},{rect.Height}");

    /// <summary>What the user presses at a point of the window, and where in that.</summary>
    private static string Pressed(ComponentPage page, double x, double y) =>
        page.Press(x + page.Scrolled.X, y + page.Scrolled.Y).Notes();

    /// <summary>
    /// Scrolls the page to one position after the other, and checks each time that a box is where it is expected: a script is
    /// told so, and the user presses it at its corners and not next to them.
    /// </summary>
    /// <param name="states">Where the page is scrolled to and where the box is then, as <c>x,y>left,top</c>.</param>
    private static void Goes(ComponentPage page, string id, string states, bool byUser = false)
    {
        foreach (var state in states.Split(' '))
        {
            var (at, expected) = (state.Split('>')[0], state.Split('>')[1]);
            var scrolled = Array.ConvertAll(at.Split(','), static number => double.Parse(number, CultureInfo.InvariantCulture));
            _ = byUser ? page.ScrollByUser(scrolled[0], scrolled[1]) : page.Do($"scrollTo({at})");

            var told = page.Ask($"rect('{id}')");
            Assert.Equal($"{at}>{expected}", $"{at}>{string.Join(',', told.Split(',')[..2])}");

            var box = Rect(told);
            foreach (var (x, y) in new[] { (box.Left, box.Top), (box.Right - 1, box.Bottom - 1) })
            {
                if (Window.Contains(x, y))
                    Assert.Equal($"{at}: {id} {x - box.Left},{y - box.Top}", $"{at}: {Pressed(page, x, y)}");
            }

            foreach (var (x, y) in new[] { (box.Left - 1, box.Top), (box.Left, box.Top - 1), (box.Right, box.Bottom - 1), (box.Right - 1, box.Bottom) })
            {
                if (Window.Contains(x, y))
                    Assert.DoesNotContain($" {id} ", $"{at}: {Pressed(page, x, y)}", StringComparison.Ordinal);
            }
        }
    }

    /// <summary>Where the page and a box are scrolled to after each turn of the wheel, down over a point of the window.</summary>
    private static string AfterTurns(ComponentPage page, string id, params (double X, double Y, double Down)[] turns) =>
        string.Join(" | ", turns.Select(turn => page.Wheel(turn.X, turn.Y, 0, turn.Down).Ask($"at('{id}')")));

    // ── What sticks to the window ────────────────────────────────────────────

    /// <summary>What the engine says of a box that sticks. It has it where it sticks while nothing is scrolled.</summary>
    private static StickyPosition Sticks(string insets, string flow, string within)
    {
        float? Inset(string side) => insets.Split(';').Select(static inset => inset.Split(':')).FirstOrDefault(inset => inset[0].Trim() == side) is [_, var value]
            ? float.Parse(value.Replace("px", ""), CultureInfo.InvariantCulture)
            : null;
        var position = new StickyPosition
        {
            InFlow = Rect(flow), Within = Rect(within),
            Top = Inset("top"), Right = Inset("right"), Bottom = Inset("bottom"), Left = Inset("left"),
        };
        return position with { LaidOutBy = position.ShiftIn(Window) };
    }

    private static string LaidOut(StickyPosition position) => Declared(new RectangleF(position.InFlow.Location + position.LaidOutBy, position.InFlow.Size));

    /// <summary>To any edge of the window, and as long as its block lasts.</summary>
    [Theory]
    [InlineData("top: 0", "0,300,1024,50", "0,0,1024,5000", "0,0>0,300 0,299>0,1 0,300>0,0 0,301>0,0 0,2000>0,0 0,200>0,100")]
    [InlineData("top: 20px", "0,300,1024,50", "0,0,1024,5000", "0,279>0,21 0,281>0,20 0,400>0,20")]
    [InlineData("top: 0", "0,100,1024,50", "0,100,1024,550", "0,300>0,0 0,600>0,0 0,620>0,-20 0,700>0,-100")]
    [InlineData("bottom: 0", "0,1500,1024,50", "0,0,1024,5000", "0,0>0,718 0,400>0,718 0,782>0,718 0,783>0,717 0,1000>0,500 0,1600>0,-100")]
    [InlineData("bottom: 0", "0,2200,1024,50", "0,1000,1024,1250", "0,0>0,1000 0,200>0,800 0,282>0,718 0,300>0,718 0,1482>0,718 0,1700>0,500")]
    [InlineData("top: 0; bottom: 0", "0,1500,1024,50", "0,0,1024,5000", "0,0>0,718 0,400>0,718 0,1000>0,500 0,1501>0,0 0,1700>0,0")]
    [InlineData("left: 0", "300,0,80,200", "0,0,5000,200", "299,0>1,0 400,0>0,0 400,100>0,-100 1900,0>0,0")]
    [InlineData("right: 10px", "1500,0,80,200", "0,0,5000,200", "0,0>934,0 300,0>934,0 566,0>934,0 567,0>933,0 900,0>600,0")]
    [InlineData("top: 10px; left: 20px", "20,200,80,50", "0,0,5000,5000", "0,0>20,200 100,100>20,100 400,400>20,10 1900,2200>20,10")]
    public void ItSticksToTheWindow(string insets, string flow, string block, string states)
    {
        var position = Sticks(insets, flow, block);
        using var page = Page(
            $"<div id=\"k\"><div id=\"p\"></div><div id=\"h\" style=\"position: sticky; {insets}\"></div></div>",
            $"k {block} p {block} h {LaidOut(position)}", (id, box) => id == "h" ? box with { Sticky = position } : box);

        Goes(page, "h", states);
    }

    /// <summary>Two in one block stick to the same edge, and the later one covers the other.</summary>
    [Fact]
    public void ThereAreTwoInOneBlock()
    {
        var (a, b) = (Sticks("top: 0", "0,100,1024,50", "0,0,1024,5000"), Sticks("top: 0", "0,350,1024,50", "0,0,1024,5000"));
        using var page = Page(
            "<div id=\"a\" style=\"position: sticky; top: 0\"></div><div id=\"b\" style=\"position: sticky; top: 0\"></div>",
            $"a {LaidOut(a)} b {LaidOut(b)}", (id, box) => box with { Sticky = id switch { "a" => a, "b" => b, _ => null } });

        page.Do("scrollTo(0, 340)");
        Assert.Equal("0,0,1024,50 0,10,1024,50", page.Ask("rect('a') + ' ' + rect('b')"));
        Assert.Equal("a 5,5 b 5,0", Pressed(page, 5, 5) + " " + Pressed(page, 5, 10));

        page.Do("scrollTo(0, 400)");
        Assert.Equal("b 5,5", Pressed(page, 5, 5));
    }

    /// <summary>One in another goes along with that, and sticks by itself from there. It does not leave it.</summary>
    [Theory]
    [InlineData("top: 0", "top: 60px", "0,80>0,20/0,80 0,100>0,0/0,60 0,400>0,0/0,60")]
    [InlineData("top: -100px", "top: 10px", "0,80>0,20/0,80 0,160>0,-60/0,10 0,200>0,-100/0,10 0,400>0,-100/0,10")]
    public void OneIsInAnother(string outerInsets, string innerInsets, string states)
    {
        var (outer, inner) = (Sticks(outerInsets, "0,100,1024,200", "0,0,1024,5000"), Sticks(innerInsets, "0,160,1024,50", "0,100,1024,200"));
        using var page = Page(
            $"<div id=\"o\" style=\"position: sticky; {outerInsets}\"><div id=\"h\" style=\"position: sticky; {innerInsets}\"><button id=\"c\" style=\"left: 20px; top: 10px\">x</button></div></div>",
            $"o {LaidOut(outer)} h {LaidOut(inner)} c 20,170,100,20", (id, box) => box with { Sticky = id switch { "o" => outer, "h" => inner, _ => null } });

        foreach (var state in states.Split(' '))
        {
            var expected = state.Split('>')[1].Split('/');
            page.Do($"scrollTo({state.Split('>')[0]})");

            Assert.Equal($"{expected[0]},1024,200 {expected[1]},1024,50", page.Ask("rect('o') + ' ' + rect('h')"));
            var top = Rect(expected[1] + ",0,0").Top;
            Assert.Equal("h 5,5 c 5,5", Pressed(page, 5, top + 5) + " " + Pressed(page, 25, top + 15));
        }
    }

    /// <summary>
    /// It lies over what goes by behind it, unless that comes later and is positioned, or has a higher <c>z-index</c>. That
    /// counts within what it is in. With one below zero it is behind the page itself.
    /// </summary>
    /// <param name="presses">Where the page is scrolled to, a point of the window, and what is pressed there: <c>y@x,y=id</c>.</param>
    [Theory]
    [InlineData("z-index: 5", "position: relative; z-index: 2", "position: relative; z-index: 9", "330@16,48=h 330@16,80=r 420@16,48=h 420@528,16=h 420@528,48=q 520@528,16=q 520@528,48=h")]
    [InlineData("", "position: static", "position: relative", "330@16,48=h 330@16,80=r 420@16,48=h 420@528,16=h 420@528,48=q")]
    [InlineData("z-index: -1", "position: static", "position: relative", "330@16,16=k 330@16,48=r 420@16,16=r")]
    public void SomethingGoesByBehindIt(string style, string first, string second, string presses)
    {
        var position = Sticks("top: 0", "0,300,1024,50", "0,0,1024,5000");
        using var page = Page(
            $"<div id=\"k\" style=\"position: static\"><div id=\"h\" style=\"position: sticky; top: 0; {style}\"></div><div id=\"r\" style=\"{first}\"></div><div id=\"q\" style=\"{second}\"></div></div>",
            $"k 0,0,1024,5000 h {LaidOut(position)} r 0,350,1024,100 q 500,450,524,100", (id, box) => id == "h" ? box with { Sticky = position } : box);

        Assert.Equal(presses, string.Join(' ', presses.Split(' ').Select(press =>
        {
            var (at, point) = (press.Split('@')[0], press.Split('@')[1].Split('=')[0]);
            page.Do($"scrollTo(0, {at})");
            var place = Rect(point + ",0,0");
            return $"{at}@{point}={Pressed(page, place.X, place.Y).Split(' ')[0]}";
        })));
    }

    /// <summary>
    /// What is in it goes with it: a menu in it that is positioned, what a frame in it shows, and what a box in it is scrolled
    /// to. A host puts its editor on the field in it with the focus.
    /// </summary>
    [Fact]
    public void ThereIsSomethingInIt()
    {
        var position = Sticks("top: 0", "0,300,1024,50", "0,0,1024,5000");
        using var page = Page(
            "<div id=\"h\" style=\"position: sticky; top: 0\"><input id=\"c\"><div id=\"m\"></div><div id=\"b\" style=\"overflow: hidden\"><div id=\"d\"></div><div id=\"e\"></div></div>" +
            "<iframe id=\"f\" srcdoc=\"<html id='in'><body><button id='i'>x</button></body></html>\"></iframe></div>",
            $"h {LaidOut(position)} c 20,310,100,20 m 200,350,100,200 b 400,300,100,50 d 400,300,100,200 e 400,500,100,200 f 600,300,100,50 in 600,300,100,50 i 610,310,50,20",
            (id, box) => id == "h" ? box with { Sticky = position } : box, "function hear(d) { d.addEventListener('mousedown', function (e) { note(e.target.id + ' ' + e.offsetX + ',' + e.offsetY); }); }");
        page.Do("hear($('f').contentDocument); scrollTo(0, 400); $('b').scrollTop = 180; $('c').focus()");

        Assert.Equal((20d, 410d), (page.Field!.X, page.Field.Y));
        Assert.Equal("m 5,10 d 5,185 e 5,5 i 5,5", string.Join(' ', Pressed(page, 205, 60), Pressed(page, 405, 5), Pressed(page, 405, 25), Pressed(page, 615, 15)));
    }

    /// <summary>
    /// The wheel scrolls a list in it where that is drawn, and the page beside it or once the list is at its end. The host is
    /// told that place on the page, to move there what is in the list.
    /// </summary>
    [Fact]
    public void AListInItIsScrolledByTheWheel()
    {
        var position = Sticks("top: 0", "0,300,1024,50", "0,0,1024,5000");
        using var page = Page(
            "<div id=\"h\" style=\"position: sticky; top: 0\"><div id=\"b\" style=\"overflow: auto\"><div id=\"d\"></div></div></div>",
            $"h {LaidOut(position)} b 400,300,100,50 d 400,300,1,140", (id, box) => id == "h" ? box with { Sticky = position } : box);

        Assert.Equal("400/60 | 400/90 | 460/90 | 520/90 | 520/30",
            AfterTurns(page.ScrollByUser(0, 400), "b", (450, 25, 60), (450, 25, 60), (450, 25, 60), (450, 100, 60), (450, 25, -60)));
        Assert.Equal(new ScrolledPart(400, 520, 100, 50, 0, -60, false), page.Wheel(450, 25, 0, 60).Turned.Scrolled);
    }

    // ── What goes with an anchor ─────────────────────────────────────────────

    private const string Auto = "position: fixed; left: auto; top: auto; right: auto; bottom: auto; ";

    /// <summary>The areas next to the button that a menu is in, and falls back to.</summary>
    private static readonly Dictionary<string, PositionAreaValue[]> Areas = new[]
    {
        "bottom span-right", "bottom", "right", "bottom span-right, top span-right",
    }.ToDictionary(static areas => areas, static areas => areas.Split(", ").Select(static area => PositionAreaValue.Parse(area)!).ToArray());

    /// <summary>A menu that its button has shown, by a click on that. It is not closed by a press.</summary>
    private static ComponentPage MenuPage(string areas, string button, string menu, string around = "", StickyPosition? sticky = null, string buttonStyle = "")
    {
        var style = areas.Split(", ") is [var area, .. var others]
            ? $"position-area: {area};" + (others.Length > 0 ? $" position-try-fallbacks: {string.Join(", ", others)}" : "")
            : "";
        var invoker = $"<button id=\"b\" popovertarget=\"m\" style=\"{buttonStyle}\">x</button>";
        var page = Page(
            $"{(around.Length > 0 ? $"<div id=\"h\" style=\"{around}\">{invoker}</div>" : invoker)}<div id=\"m\" popover=\"manual\" style=\"{Auto}{style}\"></div>",
            $"b {button} m {menu}" + (sticky is null ? around.Length > 0 ? " h 0,0,1024,50" : "" : $" h {LaidOut(sticky)}"),
            (id, box) => id switch
            {
                "m" => box with { Anchored = AnchoredPosition.InAreas(box.BorderBox, Rect(button), Window, Areas[areas]) },
                "h" => box with { Sticky = sticky },
                _ => box,
            });
        page.Do("$('b').click()");
        return page;
    }

    /// <summary>
    /// The menu of a button is fixed in the window, and goes with the button on the page. Where it is centred on that, it is
    /// kept in the window for as long as the button is.
    /// </summary>
    [Theory]
    [InlineData("bottom span-right", "100,600,120,40", "100,640,200,60", "0,0>100,640 0,200>100,440 0,400>100,240 0,700>100,-60 0,400>100,240")]
    [InlineData("bottom span-right", "700,600,120,40", "700,640,200,60", "300,400>400,240 500,100>200,540")]
    [InlineData("bottom", "500,100,120,40", "460,140,200,60", "400,0>60,140 465,0>0,140 500,0>0,140 540,0>-40,140 600,0>-100,140")]
    [InlineData("right", "100,600,120,40", "220,590,200,60", "0,570>220,20 0,595>220,0 0,600>220,0 0,610>220,-10")]
    public void AMenuGoesWithItsButton(string area, string button, string menu, string states)
    {
        using var page = MenuPage(area, button, menu);

        Goes(page, "m", states);
    }

    /// <summary>That of a button in a header stays where that does: in the window, or where it sticks to that.</summary>
    [Theory]
    [InlineData("position: fixed", null, "100,0,120,40", "100,40,200,60", "0,400>100,40 0,1500>100,40")]
    [InlineData("position: sticky; top: 0", "0,300,1024,50", "100,300,120,40", "100,340,200,60", "0,0>100,340 0,200>100,140 0,400>100,40 0,1500>100,40")]
    public void AMenuGoesWithAButtonInAHeader(string around, string? flow, string button, string menu, string states)
    {
        using var page = MenuPage("bottom span-right", button, menu, around, flow is null ? null : Sticks("top: 0", flow, "0,0,1024,5000"));

        Goes(page, "m", states);
    }

    /// <summary>
    /// The wheel scrolls it where it is drawn, and the page once it is at its end. Then it has gone from under the pointer
    /// with its button.
    /// </summary>
    [Fact]
    public void AMenuIsScrolledByTheWheel()
    {
        using var page = Page(
            $"<button id=\"b\" popovertarget=\"m\">x</button><div id=\"m\" popover=\"manual\" style=\"{Auto}position-area: bottom span-right; overflow: auto\"><div id=\"c\"></div></div>",
            "b 100,600,120,40 m 100,640,200,60 c 100,640,1,130",
            static (id, box) => id == "m" ? box with { Anchored = AnchoredPosition.InAreas(box.BorderBox, Rect("100,600,120,40"), Window, Areas["bottom span-right"]) } : box);
        page.Do("$('b').click()").ScrollByUser(0, 400);

        Assert.Equal("400/60 | 400/70 | 460/70 | 400/70 | 460/70 | 460/10",
            AfterTurns(page, "m", (150, 250, 60), (150, 250, 60), (150, 250, 60), (150, 250, -60), (150, 250, 60), (150, 190, -60)));
        Assert.Equal(new ScrolledPart(100, 640, 200, 60, 0, -60, false), page.Wheel(150, 190, 0, 60).Turned.Scrolled);
    }

    /// <summary>
    /// It goes only on the axis on which it is placed by the anchor. That is read from its style where the layout does not
    /// say how it goes.
    /// </summary>
    [Theory]
    [InlineData("top: anchor(bottom); left: 30px", "30,640,200,60", "0,400>30,240 300,400>30,240")]
    [InlineData("left: anchor(right); top: 30px", "820,30,200,60", "0,400>820,30 300,400>520,30")]
    [InlineData("left: anchor(right); top: anchor(bottom)", "820,640,200,60", "300,400>520,240")]
    [InlineData("top: 30px; left: 0; right: 0; justify-self: anchor-center", "660,30,200,60", "300,400>360,30")]
    [InlineData("top: 30px; left: 40px", "40,30,200,60", "300,400>40,30")]
    public void AMenuGoesOnTheAxisOfItsAnchor(string style, string menu, string states)
    {
        using var page = Page(
            $"<button id=\"b\" style=\"anchor-name: --b\">x</button><div id=\"m\" style=\"{Auto}position-anchor: --b; {style}\"></div>", $"b 700,600,120,40 m {menu}", static (_, box) => box);

        Goes(page, "m", states);
    }

    /// <summary>
    /// A menu takes the button that has shown it for its anchor with <c>position-anchor: auto</c>, and without a word on that
    /// when it has a <c>position-area</c>. One that only an <c>anchor()</c> with a name puts next to a button stays in the
    /// window.
    /// </summary>
    [Theory]
    [InlineData("position-area: bottom span-right", "0,400>100,240")]
    [InlineData("position-anchor: normal; position-area: bottom span-right", "0,400>100,240")]
    [InlineData("position-anchor: auto; top: anchor(bottom); left: anchor(left)", "0,400>100,240")]
    [InlineData("top: anchor(--b bottom); left: anchor(--b left)", "0,400>100,640")]
    [InlineData("position-anchor: normal; top: anchor(--b bottom); left: anchor(--b left)", "0,400>100,640")]
    [InlineData("position-anchor: none; top: anchor(--b bottom); left: anchor(--b left)", "0,400>100,640")]
    public void AMenuGoesWithWhatHasShownIt(string style, string states)
    {
        using var page = Page(
            $"<button id=\"b\" popovertarget=\"m\" style=\"anchor-name: --b\">x</button><div id=\"m\" popover=\"manual\" style=\"{Auto}{style}\"></div>",
            "b 100,600,120,40 m 100,640,200,60", static (_, box) => box);
        page.Do("$('b').click()");

        Goes(page, "m", states);
    }

    /// <summary>
    /// A name means something in its own component only. So of two with the same names in them, each menu goes with the button
    /// next to it: one with the page, and the other stays in a header.
    /// </summary>
    [Fact]
    public void AMenuGoesWithTheButtonOfItsComponent()
    {
        static string Component(int number, string button) => $"<div id=\"h{number}\">" + ComponentPage.Tree(
            $"<button id=\"b{number}\" style=\"anchor-name: --t{button}\">x</button><div id=\"m{number}\" style=\"{Auto}position-anchor: --t; position-area: right\"></div>") + "</div>";
        using var page = Page(
            Component(1, "") + Component(2, "; position: fixed"), "b1 100,600,120,40 m1 220,590,200,60 b2 100,10,120,40 m2 220,0,200,60", static (_, box) => box);

        page.ScrollByUser(0, 400);

        Assert.Equal("220,190,200,60 220,0,200,60", page.Ask("rect('m1') + ' ' + rect('m2')"));
        Assert.Equal(("h1 5,5", "h2 5,5"), (Pressed(page, 225, 195), Pressed(page, 225, 5)));
    }

    /// <summary>
    /// One that does not fit next to its button any more has the first of its other places that it fits in, and stays there
    /// for as long as it does. So it depends on where the page has been, and not only on where it is.
    /// </summary>
    /// <param name="byUser">Whether the user scrolls the page, and not a script.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMenuFallsBack(bool byUser)
    {
        using var page = MenuPage("bottom span-right, top span-right", "100,700,120,40", "100,640,200,60");

        Goes(page, "m", "0,0>100,640 0,30>100,610 0,100>100,540 0,640>100,0 0,650>100,90 0,700>100,40 0,100>100,640 0,30>100,610 0,0>100,640", byUser);
    }

    /// <summary>
    /// The host has drawn it at each of those positions, whoever asks where it is and when. It says so with each picture, and
    /// must not wait for a layout then.
    /// </summary>
    [Fact]
    public void AMenuFallsBackBetweenTwoPresses()
    {
        using var page = MenuPage("bottom span-right, top span-right", "100,700,120,40", "100,640,200,60");
        Assert.Equal("m 5,5", page.ScrollByUser(0, 100).Press(105, 645).Notes());

        var layouts = page.Layouts;
        for (var y = 100; y <= 700; y++)
            page.ScrollByUser(0, y);
        page.ScrollByUser(0, 100);
        Assert.Equal(layouts, page.Layouts);

        Assert.Equal("m 5,5", page.Press(105, 745).Notes());
    }

    /// <summary>A script that scrolls there and back moves it only if there is a picture in between.</summary>
    [Theory]
    [InlineData("scrollTo(0, 100)", "100,540")]
    [InlineData("requestAnimationFrame(function () { requestAnimationFrame(function () { scrollTo(0, 100); }); })", "100,640")]
    [InlineData("setTimeout(function () { scrollTo(0, 100); }, 100)", "100,640")]
    public void AScriptScrollsThereAndBack(string back, string expected)
    {
        using var page = MenuPage("bottom span-right, top span-right", "100,700,120,40", "100,640,200,60");

        page.Do("scrollTo(0, 700); " + back);

        Assert.Equal($"{expected},200,60 100", page.Ask("rect('m') + ' ' + scrollY"));
    }

    /// <summary>
    /// The <c>offsetTop</c> of a menu that is fixed in the window follows its button as well. That of one that is
    /// <c>absolute</c> does not, as both go with the page, and that of a header says how far down the page it sticks.
    /// </summary>
    [Fact]
    public void TheOffsetGoesAlong()
    {
        static string Offsets(ComponentPage page, string id) =>
            string.Join(' ', new[] { 0, 400, 690, 100 }.Select(y => page.Do($"scrollTo(0, {y})").Ask($"$('{id}').offsetTop")));

        using var menu = MenuPage("bottom span-right, top span-right", "100,700,120,40", "100,640,200,60");
        Assert.Equal("640 240 50 640", Offsets(menu, "m"));

        using var onPage = Page(
            $"<div id=\"k\"><button id=\"b\" popovertarget=\"m\">x</button><div id=\"m\" popover=\"manual\" style=\"{Auto}position: absolute; position-area: bottom span-right\"></div></div>",
            "k 0,0,5000,5000 b 100,600,120,40 m 100,640,200,60",
            (id, box) => id == "m" ? box with { Anchored = AnchoredPosition.InAreas(box.BorderBox, Rect("100,600,120,40"), Rect("0,0,5000,5000"), Areas["bottom span-right"]) } : box);
        onPage.Do("$('b').click()");
        Assert.Equal("640 640 640 640", Offsets(onPage, "m"));

        var position = Sticks("top: 0", "0,300,1024,50", "0,0,1024,5000");
        using var header = Page("<div id=\"k\"><div id=\"h\" style=\"position: sticky; top: 0\"></div></div>", $"k 0,0,5000,5000 h {LaidOut(position)}", (id, box) => id == "h" ? box with { Sticky = position } : box);
        Assert.Equal("300 400 690 300", Offsets(header, "h"));
    }

    /// <summary>One that is shown again starts anew, wherever it was when it was closed.</summary>
    [Fact]
    public void AMenuIsShownAgain()
    {
        using var page = MenuPage("bottom span-right, top span-right", "100,700,120,40", "100,640,200,60");
        Goes(page, "m", "0,100>100,540");

        page.Do("$('m').hidePopover(); $('b').click()");

        Goes(page, "m", "0,100>100,640");
    }

    /// <summary>
    /// The markup says which of its places it has, as what the host draws from that starts anew and would not know. It does
    /// not of one that has only one.
    /// </summary>
    [Fact]
    public void TheMarkupHasThePlaceOfAMenu()
    {
        static string? PlaceIn(ComponentPage page) => InMarkup(page, "data-broiler-position-try");

        using var page = MenuPage("bottom span-right, top span-right", "100,700,120,40", "100,640,200,60");
        Assert.Equal("1", PlaceIn(page));
        page.ScrollByUser(0, 700);
        Assert.Equal("0", PlaceIn(page));
        page.ScrollByUser(0, 100);
        Assert.Equal("0", PlaceIn(page));

        using var other = MenuPage("bottom span-right", "100,600,120,40", "100,640,200,60");
        Assert.Null(PlaceIn(other));
    }

    /// <summary>
    /// Where a menu is and how large the markup leaves to the renderer, which knows the button once it has laid the page out:
    /// also one with something in it, that is as wide as the button or has another size in another place. Only an
    /// <c>@position-try</c> rule with a limit for the size is still tried by the bridge. The markup has the menu where it is
    /// on a page that is not scrolled then, and says on which axes it goes with its anchor from there.
    /// </summary>
    [Theory]
    [InlineData("top: anchor(bottom); left: anchor(left); right: anchor(right)", true)]
    [InlineData("top: anchor(bottom); left: anchor(left); right: anchor(right)", false)]
    [InlineData("top: 30px; left: anchor(left); right: anchor(right)", true)]
    [InlineData("position: absolute; top: anchor(bottom); left: anchor(left); right: anchor(right)", true)]
    [InlineData("position-area: bottom", true)]
    [InlineData("position-area: bottom; width: anchor-size(width)", true)]
    [InlineData("position-area: bottom; min-width: anchor-size(width); max-height: calc(3 * anchor-size(height))", true)]
    [InlineData("top: anchor(bottom); left: anchor(left); inline-size: anchor-size(inline)", true)]
    [InlineData("top: 30px; left: 30px; width: anchor-size(width)", true)]
    [InlineData("top: anchor(bottom); left: anchor(left); width: 200px; position-try-fallbacks: flip-block", true)]
    [InlineData("top: anchor(bottom); left: anchor(left); width: 200px; position-try-fallbacks: --narrow", true)]
    [InlineData("top: anchor(bottom); left: anchor(left); width: 200px; position-try-fallbacks: --limited", true, "x y", "left: calc(70px + 30px) top: calc(240px + 400px)")]
    [InlineData("top: 30px; left: anchor(left); width: 200px; position-try-fallbacks: --limited", true, "x", "left: calc(70px + 30px) top: 30px")]
    [InlineData("position: absolute; top: anchor(bottom); left: anchor(left); width: 200px; position-try-fallbacks: --limited", true, "x y", "left: 100px top: 640px")]
    [InlineData("top: anchor(bottom); left: anchor(left); margin-left: anchor-size(width)", true, null, "margin-left: 120px")]
    [InlineData("position-area: bottom; width: anchor-size(width)", false, null, "width: 120px")]
    public void TheRendererPlacesAMenu(string style, bool hasContent, string? axes = null, string written = "")
    {
        using var page = new ComponentPage(
            $"<button id=\"b\">x</button><div id=\"m\">{(hasContent ? "<b>x</b>" : "")}</div>", "b 100,600,120,40", Listening,
            $"<style>@position-try --narrow {{ width: 100px }} @position-try --limited {{ max-width: 100px }} #b {{ anchor-name: --a, --b }} #m {{ {Auto}position-anchor: --b; {style} }}</style>",
            size: "5000,5000");
        page.Do("scrollTo(30, 400)");

        Assert.Equal(axes, InMarkup(page, "data-broiler-anchored"));
        var declarations = (InMarkup(page, "style") ?? "").Split("; ").Select(static declaration => declaration.TrimEnd(';'));
        Assert.Equal(written, string.Join(' ', declarations.Where(static declaration =>
            declaration.Split(':')[0] is "left" or "top" or "margin-left" or "width" or "min-width" or "max-height" or "inline-size" && (declaration.Contains("px") || declaration.Contains("anchor")) && declaration != "width: 200px").Order()));
    }

    /// <summary>
    /// A button can have several names, by a style sheet or by its <c>style</c>, and is found by each of them: where the bridge
    /// places a menu itself, and where it has a box that scrolls contain what is placed at a button in it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AButtonHasSeveralNames(bool inSheet)
    {
        const string Names = "anchor-name: --a, --b";
        using var page = new ComponentPage(
            $"<div id=\"s\" style=\"position: static; overflow: auto\"><button id=\"b\"{(inSheet ? "" : $" style=\"{Names}\"")}>x</button><div id=\"n\"></div></div><div id=\"m\"><b>x</b></div>",
            "s 0,0,500,700 b 100,600,120,40", Listening,
            $"<style>@position-try --limited {{ max-width: 100px }} #b {{ {(inSheet ? Names : "")} }} #n {{ position: absolute; position-anchor: --b; position-area: bottom }}"
            + $" #m {{ {Auto}position-anchor: --b; top: anchor(bottom); left: anchor(left); position-try-fallbacks: --limited }}</style>", size: "5000,5000");

        Assert.Equal("x y", InMarkup(page, "data-broiler-anchored"));
        Assert.Matches("<div(?=[^>]* id=\"s\")[^>]* style=\"[^\"]*position: relative", page.Rendered);
    }

    /// <summary>
    /// An <c>svg</c> has its size in pixels, as Broiler.HTML has its width go by its height before anything is laid out. So has
    /// a menu with another length by its button, as a margin.
    /// </summary>
    [Fact]
    public void ADrawingHasItsSizeInTheMarkup()
    {
        using var withMargin = new ComponentPage(
            $"<button id=\"b\" style=\"anchor-name: --b\">x</button><div id=\"m\" style=\"{Auto}position-anchor: --b; position-area: right; width: anchor-size(width); margin-left: anchor-size(height)\"><b>x</b></div>",
            "b 100,600,120,40", Listening, size: "5000,5000");
        var style = InMarkup(withMargin, "style");
        Assert.True(style?.Contains("width: 120px", StringComparison.Ordinal) == true && style.Contains("margin-left: 40px", StringComparison.Ordinal), style);

        using var page = new ComponentPage(
            "<button id=\"b\" style=\"anchor-name: --b\">x</button><svg id=\"m\" viewBox=\"0 0 40 20\"><rect width=\"40\" height=\"20\"></rect></svg>", "b 100,600,120,40", Listening,
            $"<style>#m {{ {Auto}position-anchor: --b; position-area: right; height: anchor-size(height) }}</style>", size: "5000,5000");

        Assert.Matches("<svg(?=[^>]* id=\"m\")[^>]* style=\"[^\"]*height: 40px", page.Rendered);
    }

    /// <summary>
    /// How large a menu is between its button and an edge of the window goes by where the page is scrolled to, so the markup
    /// says that. It keeps that size when the user scrolls on, and the pointer has to find it with that: the page is laid out
    /// for it as it was drawn, until it is drawn anew.
    /// </summary>
    /// <param name="goesAlong">Whether the layout says that the menu goes with its button. Without any that does, one layout is as good as another.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMarkupSaysWhereThePageIsScrolledTo(bool goesAlong)
    {
        const string Attribute = "data-broiler-page-scroll";
        var laidOut = new List<string?>();
        using var page = new ComponentPage(
            "<button id=\"b\" style=\"anchor-name: --b\">x</button><div id=\"m\"><b>x</b></div>", "b 100,600,120,40 m 100,640,200,60",
            Listening + "var changes = false; document.addEventListener('mousemove', function () { if (changes) $('m').className += 'x'; });",
            $"<style>#m {{ {Auto}position-anchor: --b; top: anchor(bottom); left: anchor(left); bottom: 20px }}</style>",
            size: "5000,5000", laidOut: document => laidOut.Add(document.DocumentElement?.GetAttribute(Attribute)),
            says: (id, box) => id == "m" && goesAlong ? box with { Anchored = AnchoredPosition.InAreas(box.BorderBox, Rect("100,600,120,40"), Window, Areas["bottom span-right"]) } : box);
        string? Drawn() => System.Text.RegularExpressions.Regex.Match(page.Rendered, $"<html[^>]* {Attribute}=\"([^\"]*)\"") is { Success: true } said ? said.Groups[1].Value : null;

        Assert.Null(Drawn());
        page.ScrollByUser(30, 400);
        Assert.Equal("30 400", Drawn());

        // Nothing has changed since, so nothing is laid out for the pointer. If it has to be, it is as it was drawn.
        var layouts = page.Layouts;
        page.ScrollByUser(0, 500).Move(105, 645);
        Assert.Equal(layouts, page.Layouts);
        using (new ComponentPage("<p>Another page has a layout thrown away.</p>"))
            page.Move(106, 645);
        Assert.Equal((layouts + 1, "30 400"), (page.Layouts, laidOut[^1]));

        Assert.Equal("0 500", Drawn());
        page.Move(105, 645);
        Assert.Equal(goesAlong ? "0 500" : "30 400", laidOut[^1]);

        // Once the page has changed, it will be drawn where it is then.
        page.Do("changes = true").ScrollByUser(0, 550).Move(106, 645).Move(105, 645);
        Assert.Equal("0 550", laidOut[^1]);
    }

    /// <summary>A page without anchors says nothing of that.</summary>
    [Fact]
    public void APageWithoutAnchorsDoesNotSayWhereItIsScrolledTo()
    {
        using var page = new ComponentPage("<dialog id=\"m\">x</dialog>", "m 100,640,200,60", Listening, size: "5000,5000");
        page.Do("$('m').showModal(); scrollTo(30, 400)");

        Assert.DoesNotContain("data-broiler-page-scroll", page.Rendered, StringComparison.Ordinal);
    }

    /// <summary>An attribute of the menu m in the markup that a host draws, or null.</summary>
    private static string? InMarkup(ComponentPage page, string attribute)
    {
        var tag = System.Text.RegularExpressions.Regex.Match(page.Rendered, "<div(?=[^>]* id=\"m\")[^>]*>").Value;
        return tag.Split($" {attribute}=\"") is [_, var rest] ? rest.Split('"')[0] : null;
    }
}
