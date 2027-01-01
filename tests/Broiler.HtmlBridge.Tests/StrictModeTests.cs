namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>StrictModeEnabled</c> makes the scripts an engine is given strict and leaves <c>eval</c>'d source
/// alone — whichever engine it is.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is pinned because it looks like a bug and is not one.</b> An indirect
/// <c>eval</c> evaluates a new script whose strictness comes from its own source (ECMA-262, PerformEval), so a host
/// that forced it strict would make the same page behave differently here than anywhere else. The suite runs on each engine
/// in a configuration of its own, so a change that "fixes" one of them fails there.
/// </para>
/// <para>
/// The probe is an assignment to an undeclared name: sloppy mode creates a global, strict mode
/// throws — so <c>Execute</c> returning <see langword="true"/> means sloppy.
/// </para>
/// </remarks>
public class StrictModeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StrictModeReachesScriptsAndNotEval(bool strict)
    {
        var engine = new ScriptEngine { StrictModeEnabled = strict };

        Assert.True(engine.Execute(["(0, eval)('probe" + strict + " = 1;');"]));
        Assert.Equal(!strict, engine.Execute(["direct" + strict + " = 1;"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ItDoesInAPageToo(bool strict)
    {
        var html = new ScriptEngine { StrictModeEnabled = strict }.Execute(
            ["(0, eval)('probe = 1;'); document.body.id = 'eval';", "direct = 1; document.body.className = 'script';"],
            "<body></body>", "https://example.test/");

        Assert.Contains("id=\"eval\"", html);
        Assert.Equal(!strict, html!.Contains("class=\"script\"", StringComparison.Ordinal));
    }
}
