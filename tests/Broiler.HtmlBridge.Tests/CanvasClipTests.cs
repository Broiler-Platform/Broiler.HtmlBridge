namespace Broiler.HtmlBridge.Tests;

/// <summary><c>clip</c>, and the fill rule that it takes and <c>fill</c> does. The context had no <c>clip</c>.</summary>
/// <remarks>
/// <b><c>fill('evenodd')</c> filled what it was to leave out.</b> Chart.js draws a bar that has a border with both: it clips to
/// the bar, fills what is between its edge and the inner one by that rule, and then the inside.
/// </remarks>
public class CanvasClipTests
{
    [Theory]
    [InlineData("ctx.rect(10, 10, 20, 20); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40) + ' ' + col(20, 0, 40);", "..........####################.......... ..........####################..........")]
    [InlineData("ctx.moveTo(0, 0); ctx.lineTo(40, 0); ctx.lineTo(0, 40); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return [a(5, 5), a(10, 20), a(35, 35), a(30, 20)].join();", "255,255,0,0")]
    [InlineData("ctx.arc(20, 20, 10, 0, 7); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return [a(20, 20), a(12, 20), a(8, 20), a(12, 12), a(14, 14)].join() + ' ' + row(20, 0, 40);", "255,255,0,0,255 ..........####################..........")]
    [InlineData("ctx.moveTo(10, 10); ctx.lineTo(30, 10); ctx.lineTo(30, 30); ctx.lineTo(10, 30); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", "..........####################..........")]
    [InlineData("ctx.translate(10, 10); ctx.rect(0, 0, 10, 10); ctx.clip(); ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillRect(0, 0, 40, 40); return row(15, 0, 40);", "..........##########....................")]
    [InlineData("ctx.rect(10, 10, 20, 20); ctx.clip(); ctx.fill(); return row(20, 0, 40);", "..........####################..........")]
    public void OnlyWhatThePathEnclosesIsDrawnOn(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>One clip is within the one before it, and nothing is in one that encloses nothing.</summary>
    [Theory]
    [InlineData("ctx.rect(10, 10, 20, 20); ctx.clip(); ctx.beginPath(); ctx.rect(20, 0, 20, 40); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40) + ' ' + col(25, 0, 40);", "....................##########.......... ..........####################..........")]
    [InlineData("ctx.rect(0, 0, 5, 5); ctx.clip(); ctx.beginPath(); ctx.rect(20, 20, 5, 5); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(2, 0, 30) + row(22, 0, 30);", "............................................................")]
    [InlineData("ctx.beginPath(); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", "........................................")]
    [InlineData("ctx.save(); ctx.rect(10, 10, 20, 20); ctx.clip(); ctx.restore(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", "########################################")]
    [InlineData("ctx.rect(0, 0, 5, 5); ctx.clip(); c.width = 40; ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", "########################################")]
    [InlineData("ctx.scale(0, 1); ctx.rect(0, 0, 9, 9); ctx.clip(); ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillRect(0, 0, 40, 40); return a(5, 5);", "255")]
    public void ItLastsUntilTheStateIsRestored(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>Its edge is smooth: of a pixel that is half in it, half is drawn.</summary>
    [Theory]
    [InlineData("ctx.rect(10.5, 10, 10, 10); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return [a(9, 15), a(10, 15), a(11, 15), a(20, 15), a(21, 15)].join();", "0,128,255,128,0")]
    [InlineData("ctx.rect(10.5, 10.5, 10, 10); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return [a(10, 10), a(10, 15), a(15, 15)].join();", "64,128,255")]
    public void ItsEdgeIsSmooth(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>It is there for all that draws, with any color, blending and alpha, and not for <c>putImageData</c>.</summary>
    [Theory]
    [InlineData("ctx.rect(10, 0, 10, 40); ctx.clip(); ctx.lineWidth = 4; stroke(0, 20, 40, 20); return row(20, 0, 40);", "..........##########....................")]
    [InlineData("ctx.rect(10, 0, 10, 40); ctx.clip(); ctx.lineWidth = 4; ctx.setLineDash([6, 4]); stroke(0, 20, 40, 20); return row(20, 0, 40);", "..........######........................")]
    [InlineData("ctx.rect(10, 0, 10, 40); ctx.clip(); ctx.lineWidth = 4; ctx.strokeRect(0, 20, 40, 10); return row(20, 0, 40);", "..........##########....................")]
    [InlineData("ctx.fillRect(0, 0, 40, 40); ctx.rect(10, 10, 20, 20); ctx.clip(); ctx.clearRect(0, 0, 40, 40); return row(20, 0, 40) + ' ' + row(5, 0, 40);", "##########....................########## ########################################")]
    [InlineData("ctx.fillRect(0, 0, 40, 40); ctx.arc(20, 20, 10, 0, 7); ctx.clip(); ctx.clearRect(0, 0, 40, 40); return [a(20, 20), a(5, 5), a(12, 12), a(35, 20)].join();", "0,255,255,255")]
    [InlineData("ctx.arc(20, 20, 10, 0, 7); ctx.clip(); ctx.drawImage(tile('red', 4), 0, 0, 40, 40); return [px(20, 20), px(5, 5)].join(' ');", "255,0,0,255 0,0,0,0")]
    [InlineData("ctx.arc(20, 20, 10, 0, 7); ctx.clip(); ctx.translate(1, 1); ctx.drawImage(tile('red', 4), 0, 0, 40, 40); return [px(20, 20), px(5, 5)].join(' ');", "255,0,0,255 0,0,0,0")]
    [InlineData("ctx.font = '40px sans-serif'; ctx.rect(0, 0, 20, 40); ctx.clip(); ctx.fillText('MMM', 0, 35); var l = 0, r = 0; for (var y = 0; y < 40; y++) for (var x = 0; x < 40; x++) if (a(x, y)) { if (x < 20) l++; else r++; } return (l > 50) + ' ' + r;", "true 0")]
    [InlineData("var g = ctx.createLinearGradient(0, 0, 40, 0); g.addColorStop(0, 'red'); g.addColorStop(1, 'red'); ctx.fillStyle = g; ctx.rect(10, 10, 20, 20); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40) + px(20, 20);", "..........####################..........255,0,0,255")]
    [InlineData("ctx.fillStyle = '#808080'; ctx.fillRect(0, 0, 40, 40); ctx.arc(20, 20, 10, 0, 7); ctx.clip(); ctx.globalCompositeOperation = 'multiply'; ctx.fillStyle = '#ff0000'; ctx.fillRect(0, 0, 40, 40); return px(20, 20) + ' ' + px(3, 3);", "128,0,0,255 128,128,128,255")]
    [InlineData("ctx.arc(20, 20, 10, 0, 7); ctx.clip(); ctx.globalAlpha = .5; ctx.fillRect(0, 0, 40, 40); return [a(20, 20), a(3, 3)].join();", "128,0")]
    [InlineData("var d = ctx.createImageData(40, 40); for (var i = 0; i < d.data.length; i++) d.data[i] = 255; ctx.rect(10, 10, 5, 5); ctx.clip(); ctx.putImageData(d, 0, 0); return row(20, 0, 40);", "########################################")]
    public void ItIsThereForAllThatDraws(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    /// <summary>The rule says whether a subpath in another is a hole in it: always, or when it goes round the other way.</summary>
    [Theory]
    [InlineData("ctx.rect(5, 5, 30, 30); ctx.rect(15, 15, 10, 10); ctx.clip(); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", ".....##############################.....")]
    [InlineData("ctx.rect(5, 5, 30, 30); ctx.rect(25, 15, -10, 10); ctx.clip('nonzero'); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", ".....##########..........##########.....")]
    [InlineData("ctx.rect(5, 5, 30, 30); ctx.rect(15, 15, 10, 10); ctx.clip('evenodd'); ctx.fillRect(0, 0, 40, 40); return row(20, 0, 40);", ".....##########..........##########.....")]
    [InlineData("ctx.rect(5, 5, 30, 30); ctx.rect(15, 15, 10, 10); ctx.fill('evenodd'); return row(20, 0, 40);", ".....##########..........##########.....")]
    [InlineData("ctx.fillStyle = 'rgba(255, 0, 0, .5)'; ctx.rect(5, 5, 30, 30); ctx.rect(15, 15, 10, 10); ctx.fill('evenodd'); return px(8, 20) + ' ' + px(20, 20);", "255,0,0,128 0,0,0,0")]
    [InlineData("var g = ctx.createLinearGradient(0, 0, 40, 0); g.addColorStop(0, 'red'); g.addColorStop(1, 'red'); ctx.fillStyle = g; ctx.rect(5, 5, 30, 30); ctx.rect(15, 15, 10, 10); ctx.fill('evenodd'); return row(20, 0, 40);", ".....##########..........##########.....")]
    [InlineData("ctx.moveTo(20, 2); ctx.lineTo(31, 36); ctx.lineTo(3, 15); ctx.lineTo(37, 15); ctx.lineTo(9, 36); ctx.fill('evenodd'); return a(20, 20) + ' ' + a(20, 8);", "0 255")]
    public void TheRuleSaysWhatIsAHole(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));

    [Theory]
    [InlineData("return each(function (r) { return err(function () { ctx.clip(r); }); }, 'x', null, {}, 'EVENODD', undefined, 'nonzero');", "TypeError,TypeError,TypeError,TypeError,no error,no error")]
    [InlineData("return each(function (r) { return err(function () { ctx.fill(r); }); }, 'x', null, undefined, 'nonzero');", "TypeError,TypeError,no error,no error")]
    public void AnythingElseIsNoRule(string script, string expected) => Assert.Equal(expected, CanvasPage.Run(script));
}
