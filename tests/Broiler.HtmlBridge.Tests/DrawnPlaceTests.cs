namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What is measured and hit where it is drawn, on a page that is scrolled and on one that is not: shapes, and what a
/// transform with depth moves.
/// </summary>
/// <remarks>
/// Every answer is Chromium's, measured over the same page in a window of 1024 by 768 pixels. The boxes declared are where
/// the layout engine has things with nothing scrolled or transformed. It gives a drawing a box and the shapes in it none.
/// </remarks>
public class DrawnPlaceTests
{
    private const string Measuring =
        "function rect(id) { var r = $(id).getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(function (n) { return Math.round(n) + 0; }).join(); }" +
        "function nameOf(e) { return e ? e.id : 'nothing'; }" +
        "function hit(x, y) { return nameOf(document.elementFromPoint(x, y)); }" +
        "function hits(x, y) { return [].map.call(document.elementsFromPoint(x, y), nameOf).join('>'); }";

    private static string Run(string body, string boxes, string script, string css = "") =>
        LaidOutPage.Run(body, boxes, Measuring + script, css);

    // ── Shapes ───────────────────────────────────────────────────────────────

    private const string Shape = "<rect id=\"r\" x=\"10\" y=\"20\" width=\"50\" height=\"30\"></rect>";

    /// <summary>
    /// A shape is in the content box of its drawing, and goes with it wherever that is drawn: scrolled, transformed, on a
    /// page that is zoomed. It was at the corner of the rect that the drawing is seen in, as big as its attributes say.
    /// </summary>
    [Theory]
    [InlineData("", "", "s 0,500,200,100", "10,120,50,30", 40, 140, 5, 110)]
    [InlineData("border: 5px solid; padding: 10px", "", "s 0,500,230,130 s:inside 15,515,200,100", "25,135,50,30", 70, 160, 18, 128)]
    [InlineData("transform: scale(2); transform-origin: 0 0", "", "s 0,500,200,100", "20,140,100,60", 110, 190, 15, 125)]
    [InlineData("transform: rotate(90deg); transform-origin: 100px 50px", "", "s 0,500,200,100", "100,60,30,50", 120, 105, 65, 85)]
    [InlineData("", "0 0 100 50", "s 0,500,200,100", "20,140,100,60", 110, 190, 15, 125)]
    [InlineData("transform: scale(.5); transform-origin: 0 0", "0 0 100 50", "s 0,500,200,100", "10,120,50,30", 50, 140, 5, 110)]
    public void AShapeIsWhereItsDrawingIs(string style, string viewBox, string box, string expected, int onX, int onY, int besideX, int besideY)
    {
        var view = viewBox.Length > 0 ? $"viewBox=\"{viewBox}\"" : "";
        Assert.Equal($"{expected} r s", Run(
            $"<div id=\"above\" style=\"height: 500px\"></div><svg id=\"s\" width=\"200\" height=\"100\" {view} style=\"display: block; {style}\">{Shape}</svg><div id=\"below\" style=\"height: 2000px\"></div>",
            $"root 0,0,1024,2600 body 0,0,1024,2600 above 0,0,1024,500 {box} below 0,630,1024,2000",
            $"scrollTo(0, 400); return [rect('r'), hit({onX}, {onY}), hit({besideX}, {besideY})].join(' ');"));
    }

    /// <summary>A user unit is one of the drawing's own pixels, which are bigger on a page that is zoomed, and a percentage is one of its size.</summary>
    [Theory]
    [InlineData(Shape, "20,140,100,60")]
    [InlineData("<rect id=\"r\" x=\"10%\" y=\"20%\" width=\"50%\" height=\"30%\"></rect>", "40,140,200,60")]
    public void AShapeOnAZoomedPage(string shape, string expected) =>
        Assert.Equal($"{expected} r s", Run(
            $"<div id=\"above\" style=\"height: 500px\"></div><svg id=\"s\" width=\"200\" height=\"100\" style=\"display: block\">{shape}</svg><div id=\"below\" style=\"height: 2000px\"></div>",
            "root 0,0,1024,5200 body 0,0,1024,5200 above 0,0,1024,1000 s 0,1000,400,200 below 0,1200,1024,4000",
            "scrollTo(0, 900); return [rect('r'), hit(60, 170), hit(10, 110)].join(' ');", css: "html { zoom: 2 }"));

    /// <summary>A group draws nothing itself. What is in it is hit, and in between what is behind it.</summary>
    [Fact]
    public void AGroupIsNotHit() =>
        Assert.Equal("10,20,140,30 r>s>body>root s>body>root", Run(
            $"<svg id=\"s\" width=\"200\" height=\"100\" style=\"display: block\"><g id=\"g\">{Shape}<rect id=\"q\" x=\"100\" y=\"20\" width=\"50\" height=\"30\"></rect></g></svg>",
            "root 0,0,1024,100 body 0,0,1024,100 s 0,0,200,100", "return [rect('g'), hits(20, 30), hits(80, 30)].join(' ');"));

    // ── Transforms with depth ────────────────────────────────────────────────

    /// <summary>
    /// A transform that has depth draws what it is on in the plane as one without does, so far as it stays in it. The
    /// renderer draws all of these moved, and they were measured and hit where they had been.
    /// </summary>
    [Theory]
    [InlineData("translate3d(30px, 20px, 0)", "30,20,200,100")]
    [InlineData("translate3d(-50%, 10%, 0px)", "-100,10,200,100")]
    [InlineData("translate3d(30px, 20px, 50px)", "30,20,200,100")]
    [InlineData("translateZ(100px)", "0,0,200,100")]
    [InlineData("scale3d(2, 1.5, 1)", "0,0,400,150")]
    [InlineData("translate(150px, 0) rotate3d(0, 0, 1, 90deg)", "50,0,100,200")]
    [InlineData("translate(0, 200px) rotate3d(0, 0, -2, 90deg)", "0,0,100,200")]
    [InlineData("matrix3d(2, 0, 0, 0, 0, 1.5, 0, 0, 0, 0, 1, 0, 30, 20, 0, 1)", "30,20,400,150")]
    [InlineData("translate3d(30px, 20px, 0) scale(2)", "30,20,400,200")]
    public void ATransformWithDepth(string transform, string expected) =>
        Assert.Equal(expected, Run($"<div id=\"t\" style=\"width: 200px; height: 100px; transform-origin: 0 0; transform: {transform}\"></div>",
            "root 0,0,1024,100 body 0,0,1024,100 t 0,0,200,100", "return rect('t');"));

    /// <summary>The slide that a carousel has moved into its box is the one that is there, and the next one is cut off.</summary>
    [Fact]
    public void ASlideOfACarousel() =>
        Assert.Equal("-300,-50,300,100 0,-50,300,100 s2 body", Run(
            "<div id=\"box\" style=\"width: 300px; overflow: hidden\"><div id=\"all\" style=\"width: 900px; height: 100px; display: flex; transform: translate3d(-300px, 0, 0)\">" +
            string.Concat(Enumerable.Range(1, 3).Select(static i => $"<div id=\"s{i}\" style=\"width: 300px; flex: none\"></div>")) + "</div></div><div id=\"below\" style=\"width: 200px; height: 2000px\"></div>",
            "root 0,0,1024,2100 body 0,0,1024,2100 box 0,0,300,100 all 0,0,900,100 s1 0,0,300,100 s2 300,0,300,100 s3 600,0,300,100 below 0,100,200,2000",
            "scrollTo(0, 50); return [rect('s1'), rect('s2'), hit(100, 30), hit(400, 30)].join(' ');"));
}
