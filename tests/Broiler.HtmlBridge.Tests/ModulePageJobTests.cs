using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Where the promise reactions of a page with module scripts run: on the thread that drives the page, at its next
/// microtask checkpoint, as on a page without them.
/// </summary>
/// <remarks>
/// A page with module roots runs on a module context, and that one handed every reaction queued while no script ran, such
/// as a timer's, to the thread pool. A window settles the page and takes the document at once, so the reactions came after
/// it, out of order, and were never seen. Those on a promise the module itself had made never ran at all: the module ran on
/// a job pump of its own, which its promises kept and which had ended. Every expectation is Chromium's, measured with the
/// same scripts.
/// </remarks>
public class ModulePageJobTests
{
    private const string PageUrl = "https://example.test/page";

    private const string Importing =
        "import { twice } from 'data:text/javascript,export const twice = n => 2 * n;'; log('module ' + twice(21));";

    private const string Jobs = """
        setTimeout(() => Promise.resolve().then(() => log('reaction')), 50);
        setTimeout(() => log('timer'), 60);
        (async () => { await new Promise(r => setTimeout(r, 70)); log('awaited'); })();
        """;

    /// <summary>The ways a host runs the page's timers: a window settles the load, then steps.</summary>
    public enum Drive { Settle, Step, Complete }

    private static InteractiveSession Load(string script, params string[] modules)
    {
        var html = "<!DOCTYPE html><html><body><div id=\"out\"></div>" +
                   string.Concat(modules.Select(m => $"<script type=\"module\">{m}</script>")) + "</body></html>";
        var extraction = ScriptExtractionService.ExtractAll(html, PageUrl);
        Assert.Equal(modules.Length, extraction.ModuleRoots.Count);

        const string helpers =
            "function log(t) { var out = document.getElementById('out'); out.append((out.textContent ? ' ' : '') + t); }" +
            "addEventListener('load', () => log('load'));";
        var session = new ScriptEngine().ExecuteInteractive([helpers, script], [], html, PageUrl, extraction.ModuleRoots);
        Assert.NotNull(session);
        return session!;
    }

    private static string Run(InteractiveSession session, Drive drive = Drive.Settle)
    {
        var html = session.CurrentHtml();
        switch (drive)
        {
            case Drive.Settle:
                html = session.SettleLoadWindow();
                break;
            case Drive.Complete:
                html = session.Complete();
                break;
            default:
                while (session.Step() is { } stepped)
                    html = stepped;
                break;
        }

        return PageProbe.OutOf(html);
    }

    [Theory]
    [InlineData(Drive.Settle)]
    [InlineData(Drive.Step)]
    [InlineData(Drive.Complete)]
    public void ATimersReactionsRunBeforeTheNextTimerOnAPageWithAnImportingModule(Drive drive)
    {
        using var session = Load(Jobs, Importing);

        Assert.Equal("module 42 load reaction timer awaited", Run(session, drive));
    }

    /// <summary>The import is not what it takes: any module script puts the page on the module context.</summary>
    [Fact]
    public void ATimersReactionsRunOnAPageWhoseModuleImportsNothing()
    {
        using var session = Load(Jobs, "log('module 42');");

        Assert.Equal("module 42 load reaction timer awaited", Run(session));
    }

    /// <summary>A timer that is due only once the load has settled, which a window's step runs.</summary>
    [Fact]
    public void ATimersReactionsRunAfterTheLoadHasSettled()
    {
        using var session = Load(
            "setTimeout(() => Promise.resolve().then(() => log('reaction')).then(() => log('next')), 60000);", Importing);

        Assert.Equal("module 42 load", Run(session));
        Assert.Equal("module 42 load reaction next", Run(session, Drive.Step));
    }

    /// <summary>The module's own jobs: on a promise of a later timer's, and on ones it made itself.</summary>
    [Theory]
    [InlineData(Drive.Settle)]
    [InlineData(Drive.Step)]
    public void TheModulesOwnPromisesAreAnsweredOnceItHasRun(Drive drive)
    {
        using var session = Load(string.Empty, Importing + Jobs +
            "let settle; new Promise(r => { settle = r; }).then(() => log('settled')); setTimeout(() => settle(), 80);");

        Assert.Equal("module 42 load reaction timer awaited settled", Run(session, drive));
    }

    /// <summary>
    /// A top-level <c>await</c> of a timer holds up neither the next module nor the load. It held up the load for good:
    /// the thread that waited for the module is the one that runs the timers.
    /// </summary>
    [Fact]
    public async Task ATopLevelAwaitOfATimerDoesNotHoldUpTheLoad()
    {
        var run = Task.Run(() =>
        {
            using var session = Load(string.Empty,
                "log('before'); await new Promise(r => setTimeout(r, 10)); log('after');", "log('next');");
            return Run(session);
        });

        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30))));
        Assert.Equal("before next load after", await run);
    }

    /// <summary>What a module has queued runs before the next one, also when it throws.</summary>
    [Theory]
    [InlineData("Promise.resolve().then(() => log('job'));")]
    [InlineData("Promise.resolve().then(() => log('job')); throw new Error('no');")]
    [InlineData("await null; log('job'); await null; throw new Error('no');")]
    public void AModulesJobsRunBeforeTheNextModule(string first)
    {
        using var session = Load(string.Empty, first, "log('next');");

        Assert.Equal("job next load", Run(session));
    }

    /// <summary>A module script that a module before it has imported is that module, and runs once.</summary>
    [Fact]
    public void AModuleScriptThatIsImportedBeforeRunsOnce()
    {
        const string shared = "data:text/javascript,log('once');";
        var html = "<!DOCTYPE html><html><body><div id=\"out\"></div>" +
                   $"<script type=\"module\">import \"{shared}\"; log('importer');</script>" +
                   $"<script type=\"module\" src=\"{shared}\"></script></body></html>";
        var extraction = ScriptExtractionService.ExtractAll(html, PageUrl);
        Assert.Equal(2, extraction.ModuleRoots.Count);

        var rendered = new ScriptEngine().Execute(
            ["function log(t) { document.getElementById('out').append('[' + t + ']'); }"], [], html, PageUrl, extraction.ModuleRoots);

        Assert.Equal("[once][importer]", PageProbe.OutOf(rendered!));
    }
}
