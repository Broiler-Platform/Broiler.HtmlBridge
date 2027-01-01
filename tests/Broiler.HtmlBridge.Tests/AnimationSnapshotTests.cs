namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Before a page is drawn, the bridge works out its animations whose time it knows (<see cref="DomBridge.ResolveAnimationSnapshots"/>).
/// </summary>
/// <remarks>
/// A renderer draws the animation of a style sheet by itself, by the time since the page was shown. So one that a script has at another
/// time was drawn a second time, over what the bridge had worked out. The bridge turns it off now. All others it leaves to the renderer,
/// also those of a page that only waits for them to be ready: what it takes for their time is a guess.
/// </remarks>
public class AnimationSnapshotTests
{
    [Theory]
    [InlineData("linear", "document.getAnimations()[0].currentTime = 5000", "width: 50px; animation-name: none")]
    [InlineData("linear -5s", "document.getAnimations()[0].currentTime", "width: 50px; animation-name: none")]
    [InlineData("steps(1, jump-start) 0.2s", "document.getAnimations()[0].currentTime > 200", "width: 100px; animation-name: none")]
    [InlineData("linear -5s", "document.getAnimations()[0].ready.then(function () { })", "width: 50px")]
    [InlineData("linear -5s", "", "width: 50px")]
    [InlineData("linear", "", "")]
    public void AnAnimationIsTurnedOffIfAScriptHasLookedAtItsTime(string timing, string script, string expected)
    {
        var factory = new CapturingBridgeFactory();
        using var session = new ScriptEngine(factory).ExecuteInteractive(
            [script], [],
            "<!DOCTYPE html><html><head><style>@keyframes grow { from { width: 0px } to { width: 100px } }" +
            $" #e {{ animation: grow 10s {timing} }}</style></head><body><p id=\"e\">x</p></body></html>",
            "https://example.com/")!;
        session.SettleLoadWindow();

        factory.Bridge!.ResolveAnimationSnapshots();

        var element = System.Text.RegularExpressions.Regex.Match(session.CurrentHtml(), "<p id=\"e\"(?: style=\"([^\"]*)\")?>x</p>");
        Assert.True(element.Success);
        Assert.Equal(expected, element.Groups[1].Value);
    }

    private sealed class CapturingBridgeFactory : Dom.IDomBridgeRuntimeFactory
    {
        internal DomBridge? Bridge { get; private set; }

        public Dom.IDomBridgeRuntime Create() => Bridge = new DomBridge();
    }
}
