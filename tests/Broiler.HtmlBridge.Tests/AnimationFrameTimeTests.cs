using System.Diagnostics;
using static Broiler.HtmlBridge.Tests.AnimationEventTests;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An animation frame gets its time. It got 0 each time, so an animation that goes by it never came to its end: a counter stayed at 0, and a
/// window went on with its page for ever.
/// </summary>
/// <remarks>
/// <para>
/// Every row is a page that Chromium 159 was given too, and that said the same there.
/// </para>
/// <para>
/// Each page runs twice: step by step as in a window, where its time is the real one, and without anybody watching, where the waits are skipped.
/// </para>
/// </remarks>
public class AnimationFrameTimeTests
{
    /// <summary>
    /// A page compares the time of a frame with the others that it has. In Chromium a frame can have begun shortly before it was asked for, so
    /// its time can be earlier by as much.
    /// </summary>
    [Theory]
    [InlineData("requestAnimationFrame(t => notes.push(typeof t, t > 0))", "number, true")]
    [InlineData("var first; requestAnimationFrame(t => { first = t; work() }); requestAnimationFrame(t => notes.push(t === first))", "true")]
    [InlineData("var asked = performance.now(); requestAnimationFrame(t => notes.push(t > asked - 17, t <= performance.now()))", "true, true")]
    [InlineData("requestAnimationFrame(t => { notes.push(t === document.timeline.currentTime); requestAnimationFrame(u => notes.push(u > t)) })", "true, true")]
    [InlineData("(async () => { const t = await new Promise(requestAnimationFrame), u = await new Promise(requestAnimationFrame); notes.push(u > t) })()", "true")]
    [InlineData("requestAnimationFrame(t => { performance.mark('m'); notes.push(performance.getEntriesByName('m')[0].startTime >= t) })", "true")]
    [InlineData("p.insertAdjacentHTML('beforeend', `<iframe srcdoc=\"<script>const s = performance.now();" +
        " requestAnimationFrame(t => parent.notes.push(t > s - 17, t <= performance.now()))</script>\"></iframe>`)", "true, true")]
    public void IsOnTheClockOfThePage(string script, string expected) => Assert.Equal(expected, NotesOf("", Work + script));

    /// <summary>The time of the timeline is that of the frames. In a script it stands still.</summary>
    [Theory]
    [InlineData("var t = document.timeline.currentTime; work(); notes.push(document.timeline.currentTime === t)", "true")]
    [InlineData("var t = document.timeline.currentTime; later(50, 'later', () => { var u = document.timeline.currentTime; work(); notes.push(u > t, document.timeline.currentTime === u) })",
        "[later], true, true")]
    [InlineData("var t = document.timeline.currentTime; (function next() { if (document.timeline.currentTime === t) requestAnimationFrame(next); else notes.push('another') })()", "another")]
    public void IsThatOfTheTimeline(string script, string expected) => Assert.Equal(expected, NotesOf("", Work + script));

    /// <summary>However a page writes it, it gets there, and does not go backwards on its way by more than that.</summary>
    [Theory]
    [InlineData("undefined", "t")]
    [InlineData("performance.now()", "t")]
    [InlineData("document.timeline.currentTime", "t")]
    [InlineData("performance.now()", "performance.now()")]
    public void AnAnimationByItComesToItsEnd(string start, string now) => Assert.Equal("1, true", NotesOf("", $$"""
        var start = {{start}}, least = 0;
        requestAnimationFrame(function draw(t) {
            start ??= t;
            const progress = Math.min(({{now}} - start) / 100, 1);
            least = Math.min(least, progress);
            if (progress < 1) requestAnimationFrame(draw); else notes.push(progress, least > -0.17);
        });
        """));

    /// <summary>Frames take time for the animations of the styles, too, so a page that looks at one in each frame sees it end.</summary>
    [Theory]
    [InlineData("frames(() => e.getAnimations().length === 0, () => 'over')", "over")]
    [InlineData("var a = e.getAnimations()[0]; frames(() => a.playState === 'finished', () => a.currentTime)", "100")]
    [InlineData("var a = e.getAnimations()[0]; frames(() => a.currentTime >= 50, () => a.playState)", "running")]
    public void AnAnimationOfAStyleGoesOnWithThem(string script, string expected) => Assert.Equal(expected, NotesOf("#e { animation: k .1s }", $$"""
        function frames(isReached, tell) { requestAnimationFrame(function look() { if (isReached()) notes.push(tell()); else requestAnimationFrame(look) }) }
        {{script}}
        """));

    /// <summary>The start of an animation is a time on the timeline.</summary>
    [Theory]
    [InlineData("a.startTime = document.timeline.currentTime; notes.push(a.currentTime)", "0")]
    [InlineData("a.startTime = document.timeline.currentTime - 1000; notes.push(Math.round(a.currentTime))", "1000")]
    [InlineData("var s = a.startTime; requestAnimationFrame(() => notes.push(s > 0, a.startTime === s))", "true, true")]
    [InlineData("var b = e.animate([{ width: '0px' }, { width: '5px' }], 5000); b.startTime = a.startTime; notes.push(Math.abs(a.currentTime - b.currentTime) < 1)", "true")]
    [InlineData("a.onfinish = event => notes.push(event.timelineTime > t - 17, event.timelineTime <= performance.now()); var t = performance.now(); a.finish()", "true, true")]
    public void TheStartOfAnAnimationIsOnTheTimeline(string script, string expected) => Assert.Equal("[later], " + expected,
        NotesOf("", $"var a = e.animate([{{ opacity: 0 }}, {{ opacity: 1 }}], 5000); later(50, 'later', () => {{ {script} }})"));

    /// <summary>A page that draws for long before it sets a timer has that timer run as well.</summary>
    [Fact]
    public void FramesDoNotUseUpTheTimeThatAHostWaitsForTimers() => Assert.Equal("[shown]",
        NotesOf("", "var n = 0; (function draw() { if (++n < 400) requestAnimationFrame(draw); else later(100, 'shown', () => { }) })()"));

    /// <summary>In a window an animation takes as long as it says.</summary>
    [Fact]
    public void WhoeverWatchesSeesItInRealTime()
    {
        using var session = Load("", Until(200), out var bridge);
        var time = Stopwatch.StartNew();
        StepToTheEnd(session);

        Assert.Equal("end", Ask(bridge, "notes.join()"));
        Assert.InRange(time.ElapsedMilliseconds, 150, 20_000);
    }

    /// <summary>A capture does not wait for it, and has its end all the same. It was cut off after 1,000 frames, wherever it had got to.</summary>
    [Fact]
    public void WhereNobodyWatchesTheWaitsAreSkipped()
    {
        using var session = Load("", Until(4000), out var bridge);
        var time = Stopwatch.StartNew();
        session.SettleLoadWindow();

        Assert.Equal("end", Ask(bridge, "notes.join()"));
        Assert.False(session.AsyncDrainLimitExhausted);
        Assert.InRange(time.ElapsedMilliseconds, 0, 3_900);
    }

    /// <summary>The time of the page goes along with the timers that it skips to, so a second of an interval is one for an animation beside it.</summary>
    [Fact]
    public void ThePageIsToldOfTheWaitsThatAreSkipped()
    {
        using var session = Load("", "var ticks = 0, t = performance.now(); setInterval(() => ticks++, 1000);" +
            " setTimeout(() => notes.push(performance.now() - t >= 500), 500); " + Until(2000, "ticks"), out var bridge);
        session.SettleLoadWindow();

        Assert.Equal("true", Ask(bridge, "notes[0]"));
        Assert.InRange(int.Parse(Ask(bridge, "notes[1]")), 1, 3);
    }

    /// <summary>A loop without end, such as a game's, is not far ahead when it is captured: by as much as is waited for timers at most.</summary>
    [Fact]
    public void ALoopWithoutEndDoesNotRunFarAhead()
    {
        var time = Stopwatch.StartNew();
        using var session = Load("", "var start = performance.now(); (function draw() { requestAnimationFrame(draw) })()", out var bridge);
        session.SettleLoadWindow();

        var ahead = bridge.Realm.ToNumber(bridge.Realm.EvaluateClassicScript("performance.now() - start", "test"));
        Assert.True(session.AsyncDrainLimitExhausted);
        Assert.InRange(ahead, 4_900, 5_000 + time.ElapsedMilliseconds + 1);
    }

    /// <summary>Uses up some time.</summary>
    private const string Work = "function work() { for (const t = performance.now(); performance.now() - t < 3;); } ";

    /// <summary>An animation by the time of its frames that lasts for <paramref name="milliseconds"/>.</summary>
    private static string Until(int milliseconds, string note = "'end'") =>
        $"var s; requestAnimationFrame(function draw(t) {{ s ??= t; if (t - s < {milliseconds}) requestAnimationFrame(draw); else notes.push({note}) }})";
}
