using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page's own module that waits for the event loop, in a top-level <c>await</c> or a promise reaction. The page goes on
/// without it, and it goes on when what it waits for comes, as one of the page's microtasks (HTML, "run a module script").
/// The orders are Chromium's, measured.
/// </summary>
public class ModuleTopLevelAwaitTests
{
    private const string Url = "https://example.test/page";
    private const string Wait = "new Promise(function (r) { setTimeout(r, 10); })";

    private static string Page(string markup) =>
        "<!DOCTYPE html><html><body><div id=\"out\"></div><script>var said = [];" +
        "function say(text) { said.push(text); document.getElementById('out').textContent = said.join(', '); }</script>" + markup + "</body></html>";

    private static InteractiveSession Open(string html)
    {
        var page = ScriptExtractionService.ExtractAll(html, Url);
        return new ScriptEngine().ExecuteInteractive(page.Scripts, page.DeferredScripts, html, Url, page.ModuleRoots)!;
    }

    [Theory]
    [InlineData("1, 2", "1, 2, 1b",
        $"<script type=\"module\">say('1'); await {Wait}; say('1b');</script><script type=\"module\">say('2');</script>")]
    [InlineData("1, 2, load", "1, 2, load, 1b",
        $"<script type=\"module\">addEventListener('load', function () {{ say('load'); }}); say('1'); await {Wait}; say('1b');</script><script type=\"module\">say('2');</script>")]
    [InlineData("1, 2", "1, 2, 1b, 1c",
        $"<script type=\"module\">say('1'); await {Wait}; say('1b'); await {Wait}; say('1c');</script><script type=\"module\">say('2');</script>")]
    [InlineData("1, 2", "1, 2, dep, 1b",
        $"<script type=\"module\">say('1'); await {Wait}; await import(\"data:text/javascript,say('dep');\"); say('1b');</script><script type=\"module\">say('2');</script>")]
    [InlineData("dep, 2", "dep, 2, dep b, 1",
        "<script type=\"module\">import \"data:text/javascript,say('dep'); await new Promise(r => setTimeout(r, 10)); say('dep b');\"; say('1');</script><script type=\"module\">say('2');</script>")]
    public void AModuleThatWaitsForATimerDoesNotHoldUpThePage(string loaded, string settled, string markup)
    {
        var html = Page(markup);

        using (var session = Open(html))
        {
            Assert.Equal(loaded, PageProbe.OutOf(session.CurrentHtml()));
            Assert.Equal(settled, PageProbe.OutOf(session.SettleLoadWindow()));
        }

        // And where the host leaves the page's timers to the engine.
        var page = ScriptExtractionService.ExtractAll(html, Url);
        Assert.Equal(settled, PageProbe.OutOf(new ScriptEngine().Execute(page.Scripts, page.DeferredScripts, html, Url, page.ModuleRoots)!));
    }

    /// <summary>What waits for no timer and no event is over before the next module runs.</summary>
    [Theory]
    [InlineData("1, 1b, 2", "<script type=\"module\">say('1'); await null; say('1b');</script><script type=\"module\">say('2');</script>")]
    [InlineData("1, job of 1, 2",
        "<script type=\"module\">say('1'); Promise.resolve().then(function () { say('job of 1'); }); throw 1;</script><script type=\"module\">say('2');</script>")]
    [InlineData("a, 1, 2",
        "<script type=\"module\">import \"data:text/javascript,say('a');\"; say('1');</script><script type=\"module\" src=\"data:text/javascript,say('a');\"></script><script type=\"module\">say('2');</script>")]
    public void AModuleThatWaitsForNothingElseIsOverBeforeTheNext(string expected, string markup)
    {
        using var session = Open(Page(markup));

        Assert.Equal(expected, PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>The engine takes an address like this one for that of a CommonJS module, which a browser does not know.</summary>
    [Fact]
    public void ARootIsAModuleWhateverItsAddressEndsWith()
    {
        using var session = Open(Page("<script type=\"module\" src=\"data:text/javascript,say(typeof import.meta); export {}; //.cjs\"></script>"));

        Assert.Equal("object", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>A reaction to what a timer does runs in that timer's task, in a page with modules as in any other.</summary>
    [Theory]
    [InlineData("1, 2, 1b", $"<script type=\"module\">say('1'); {Wait}.then(function () {{ say('1b'); }});</script><script type=\"module\">say('2');</script>")]
    [InlineData("t1, job of t1, t2",
        "<script type=\"module\">setTimeout(function () { say('t1'); Promise.resolve().then(function () { say('job of t1'); }); }, 10); setTimeout(function () { say('t2'); }, 10);</script>")]
    public void AReactionToATimerRunsInItsTask(string expected, string markup)
    {
        using var session = Open(Page(markup));

        Assert.Equal(expected, PageProbe.OutOf(session.SettleLoadWindow()));
    }

    [Fact]
    public void WhatAModuleThrowsAfterItsAwaitIsLoggedAndThePageGoesOn()
    {
        var html = Page(
            $"<script type=\"module\">say('1'); setTimeout(function () {{ say('timer'); }}, 30); await {Wait}; say('1b'); throw new Error('late failure of a module');</script>" +
            "<script type=\"module\">say('2');</script>");
        var failures = new List<RenderLogEntry>();
        void Capture(RenderLogEntry entry)
        {
            if (entry.Level == LogLevel.Error && entry.Message.Contains("late failure of a module", StringComparison.Ordinal))
                lock (failures)
                    failures.Add(entry);
        }

        RenderLogger.EntryLogged += Capture;
        try
        {
            using var session = Open(html);
            Assert.Empty(failures);

            Assert.Equal("1, 2, 1b, timer", PageProbe.OutOf(session.SettleLoadWindow()));
            Assert.Contains("inline:", Assert.Single(failures).Message, StringComparison.Ordinal);
        }
        finally
        {
            RenderLogger.EntryLogged -= Capture;
        }
    }

    /// <summary>
    /// The thread that steps the page runs all of a module, and has run what a timer lets go on when the step returns. Broiler.VM
    /// runs every script on a thread of its own, for its stack, while that one waits; neither engine runs any on the thread pool.
    /// </summary>
    [Fact]
    public void AModuleGoesOnOnTheThreadThatRunsThePage()
    {
        const string mark = "a module that waits is at ";
        var html = Page(
            $"<script type=\"module\">console.log('{mark}0'); for (var i = 1; i < 4; i++) {{ await {Wait}; console.log('{mark}' + i); say(i); }}</script>");
        var said = new List<(string Message, int Thread, bool IsPooled)>();
        void Capture(RenderLogEntry entry)
        {
            if (entry.Message.Contains(mark, StringComparison.Ordinal))
                lock (said)
                    said.Add((entry.Message, Environment.CurrentManagedThreadId, Thread.CurrentThread.IsThreadPoolThread));
        }

        var steps = new List<string>();
        var page = 0;
        Exception? error = null;
        RenderLogger.EntryLogged += Capture;
        try
        {
            // Not the test's own, which is one of the thread pool's. It has no context to post to, as a host's may not.
            var thread = new Thread(() =>
            {
                page = Environment.CurrentManagedThreadId;
                try
                {
                    using var session = Open(html);
                    while (session.Step() is { } document)
                        steps.Add(PageProbe.OutOf(document));
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            thread.Start();
            thread.Join();
        }
        finally
        {
            RenderLogger.EntryLogged -= Capture;
        }

        Assert.Null(error);
        Assert.Equal(["1", "1, 2", "1, 2, 3"], steps);
        Assert.Equal([mark + "0", mark + "1", mark + "2", mark + "3"], said.Select(line => line.Message));
        Assert.DoesNotContain(said, line => line.IsPooled);
#if !BROILER_VM_JS
        Assert.All(said, line => Assert.Equal(page, line.Thread));
#endif
    }
}
