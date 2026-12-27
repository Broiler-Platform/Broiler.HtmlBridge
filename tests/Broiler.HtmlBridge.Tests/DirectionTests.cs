using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What goes by the direction of an element beside what scrolls (<see cref="ScrollRuleTests"/>): the side of a list item
/// its marker is on, and the end a progress bar is filled from. Both went by a <c>direction</c> of the element's own,
/// and not by its <c>dir</c> attribute or by the direction of what it is in. Measured in Chromium.
/// </summary>
public class DirectionTests
{
    /// <summary>The marker of a list item, which is hit as the item itself, is to the left of it, or to the right when it runs from right to left.</summary>
    [Theory]
    [InlineData("", "", "28")]
    [InlineData("dir=\"rtl\"", "", "252")]
    [InlineData("style=\"direction: rtl\"", "", "252")]
    [InlineData("", "dir=\"rtl\"", "252")]
    [InlineData("dir=\"rtl\"", "dir=\"ltr\"", "28")]
    public void TheSideOfAMarker(string list, string item, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run($"<ul id=\"u\" {list}><li id=\"i\" {item}>x</li></ul>", "root 0,0,1024,20 body 0,0,1024,20 u 0,0,280,20 i 40,0,200,20",
            "return [28, 252].filter(x => document.elementFromPoint(x, 10).id == 'i').join(' ');", "ul { margin: 0; padding: 0 40px; width: 200px } li { height: 20px }"));

    /// <summary>A progress bar and a meter are drawn from the left, or from the right when they run from right to left.</summary>
    [Theory]
    [InlineData("", "", "left: 0")]
    [InlineData("dir=\"rtl\"", "", "right: 0")]
    [InlineData("style=\"direction: rtl\"", "", "right: 0")]
    [InlineData("", "dir=\"rtl\"", "right: 0")]
    [InlineData("dir=\"rtl\"", "dir=\"ltr\"", "left: 0")]
    public void TheEndAProgressBarIsFilledFrom(string around, string own, string expected)
    {
        foreach (var tag in new[] { "progress", "meter" })
        {
            var html = new ScriptEngine(new DomBridgeFactory()).Execute(["1;"],
                $"<!DOCTYPE html><html><body><div {around}><{tag} {own} value=\"0.25\" style=\"width: 200px\"></{tag}></div></body></html>", "https://example.test/direction");
            var fill = html!.IndexOf("<div style=\"position: absolute", StringComparison.Ordinal);

            Assert.True(fill >= 0, $"no bar in {html}");
            Assert.Contains(expected, html[fill..html.IndexOf('>', fill)]);
        }
    }
}
