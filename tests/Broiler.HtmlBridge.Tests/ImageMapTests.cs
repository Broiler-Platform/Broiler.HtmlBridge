using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Image maps: where an area of its map covers an image, a press goes to the area, the area is hovered, and its link
/// is followed.
/// </summary>
/// <remarks>
/// <b>The image was hit, and never the area.</b> The areas at a point were found, whether the image was hit there or
/// not, and then put behind everything else: an area has no box, and so no place in the painting order.
/// </remarks>
public class ImageMapTests
{
    private const string Image = "<img id=\"i\" usemap=\"#m\">";
    private const string Box = "i 0,0,100,100";

    // at(x, y) is what elementFromPoint answers, and what elementsFromPoint lists.
    private const string At =
        "function at(x, y) { return nameOf(document.elementFromPoint(x, y)) + '=' + document.elementsFromPoint(x, y).map(nameOf).join('<'); }" +
        "function matching(selector) { return Array.from(document.querySelectorAll(selector)).map(nameOf).join('>'); }";

    private static readonly string Link = Area("a", "href=\"#a\"");
    private static readonly string NoLink = Area("a");

    private static string Area(string id, string attributes = "", string coords = "0,0,50,50", string shape = "rect") =>
        $"<area id=\"{id}\" shape=\"{shape}\" coords=\"{coords}\" {attributes}>";

    private static string Map(string areas, string attributes = "name=\"m\"") => $"<map id=\"map\" {attributes}>{areas}</map>";

    /// <summary>The whole gesture goes to the area, and through its map. Beside the area it goes to the image.</summary>
    [Fact]
    public void APressGoesToTheArea()
    {
        using var page = new ComponentPage(Image + Map(NoLink), Box,
            "['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click'].forEach(function (type) {" +
            " document.addEventListener(type, function (e) { note(type + ' ' + e.composedPath().map(nameOf).join('<')); }); });");

        const string area = "a<map<body<html<document<window";
        const string image = "i<body<html<document<window";
        Assert.Equal($"pointerdown {area}, mousedown {area}, pointerup {area}, mouseup {area}, click {area}", page.Click(10, 10).Notes());
        Assert.Equal($"pointerdown {image}, mousedown {image}, pointerup {image}, mouseup {image}, click {image}", page.Click(70, 70).Notes());
    }

    /// <summary><c>elementFromPoint</c> answers the area, and <c>elementsFromPoint</c> lists the image and no area.</summary>
    [Fact]
    public void OneElementFromPointIsTheAreaAndAllOfThemAreNot()
    {
        using var page = new ComponentPage(Image + Map(Link), Box, At);

        Assert.Equal("a=i<html", page.Ask("at(10, 10)"));
        Assert.Equal("i=i<html", page.Ask("at(70, 70)"));
        Assert.Equal("html=html", page.Ask("at(110, 10)"));
    }

    /// <summary>
    /// The area is hovered in the place of the image, with its map and what that is in, and its way from one to the
    /// next is that of any two elements.
    /// </summary>
    [Fact]
    public void AnAreaIsHovered()
    {
        using var page = new ComponentPage(Image + Map(NoLink + Area("b", coords: "50,0,100,50")), Box,
            At + "listen('mouseover mouseout', 'document'); listen('mouseenter mouseleave', 'a b i map');");

        Assert.Equal("mouseover document:a, mouseenter map:map, mouseenter a:a, html>body>map>a", page.Move(10, 10).Ask("matching(':hover')"));
        Assert.Equal(string.Empty, page.Move(20, 10).Notes());
        Assert.Equal("mouseout document:a<b, mouseleave a:a<b, mouseover document:b<a, mouseenter b:b<a", page.Move(70, 10).Notes());
        Assert.Equal(
            "mouseout document:b<i, mouseleave b:b<i, mouseleave map:map<i, mouseover document:i<b, mouseenter i:i<b, html>body>i",
            page.Move(70, 70).Ask("matching(':hover')"));
    }

    /// <summary>The points of <paramref name="points"/> that are in an area of the shape. Its outline is in it.</summary>
    [Theory]
    [InlineData("rect", "20,20,60,60", "19,30 20,30 60,30 61,30 30,19 30,20 30,60 30,61 20,20 60,60", "20,30 60,30 30,20 30,60 20,20 60,60")]
    [InlineData("rect", "60,60,20,20", "19,30 20,30 60,30 61,30", "20,30 60,30")]
    [InlineData("rect", "20,20,60", "20,20 30,30", "")]
    [InlineData("rect", "0,0,0,0", "0,0 10,10", "")]
    [InlineData("rect", "20,20,20,60", "20,20 20,40 20,60", "20,20 20,60")]
    [InlineData("circle", "50,50,30", "50,50 20,50 19,50 80,50 81,50 50,20 50,80 71,71 72,72", "50,50 20,50 80,50 50,20 50,80 71,71")]
    [InlineData("circle", "50,50,0", "50,50", "")]
    [InlineData("circle", "50,50,-30", "50,50 60,60", "")]
    [InlineData("circle", "50,50", "50,50", "")]
    [InlineData("poly", "10,10,90,10,10,90", "10,10 9,10 90,10 91,10 10,90 50,50 51,50 50,51 30,30 70,70", "10,10 90,10 10,90 50,50 30,30")]
    [InlineData("poly", "10,10,90,10,10,90,10,10", "10,10 90,10 10,90 50,50 30,30 70,70", "10,10 90,10 10,90 50,50 30,30")]
    [InlineData("poly", "50,5,79,95,3,39,97,39,21,95", "50,50 50,20 15,42 85,42 5,5", "50,20 15,42 85,42")]
    [InlineData("poly", "10,10,90,90", "10,10 50,50", "")]
    [InlineData("poly", "10,10,90,90,10,10", "30,30 50,50", "")]
    [InlineData("default", "", "0,0 50,50 99,99", "0,0 50,50 99,99")]
    [InlineData("default", "0,0,10,10", "0,0 50,50 99,99", "0,0 50,50 99,99")]
    [InlineData("CIRC", "50,50,30", "20,50 21,21", "20,50")]
    [InlineData("Polygon", "10,10,90,10,10,90", "50,50 70,70", "50,50")]
    [InlineData("", "20,20,60,60", "19,30 20,30", "20,30")]
    [InlineData("star", "20,20,60,60", "19,30 20,30", "20,30")]
    [InlineData(" circle", "20,20,60,60", "19,30 20,30", "20,30")]
    public void ShapesHaveTheirPoints(string shape, string coords, string points, string inside) =>
        Assert.Equal(inside, PointsInside(Area("a", coords: coords, shape: shape), points));

    /// <summary>Coordinates are separated by commas, semicolons or spaces, and each is the number that it starts with, or 0.</summary>
    [Theory]
    [InlineData("20 20 60 60")]
    [InlineData(" 20 ,\n20 ;; 60 ,60, ")]
    [InlineData("20px,20%,60.0,6e1")]
    [InlineData("+20,x20,60-10,60/90")]
    [InlineData("20,20,60,60,90,90")]
    public void CoordinatesAreReadAsNumbers(string coords) =>
        Assert.Equal("20,20 60,60", PointsInside(Area("a", coords: coords), "19,30 20,20 60,60 61,30 0,0"));

    /// <summary>What is no number is 0, and so is one that is too large.</summary>
    [Theory]
    [InlineData("x,20,60,60")]
    [InlineData("--5,20,60,60")]
    [InlineData("1e999,20,60,60")]
    public void WhatIsNoNumberIsZero(string coords) =>
        Assert.Equal("0,20 20,20 60,60", PointsInside(Area("a", coords: coords), "0,19 0,20 20,20 60,60 61,30"));

    private static string PointsInside(string area, string points)
    {
        using var page = new ComponentPage(Image + Map(area), Box);
        return page.Ask(
            $"'{points}'.split(' ').filter(function (point) {{ var at = point.split(','); return nameOf(document.elementFromPoint(+at[0], +at[1])) === 'a'; }}).join(' ')");
    }

    /// <summary>
    /// The first area that a point is in counts, with a link or without. The first default one is for where no other
    /// is, and any other default one is an area like all of the image.
    /// </summary>
    [Theory]
    [InlineData("a b", "a a b i")]
    [InlineData("b a", "a b b i")]
    [InlineData("d a b", "a a b d")]
    [InlineData("a d e", "a a e e")]
    [InlineData("d e a", "e e e e")]
    [InlineData("d a e b", "a a e e")]
    public void TheFirstAreaCounts(string order, string at)
    {
        var areas = string.Concat(order.Split(' ').Select(static id => id switch
        {
            "a" => Area("a"),
            "b" => Area("b", "href=\"#b\"", "20,20,80,80"),
            _ => Area(id, "href=\"#d\"", shape: "default"),
        }));
        using var page = new ComponentPage(Image + Map($"<p><b>{areas}</b></p>"), Box);

        Assert.Equal(at, page.Ask("[10, 30, 60, 90].map(function (at) { return nameOf(document.elementFromPoint(at, at)); }).join(' ')"));
    }

    /// <summary>
    /// There is an area only where the image is hit: not where it is covered, clipped away, hidden or inert, nor
    /// where it lets the pointer through. What is behind it is hit there.
    /// </summary>
    [Theory]
    [InlineData("visibility: hidden", "", "behind")]
    [InlineData("pointer-events: none", "", "behind")]
    [InlineData("display: none", "", "behind")]
    [InlineData("", "style=\"visibility: hidden\"", "w")]
    [InlineData("", "style=\"pointer-events: none\"", "w")]
    [InlineData("", "style=\"display: none\"", "w")]
    [InlineData("", "style=\"border-radius: 50px\"", "w")]
    [InlineData("", "inert", "w")]
    [InlineData("opacity: 0", "", "a")]
    [InlineData("pointer-events: none", "style=\"pointer-events: auto\"", "a")]
    public void AnImageThatIsNotHitHasNoAreas(string around, string image, string hit)
    {
        using var page = new ComponentPage(
            $"<p id=\"behind\">x</p><div id=\"w\" style=\"{around}\"><img id=\"i\" usemap=\"#m\" {image}></div>" + Map(Link),
            "behind 0,0,100,100 w 0,0,100,100 " + Box,
            "document.addEventListener('click', function (e) { note('click ' + nameOf(e.target)); });");

        Assert.Equal(hit, page.Ask("nameOf(document.elementFromPoint(5, 5))"));
        Assert.Equal("click " + hit, page.Click(5, 5).Notes());
    }

    /// <summary>A part of the image that is covered or clipped away has no area, and what shows of it does.</summary>
    [Fact]
    public void WhatIsNotSeenOfTheImageHasNoAreas()
    {
        using (var page = new ComponentPage(Image + Map(Link) + "<p id=\"cover\">x</p>", Box + " cover 0,0,30,100", At + "listen('click', 'document');"))
        {
            Assert.Equal("cover=cover<i<html", page.Ask("at(10, 10)"));
            Assert.Equal("click document:cover", page.Click(10, 10).Ask("location.hash"));
            Assert.Equal("a=i<html", page.Ask("at(40, 10)"));
            Assert.Equal("click document:a, #a", page.Click(40, 10).Ask("location.hash"));
        }

        using (var page = new ComponentPage(
            "<div id=\"clip\" style=\"position: absolute; overflow: hidden\"><img id=\"i\" usemap=\"#m\" style=\"position: absolute\"></div>" + Map(Link),
            "clip 0,0,30,100 " + Box, At))
        {
            Assert.Equal("a=i<clip<html", page.Ask("at(10, 10)"));
            Assert.Equal("html=html", page.Ask("at(40, 10)"));
        }
    }

    /// <summary>What style the area and its map have, where they are and whether they are inert makes no difference.</summary>
    [Theory]
    [InlineData("style=\"pointer-events: none\"")]
    [InlineData("style=\"visibility: hidden\"")]
    [InlineData("style=\"display: none\"")]
    [InlineData("style=\"transform: scale(2); zoom: 2\"")]
    [InlineData("inert hidden")]
    public void WhatTheMapIsMakesNoDifference(string attributes)
    {
        using var page = new ComponentPage($"{Image}<div {attributes}>{Map(Area("a", "href=\"#a\" " + attributes), "name=\"m\" " + attributes)}</div>", Box, At);

        Assert.Equal("a=i<html", page.Ask("at(10, 10)"));
        Assert.Equal("i=i<html", page.Ask("at(70, 70)"));
        Assert.Equal("a #a", page.Click(10, 10).Ask("focused() + ' ' + location.hash"));
    }

    /// <summary>An area that a page gives a box of its own is hit there, too, as anything is.</summary>
    [Fact]
    public void AnAreaWithABoxIsHitThereToo()
    {
        using var page = new ComponentPage(Image + Map(Area("a", "style=\"display: block\"")), Box + " a 200,0,50,50", At);

        Assert.Equal("a=i<html", page.Ask("at(10, 10)"));
        Assert.Equal("a=a<html", page.Ask("at(210, 10)"));
    }

    /// <summary>
    /// The coordinates count in the pixels of the image as it is drawn, and not of its <c>width</c> and
    /// <c>height</c>. A transform and a zoom take the areas along.
    /// </summary>
    [Theory]
    [InlineData("width=\"100\" height=\"100\"", "0,0,200,200", "0,0 50,30 51,30 50,31 100,60", "0,0 50,30")]
    [InlineData("style=\"transform-origin: 0 0; transform: scale(2)\"", "0,0,100,100", "0,0 100,60 101,60 100,61", "0,0 100,60")]
    [InlineData("style=\"transform: scaleX(-1)\"", "0,0,100,100", "0,0 49,0 50,0 99,30 99,31", "50,0 99,30")]
    [InlineData("style=\"transform: rotate(90deg)\"", "0,0,100,100", "0,0 69,0 70,0 99,50 99,51", "70,0 99,50")]
    [InlineData("style=\"transform: rotate(180deg)\"", "0,0,100,100", "0,0 50,70 49,70 50,69 99,99", "50,70 99,99")]
    [InlineData("style=\"transform: translate(100px, 50px) rotate(45deg)\"", "0,0,100,100", "150,31 150,60 150,79 185,65 120,80 150,118", "150,31 150,60 185,65")]
    [InlineData("style=\"zoom: 2\"", "0,0,200,200", "0,0 100,60 101,60 100,61", "0,0 100,60")]
    public void TheAreasAreWhereTheImageIsDrawn(string image, string box, string points, string inside)
    {
        using var page = new ComponentPage($"<img id=\"i\" usemap=\"#m\" {image}>" + Map(Area("a", coords: "0,0,50,30")), "i " + box);

        Assert.Equal(inside, page.Ask(
            $"'{points}'.split(' ').filter(function (point) {{ var at = point.split(','); return nameOf(document.elementFromPoint(+at[0], +at[1])) === 'a'; }}).join(' ')"));
    }

    /// <summary>
    /// The map is the one with the id or the name that <c>usemap</c> has after its first <c>#</c>, to the letter.
    /// </summary>
    [Theory]
    [InlineData("#m", "name=\"m\"", "a")]
    [InlineData("#map", "name=\"m\"", "a")]
    [InlineData("page#m", "name=\"m\"", "a")]
    [InlineData("#m n", "name=\"m n\"", "a")]
    [InlineData("#m", "name=\"#m\"", "a")]
    [InlineData("#M", "name=\"m\"", "i")]
    [InlineData("m", "name=\"m\"", "i")]
    [InlineData("##m", "name=\"m\"", "i")]
    [InlineData("#m ", "name=\"m\"", "i")]
    [InlineData("#", "name=\"\"", "i")]
    [InlineData("", "name=\"\"", "i")]
    public void AMapIsFoundByItsIdOrName(string useMap, string map, string hit)
    {
        using var page = new ComponentPage($"<img id=\"i\" usemap=\"{useMap}\">" + Map(NoLink, map), Box);

        Assert.Equal(hit, page.Ask("nameOf(document.elementFromPoint(10, 10))"));
    }

    /// <summary>Of two maps of a name the first counts, even without areas. Any number of images can have one map.</summary>
    [Fact]
    public void AMapCanHaveMoreThanOneImage()
    {
        using (var page = new ComponentPage(Image + "<map name=\"m\"></map>" + Map(NoLink), Box))
            Assert.Equal("i", page.Ask("nameOf(document.elementFromPoint(10, 10))"));

        using (var page = new ComponentPage(Image + "<img id=\"j\" usemap=\"#m\">" + Map(NoLink), Box + " j 200,0,100,100",
            "document.addEventListener('click', function (e) { note(nameOf(e.target)); });"))
        {
            Assert.Equal("a, i, a, j", page.Click(10, 10).Click(70, 70).Click(210, 10).Click(270, 70).Notes());
        }
    }

    /// <summary>A map is looked up when a point is hit: what a script changes counts from then on.</summary>
    [Fact]
    public void AScriptChangesTheMap()
    {
        using var page = new ComponentPage(Image + Map(NoLink), Box, "function hit() { return nameOf(document.elementFromPoint(10, 10)); }");

        Assert.Equal("a", page.Ask("hit()"));
        Assert.Equal("i", page.Do("$('a').coords = '60,60,90,90'").Ask("hit()"));
        Assert.Equal("late", page.Do("var late = document.createElement('area'); late.id = 'late'; late.shape = 'default'; $('map').append(late)").Ask("hit()"));
        Assert.Equal("i", page.Do("$('map').name = 'other'").Ask("hit()"));
        Assert.Equal("late", page.Do("$('i').useMap = '#other'").Ask("hit()"));
        Assert.Equal("i", page.Do("$('map').remove()").Ask("hit()"));
    }

    /// <summary>
    /// The page follows the link of an area and tells the host that it did, as that finds no link there. It follows
    /// none when the click is cancelled, or when the area is gone by then.
    /// </summary>
    [Fact]
    public void ALinkInAMapIsFollowed()
    {
        using var page = new ComponentPage(Image + Map(Area("a", "href=\"next\"") + Area("b", "href=\"javascript:note('ran')\"", "50,0,100,50")), Box,
            "document.addEventListener('click', function (e) { if (window.stop) { stop(e); } });");

        Assert.Equal("https://example.test/next", page.Click(10, 10).Navigation());
        Assert.Equal(new PointerInputResult(true, false) { Handled = true }, page.Result);
        Assert.Null(page.Click(70, 10).Navigation());
        Assert.Equal("ran", page.Notes());

        Assert.Null(page.Click(70, 70).Navigation());
        Assert.False(page.Result.Handled);

        Assert.Null(page.Do("window.stop = function (e) { e.preventDefault(); }").Click(10, 10).Navigation());
        Assert.Equal(new PointerInputResult(true, true), page.Result);
        Assert.Null(page.Do("window.stop = function (e) { e.target.remove(); }").Click(10, 10).Navigation());
    }

    /// <summary>A script's click on an area and Enter on one follow its link, too, and not when the area is gone by then.</summary>
    [Fact]
    public void AnAreaIsALinkForAScriptAndForAKey()
    {
        using var page = new ComponentPage(Image + Map(Area("a", "href=\"next\"")), Box);

        Assert.Equal("https://example.test/next", page.Do("$('a').click()").Navigation());
        Assert.Equal("https://example.test/next", page.Key("Tab").Key("Enter").Navigation());
        Assert.Equal("a", page.Ask("focused()"));
        Assert.Null(page.Do("$('a').addEventListener('click', function (e) { e.target.remove(); }); $('a').click()").Navigation());
    }

    /// <summary>
    /// A click on an area activates what the area is in, and not what the image is in: the link around the map is
    /// followed, and the one around the image is not. The host, which finds that one, is told that there is nothing
    /// left to do.
    /// </summary>
    [Fact]
    public void AClickOnAnAreaActivatesWhatTheMapIsIn()
    {
        const string around = "<a id=\"l\" href=\"around\">";

        using (var page = new ComponentPage($"{around}{Image}</a>" + Map(NoLink), Box))
        {
            Assert.Null(page.Click(10, 10).Navigation());
            Assert.True(page.Result.Handled);

            // Beside the area it is the host that follows the link around the image.
            Assert.Null(page.Click(70, 70).Navigation());
            Assert.False(page.Result.Handled);
        }

        using (var page = new ComponentPage($"{Image}{around}{Map(NoLink)}</a>", Box))
            Assert.Equal("https://example.test/around", page.Click(10, 10).Navigation());

        using (var page = new ComponentPage($"{Image}{around}{Map(Area("a", "href=\"area\""))}</a>", Box))
            Assert.Equal("https://example.test/area", page.Click(10, 10).Navigation());

        // From an area to the image or back a click goes to what both are in.
        using (var page = new ComponentPage($"{around}{Image}{Map(Area("a", "href=\"area\""))}</a>", Box, "listen('click', 'document');"))
        {
            Assert.Equal("https://example.test/around", page.Press(10, 10).Release(70, 70).Navigation());
            Assert.Equal("https://example.test/around", page.Press(70, 70).Release(10, 10).Navigation());
            Assert.Equal("click document:l, click document:l", page.Notes());
        }

        using (var page = new ComponentPage($"{around}{Image}</a>" + Map(Area("a", "href=\"area\"")), Box, "listen('click', 'document');"))
        {
            Assert.Null(page.Press(10, 10).Release(70, 70).Navigation());
            Assert.True(page.Result.Handled);
            Assert.Equal("click document:body", page.Notes());
        }
    }

    /// <summary>
    /// In a label or a submit button an area that is a link is that alone, and one that is none is a part of it. The
    /// rest of the image is a part of the button, and not of the label.
    /// </summary>
    [Theory]
    [InlineData("href=\"#a\"", "#a", "#a")]
    [InlineData("", "change c", "submit b")]
    public void AnAreaInALabelOrAButton(string area, string inLabel, string inButton)
    {
        const string script =
            "document.addEventListener('submit', function (e) { e.preventDefault(); note('submit ' + nameOf(e.submitter)); });" +
            "document.addEventListener('change', function (e) { note('change ' + nameOf(e.target)); });";

        using (var page = new ComponentPage($"{Image}<label>{Map(Area("a", area))}<input type=\"checkbox\" id=\"c\"></label>", Box + " c 200,0,20,20", script))
        {
            Assert.Equal(inLabel, page.Click(10, 10).Ask("location.hash"));
            Assert.Equal(string.Empty, page.Click(70, 70).Notes());
        }

        using (var page = new ComponentPage($"<form><button id=\"b\">{Image}{Map(Area("a", area))}</button></form>", "b 0,0,100,100 " + Box, script))
        {
            Assert.Equal(inButton, page.Click(10, 10).Ask("location.hash"));
            Assert.Equal("submit b", page.Click(70, 70).Notes());
        }
    }

    /// <summary>
    /// A press focuses an area that is a link or has a <c>tabindex</c>, and else what its map is in. A negative
    /// <c>tabindex</c> keeps focus from it, from a script's too.
    /// </summary>
    [Theory]
    [InlineData("href=\"#a\"", "a", "a")]
    [InlineData("tabindex=\"0\"", "a", "a")]
    [InlineData("", "b", "body")]
    [InlineData("tabindex=\"-1\"", "b", "body")]
    [InlineData("href=\"#a\" tabindex=\"-1\"", "b", "body")]
    public void APressFocusesAnArea(string area, string pressed, string focused)
    {
        using var page = new ComponentPage($"{Image}<div id=\"b\" tabindex=\"0\">{Map(Area("a", area))}</div>", Box);

        Assert.Equal(pressed, page.Press(10, 10).Ask("focused()"));
        Assert.Equal(focused, page.Do("document.activeElement.blur(); $('a').focus()").Ask("focused()"));
    }

    /// <summary>
    /// Whether an area can have focus is up to the first image of its map: that has to be there to be seen. Tab comes
    /// by an area where it stands in the page, and the area loses its focus with the image.
    /// </summary>
    [Fact]
    public void AnAreaIsAsFocusableAsItsImage()
    {
        using var page = new ComponentPage(
            $"<button id=\"b\">x</button>{Map(Link + Area("n") + Area("c", "href=\"#c\"", "50,50,90,90"))}<button id=\"d\">x</button><img id=\"j\" usemap=\"#m\">{Image}",
            "b 300,0,20,20 d 330,0,20,20 j 0,200,100,100 " + Box);

        Assert.Equal("b a c d body", string.Join(' ', Enumerable.Range(0, 5).Select(_ => page.Key("Tab").Ask("focused()"))));

        // Neither the other image nor the map makes a difference, and the first image does.
        Assert.Equal("a", page.Do("$('i').style.visibility = 'hidden'; $('map').inert = true; $('a').focus()").Ask("focused()"));
        Assert.Equal("body", page.Do("$('i').style.visibility = ''; $('j').style.visibility = 'hidden'").Ask("focused()"));
        Assert.Equal("d", page.Do("$('b').focus()").Key("Tab").Ask("focused()"));
        Assert.Equal("d", page.Do("$('a').focus()").Ask("focused()"));

        Assert.Equal("a", page.Do("$('j').remove(); $('a').focus()").Ask("focused()"));
        Assert.Equal("body", page.Do("$('i').inert = true").Ask("focused()"));
    }

    /// <summary>A modal dialog keeps the pointer from an image behind it, and not from the map of one that is in it.</summary>
    [Fact]
    public void AModalDialogMindsTheImageAndNotTheMap()
    {
        using (var page = new ComponentPage(Image + "<dialog id=\"d\">" + Map(Link) + "</dialog>", "d 300,300,50,50 " + Box, At))
        {
            Assert.Equal("d=d<html", page.Do("$('d').showModal()").Ask("at(10, 10)"));
            Assert.Equal("d", page.Do("$('a').focus()").Ask("focused()"));
        }

        using (var page = new ComponentPage($"<dialog id=\"d\">{Image}</dialog>" + Map(Link), "d 0,0,300,300 " + Box, At))
        {
            Assert.Equal("a=i<d<html", page.Do("$('d').showModal()").Ask("at(10, 10)"));
            Assert.Equal("a #a", page.Click(10, 10).Ask("focused() + ' ' + location.hash"));
        }
    }

    /// <summary>
    /// The events of an area have their <c>offsetX</c> and <c>offsetY</c> from the corner of the document, wherever
    /// the image and the map are. An area that captured the pointer has the rest of the gesture.
    /// </summary>
    [Fact]
    public void AnAreaHasNoCornerToMeasureFrom()
    {
        using var page = new ComponentPage(
            $"<div id=\"w\" style=\"transform: translate(100px, 50px)\">{Image}{Map(Link)}</div>", "w 0,0,300,300 i 100,50,100,100",
            "['pointerdown', 'gotpointercapture', 'pointerup', 'click'].forEach(function (type) { document.addEventListener(type, function (e) {" +
            " note([type, nameOf(e.target), e.clientX, e.clientY, e.offsetX, e.offsetY].join(' ')); }); });" +
            "$('a').addEventListener('pointerdown', function (e) { if (window.capture) { $('a').setPointerCapture(e.pointerId); } });");

        Assert.Equal("pointerdown a 210 110 210 110, pointerup a 210 110 210 110, click a 210 110 210 110", page.Click(210, 110).Notes());
        Assert.Equal("pointerdown i 270 170 70 70, pointerup i 270 170 70 70, click i 270 170 70 70", page.Click(270, 170).Notes());
        Assert.Equal(
            "pointerdown a 210 110 210 110, gotpointercapture a 400 300 400 300, pointerup a 400 300 400 300, click a 400 300 400 300",
            page.Do("window.capture = true").Press(210, 110).Move(400, 300).Release(400, 300).Notes());
    }

    /// <summary>
    /// An image finds its map in its own tree. A map of the page is none for an image in a component, nor one in a
    /// component for an image of the page.
    /// </summary>
    [Fact]
    public void AnImageFindsItsMapInItsOwnTree()
    {
        const string script =
            "document.addEventListener('click', function (e) { note('click ' + nameOf(e.target) + ' ' + e.composedPath().map(nameOf).join('<')); });" +
            "function at() { return [document, $('h').shadowRoot].map(function (root) {" +
            " return nameOf(root.elementFromPoint(10, 10)) + '=' + root.elementsFromPoint(10, 10).map(nameOf).join('<'); }).join(' '); }";
        const string boxes = "h 0,0,300,100 " + Box;
        const string after = "<body<html<document<window";

        // The page has a map of the name as well.
        using (var page = new ComponentPage($"<map name=\"m\">{Area("other")}</map><x-c id=\"h\">{Tree(Image + Map(Link))}</x-c>", boxes, script))
        {
            Assert.Equal("h=h<html a=i<h<html", page.Ask("at()"));
            Assert.Equal("click h a<map<h#<h" + after + ", #a", page.Click(10, 10).Ask("location.hash"));

            // Chromium does not focus an area in a component.
            Assert.Equal("body", page.Do("$('a').focus()").Ask("focused()"));
        }

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree(Image)}</x-c>" + Map(Link), boxes, script))
        {
            Assert.Equal("h=h<html i=i<h<html", page.Ask("at()"));
            Assert.Equal("click h i<h#<h" + after, page.Click(10, 10).Notes());
        }

        using (var page = new ComponentPage($"{Image}<x-c id=\"h\">{Tree(Map(Link))}</x-c>", "h 300,0,10,10 " + Box, script))
        {
            Assert.Equal("i=i<html i=i<html", page.Ask("at()"));
            Assert.Equal("click i i" + after, page.Click(10, 10).Notes());
        }

        // An image in a slot is one of the page's.
        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree("<slot id=\"s\"></slot>" + $"<map name=\"m\">{Area("inner")}</map>")}{Image}</x-c>" + Map(Link), boxes, script))
        {
            Assert.Equal("a=i<h<html a=i<h<html", page.Ask("at()"));
            Assert.Equal("click a a<map" + after, page.Click(10, 10).Notes());
        }
    }

    /// <summary>In a frame an image map is that of its document: it counts from the corner of the frame, and its links go where a frame's do.</summary>
    [Fact]
    public void AnImageMapInAFrame()
    {
        const string frame =
            "<body style='margin: 0'><img id=fi usemap=#m style='position: absolute; left: 30px; top: 20px; width: 100px; height: 100px'>" +
            "<map name=m><area id=fa coords=0,0,50,50 href='https://example.test/top' target=_top><area id=fb coords=50,0,100,50></map>" +
            "<script>var heard = []; document.addEventListener('click', function (e) {" +
            " heard.push([e.target.id, e.clientX, e.clientY, e.offsetX, e.offsetY].join(' ')); });</script></body>";
        using var page = new ComponentPage($"<iframe id=\"fr\" srcdoc=\"{frame}\"></iframe>", "fr 100,50,300,200 fi 130,70,100,100");
        const string heard = "$('fr').contentWindow.heard.join(', ')";

        Assert.Equal("fr", page.Ask("nameOf(document.elementFromPoint(140, 85))"));
        Assert.Null(page.Click(190, 85).Navigation());
        Assert.Equal("fb 90 35 90 35", page.Ask(heard));
        Assert.Equal("https://example.test/top", page.Click(140, 85).Navigation());
        Assert.Equal("fb 90 35 90 35, fa 40 35 40 35", page.Ask(heard));
    }
}
