namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a frame's own script scrolls, and how far a frame goes.
/// </summary>
/// <remarks>
/// What a row expects was measured in Chromium over the same page (<see cref="LaidOutPage"/>,
/// <see cref="ComponentPage"/>).
/// </remarks>
public class FrameScrollTests
{
    /// <summary>
    /// What the script of a frame scrolls without saying whose, and where it finds that, is the frame. It was the page
    /// around it, which is <c>parent</c>.
    /// </summary>
    [Theory]
    [InlineData("scrollTo(0, 100); scrollBy(0, 20)", "120 120 120 120 0 0", "0/120")]
    [InlineData("scroll({ top: 100 }); window.scrollBy(0, 20)", "120 120 120 120 0 0", "0/120")]
    [InlineData("parent.scrollTo(0, 70)", "0 0 0 0 70 70", "70/0")]
    [InlineData("top.scrollBy(0, 70); self.scrollTo(0, 100)", "100 100 100 100 70 70", "70/100")]
    [InlineData("setTimeout(function () { scrollTo(0, 100); tell(); }, 1)", "100 100 100 100 0 0", "0/100")]
    [InlineData("addEventListener('click', function () { scrollBy(0, 30); tell(); })", "30 30 30 30 0 0", "0/30")]
    public void AFramesScriptScrollsTheFrame(string script, string found, string expected)
    {
        const string tell = "function tell() { parent.told = [scrollY, pageYOffset, window.scrollY, document.documentElement.scrollTop, parent.scrollY, top.pageYOffset].join(' '); }";
        using var page = new ComponentPage(
            $"<iframe id=\"f\" srcdoc=\"<!DOCTYPE html><html id='in'><body style='margin: 0'><div id='i' style='height: 900px'></div><script>{tell} {script}; tell();</script></body></html>\"></iframe>",
            "f 10,100,200,150 in 10,100,200,900 i 10,100,200,900", size: "1024,5000");
        page.Do("$('f').contentWindow");
        if (script.Contains("click", StringComparison.Ordinal))
            page.Click(50, 150);

        Assert.Equal((found, expected), (page.Ask("told"), page.Ask("at('f')")));
    }

    /// <summary>
    /// How big the viewport of a frame is, and so how far it scrolls, is what its box in the layout says, and not only its
    /// width and height in pixels: any other frame had the viewport of the page.
    /// </summary>
    [Theory]
    [InlineData("width: 300px; height: 200px", "f 0,0,300,200", "300,200 1700,1400")]
    [InlineData("width: 50%; height: 200px", "f 0,0,250,200", "250,200 1750,1400")]
    [InlineData("", "f 0,0,300,150", "300,150 1700,1450")]
    [InlineData("width: 300px; height: 500px; max-height: 180px", "f 0,0,300,180", "300,180 1700,1420")]
    [InlineData("width: 300px; height: 200px; box-sizing: border-box; border: 10px solid", "f 0,0,300,200 f:inside 10,10,280,180", "280,180 1720,1420")]
    [InlineData("width: 50%; height: 100px; zoom: 2", "f 0,0,250,200", "125,100 1875,1500")]
    public void AFrameIsAsBigAsItsBox(string style, string boxes, string expected)
    {
        var zoom = style.Contains("zoom", StringComparison.Ordinal) ? 2 : 1;
        var at = boxes.Contains(":inside 10,10", StringComparison.Ordinal) ? "10,10" : "0,0";
        Assert.Equal(expected, LaidOutPage.Run(
            "<div id=\"w\"><iframe id=\"f\" srcdoc=\"<!DOCTYPE html><html id='in'><body style='margin: 0'><div id='i' style='width: 2000px; height: 1600px'></div></body></html>\"></iframe></div>",
            $"root 0,0,1024,300 body 0,0,1024,300 w 0,0,500,300 {boxes} in {at},300,{1600 * zoom} i {at},{2000 * zoom},{1600 * zoom}",
            "var w = $('f').contentWindow, e = w.document.documentElement; w.scrollTo(99999, 99999); return pair(e.clientWidth, e.clientHeight) + ' ' + pair(w.scrollX, w.scrollY);",
            $"#w {{ width: 500px; height: 300px }} #f {{ display: block; border: 0; {style} }}"));
    }

    /// <summary>
    /// A frame whose document begins with a margin goes as far as that does. The layout has all of such a document too
    /// high, and each box in it too short, which made the end of it out of reach: with the one of a body by default, the
    /// last 24 pixels. Where it has it right, nothing changes.
    /// </summary>
    [Theory]
    [InlineData("in 0,-20,200,800 on 20,-20,160,780 i 20,-20,160,780")]
    [InlineData("in 0,0,200,840 on 20,20,160,800 i 20,20,160,800")]
    public void AFrameThatBeginsWithAMarginGoesToItsEnd(string boxes) =>
        Assert.Equal("840 0,690", LaidOutPage.Run(
            "<iframe id=\"f\" srcdoc=\"<!DOCTYPE html><html id='in'><body id='on' style='margin: 20px'><div id='i' style='height: 800px'></div></body></html>\"></iframe>",
            $"root 0,0,1024,150 body 0,0,1024,150 f 0,0,200,150 {boxes}",
            "var w = $('f').contentWindow; w.scrollTo(0, 99999); return w.document.documentElement.scrollHeight + ' ' + pair(w.scrollX, w.scrollY);",
            "#f { display: block; border: 0; width: 200px; height: 150px }"));
}
