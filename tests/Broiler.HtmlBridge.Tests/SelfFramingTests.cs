using static Broiler.HtmlBridge.Tests.NestedFramePage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A document that frames itself: it is shown in itself once, and the frame in that one loads nothing. Since the frames of
/// a frame's document load, such a page would go on for ever, as it did when a script added the frame.
/// </summary>
/// <remarks>What is expected here is what Chromium 159 says on the same page, but where it says otherwise.</remarks>
public class SelfFramingTests
{
    /// <summary>Says how deep its document is, the page's frames being at 1, and when that has loaded.</summary>
    private const string Depth =
        "<script>(function () { var depth = 0; for (var w = window; w !== top; w = w.parent) depth++;" +
        " top.say('at ' + depth); addEventListener('load', function () { top.say('load ' + depth); }); })();</script>";

    /// <summary>
    /// A document may be framed in itself once, whatever its fragment and however the frame comes to it. The frame in that
    /// one is not even asked for, gets no <c>load</c>, and does not keep the documents around it waiting.
    /// </summary>
    [Theory]
    [InlineData("<iframe id=\"g\" src=\"/self\"></iframe>")]
    [InlineData("<iframe id=\"g\" src=\"/self#part\"></iframe>")]
    [InlineData("<iframe id=\"g\" src=\"self\"></iframe>")]
    [InlineData("<object id=\"g\" type=\"text/html\" data=\"/self\"></object>")]
    [InlineData("<script>(function () { var e = document.createElement('iframe'); e.id = 'g'; e.src = '/self'; document.documentElement.appendChild(e); })();</script>")]
    [InlineData("<script>document.write('<iframe id=\"g\" src=\"' + location.href + '\"></iframe>');</script>")]
    public void ADocumentIsFramedInItselfOnce(string frame)
    {
        var (said, asked) = Run(Src("f", "/self"), "",
            ("/self", Depth + frame + "<script>document.getElementById('g').onload = function () { top.say('<g>'); };</script>"));

        Assert.Equal("at 1|at 2|load 2|<g>|load 1|<f>|page load", said);
        Assert.Equal(["/self", "/self"], asked);
    }

    /// <summary>
    /// Every document around the frame counts, the page's too; two that frame each other are each shown twice; and another
    /// query makes another document.
    /// </summary>
    [Theory]
    [InlineData("/self", "at 1|at 2|at 3|load 3|load 2|load 1|<f>|page load")]
    [InlineData("/a", "at 1|at 2|at 3|at 4|load 4|load 3|load 2|load 1|<f>|page load")]
    [InlineData("/back", "at 1|at 2|at 3|load 3|load 2|load 1|<f>|page load")]
    public void EveryDocumentAroundCounts(string first, string expected)
    {
        var (said, asked) = Run(Src("f", first), "",
            ("/self", Depth + "<iframe src=\"/self?again\"></iframe>"),
            ("/a", Depth + "<iframe src=\"/b\"></iframe>"), ("/b", Depth + "<iframe src=\"/a\"></iframe>"),
            ("/back", Depth + "<iframe src=\"/page\"></iframe>"), ("/page", Depth + "<iframe src=\"/back\"></iframe>"));

        Assert.Equal(expected, said);
        Assert.Equal(expected.Split("at ").Length - 1, asked.Length);
    }

    /// <summary>A redirect does not lead to a document framed in itself either, and is not followed there.</summary>
    [Fact]
    public void ARedirectDoesNotFrameADocumentInItself()
    {
        var (said, asked) = Run(Src("f", "/self"), "", ("/self", Depth + Src("g", "/moved")), ("/moved", "-> /self"));

        Assert.Equal("at 1|at 2|load 2|<g>|load 1|<f>|page load", said);
        Assert.Equal(["/self", "/moved", "/self", "/moved"], asked);
    }

    /// <summary>
    /// A document counts with the URL it has now, which <c>pushState</c> moves: the first one here has moved to that of the
    /// second, which is framed in itself then.
    /// </summary>
    [Fact]
    public void ADocumentCountsWithTheUrlItHasNow() =>
        Assert.Equal("one|two|<g>|<f>|page load",
            Run(Src("f", "/one"), "",
                ("/one", Script("say('one'); history.pushState(null, '', '/two');") + Src("g", "/two")),
                ("/two", Script("say('two');") + Src("h", "/two"))).Said);

    /// <summary>The frame that loads nothing shows an empty <c>about:blank</c> that its container's script may read, and loads what it is sent to next.</summary>
    [Fact]
    public void TheFrameThatLoadsNothingShowsABlankDocument() =>
        Assert.Equal(
            "about:blank complete <html><head></head><body></body></html>|<g>|<f>|page load|other|other load|<g>",
            Run(Src("f", "/self"), "",
                ("/self", Src("g", "/self") + Script(
                    "if (parent !== top) addEventListener('load', function () { var g = document.getElementById('g');" +
                    " say(g.contentWindow.location.href + ' ' + g.contentDocument.readyState + ' ' + g.contentDocument.documentElement.outerHTML);" +
                    " setTimeout(function () { g.src = '/other'; }, 50); });")),
                ("/other", Tell("other"))).Said);

    /// <summary>A frame that is sent to a document it would show in itself once too often keeps the one it has, with no <c>load</c>.</summary>
    [Theory]
    [InlineData("g.src = '/a';")]
    [InlineData("g.contentWindow.location.href = '/a';")]
    public void AFrameSentToADocumentAroundItKeepsItsOwn(string send) =>
        Assert.Equal("a|b|<g>|<f>|page load|a|b|<g>|<g>|B still",
            Run(Src("f", "/a"), "",
                ("/a", Script("say('a');" + Later($"var g = document.getElementById('g'); {send}" +
                              "if (parent !== top) setTimeout(function () { say(g.contentDocument.title + ' still'); }, 100);")) + Src("g", "/b")),
                ("/b", "<title>B</title>" + Script("say('b');"))).Said);

    /// <summary>
    /// A nesting with another URL each time ends too, and the page loads. Chromium goes on with it, more and more slowly, and
    /// the page's <c>load</c> does not come.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("document.getElementById('g').contentWindow;")]
    public void ANestingWithoutAnEndEnds(string reach)
    {
        var (said, asked) = Run(Src("f", "/deeper?1"), "",
            ("/deeper", $"<script>document.write('<iframe id=\"g\" src=\"/deeper?' + (+location.search.slice(1) + 1) + '\"></iframe>'); {reach}</script>"));

        Assert.Equal("<f>|page load", said);
        Assert.Equal(31, asked.Length);
    }

    /// <summary>A page has no more than a thousand frames, those in its frames counted, as in Chromium.</summary>
    [Fact]
    public void APageHasAThousandFrames()
    {
        static string Forty(string url) => string.Concat(Enumerable.Range(0, 40).Select(i => $"<iframe src=\"{url}?{i}\"></iframe>"));

        var (said, asked) = Run(Src("f", "/rows"), "", ("/rows", Forty("/row")), ("/row", Forty("/cell")), ("/cell", "x"));

        Assert.Equal("<f>|page load", said);
        Assert.Equal(1000, asked.Length);
    }
}
