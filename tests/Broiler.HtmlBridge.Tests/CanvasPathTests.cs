namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>isPointInPath</c>, <c>isPointInStroke</c>, <c>arcTo</c> and <c>roundRect</c>, none of which the context had. The first two
/// say where the others go.
/// </summary>
public class CanvasPathTests
{
    /// <summary>A path holds what it encloses and its edge. Its points stay where they were when the transform changes.</summary>
    [Theory]
    [InlineData("ctx.rect(10, 10, 20, 20); return yes([ctx.isPointInPath(20, 20), ctx.isPointInPath(10, 10), ctx.isPointInPath(30, 30), ctx.isPointInPath(10, 20), ctx.isPointInPath(5, 5), ctx.isPointInPath(30.01, 20)]);", "111100")]
    [InlineData("ctx.moveTo(0, 0); ctx.lineTo(20, 0); ctx.lineTo(0, 20); return yes([ctx.isPointInPath(5, 5), ctx.isPointInPath(15, 15)]);", "10")]
    [InlineData("ctx.arc(20, 20, 10, 0, 7); return yes([ctx.isPointInPath(20, 20), ctx.isPointInPath(28, 20), ctx.isPointInPath(28, 28)]);", "110")]
    [InlineData("ctx.moveTo(0, 10); ctx.lineTo(20, 10); return yes([ctx.isPointInPath(10, 10), ctx.isPointInPath(10, 11)]);", "00")]
    [InlineData("ctx.translate(10, 10); ctx.rect(0, 0, 10, 10); var x = [ctx.isPointInPath(15, 15), ctx.isPointInPath(5, 5)]; ctx.resetTransform(); return yes(x.concat([ctx.isPointInPath(15, 15), ctx.isPointInPath(5, 5)]));", "1010")]
    [InlineData("ctx.rect(5, 5, 30, 30); ctx.rect(15, 15, 10, 10); return yes([ctx.isPointInPath(20, 20), ctx.isPointInPath(20, 20, 'evenodd'), ctx.isPointInPath(20, 20, 'nonzero'), ctx.isPointInPath(8, 8, 'evenodd')]);", "1011")]
    [InlineData("ctx.rect(0, 0, 5, 5); ctx.clip(); ctx.beginPath(); ctx.rect(10, 10, 20, 20); return ctx.isPointInPath(20, 20);", "true")]
    [InlineData("var x = [ctx.isPointInPath(0, 0)]; ctx.rect(0, 0, 10, 10); return yes(x.concat([ctx.isPointInPath(NaN, 1), ctx.isPointInPath(Infinity, 1), ctx.isPointInPath('5', '5')]));", "0001")]
    public void APointIsInThePath(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>A stroke ends where its line does and has pointed corners, if they are not too sharp. Its dashes and its scale count.</summary>
    [Theory]
    [InlineData("ctx.lineWidth = 4; ctx.moveTo(10, 20); ctx.lineTo(30, 20); return yes([[20, 20], [20, 21.5], [20, 22], [10.5, 20], [20, 23], [9, 20], [31, 20]].map(function (p) { return ctx.isPointInStroke(p[0], p[1]); }));", "1111000")]
    [InlineData("ctx.lineWidth = 4; ctx.rect(10, 10, 20, 20); return yes([[10, 20], [8.5, 8.5], [31.5, 31.5], [20, 20], [32.5, 20]].map(function (p) { return ctx.isPointInStroke(p[0], p[1]); }));", "11100")]
    [InlineData("ctx.lineWidth = 4; ctx.moveTo(10, 30); ctx.lineTo(10, 10); ctx.lineTo(30, 10); return yes([[8.5, 8.5], [30.5, 10], [10, 31]].map(function (p) { return ctx.isPointInStroke(p[0], p[1]); }));", "100")]
    [InlineData("ctx.lineWidth = 4; ctx.moveTo(10, 20); ctx.lineTo(30, 20); ctx.lineTo(10, 21); return yes([[29, 20.5], [31, 20.5], [35, 20.5]].map(function (p) { return ctx.isPointInStroke(p[0], p[1]); }));", "100")]
    [InlineData("ctx.lineWidth = 4; ctx.setLineDash([6, 4]); ctx.moveTo(0, 20); ctx.lineTo(40, 20); return yes([ctx.isPointInStroke(3, 20), ctx.isPointInStroke(8, 20), ctx.isPointInStroke(13, 20)]);", "101")]
    [InlineData("ctx.lineWidth = 2; ctx.scale(4, 4); ctx.moveTo(0, 5); ctx.lineTo(10, 5); return yes([ctx.isPointInStroke(20, 20), ctx.isPointInStroke(20, 23), ctx.isPointInStroke(20, 25), ctx.isPointInStroke(5, 5)]);", "1100")]
    [InlineData("var x = [ctx.isPointInStroke(0, 0)]; ctx.moveTo(0, 0); ctx.lineTo(9, 0); return yes(x.concat([ctx.isPointInStroke(NaN, 0), ctx.isPointInStroke(5, 0)]));", "001")]
    public void APointIsInTheStroke(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>The line goes round the corner on a circle that touches both of its sides, or to the corner when there is none.</summary>
    [Theory]
    [InlineData("ctx.lineWidth = 2; ctx.moveTo(5, 5); ctx.arcTo(30, 5, 30, 30, 10); ctx.lineTo(30, 35); return yes([[20, 5], [27.07, 7.93], [30, 15], [29, 6]].map(function (p) { return ctx.isPointInStroke(p[0], p[1]); }));", "1110")]
    [InlineData("ctx.moveTo(0, 0); ctx.arcTo(20, 0, 20, 20, 5); ctx.lineTo(0, 20); return yes([[18, 2], [19.5, .5], [19, 10]].map(function (p) { return ctx.isPointInPath(p[0], p[1]); }));", "100")]
    [InlineData("ctx.lineWidth = 2; ctx.moveTo(5, 35); ctx.arcTo(5, 5, 35, 5, 10); ctx.lineTo(35, 5); return yes([[5, 20], [7.93, 7.93], [20, 5], [6, 6]].map(function (p) { return ctx.isPointInStroke(p[0], p[1]); }));", "1110")]
    [InlineData("ctx.lineWidth = 2; ctx.arcTo(10, 10, 30, 10, 5); ctx.lineTo(30, 10); return yes([ctx.isPointInStroke(20, 10), ctx.isPointInStroke(5, 5), ctx.isPointInStroke(11, 10)]);", "101")]
    [InlineData("ctx.lineWidth = 2; ctx.moveTo(0, 10); ctx.arcTo(10, 10, 20, 10, 5); return yes([ctx.isPointInStroke(5, 10), ctx.isPointInStroke(9, 10), ctx.isPointInStroke(15, 10)]);", "110")]
    [InlineData("ctx.lineWidth = 2; ctx.moveTo(0, 10); ctx.arcTo(10, 10, 10, 20, 0); return yes([ctx.isPointInStroke(5, 10), ctx.isPointInStroke(9, 10), ctx.isPointInStroke(10, 15)]);", "110")]
    [InlineData("ctx.lineWidth = 2; ctx.moveTo(20, 0); ctx.arcTo(20, 10, 30, 10, 20); return yes([ctx.isPointInStroke(20, -5), ctx.isPointInStroke(25.86, 4.14), ctx.isPointInStroke(39, 10), ctx.isPointInStroke(20, 5)]);", "1110")]
    [InlineData("ctx.scale(2, 2); ctx.moveTo(0, 0); ctx.arcTo(10, 0, 10, 10, 5); ctx.lineTo(0, 10); return yes([ctx.isPointInPath(16, 4), ctx.isPointInPath(19, 1), ctx.isPointInPath(19, 12)]);", "100")]
    [InlineData("return each(function (v) { return err(function () { ctx.arcTo.apply(ctx, v); }); }, [0, 0, 1, 1, -1], [0, 0, 1, 1], [NaN, 0, 1, 1, 1], [NaN, 0, 1, 1, -1]);", "IndexSizeError,TypeError,no error,no error")]
    public void ArcToGoesRoundACorner(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    private const string Corners = "function corners(r, w, h) { ctx.beginPath(); ctx.roundRect(w < 0 ? 20 : 0, h < 0 ? 20 : 0, w || 20, h || 20, r); return yes([[1, 1], [19, 1], [19, 19], [1, 19]].map(function (p) { return ctx.isPointInPath(p[0], p[1]); })); }";

    /// <summary>A radius is for all corners, or a list of them goes round from the one that the rectangle begins at.</summary>
    [Theory]
    [InlineData("return each(corners, undefined, 8, [8], [8, 0], [8, 0, 0], [0, 8, 0], [8, 0, 0, 0], [0, 0, 8, 0], [0, 0, 0, 8]);", "1111,0000,0000,0101,0111,1010,0111,1101,1110")]
    [InlineData("return each(corners, { x: 8, y: 8 }, [{ x: 8, y: 8 }, 0, { x: 0, y: 8 }, {}], [null], null, '8', new Set([8, 0]));", "0000,0111,1111,1111,0000,0101")]
    [InlineData("return [corners([8, 0, 0, 0], 20, 20), corners([8, 0, 0, 0], -20, -20), corners([8, 0, 0, 0], -20, 20), corners([8, 0, 0, 0], 20, -20)].join();", "0111,1101,1011,1110")]
    [InlineData("ctx.roundRect(0, 0, 20, 20, { x: 10, y: 2 }); return yes([ctx.isPointInPath(1, 1), ctx.isPointInPath(1, 3), ctx.isPointInPath(5, .1), ctx.isPointInPath(5, .5)]);", "0101")]
    [InlineData("ctx.roundRect(0, 0, 20, 10, 100); return yes([ctx.isPointInPath(1, 1), ctx.isPointInPath(1, 5), ctx.isPointInPath(10, .1)]);", "011")]
    [InlineData("ctx.roundRect(5, 5, 30, 30, 10); ctx.fill(); return row(20, 0, 40) + ' ' + [a(6, 6), a(20, 20)].join();", ".....##############################..... 0,255")]
    public void RoundRectHasRoundCorners(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(Corners + script));

    /// <summary>It is a subpath by itself, and the next begins where the rectangle did.</summary>
    [Theory]
    [InlineData("ctx.lineWidth = 2; ctx.roundRect(10, 10, 20, 20, 5); ctx.lineTo(0, 0); return yes([ctx.isPointInStroke(5, 5), ctx.isPointInStroke(10, 20), ctx.isPointInStroke(30, 20), ctx.isPointInStroke(20, 20)]);", "1110")]
    public void RoundRectIsClosed(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>One to four radii that are not negative; one that is no number draws nothing.</summary>
    [Theory]
    [InlineData("return each(function (r) { return err(function () { ctx.roundRect(0, 0, 9, 9, r); }); }, -1, [], [1, 2, 3, 4, 5], [1, -1], { x: -1 });", "RangeError,RangeError,RangeError,RangeError,RangeError")]
    [InlineData("return each(function (r) { return err(function () { ctx.roundRect(0, 0, 9, 9, r); }); }, NaN, Infinity) + yes([ctx.isPointInPath(5, 5)]);", "no error,no error0")]
    [InlineData("ctx.roundRect(NaN, 0, 20, 20, 1); return err(function () { ctx.roundRect(0, 0, 9); }) + yes([ctx.isPointInPath(5, 5)]);", "TypeError0")]
    public void OtherRadiiAreErrors(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    [Theory]
    [InlineData("return [err(function () { ctx.isPointInPath(1); }), err(function () { ctx.isPointInPath(1, 1, 'x'); }), err(function () { ctx.isPointInPath(1, 1, undefined); }), err(function () { ctx.isPointInStroke(1); })].join();", "TypeError,TypeError,no error,TypeError")]
    [InlineData("return each(function (n) { return ctx[n].length; }, 'arcTo', 'clip', 'createPattern', 'fill', 'getLineDash', 'isPointInPath', 'isPointInStroke', 'roundRect', 'setLineDash');", "5,0,2,0,0,2,2,4,1")]
    public void ThePointAndTheArgumentsAreRequired(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));
}
