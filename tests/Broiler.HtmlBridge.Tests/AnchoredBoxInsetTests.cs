using static Broiler.HtmlBridge.Tests.AnchoredBoxVariableTests;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An <c>anchor()</c> or an <c>anchor-size()</c> counts in a <c>calc()</c> too. The layout engine takes only one that
/// stands alone, so it is the bridge that places such a box. It was left to the layout engine, and then nowhere near
/// its anchor. And it counts in a flow-relative inset, on the side that this is on.
/// </summary>
/// <remarks>Chromium, measured: every box is where these values put it, and as large.</remarks>
public class AnchoredBoxInsetTests
{
    [Theory]
    [InlineData("top: calc(anchor(--a bottom) + 8px); left: anchor(--a left)", "text", "top: calc(130px + 8px); left: 100px")]
    [InlineData("right: calc(anchor(--a left) + 8px); bottom: calc(5% + anchor(--a bottom))", "text", "right: calc(300px + 8px); bottom: calc(5% + 170px)")]
    [InlineData("top: max(20px, anchor(--a bottom))", "", "top: max(20px, 130px)")]
    [InlineData("width: calc(anchor-size(--a width) + 10px)", "", "width: calc(80px + 10px)")]
    [InlineData("width: calc(anchor-size(--a width) + 10px); left: anchor(--a right)", "", "width: calc(80px + 10px); left: 180px")]
    [InlineData("width: anchor-size(--a width); left: calc(anchor(--a right) + 8px)", "text", "width: 80px; left: calc(180px + 8px)")]
    [InlineData("width: anchor-size(--a width); left: calc(anchor(--a right) + 8px)", "", "left: calc(180px + 8px)")]
    public void ABoxIsPlacedByACalculationWithItsAnchor(string declarations, string content, string expected) =>
        AssertDrawn(expected, DrawnStyle(declarations, content));

    // Too wide for its place beside the anchor.
    private const string Wide =
        "top: calc(anchor(--a top) + 1px); left: calc(anchor(--a right) + 8px); width: 300px; height: 20px; position-try-fallbacks: ";

    [Theory]
    [InlineData(Wide + "--f", "top: 11px; left: 12px; width: 300px; height: 20px")]
    [InlineData(Wide + "--g", "top: 72px; left: 100px; width: 300px; height: 20px")]
    [InlineData(Wide + "--h", "top: 138px; left: 90px; width: 300px; height: 20px")]
    [InlineData(Wide + "--i", "top: 130px; left: 92px; width: 300px; height: 20px")]
    [InlineData("top: calc(anchor(--a bottom) + 8px); left: anchor(--a left); width: 20px; height: 200px; position-try-fallbacks: --f",
        "top: 11px; left: 12px; width: 20px; height: 200px")]
    public void ACalculationCountsForTheFallback(string declarations, string expected) =>
        AssertDrawn(expected, DrawnStyle(declarations));

    [Theory]
    [InlineData("top: anchor(--a bottom); left: anchor(--a left)")]
    [InlineData("top: anchor( --a bottom , 5px )")]
    public void ABoxWithAnAnchorAloneIsLeftToTheLayoutEngine(string declarations) => Assert.Empty(DrawnStyle(declarations));

    /// <summary>
    /// The page has the box as if the inset had the physical name: that alone, or nothing where the layout engine
    /// places the box.
    /// </summary>
    [Theory]
    [InlineData("", "inset-inline-end: anchor(--a left)", "right: anchor(--a left)")]
    [InlineData("", "inset-inline-start: calc(anchor(--a right) + 8px)", "left: calc(anchor(--a right) + 8px)")]
    [InlineData("", "inset-inline-end: calc(anchor(--a left) + 8px)", "right: calc(anchor(--a left) + 8px)")]
    [InlineData("", "inset-inline: auto calc(anchor(--a left) + 8px)", "left: auto; right: calc(anchor(--a left) + 8px)")]
    [InlineData("", "inset-block: 7px anchor(--a top)", "top: 7px; bottom: anchor(--a top)")]
    [InlineData("", "inset-inline: auto 7px; right: calc(anchor(--a left) + 8px)", "left: auto; right: calc(anchor(--a left) + 8px)")]
    [InlineData("", "inset-inline-start: anchor(--a right); width: 300px; height: 20px; position-try-fallbacks: --f", "left: anchor(--a right); width: 300px; height: 20px; position-try-fallbacks: --f")]
    [InlineData("direction: rtl; ", "inset-inline-end: calc(anchor(--a right) + 8px)", "left: calc(anchor(--a right) + 8px)")]
    [InlineData("writing-mode: vertical-rl; ", "inset-block-start: calc(anchor(--a left) + 8px)", "right: calc(anchor(--a left) + 8px)")]
    public void AFlowRelativeInsetIsTheOneOfItsSide(string flow, string flowRelative, string physical) =>
        Assert.Equal(DrawnStyle(flow + physical).Split("; ").Order(), DrawnStyle(flow + flowRelative).Split("; ").Order());
}
