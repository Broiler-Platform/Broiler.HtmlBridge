namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Turns of the wheel that belong together, as the host says (<see cref="WheelInput.Continues"/>), scroll what the first of
/// them did.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each was looked at by itself</b>, as those of Playwright's <c>page.mouse.wheel</c> are in Chromium: a list that came to
/// its end took the page along at once, and a page on its way stopped at the first list that came under the pointer.
/// </para>
/// <para>
/// Every answer is Chromium's, measured with a wheel turned in an X server over the same boxes, 120 pixels for a notch. A
/// page is 3,000 pixels wide and high.
/// </para>
/// </remarks>
public class WheelRunTests
{
    // A box b of 200 by 200 pixels with rows of 40 in it, on a page of 3,000.
    private static ComponentPage Rows(string script = "", int count = 20, int top = 0, string style = "") => new(
        $"<div id=\"b\" style=\"overflow: auto; {style}\">{string.Concat(Enumerable.Range(0, count).Select(static i => $"<div id=\"r{i}\"></div>"))}</div>",
        $"b 0,{top},200,200 " + string.Join(' ', Enumerable.Range(0, count).Select(i => $"r{i} 0,{top + i * 40},180,40")), script, size: "3000,3000");

    // Notches one after the other, down or up, and where that leads. The first begins a run.
    private static string Run(ComponentPage page, string where, double x, double y, params double[] notches)
    {
        for (var i = 0; i < notches.Length; i++)
            page.Wheel(x, y, 0, notches[i], goesOn: i > 0);
        return page.Ask(where);
    }

    /// <summary>A box that comes to its end does not take the page along, and goes back at once. The next run begins anew.</summary>
    [Fact]
    public void AListAtItsEndDoesNotTakeThePageAlong()
    {
        using var page = Rows(count: 9, top: 200);

        Assert.Equal("0/160", Run(page, "at('b')", 50, 250, 120, 120, 120));
        Assert.Equal("0/40", page.Wheel(50, 250, 0, -120, goesOn: true).Ask("at('b')"));
        Assert.Equal("0/160", Run(page, "at('b')", 50, 250, 120, 120));
        Assert.Equal("240/160", Run(page, "at('b')", 50, 250, 120, 120));
    }

    /// <summary>A page that is on its way goes on, whatever comes under the pointer.</summary>
    [Fact]
    public void APageOnItsWayPassesAList()
    {
        using var page = Rows(top: 200);

        Assert.Equal("240/0", Run(page, "at('b')", 50, 100, 120, 120));
        Assert.Equal((0, 120), (page.Turned.PageDeltaX, page.Turned.PageDeltaY));
        Assert.Equal("240/120", page.Wheel(50, 100, 0, 120).Ask("at('b')"));
    }

    /// <summary>
    /// The turns of a run are heard where it began, by an event that counts from where that is by then. Once it is gone, what
    /// is under the pointer hears them, and the box goes on.
    /// </summary>
    [Fact]
    public void ARunIsHeardWhereItBegan()
    {
        using var page = Rows("$('b').addEventListener('wheel', function (e) { note([e.target.id, e.offsetY, e.clientY].join(' ')); });");

        Assert.Equal("r1 10 50, r1 130 50, r1 250 50, 0/360", Run(page, "at('b')", 50, 50, 120, 120, 120));
        Assert.Equal("r11 0 80, 0/480", Run(page, "at('b')", 50, 80, 120));
        Assert.Equal("r14 0 80, 0/600", page.Do("$('r11').remove()").Wheel(50, 80, 0, 120, goesOn: true).Ask("at('b')"));
    }

    /// <summary>A script that scrolls the box during a run is gone on from.</summary>
    [Fact]
    public void ARunGoesOnFromWhereAScriptHasScrolledTo()
    {
        using var page = Rows("var turn = 0; $('b').addEventListener('wheel', function () { if (++turn === 2) this.scrollTop = 400; });");

        Assert.Equal("0/520", Run(page, "at('b')", 50, 50, 120, 120));
        Assert.Equal("0/600", page.Wheel(50, 50, 0, 120, goesOn: true).Ask("at('b')"));
    }

    /// <summary>When the box is gone, or is not shown any more, nothing scrolls in its place until the run ends.</summary>
    [Theory]
    [InlineData("$('b').remove()")]
    [InlineData("$('b').style.display = 'none'")]
    public void NothingTakesThePlaceOfABoxThatIsGone(string script)
    {
        using var page = Rows();
        page.Wheel(50, 50, 0, 120).Do(script);

        Assert.Equal("0", page.Wheel(50, 50, 0, 120, goesOn: true).Ask("at()"));
        Assert.Equal("120", page.Wheel(50, 50, 0, 120).Ask("at()"));
    }

    /// <summary>
    /// Only the first turn of a run can be cancelled. Once it was, each of those after it can be, and one that follows a turn
    /// that was cancelled goes to what is under the pointer then.
    /// </summary>
    /// <param name="kept">Which of four turns are cancelled, and of one more once the wheel has rested.</param>
    [Theory]
    [InlineData("00000", "r1 yes, r1 no, r1 no, r1 no, 0/480, r13 yes, 0/600")]
    [InlineData("01000", "r1 yes, r1 no, r1 no, r1 no, 0/480, r13 yes, 0/600")]
    [InlineData("10000", "r1 yes kept, r1 yes, r1 yes, r1 yes, 0/360, r10 yes, 0/480")]
    [InlineData("10010", "r1 yes kept, r1 yes, r1 yes, r1 yes kept, 0/240, r7 yes, 0/360")]
    [InlineData("10100", "r1 yes kept, r1 yes, r1 yes kept, r4 yes, 0/240, r7 yes, 0/360")]
    [InlineData("11010", "r1 yes kept, r1 yes kept, r1 yes, r1 yes kept, 0/120, r4 yes, 0/240")]
    public void WhichTurnsOfARunCanBeCancelled(string kept, string expected)
    {
        using var page = Rows($"var kept = '{kept}', turn = 0; $('b').addEventListener('wheel', function (e) {{ if (kept[turn++] === '1') e.preventDefault();" +
            " note(e.target.id + (e.cancelable ? ' yes' : ' no') + (e.defaultPrevented ? ' kept' : '')); });");

        Assert.Equal(expected, Run(page, "at('b')", 50, 50, 120, 120, 120, 120) + ", " + page.Wheel(50, 50, 0, 120).Ask("at('b')"));
    }

    /// <summary>
    /// The turns of a run add up before the box snaps: three notches come two sections further, where each of them by itself
    /// comes one.
    /// </summary>
    [Fact]
    public void ARunAddsUpBeforeItSnaps()
    {
        using var page = new ComponentPage(
            "<div id=\"b\" style=\"overflow: auto; scroll-snap-type: y mandatory\">" + string.Concat("ijklm".Select(static id => $"<div id=\"{id}\" style=\"scroll-snap-align: start\"></div>")) + "</div>",
            "b 0,0,300,300 " + string.Join(' ', "ijklm".Select(static (id, i) => $"{id} 0,{i * 300},300,300")), size: "3000,3000");

        Assert.Equal("0/600", Run(page, "at('b')", 50, 50, 120, 120, 120));
        Assert.Equal("0/900", page.Wheel(50, 50, 0, 120).Ask("at('b')"));
        Assert.Equal("0/600", page.Wheel(50, 50, 0, -120).Ask("at('b')"));
    }

    /// <summary>A box is scrolled to a whole pixel, and what is left of one is not lost for the turns after that, as on a touchpad.</summary>
    [Fact]
    public void ARunCountsPartsOfAPixel()
    {
        using var page = Rows();

        Assert.Equal(["33", "67", "100"], new[] { false, true, true }.Select(goesOn => page.Wheel(50, 50, 0, 33.3, goesOn: goesOn).Ask("$('b').scrollTop")));
    }

    /// <summary>
    /// What is under the pointer once the wheel has come to rest hears so, though the pointer has not moved, and nothing hears
    /// that it has. When it has left the page, nothing is under it.
    /// </summary>
    [Fact]
    public void WhatCameUnderThePointerHearsIt()
    {
        using var page = Rows("listen('mouseover mouseout mousemove pointerover pointermove', 'b');");
        page.Move(50, 50).Notes();

        Assert.Equal("", page.Wheel(50, 50, 0, 120).Notes());
        Assert.Equal("pointerover b:r4<r1, mouseout b:r1<r4, mouseover b:r4<r1", page.Rest(50, 50).Notes());
        Assert.Equal("", page.Rest(50, 50).Notes());

        page.Leave().Wheel(50, 50, 0, -120).Notes();
        Assert.Equal("", page.Rest(50, 50).Notes());
    }

    /// <summary>An element that has captured the pointer keeps it, whatever comes under that.</summary>
    [Fact]
    public void ACapturedPointerStaysWhereItIs()
    {
        using var page = Rows("$('r1').addEventListener('pointerdown', function (e) { this.setPointerCapture(e.pointerId); }); listen('mouseover mouseout', 'b');");
        page.Move(50, 50).Press(50, 50).Wheel(50, 50, 0, 120).Notes();

        Assert.Equal("", page.Rest(50, 50).Notes());
    }
}
