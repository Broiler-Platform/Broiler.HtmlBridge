namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>setLineDash</c>, <c>getLineDash</c> and <c>lineDashOffset</c>, and what a stroke with them draws.
/// </summary>
/// <remarks>
/// <b>The context had none of them</b>, and Chart.js calls the first for every line of its grid: it stopped at
/// "undefined is not a function", and no chart appeared.
/// </remarks>
public class CanvasLineDashTests
{
    /// <summary>The list reads back as it is used: twice when it is odd in number, and as <c>float</c>s.</summary>
    [Theory]
    [InlineData("return JSON.stringify(ctx.getLineDash()) + ctx.lineDashOffset;", "[]0")]
    [InlineData("ctx.setLineDash([4, 2]); return ctx.getLineDash().join();", "4,2")]
    [InlineData("ctx.setLineDash([1, 2, 3]); return ctx.getLineDash().join();", "1,2,3,1,2,3")]
    [InlineData("ctx.setLineDash([4, 2]); ctx.setLineDash([]); return ctx.getLineDash().length;", "0")]
    [InlineData("ctx.setLineDash(['3', true, null]); return ctx.getLineDash().join();", "3,1,0,3,1,0")]
    [InlineData("ctx.setLineDash([.1, .2]); return ctx.getLineDash().join();", "0.10000000149011612,0.20000000298023224")]
    [InlineData("ctx.setLineDash(new Set([5, 6])); return ctx.getLineDash().join();", "5,6")]
    [InlineData("ctx.setLineDash(new Float32Array([7, 8])); return ctx.getLineDash().join();", "7,8")]
    [InlineData("ctx.setLineDash((function* () { yield 2; yield 3; })()); return ctx.getLineDash().join();", "2,3")]
    [InlineData("var d = [4, 2]; ctx.setLineDash(d); d[0] = 9; ctx.getLineDash()[0] = 8; return ctx.getLineDash().join() + Array.isArray(ctx.getLineDash());", "4,2true")]
    public void TheListReadsBack(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>A list with something in it that is no length changes nothing, and what is no list is an error.</summary>
    [Theory]
    [InlineData("ctx.setLineDash([4, 2]); [[1, -1], [NaN], [1, Infinity], [1, undefined], [1, , 2]].forEach(function (d) { ctx.setLineDash(d); }); return ctx.getLineDash().join();", "4,2")]
    [InlineData("return each(function (d) { return err(function () { ctx.setLineDash(d); }); }, undefined, null, 5, '12', {}, { length: 2, 0: 1, 1: 2 });", "TypeError,TypeError,TypeError,TypeError,TypeError,TypeError")]
    [InlineData("return err(function () { ctx.setLineDash(); });", "TypeError")]
    [InlineData("ctx.setLineDash([4, 2]); return err(function () { ctx.setLineDash([{ valueOf: function () { throw new RangeError('x'); } }]); }) + ctx.getLineDash().join();", "RangeError4,2")]
    public void WhatIsNoListOfLengthsIsNotTaken(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    [Theory]
    [InlineData("return each(function (o) { ctx.lineDashOffset = o; return ctx.lineDashOffset; }, -2.5, Infinity, NaN, '4', undefined, null);", "-2.5,-2.5,-2.5,4,4,0")]
    public void TheOffsetIsAnyFiniteNumber(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>Both are of the state that <c>save</c> keeps and a new size resets, and no path's.</summary>
    [Theory]
    [InlineData("ctx.setLineDash([4, 2]); ctx.lineDashOffset = 3; ctx.save(); ctx.setLineDash([1]); ctx.lineDashOffset = 1; ctx.restore(); return ctx.getLineDash().join() + ' ' + ctx.lineDashOffset;", "4,2 3")]
    [InlineData("ctx.setLineDash([4, 2]); ctx.lineDashOffset = 3; c.width = c.width; return ctx.getLineDash().length + ' ' + ctx.lineDashOffset;", "0 0")]
    [InlineData("ctx.setLineDash([4, 2]); ctx.beginPath(); return ctx.getLineDash().join();", "4,2")]
    public void TheyAreOfTheDrawingState(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>Dashes and gaps are as long as they are given, whatever the width of the line, and begin anew with each subpath.</summary>
    [Theory]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 4]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "######....######....######....######....")]
    [InlineData("ctx.lineWidth = 8; ctx.setLineDash([6, 4]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "######....######....######....######....")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([5]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "#####.....#####.....#####.....#####.....")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 2, 4]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "######..####......##....######..####....")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 4]); ctx.lineDashOffset = 3; stroke(0, 10, 40, 10); return row(10, 0, 40);", "###....######....######....######....###")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 4]); ctx.lineDashOffset = -3; stroke(0, 10, 40, 10); return row(10, 0, 40);", "...######....######....######....######.")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([8, 4]); stroke(0, 10, 18, 10, 18, 40); return row(10, 0, 20) + ' ' + col(18, 9, 40);", "########....#######. ###....########....########....")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 4]); ctx.moveTo(0, 10); ctx.lineTo(8, 10); ctx.moveTo(0, 20); ctx.lineTo(40, 20); ctx.stroke(); return row(10, 0, 12) + ' ' + row(20, 0, 20);", "######...... ######....######....")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 4]); ctx.strokeRect(5, 5, 30, 20); return [row(5, 0, 40), col(35, 0, 30), row(25, 0, 40), col(5, 0, 30)].join(' ');", ".....######....######....######...##.... .....######....######......... .........######....######....######..... ....##...######....######.....")]
    [InlineData("ctx.lineWidth = 4; ctx.setLineDash([10, 5]); ctx.rect(10, 10, 20, 20); ctx.stroke(); return each(function (p) { return a(p[0], p[1]); }, [8, 8], [31, 8], [31, 31], [20, 10]);", "255,255,0,0")]
    public void DashesAreAsLongAsGiven(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>The transform that is there at the stroke scales the dashes, and the line with them.</summary>
    [Theory]
    [InlineData("ctx.lineWidth = 2; ctx.scale(2, 2); ctx.setLineDash([3, 2]); stroke(0, 5, 20, 5); return row(10, 0, 40) + ' ' + col(2, 0, 20);", "######....######....######....######.... ........####........")]
    [InlineData("ctx.lineWidth = 2; ctx.scale(2, 1); ctx.setLineDash([3, 2]); stroke(0, 10, 20, 10); return row(10, 0, 40);", "######....######....######....######....")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([4]); ctx.moveTo(0, 10); ctx.lineTo(40, 10); ctx.scale(0, 1); ctx.stroke(); return a(1, 10);", "0")]
    public void DashesAreScaled(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>Dashes of no length are not drawn, and gaps of no length are none.</summary>
    [Theory]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([0, 0]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "########################################")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([5, 0]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "########################################")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([0, 5]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "........................................")]
    [InlineData("ctx.lineWidth = 2; ctx.setLineDash([6, 4]); ctx.setLineDash([]); stroke(0, 10, 40, 10); return row(10, 0, 40);", "########################################")]
    [InlineData("ctx.setLineDash([2, 2]); ctx.fillRect(0, 0, 10, 10); return row(5, 0, 12);", "##########..")]
    public void WithoutGapsTheLineIsWhole(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>A line that comes from far away is cut into dashes where it can be seen, and there as from its beginning.</summary>
    [Fact]
    public void ALineFromFarAwayIsDashedWhereItIsSeen() =>
        Assert.Equal("######....######....######....######....", CanvasPage.Run(
            "ctx.lineWidth = 2; ctx.setLineDash([6, 4]); stroke(-1000000, 10, 1000000, 10); return row(10, 0, 40);"));

    /// <summary>A stroke is one shape: where its parts overlap, as at a corner, it is no darker.</summary>
    [Theory]
    [InlineData("ctx.strokeStyle = 'rgba(255, 0, 0, .5)'; ctx.lineWidth = 4; ctx.setLineDash([12, 4]); stroke(4, 10, 12, 10, 12, 30); return [px(8, 10), px(12, 10), px(12, 13)].join(' ');", "255,0,0,128 255,0,0,128 255,0,0,128")]
    [InlineData("var g = ctx.createLinearGradient(0, 0, 40, 0); g.addColorStop(0, 'red'); g.addColorStop(1, 'red'); ctx.strokeStyle = g; ctx.lineWidth = 2; ctx.setLineDash([6, 4]); stroke(0, 10, 40, 10); return row(10, 0, 20) + ' ' + px(2, 10);", "######....######.... 255,0,0,255")]
    public void DashesAreInTheColorOfTheStroke(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));
}
