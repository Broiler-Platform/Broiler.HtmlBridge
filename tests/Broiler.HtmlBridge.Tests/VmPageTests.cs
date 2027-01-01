#if BROILER_VM_JS

namespace Broiler.HtmlBridge.Tests;

/// <summary>What <see cref="VmScriptEngine"/> has to do for a page that the engine on Broiler.JS has not.</summary>
public class VmPageTests
{
    private const string Url = "https://example.test/";

    [Fact]
    public void APageRunsOnTheVm()
    {
        using var session = new VmScriptEngine().ExecuteInteractive(["document.body.id = 'ran';"], [], "<body></body>", Url);

        Assert.Equal("broiler-vm", TestEngine.Provider.Name);
        Assert.Contains("id=\"ran\"", session!.CurrentHtml());
    }

    /// <summary>
    /// The realm leaves its promise jobs to the host. They run once the script has returned, before anything else does, and
    /// what they queue with them: HTML's microtask checkpoint.
    /// </summary>
    [Fact]
    public void PromiseJobsRunBeforeTheNextScript()
    {
        var html = new VmScriptEngine().Execute(
            [
                "var said = []; Promise.resolve().then(() => { said.push('job'); Promise.resolve().then(() => said.push('its job')); }); said.push('script');",
                "said.push('next'); document.body.textContent = said.join(', ');",
            ],
            "<body></body>", Url);

        Assert.Contains("script, job, its job, next", html);
    }

    /// <summary>And between two listeners of one event, when a script did not dispatch it.</summary>
    [Fact]
    public void PromiseJobsRunBetweenTheListenersOfAnEvent()
    {
        var html = new VmScriptEngine().Execute(
            [
                """
                var said = [];
                addEventListener('load', () => { Promise.resolve().then(() => said.push('job')); said.push('first'); });
                addEventListener('load', () => { said.push('second'); document.body.textContent = said.join(', '); });
                """,
            ],
            "<body></body>", Url);

        Assert.Contains("first, job, second", html);
    }

    /// <summary>A listener that a script's own <c>dispatchEvent</c> calls is no end of a script: its jobs wait for that one.</summary>
    [Fact]
    public void PromiseJobsWaitForTheScriptThatDispatchesAnEvent()
    {
        var html = new VmScriptEngine().Execute(
            [
                """
                var said = [];
                document.addEventListener('x', () => { Promise.resolve().then(() => said.push('job')); said.push('first'); });
                document.addEventListener('x', () => said.push('second'));
                document.dispatchEvent(new Event('x'));
                said.push('after');
                Promise.resolve().then(() => { document.body.textContent = said.join(', '); });
                """,
            ],
            "<body></body>", Url);

        Assert.Contains("first, second, after, job", html);
    }

    /// <summary>
    /// A page whose jobs queue jobs for ever does not hold its host up for ever: a checkpoint runs a million of them.
    /// </summary>
    [Fact]
    public void JobsThatNeverEndDoNotHoldTheHostUp()
    {
        using var session = new VmScriptEngine().ExecuteInteractive(
            ["document.body.id = 'ran'; (function again() { Promise.resolve().then(again); })();"], [], "<body></body>", Url);

        Assert.Contains("id=\"ran\"", session!.CurrentHtml());
    }

    /// <summary>
    /// A task that does not come to an end is stopped, and the page's scripts with it. Its host goes on: the document is there
    /// with what the task had done to it, and nothing that the host asks for throws.
    /// </summary>
    [Fact]
    public void AScriptThatDoesNotEndStopsThePagesScripts()
    {
        using var session = new VmScriptEngine().ExecuteInteractive(
            [
                """
                document.body.onclick = function () { this.id = 'clicked'; for (;;); };
                setTimeout(function () { document.body.click(); }, 0);
                setInterval(function () { document.body.className = 'later'; }, 10);
                """,
            ],
            [], "<body></body>", Url)!;
        Assert.False(session.ScriptsStopped);
        Assert.True(session.HasPendingWork);

        var html = session.SettleLoadWindow();

        Assert.True(session.ScriptsStopped);
        Assert.Contains("id=\"clicked\"", html);
        Assert.DoesNotContain("later", html);
        Assert.False(session.HasPendingWork);
        Assert.False(session.HasWorkDueInLoadWindow);
        Assert.Null(session.Step());
        Assert.False(session.RunJavaScriptUrl("javascript:void(document.body.id = 'url')"));
        Assert.Equal(default, session.DispatchPointer(new PointerInput(PointerInputKind.Down, 1, 1) { Buttons = 1, ClickCount = 1 }));
        Assert.Equal(default, session.DispatchKey(new KeyboardInput(KeyboardInputKind.Down, "a", "KeyA") { KeyCode = 65 }));
        Assert.Equal(10, session.DispatchWheel(new WheelInput(1, 1, 0, 10)).PageDeltaY);
        session.SetViewport(300, 200);
        session.ScrollViewportTo(0, 10);
        Assert.Equal(html, session.Complete());
        Assert.NotNull(session.CurrentDocument().DocumentElement);
    }

    /// <summary>So does one that hears the end of an animation: no other event comes after it, and no frame.</summary>
    [Fact]
    public void AnAnimationEventThatDoesNotEndStopsThePagesScripts()
    {
        using var session = new VmScriptEngine().ExecuteInteractive(
            [
                """
                document.getElementById('a').onanimationend = function () { this.className = 'ended'; for (;;); };
                document.getElementById('b').onanimationend = function () { this.className = 'later'; };
                document.getElementById('a').getAnimations()[0].onfinish = function () { document.body.className = 'later'; };
                """,
            ],
            [], "<style>@keyframes k { from { opacity: 0 } } p { animation: k .1s }</style><body><p id=\"a\"></p><p id=\"b\"></p></body>", Url)!;
        Assert.True(session.HasPendingWork);

        var html = session.SettleLoadWindow();

        Assert.True(session.ScriptsStopped);
        Assert.Contains("class=\"ended\"", html);
        Assert.DoesNotContain("later", html);
        Assert.False(session.HasPendingWork);
        Assert.False(session.HasWorkDueInLoadWindow);
        Assert.Null(session.Step());
    }

    /// <summary>
    /// So does a module, and the document keeps the style sheets it had adopted, though the list of them is the script's.
    /// </summary>
    [Fact]
    public void AModuleThatDoesNotEndStopsThePagesScripts()
    {
        const string html = """
            <!DOCTYPE html><html><head></head><body><p>text</p><script type="module">document.body.id = 'ran'; for (;;);</script></body></html>
            """;
        using var session = new VmScriptEngine().ExecuteInteractive(
            ["var sheet = new CSSStyleSheet(); sheet.replaceSync('p { color: rgb(1, 2, 3) }'); document.adoptedStyleSheets = [sheet];"],
            [], html, Url, ScriptExtractionService.ExtractAll(html, Url).ModuleRoots)!;

        Assert.True(session.ScriptsStopped);
        Assert.Contains("id=\"ran\"", session.CurrentHtml());
        Assert.Contains("rgb(1, 2, 3)", session.CurrentHtml());
        Assert.NotNull(session.CurrentDocument().DocumentElement);
    }

    /// <summary>A worker's that does not end is the worker's own: the page is told with an <c>error</c> event, and goes on.</summary>
    [Fact]
    public void AWorkerThatDoesNotEndIsStoppedAlone()
    {
        using var session = new VmScriptEngine().ExecuteInteractive(
            [
                """
                var worker = new Worker('data:text/javascript,' + encodeURIComponent('onmessage = function () { for (;;); };'));
                var errors = 0;
                worker.onerror = function () { document.body.id = 'told' + ++errors; };
                worker.postMessage(1);
                """,
            ],
            [], "<body></body>", Url)!;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!session.CurrentHtml().Contains("told", StringComparison.Ordinal) && clock.Elapsed < TimeSpan.FromMinutes(2))
        {
            session.Step();
            Thread.Sleep(20);
        }

        // And told once, though its handler and the checkpoint after it have both found the realm ended.
        Thread.Sleep(200);
        session.SettleLoadWindow();
        Assert.Contains("id=\"told1\"", session.CurrentHtml());
        Assert.False(session.ScriptsStopped);
    }
}

#endif
