using System;
using System.Collections.Generic;
using System.Threading;
using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom.Runtime;
using Xunit;
using TextRegex = System.Text.RegularExpressions.Regex;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Verifies event loop semantics and load settling in <see cref="BrowserEventLoop"/>,
/// <see cref="ScriptEngine"/> and <see cref="InteractiveSession"/>.
/// </summary>
public class BrowserEventLoopTests
{
    private const string PageUrl = "https://example.test/event-loop";
    private const string BaseHtml = "<!DOCTYPE html><html><head></head><body><div id=\"out\"></div></body></html>";

    private static string ExtractOut(string html)
    {
        var match = TextRegex.Match(html, @"<div id=""out"">(.*?)</div>");
        Assert.True(match.Success, $"no #out div in output: {html}");
        return match.Groups[1].Value;
    }

    // =========================================================================
    //  1. Animation-Frame Cancellation
    // =========================================================================

    [Fact]
    public void Timer_CanCancel_PendingAnimationFrameCallback()
    {
        // A zero-delay timer cancels a rAF callback before it is invoked.
        // The rAF callback must not execute.
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                window.id = requestAnimationFrame(function() {
                    document.getElementById('out').textContent = 'ran-raf';
                });
                setTimeout(function() {
                    cancelAnimationFrame(window.id);
                    document.getElementById('out').textContent = 'timer-cancelled';
                }, 0);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var html = session!.Step();
        Assert.NotNull(html);
        Assert.Equal("timer-cancelled", ExtractOut(html!));
    }

    [Fact]
    public void AllCallbacksOfAnAnimationFrameGetItsTimeOnThePagesClock()
    {
        // All callbacks of a frame get the same time, however long one of them takes, and the next frame a later one. It is
        // one of performance.now(), so that a page can work out how far its animation has got.
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                var times = [], began = performance.now();
                function record(time) { times.push(time); var now = performance.now(); while (performance.now() - now < 5); return time <= now; }
                requestAnimationFrame(function(first) {
                    var fits = record(first);
                    requestAnimationFrame(function(third) {
                        fits = fits && record(third);
                        document.getElementById('out').textContent =
                            [fits, began <= times[0], times[0] === times[1], times[2] - times[0] >= 10, times.length].join();
                    });
                });
                requestAnimationFrame(record);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        session!.Step();
        Assert.Equal("true,true,true,true,3", ExtractOut(session.Step()!));
    }

    [Fact]
    public void AnimationFrameCallback_CanCancel_LaterAnimationFrameCallbackInSameBatch()
    {
        // rAF callback 1 cancels rAF callback 2 in the same batch.
        // Callback 2 must not run.
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                var id2 = 0;
                requestAnimationFrame(function() {
                    cancelAnimationFrame(id2);
                    document.getElementById('out').textContent += 'A';
                });
                id2 = requestAnimationFrame(function() {
                    document.getElementById('out').textContent += 'B';
                });
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var html = session!.Step();
        Assert.NotNull(html);
        Assert.Equal("A", ExtractOut(html!));
    }

    [Fact]
    public void AnimationFrameCallback_RegisteredDuringBatch_IsDeferredToNextStep()
    {
        // A rAF callback registered during the batch must not run in the same step.
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                requestAnimationFrame(function() {
                    document.getElementById('out').textContent += '1';
                    requestAnimationFrame(function() {
                        document.getElementById('out').textContent += '2';
                    });
                });
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var step1 = session!.Step();
        Assert.NotNull(step1);
        Assert.Equal("1", ExtractOut(step1!));

        var step2 = session.Step();
        Assert.NotNull(step2);
        Assert.Equal("12", ExtractOut(step2!));
    }

    // =========================================================================
    //  2. Timer Cancellation Bookkeeping
    // =========================================================================

    [Fact]
    public void CancellingNonExistentTimer_DoesNotRetainClearedIds()
    {
        var loop = new BrowserEventLoop(() => null);
        for (var i = 1; i <= 10000; i++)
        {
            loop.ClearTimeout(i);
        }

        Assert.Equal(0, loop.ClearedTimerCount);
    }

    [Fact]
    public void Timer_CanCancel_AnotherTimerInSameBatch()
    {
        // Timer 1 cancels Timer 2 scheduled at the same deadline.
        // Timer 2 must not run.
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                var t2 = 0;
                setTimeout(function() {
                    clearTimeout(t2);
                    document.getElementById('out').textContent += 'T1';
                }, 0);
                t2 = setTimeout(function() {
                    document.getElementById('out').textContent += 'T2';
                }, 0);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var html = session!.Step();
        Assert.NotNull(html);
        Assert.Equal("T1", ExtractOut(html!));
    }

    [Fact]
    public void Interval_CanCancelItself_PreventsRescheduling()
    {
        // Repeating interval cancels itself in its first callback.
        // It must fire once and not reschedule.
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                var ticks = 0;
                var intervalId = setInterval(function() {
                    ticks++;
                    clearInterval(intervalId);
                    document.getElementById('out').textContent = String(ticks);
                }, 0);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var step1 = session!.Step();
        Assert.NotNull(step1);
        Assert.Equal("1", ExtractOut(step1!));

        // After step 1, interval should not be rescheduled
        var step2 = session.Step();
        Assert.Null(step2);
        Assert.False(session.HasPendingWork);
    }

    // =========================================================================
    //  3. Load Settling Loop
    // =========================================================================

    [Fact]
    public void LoadSettling_FiniteTimerSequence_SettlesCleanly()
    {
        var engine = new ScriptEngine();
        var html = engine.Execute(
            [
                """
                var count = 0;
                function chain() {
                    count++;
                    if (count < 3) {
                        setTimeout(chain, 0);
                    } else {
                        document.getElementById('out').textContent = 'settled-' + count;
                    }
                }
                setTimeout(chain, 0);
                """
            ],
            BaseHtml,
            PageUrl);

        Assert.NotNull(html);
        Assert.Equal("settled-3", ExtractOut(html!));
        Assert.False(engine.AsyncDrainLimitExhausted);
    }

    [Fact]
    public void LoadSettling_InfiniteSelfReschedulingTimer_ExhaustsBudgetAndTerminates()
    {
        var engine = new ScriptEngine();
        var html = engine.Execute(
            [
                """
                var count = 0;
                function loop() {
                    count++;
                    document.getElementById('out').textContent = 'loop-' + count;
                    setTimeout(loop, 0);
                }
                setTimeout(loop, 0);
                """
            ],
            BaseHtml,
            PageUrl);

        Assert.NotNull(html);
        Assert.True(engine.AsyncDrainLimitExhausted);
    }

    [Fact]
    public void InteractiveSession_SettleLoadWindow_SetsExhaustedDrainBudget()
    {
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                function loop() {
                    setTimeout(loop, 0);
                }
                setTimeout(loop, 0);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var html = session!.SettleLoadWindow();
        Assert.NotNull(html);
        Assert.True(session.AsyncDrainLimitExhausted);
    }

    private static InteractiveSession OpenLive(string script)
    {
        var session = new ScriptEngine(new DomBridgeFactory(new() { AnimatesInRealTime = true })).ExecuteInteractive(
            [
                $$"""
                var frames = 0, timers = 0, onFrame = function () {};
                function say() { document.getElementById('out').textContent = 'frames ' + frames + ', timers ' + timers; }
                function frame() { frames++; say(); onFrame(); requestAnimationFrame(frame); }
                function timer() { timers++; say(); }
                requestAnimationFrame(frame);
                {{script}}
                """
            ],
            [],
            BaseHtml,
            PageUrl);
        Assert.NotNull(session);
        return session;
    }

    /// <summary>
    /// An animation never ends. If the host goes on with it, the page is settled when for some frames nothing else was due. It ran a
    /// thousand of them before, and nobody could use the page until then. A timer that comes later comes later.
    /// </summary>
    [Theory]
    [InlineData("", "frames 10, timers 0")]
    [InlineData("setTimeout(timer, 0);", "frames 11, timers 1")]
    [InlineData("setTimeout(timer, 60000); setInterval(timer, 60000);", "frames 10, timers 0")]
    [InlineData("onFrame = function () { if (frames == 7) setTimeout(timer, 0); };", "frames 18, timers 1")]
    [InlineData("onFrame = function () { if (frames == 7) window.onmessage = timer, postMessage(1, '*'); };", "frames 18, timers 1")]
    public void AnAnimationDoesNotKeepAPageFromBeingSettled(string script, string expected)
    {
        using var session = OpenLive(script);

        Assert.Equal(script != "setTimeout(timer, 0);", session.IsOnlyAnimating);
        Assert.Equal(expected, ExtractOut(session.SettleLoadWindow()));
        Assert.False(session.AsyncDrainLimitExhausted);
        Assert.True(session.HasWorkDueInLoadWindow);
        Assert.True(session.IsOnlyAnimating);
    }

    /// <summary>
    /// While a page animates, its timers come when their time has come. They came with the next frame before, however late they were due,
    /// and so they still do for a host that only makes a picture of the page.
    /// </summary>
    [Fact]
    public void WhileAPageAnimatesItsClockIsTheRealOne()
    {
        using var session = OpenLive(
            """
            var began = performance.now(), ticks = 0, log = [];
            setInterval(function () { ticks++; }, 100);
            setTimeout(function () { log.push(performance.now() - began >= 340, ticks >= 1 && ticks <= 3, frames > 0); }, 350);
            onFrame = function () { if (log.length) { document.getElementById('out').textContent = log.join(); frame = function () {}; } };
            """);

        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (session.RunStep() && !session.CurrentHtml().Contains("true", StringComparison.Ordinal) && DateTime.UtcNow < deadline)
            Thread.Sleep(5);
        Assert.Equal("true,true,true", ExtractOut(session.CurrentHtml()));
    }

    /// <summary>An interval does not make up for the ticks that it missed while nobody ran the page.</summary>
    [Fact]
    public void AnIntervalDoesNotMakeUpForWhatItHasMissed()
    {
        using var session = OpenLive("setInterval(timer, 20);");
        session.SettleLoadWindow();
        var before = ExtractOut(session.CurrentHtml());

        Thread.Sleep(200);
        for (var step = 0; step < 3; step++)
            Assert.True(session.RunStep());

        var ticks = new[] { before, ExtractOut(session.CurrentHtml()) }.Select(static text => int.Parse(text[(text.LastIndexOf(' ') + 1)..])).ToArray();
        Assert.InRange(ticks[1] - ticks[0], 1, 3);
        Assert.True(session.RunStep());
    }

    /// <summary>When the last frame is over, the clock goes to the next timer at once again, and so it does for a host that shows no animation.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutAnAnimationNobodyWaitsForATimer(bool animatesInRealTime)
    {
        using var session = new ScriptEngine(new DomBridgeFactory(new() { AnimatesInRealTime = animatesInRealTime })).ExecuteInteractive(
            [
                """
                var frames = 0;
                function frame() { if (++frames < 30) requestAnimationFrame(frame); else setTimeout(done, 4000); }
                function done() { document.getElementById('out').textContent = 'after ' + frames; }
                requestAnimationFrame(frame);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        session.SettleLoadWindow();
        for (var step = 0; step < 40 && session.RunStep(); step++) { }
        Assert.Equal("after 30", ExtractOut(session.CurrentHtml()));
        Assert.False(session.HasWorkDueInLoadWindow);
        Assert.False(session.IsOnlyAnimating);
    }

    /// <summary>A window runs the page's tasks, and asks for the document when it needs one.</summary>
    [Fact]
    public void AStepDoesNotNeedToMakeADocument()
    {
        using var session = new ScriptEngine().ExecuteInteractive(
            [
                """
                var seen = 0;
                setTimeout(function () { seen = 1; }, 0);
                setTimeout(function () { document.getElementById('out').textContent = 'seen-' + seen; }, 10);
                """
            ],
            [],
            BaseHtml,
            PageUrl);

        Assert.NotNull(session);
        var version = session.RenderVersion;
        Assert.True(session.RunStep());
        Assert.Equal(version, session.RenderVersion);
        Assert.True(session.RunStep());
        Assert.NotEqual(version, session.RenderVersion);
        Assert.Equal("seen-1", ExtractOut(session.CurrentHtml()));
        Assert.False(session.RunStep());
        Assert.Null(session.Step());
    }
}
