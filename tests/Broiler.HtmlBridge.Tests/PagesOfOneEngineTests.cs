using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A host may keep more than one page of a script engine, as one does that leaves a page on the screen while it loads the next. They
/// share the engine's microtask queue, and nothing else.
/// </summary>
public class PagesOfOneEngineTests
{
    private static InteractiveSession Page(ScriptEngine engine, string name) => engine.ExecuteInteractive(
        [$"setTimeout(async function () {{ await null; document.body.id = '{name}'; }}, 0);"], [], "<body></body>", $"https://{name}.test/")!;

    private static void Say(InteractiveSession page, string text) =>
        Assert.True(page.RunJavaScriptUrl($"javascript:void Promise.resolve().then(function () {{ document.body.title = '{text}'; }})"));

    /// <summary>The promise jobs of each run at its own checkpoints, whichever was opened last, and after the other has gone.</summary>
    [Fact]
    public void EachRunsItsPromiseJobs()
    {
        var engine = new ScriptEngine();
        using var first = Page(engine, "first");
        var second = Page(engine, "second");

        Assert.Contains("id=\"first\"", first.SettleLoadWindow());
        Assert.Contains("id=\"second\"", second.SettleLoadWindow());

        second.Dispose();
        Say(first, "still here");
        Assert.Contains("still here", first.SettleLoadWindow());
    }

    /// <summary>A host that drains the engine's queue itself serves all of them (<see cref="IScriptEventLoop.MicroTasks"/>).</summary>
    [Fact]
    public void TheEnginesQueueServesThemAll()
    {
        var engine = new ScriptEngine();
        using var first = Page(engine, "first");
        using var second = Page(engine, "second");
        first.SettleLoadWindow();
        second.SettleLoadWindow();

        var said = new List<string>();
        foreach (var page in new[] { first, second })
            engine.MicroTasks.Enqueue(() => said.Add(page.CurrentHtml().Contains("id=\"first\"", StringComparison.Ordinal) ? "first" : "second"));
        engine.MicroTasks.Drain();

        Assert.Equal(["first", "second"], said);
        Assert.Equal(0, engine.MicroTasks.Count);
    }
}
