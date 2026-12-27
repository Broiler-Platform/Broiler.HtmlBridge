using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>:fullscreen</c> matches the elements a script took into fullscreen, and only as long as they are there.
/// </summary>
/// <remarks>
/// <c>document.fullscreenElement</c> named the element, and the selector never matched it. One that is taken
/// out of the document leaves fullscreen for good; the bridge filled the page with it again once it was put
/// back. Every expectation is Chromium's.
/// </remarks>
public class FullscreenSelectorTests
{
    /// <summary><c>enter</c> and <c>leave</c> log what <c>:fullscreen</c> matches after them, and the document's element.</summary>
    private const string Helpers = """
        var log = [];
        function $(selector) { return document.querySelector(selector); }
        function state() {
          var all = Array.prototype.map.call(document.querySelectorAll(':fullscreen'), function (e) { return e.id; });
          return all.join(' ') + '|' + (document.fullscreenElement ? document.fullscreenElement.id : 'none');
        }
        function enter(selector) { $(selector).requestFullscreen(); log.push(state()); }
        function leave() { document.exitFullscreen(); log.push(state()); }
        """;

    private static string Run(string script) => PageProbe.RunGuarded(
        "<html><head><style>:fullscreen { color: rgb(1, 1, 1) }</style></head><body><div id=\"a\"><p id=\"b\"></p></div><div id=\"c\"></div>" +
        "<x-h id=\"h\"><template shadowrootmode=\"open\"><style>:host(:fullscreen) b { color: rgb(2, 2, 2) }</style><b></b></template></x-h>" +
        "<div id=\"out\"></div></body></html>",
        "https://example.test/fullscreen", Helpers, $"(function () {{ {script} }})()");

    [Theory]
    [InlineData("enter('#a'); leave();", "a|a, |none")]
    [InlineData("enter('#a'); enter('#b'); leave(); leave();", "a|a, a b|b, a|a, |none")]
    [InlineData("enter('#a'); enter('#c'); leave(); leave();", "a|a, a c|c, a|a, |none")]
    [InlineData("enter('#b'); enter('#a'); leave();", "b|b, a b|a, b|b")]
    [InlineData("enter('#a'); enter('#a'); leave();", "a|a, a|a, |none")]
    public void ItMatchesEveryElementInFullscreen(string script, string expected) =>
        Assert.Equal(expected, Run(script + " return log.join(', ');"));

    [Fact]
    public void ItStylesTheElementAndTellsItsComponent() =>
        Assert.Equal("rgb(1, 1, 1) rgb(0, 0, 0) rgb(2, 2, 2)", Run("""
            enter('#c');
            enter('#h');
            return [$('#c'), $('#a'), $('#h').shadowRoot.querySelector('b')].map(e => getComputedStyle(e).color).join(' ');
            """));

    [Theory]
    [InlineData("const a = $('#a'); enter('#a'); a.remove(); log.push(a.matches(':fullscreen')); document.body.append(a); log.push(state());", "a|a, false, |none")]
    [InlineData("enter('#a'); $('#c').append($('#a')); log.push(state());", "a|a, |none")]
    [InlineData("const a = $('#a'); enter('#b'); a.remove(); document.body.append(a); log.push(state());", "b|b, |none")]
    [InlineData("enter('#a'); enter('#c'); $('#a').remove(); log.push(state());", "a|a, a c|c, c|c")]
    [InlineData("const h = $('#h'), b = h.shadowRoot.querySelector('b'); b.requestFullscreen(); log.push(b.matches(':fullscreen')); h.remove(); document.body.append(h); log.push(b.matches(':fullscreen'));", "true, false")]
    public void AnElementTakenOutOfTheDocumentLeavesFullscreen(string script, string expected) =>
        Assert.Equal(expected, Run(script + " return log.join(', ');"));

    [Fact]
    public void ACloneIsNotInFullscreen() =>
        Assert.Equal("false", Run("enter('#a'); const clone = $('#a').cloneNode(true); document.body.append(clone); return clone.matches(':fullscreen');"));
}
