namespace Broiler.HtmlBridge.Tests;

/// <summary><c>createPattern</c>, which the context did not have, and painting with what it makes.</summary>
public class CanvasPatternTests
{
    [Theory]
    [InlineData("var t = tile('red', 4), x = t.getContext('2d'); x.fillStyle = 'blue'; x.fillRect(2, 0, 2, 4); ctx.fillStyle = ctx.createPattern(t, 'repeat'); ctx.fillRect(0, 0, 40, 40); return [px(0, 0), px(2, 0), px(4, 0), px(39, 39)].join(' ');", "255,0,0,255 0,0,255,255 255,0,0,255 0,0,255,255")]
    [InlineData("return each(function (how) { c.width = 40; ctx.fillStyle = ctx.createPattern(tile('red', 4), how); ctx.fillRect(0, 0, 40, 40); return yes([a(1, 1), a(20, 1), a(1, 20), a(20, 20)]); }, 'repeat', 'repeat-x', 'repeat-y', 'no-repeat', '', null);", "1111,1100,1010,1000,1111,1111")]
    public void ItRepeatsAsItIsToldTo(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>It begins at the origin, wherever the transform or its own has put that, and not at the shape.</summary>
    [Theory]
    [InlineData("ctx.fillStyle = ctx.createPattern(tile('red', 2), 'repeat'); ctx.fillRect(3, 0, 40, 40); return row(5, 0, 12);", "....##..##..")]
    [InlineData("ctx.fillStyle = ctx.createPattern(tile('red', 2), 'repeat'); ctx.translate(1, 0); ctx.fillRect(-1, 0, 40, 40); return row(5, 0, 12);", ".##..##..##.")]
    [InlineData("var p = ctx.createPattern(tile('red', 2), 'repeat'); p.setTransform({ e: 1 }); ctx.fillStyle = p; ctx.fillRect(0, 0, 40, 40); return row(5, 0, 12) + p.setTransform();", ".##..##..##.undefined")]
    [InlineData("ctx.strokeStyle = ctx.createPattern(tile('red', 2), 'repeat'); ctx.lineWidth = 4; stroke(0, 10, 40, 10); return row(10, 0, 12);", "##..##..##..")]
    [InlineData("ctx.globalAlpha = .5; ctx.fillStyle = ctx.createPattern(tile('red', 4), 'repeat'); ctx.fillRect(0, 0, 40, 40); return a(5, 5);", "128")]
    public void ItBeginsAtTheOrigin(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>It is what the canvas was when it was made, and reads back as itself. Chart.js goes by what its <c>toString</c> says.</summary>
    [Theory]
    [InlineData("var t = tile('red', 4), p = ctx.createPattern(t, 'repeat'), x = t.getContext('2d'); x.fillStyle = 'blue'; x.fillRect(0, 0, 4, 4); ctx.fillStyle = p; ctx.fillRect(0, 0, 40, 40); return px(5, 5);", "255,0,0,255")]
    [InlineData("var p = ctx.createPattern(tile('red', 4), 'repeat'); ctx.fillStyle = p; ctx.save(); ctx.fillStyle = 'red'; ctx.restore(); ctx.strokeStyle = p; return [ctx.fillStyle === p, ctx.strokeStyle === p, String(p)].join();", "true,true,[object CanvasPattern]")]
    [InlineData("ctx.fillStyle = ctx.createPattern(document.createElement('canvas'), 'repeat'); ctx.fillRect(0, 0, 40, 40); return a(5, 5);", "0")]
    public void ItKeepsThePixels(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    [Theory]
    [InlineData("return each(function (how) { return err(function () { ctx.createPattern(tile('red', 4), how); }); }, 'x', 'REPEAT', undefined, {});", "SyntaxError,SyntaxError,SyntaxError,SyntaxError")]
    [InlineData("var none = document.createElement('canvas'); none.width = 0; return each(function (image) { return err(function () { ctx.createPattern(image, 'repeat'); }); }, none, null, {}, document.body);", "InvalidStateError,TypeError,TypeError,TypeError")]
    [InlineData("return err(function () { ctx.createPattern(tile('red', 4)); }) + ctx.createPattern(new Image(), 'repeat');", "TypeErrornull")]
    public void WhatCannotRepeatIsRefused(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));
}
