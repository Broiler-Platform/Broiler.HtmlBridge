using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a script or a callback has left for a microtask runs as soon as that is over, whether it has thrown or not: before the
/// next one, and before the event that says it has loaded (HTML, "clean up after running script"). The orders are Chromium's,
/// measured.
/// </summary>
public class MicrotaskCheckpointTests
{
    private const string Url = "https://example.test/page";

    [Theory]
    [InlineData("1, job of 1, 2", "<script>say('1'); jobs('1'); throw 1;</script><script>say('2');</script>")]
    [InlineData("1, job of 1, 2", "<script defer src=\"data:text/javascript,say('1'); jobs('1'); throw 1;\"></script><script defer src=\"data:text/javascript,say('2');\"></script>")]
    [InlineData("1, job of 1, 2", "<script type=\"module\">say('1'); jobs('1'); throw 1;</script><script type=\"module\">say('2');</script>")]
    [InlineData("1, job of 1, 2", "<iframe srcdoc=\"<script>parent.say('1'); parent.jobs('1');</script><script>parent.say('2');</script>\"></iframe>")]
    [InlineData("1, job of 1, 2", "<iframe srcdoc=\"<script>parent.say('1'); parent.jobs('1'); throw 1;</script><script>parent.say('2');</script>\"></iframe>")]
    [InlineData("after, lib, job of lib, load",
        "<script>var s = document.createElement('script'); s.src = \"data:text/javascript,say('lib'); jobs('lib');\"; s.onload = function () { say('load'); }; document.body.append(s); say('after');</script>")]
    [InlineData("inner, after, job of inner",
        "<script>var s = document.createElement('script'); s.textContent = \"say('inner'); jobs('inner');\"; document.body.append(s); say('after');</script>")]
    [InlineData("on, job of on, load", "<script>onload = function () { say('on'); jobs('on'); }; addEventListener('load', function () { say('load'); });</script>")]
    [InlineData("1, job of 1, 2", "<script>setTimeout(function () { say('1'); jobs('1'); }, 0); setTimeout(function () { say('2'); }, 0);</script>")]
    public void JobsRunBeforeWhatComesNext(string expected, string markup)
    {
        var html = "<!DOCTYPE html><html><body><div id=\"out\"></div><script>var out = document.getElementById('out'), said = [];" +
                   "function say(text) { said.push(text); out.textContent = said.join(', '); }" +
                   "function jobs(name) { Promise.resolve().then(function () { say('job of ' + name); }); }</script>" + markup + "</body></html>";
        var page = ScriptExtractionService.ExtractAll(html, Url);

        using var session = new ScriptEngine().ExecuteInteractive(page.Scripts, page.DeferredScripts, html, Url, page.ModuleRoots);

        Assert.Equal(expected, PageProbe.OutOf(session!.SettleLoadWindow()));
    }

    /// <summary>A page may have as many modules as it likes: each is a piece of work at the checkpoint that loads them.</summary>
    [Fact]
    public void AllOfAPagesModulesAreLoadedAtOneCheckpoint()
    {
        var imports = string.Concat(Enumerable.Range(0, 300).Select(i => $"import m{i} from 'data:text/javascript,export default {i};';"));
        var html = $"<!DOCTYPE html><html><body><div id=\"out\"></div><script type=\"module\">{imports} document.getElementById('out').textContent = m0 + m299;</script></body></html>";

        using var session = new ScriptEngine().ExecuteInteractive([], [], html, Url, ScriptExtractionService.ExtractAll(html, Url).ModuleRoots);

        Assert.Equal("299", PageProbe.OutOf(session!.CurrentHtml()));
    }
}
