using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a script sets on a <c>&lt;style&gt;</c> or a <c>&lt;link&gt;</c> decides whether its sheet applies, as the
/// attribute that it stands for does.
/// </summary>
public class StyleElementMediaTests
{
    private const string Rule = "p { color: rgb(1, 2, 3); display: inline }";
    private const string Off = "rgb(0, 0, 0) block";
    private const string On = "rgb(1, 2, 3) inline";
    private const string Style = "<style id='s' media='print'>" + Rule + "</style>";
    private const string Link = "<link id='s' rel='stylesheet' media='print' href='data:text/css,p%7Bcolor:rgb(1,%202,%203);display:inline%7D'>";

    // The style is asked for before the change, so that one that is kept shows. The bridge keeps the display by itself.
    [Theory]
    [InlineData(Style, "s.media = 'all'", Off, On)]
    [InlineData(Style, "s.media = ''", Off, On)]
    [InlineData(Style, "s.media = 'screen and (min-width: 1px)'", Off, On)]
    [InlineData(Style, "s.media = 'speech'", Off, Off)]
    [InlineData(Style, "s.setAttribute('media', 'all')", Off, On)]
    [InlineData("<style id='s'>" + Rule + "</style>", "s.media = 'print'", On, Off)]
    [InlineData(Link, "s.media = 'all'", Off, On)]
    [InlineData(Link, "s.media = 'all'; s.rel = 'none'", Off, Off)]
    public void TheSheetAppliesByTheMediaThatAScriptSets(string sheet, string change, string before, string after) =>
        Assert.Equal($"{before} | {after}", Run(sheet, $"var before = style(); {change}; out(before + ' | ' + style());"));

    [Fact]
    public void ASheetIsTurnedOffAgainByItsMedia() => Assert.Equal($"{On} | {Off} | {On}", Run(Style,
        "s.media = 'all'; var a = style(); s.media = 'print'; var b = style(); s.media = 'all'; out([a, b, style()].join(' | '));"));

    [Fact]
    public void MediaIsTheAttribute() => Assert.Equal("print|true|all|all||string|x", Run(Style,
        "var log = [s.media, 'media' in s]; s.media = 'all'; log.push(s.media, s.getAttribute('media'));" +
        "var n = document.createElement('style'); log.push(n.media, typeof n.media); n.setAttribute('media', 'x'); log.push(n.media); out(log.join('|'));"));

    private static string Run(string head, string script)
    {
        using var session = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredBoxLayoutView(new Dictionary<string, System.Drawing.RectangleF>()),
        })).ExecuteInteractive(
            ["function out(text) { document.getElementById('out').textContent = text; }" +
             "function style() { var c = getComputedStyle(document.querySelector('p')); return c.color + ' ' + c.display; }" +
             "var s = document.getElementById('s');" + script],
            [],
            $"<html><head>{head}</head><body><p></p><div id='out'></div></body></html>",
            "https://example.test/style-media");
        Assert.NotNull(session);
        return PageProbe.OutOf(session.SettleLoadWindow(), decode: true);
    }
}
