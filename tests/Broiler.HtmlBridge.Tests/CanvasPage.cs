namespace Broiler.HtmlBridge.Tests;

/// <summary>A page with a canvas of 40 by 40 pixels, and what its script answers.</summary>
/// <remarks>
/// What the tests with this page expect was measured in Chromium 159, over the same page. Where the edge of a shape goes
/// through a pixel they look at the pixels next to it, or at how the two sides of it add up: the browsers' own rounding
/// differs there by one.
/// </remarks>
internal static class CanvasPage
{
    private const string PageUrl = "https://example.test/canvas";

    private const string PageHtml =
        "<!DOCTYPE html><html><body><canvas id=\"c\" width=\"40\" height=\"40\"></canvas><div id=\"out\"></div></body></html>";

    /// <summary>
    /// What the scripts of these pages begin with. <c>px(x, y)</c> is a pixel as <c>r,g,b,a</c>, <c>a(x, y)</c> its alpha
    /// alone, <c>row(y, from, to)</c> and <c>col(x, from, to)</c> a line of pixels with <c>#</c> for one that is at least half
    /// covered and <c>.</c> for any other, <c>err(f)</c> the name of what <c>f</c> throws, and <c>each(f, …)</c> what it says
    /// of each of the others. <c>tile(fill, width)</c> is a canvas of 4 by 4 pixels with that many columns of it filled.
    /// </summary>
    internal const string Helpers =
        "function px(x, y) { return [].join.call(ctx.getImageData(x, y, 1, 1).data, ','); }" +
        "function a(x, y) { return ctx.getImageData(x, y, 1, 1).data[3]; }" +
        "function line(d) { var s = ''; for (var i = 3; i < d.length; i += 4) s += d[i] >= 128 ? '#' : '.'; return s; }" +
        "function row(y, from, to) { return line(ctx.getImageData(from, y, to - from, 1).data); }" +
        "function col(x, from, to) { return line(ctx.getImageData(x, from, 1, to - from).data); }" +
        "function err(f) { try { f(); return 'no error'; } catch (e) { return e.name; } }" +
        "function each(f) { return [].slice.call(arguments, 1).map(function (x) { return f(x); }).join(); }" +
        "function yes(answers) { return answers.map(function (b) { return b ? 1 : 0; }).join(''); }" +
        "function stroke() { ctx.beginPath(); for (var i = 0; i < arguments.length; i += 2) ctx[i ? 'lineTo' : 'moveTo'](arguments[i], arguments[i + 1]); ctx.stroke(); }" +
        "function tile(fill, width) { var t = document.createElement('canvas'); t.width = t.height = 4; var x = t.getContext('2d'); x.fillStyle = fill; x.fillRect(0, 0, width, 4); return t; }";

    /// <summary>What <paramref name="script"/>, the body of a function, answers, with <c>c</c> the canvas and <c>ctx</c> its context.</summary>
    internal static string Run(string script) =>
        PageProbe.RunGuarded(
            PageHtml, PageUrl, "var c = document.getElementById('c'), ctx = c.getContext('2d');" + Helpers, $"(function () {{ {script} }})()");
}
