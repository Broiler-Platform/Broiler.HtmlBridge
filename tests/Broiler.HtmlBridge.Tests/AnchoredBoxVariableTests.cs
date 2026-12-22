using System.Drawing;
using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An anchored box whose size, insets, margins or borders are set through a <c>var()</c> is drawn as if the value
/// were written out: placed by the bridge where the layout engine does not place such a box, and left to that
/// where it does.
/// </summary>
/// <remarks>
/// <para>
/// The anchor passes read declared values, in which a <c>var()</c> stands as it is written, and
/// <c>inset: var(--gap)</c> without its four sides. Broiler.CSS used to add a guess at those, until
/// Broiler-Platform/Broiler.CSS#153. A box stretched down from its anchor then seemed to have its <c>bottom</c>
/// free, and came out too tall.
/// </para>
/// <para>Chromium, measured: every box is where these values put it, and as large. Of a box with an inset in
/// its area only the size is asserted: the bridge does not move it by the inset, written out or not.</para>
/// </remarks>
public class AnchoredBoxVariableTests
{
    // Next to the anchor, in an area of 220x170. The fallback is what the bridge places such a box itself for.
    private const string Area =
        "position-anchor: --a; position-area: bottom right; place-self: stretch; position-try-fallbacks: --f; ";

    [Theory]
    [InlineData("inset: var(--gap); top: anchor(--a bottom)", "top: 130px; right: 7px; bottom: 7px; left: 7px")]
    [InlineData("inset: 5px var(--gap); top: anchor(--a bottom); left: anchor(--a right)", "top: 130px; right: 7px; bottom: 5px; left: 180px")]
    [InlineData("inset: auto var(--gap); left: anchor(--a right)", "top: auto; right: 7px; bottom: auto; left: 180px")]
    [InlineData(Area + "margin: 10% var(--gap)", "top: 130px; left: 180px; width: 206px; height: 126px; margin-top: 22px; margin-left: 7px")]
    [InlineData(Area + "margin: 10%; border-left: 5px solid var(--color)", "top: 130px; left: 180px; width: 171px; height: 126px")]
    [InlineData(Area + "margin: 10%; border: solid teal; border-width: 0 0 0 var(--border)", "top: 130px; left: 180px; width: 171px; height: 126px")]
    [InlineData(Area + "padding: 10% var(--gap)", "top: 130px; left: 180px; width: 206px; padding-right: 7px; padding-left: 7px")]
    [InlineData(Area + "inset: 5px var(--gap)", "width: 206px; height: 160px")]
    [InlineData(Area + "width: var(--width)", "top: 130px; left: 180px; width: 60px; height: 170px")]
    public void ABoxTheBridgePlacesHasTheValuesOfItsVariables(string declarations, string expected)
    {
        AssertDrawn(expected, DrawnStyle(declarations));
    }

    [Fact]
    public void WhatIsWrittenWithoutAVariableIsLeftAsItIs() => AssertDrawn(
        "top: 130px; right: 7px; bottom: 7px; margin-left: calc(1px + 2px)",
        DrawnStyle("inset: 7px; top: anchor(--a bottom); right: var(--gap); margin-left: calc(1px + 2px)"));

    /// <summary>The style attribute counts: for a custom property that it sets, and where it overrides the sheet.</summary>
    [Theory]
    [InlineData("inset: var(--gap); top: anchor(--a bottom)", "--gap: 9px", "top: 130px; right: 9px; bottom: 9px; left: 9px")]
    [InlineData(Area + "padding: 10%; margin: var(--gap)", "margin: 0", "width: 176px; height: 126px; margin-top: 0px; margin-left: 0px")]
    public void TheStyleAttributeCounts(string declarations, string style, string expected)
    {
        AssertDrawn(expected, DrawnStyle(declarations, style: style));
    }

    /// <summary>
    /// With one side free on each axis, without content, or with a definite size for the overflow that decides
    /// about a fallback, the layout engine places the box, and the page keeps the author's declarations. In the
    /// last case the style attribute has the insets, and the anchor does not count.
    /// </summary>
    [Theory]
    [InlineData("inset: auto auto auto var(--gap); top: anchor(--a bottom)", "text", "")]
    [InlineData("inset: var(--gap); top: anchor(--a bottom)", "", "")]
    [InlineData("top: anchor(--a bottom); left: anchor(--a right); width: var(--wide); height: 20px; position-try-fallbacks: --f", "text", "")]
    [InlineData("top: anchor(--a bottom); width: var(--width)", "text", "inset: 3px")]
    public void ABoxTheLayoutEnginePlacesIsLeftToIt(string declarations, string content, string style) =>
        Assert.Equal(style, DrawnStyle(declarations, content, style));

    internal static void AssertDrawn(string expected, string drawn) =>
        Assert.Superset(expected.Split("; ").ToHashSet(), drawn.Split("; ").ToHashSet());

    /// <summary>The style that the box with these declarations has in the page that is drawn.</summary>
    internal static string DrawnStyle(string declarations, string content = "text", string style = "")
    {
        var boxes = new Dictionary<string, RectangleF>
        {
            ["cb"] = new(0, 0, 400, 300),
            ["anc"] = new(100, 100, 80, 30),
            ["q"] = new(0, 0, 60, 20),
        };
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredBoxLayoutView(boxes),
        }));
        using var session = engine.ExecuteInteractive(["var none;"], [],
            "<html><head><style>:root { --gap: 7px; --width: 60px; --wide: 300px; --border: 5px; --color: teal }" +
            "#cb { position: relative; width: 400px; height: 300px }" +
            "#anc { position: absolute; left: 100px; top: 100px; width: 80px; height: 30px; anchor-name: --a }" +
            "@position-try --f { inset: auto; top: 11px; left: 12px }" +
            "@position-try --g { inset: auto; bottom: calc(anchor(--a top) + 8px); left: anchor(--a left) }" +
            "@position-try --h { inset: auto; top: calc(anchor(--a bottom) + 8px); right: calc(anchor(--a left) - 290px) }" +
            "@position-try --i { inset: auto; top: anchor(--a bottom); left: calc(anchor(--a left) - 8px) }" +
            $"#q {{ position: absolute; {declarations} }}</style></head>" +
            $"<body><div id=\"cb\"><div id=\"anc\"></div><div id=\"q\" style=\"{style}\">{content}</div></div></body></html>",
            "https://example.test/anchored-box-variables");
        Assert.NotNull(session);

        var box = System.Text.RegularExpressions.Regex.Match(
            session.CurrentHtml(), "<div id=\"q\"(?: style=\"([^\"]*)\")?>");
        Assert.True(box.Success, session.CurrentHtml());
        return box.Groups[1].Value;
    }
}
