using System.Net;

using static Broiler.HtmlBridge.Tests.NestedFramePage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Frames in a frame's document that a script adds, takes out or sends elsewhere, while the page loads and after: which
/// load, what waits for them, and what becomes of those in a document that is left. The page's own do the same.
/// </summary>
/// <remarks>What is expected here is what Chromium 159 says on the same page, but where it says otherwise.</remarks>
public class NestedFrameChangeTests
{
    // ── Added ───────────────────────────────────────────────────────────────

    /// <summary>
    /// A frame that a script adds to a document once that has loaded loads, whichever way it adds it, with the frame in it.
    /// Those that came as markup or by a range did not, nor those in a component that had them before it came, in the page
    /// either.
    /// </summary>
    [Theory]
    [InlineData("a script of the frame")]
    [InlineData("a script of the page, in the frame")]
    [InlineData("a script of the page, in the page")]
    public void AFrameThatIsAddedLaterLoads(string who)
    {
        string[] ways =
        [
            "place.appendChild(made());",
            "place.append('text', made());",
            "place.replaceWith(made());",
            "var p = document.createElement('p'); p.appendChild(made()); document.body.insertBefore(p, place);",
            "place.insertAdjacentHTML('afterend', markup);",
            "place.innerHTML = markup;",
            "place.outerHTML = markup;",
            "place.outerHTML = '<p>' + markup + '</p>';",
            "var p = document.createElement('p'); p.innerHTML = markup; document.body.appendChild(p);",
            "place.attachShadow({ mode: 'open' }).innerHTML = markup;",
            "var c = document.createElement('div'); c.attachShadow({ mode: 'closed' }).innerHTML = markup; place.appendChild(c);",
            "var r = document.createRange(); r.selectNode(place); r.insertNode(r.createContextualFragment(markup));",
            "var t = document.createElement('template'); t.innerHTML = markup; document.body.appendChild(t.content.cloneNode(true));",
        ];
        var added = Tell("inner") + Srcdoc("h", Tell("innermost"));
        var places = string.Concat(ways.Select(static (_, i) => $"<div id=\"d{i}\"></div>"));
        var script =
            $"var markup = {Literal(Srcdoc("g", added))};" +
            $"function made() {{ var e = document.createElement('iframe'); e.srcdoc = {Literal(added)}; e.onload = function () {{ say('<g>'); }}; return e; }}" +
            string.Concat(ways.Select(static (way, i) => $"setTimeout(function () {{ say('way {i}'); var place = document.getElementById('d{i}'); {way} }}, {i * 200});"));

        var said = who switch
        {
            "a script of the frame" => Run(Srcdoc("f", places + Script(Later(script)))).Said,
            "a script of the page, in the frame" =>
                Run(Srcdoc("f", places), Later($"(function (document) {{ {script} }})(document.getElementById('f').contentDocument);")).Said,
            _ => Run(places, Later(script)).Said,
        };

        Assert.Equal(
            string.Concat(ways.Select(static (_, i) => $"|way {i}|inner|innermost|innermost load|<h>|inner load|<g>")),
            said[(said.IndexOf("page load", StringComparison.Ordinal) + "page load".Length)..]);
    }

    /// <summary>A frame in what a script writes to the document of a frame later loads, and one in another root it gives that.</summary>
    [Theory]
    [InlineData("", "var d = f.contentDocument; d.open(); d.write(markup); say('wrote');")]
    [InlineData("", "f.contentDocument.getElementById('h').contentDocument.write('<p>text</p>' + markup); say('wrote');")]
    [InlineData("document.write(markup); say('wrote');", "")]
    [InlineData("", "var d = f.contentDocument, r = d.createElement('html'); r.innerHTML = '<body>' + markup + '</body>';" +
                    "d.removeChild(d.documentElement); d.appendChild(r); say('wrote');")]
    public void AFrameThatIsWrittenLaterLoads(string frames, string pages)
    {
        var declare = $"var markup = {Literal(Srcdoc("g", Tell("inner")))}, f = top.document.getElementById('f');";
        var document = "<iframe id=\"h\" srcdoc=\"text\"></iframe>" + Script(Later(declare + frames, after: 100));

        Assert.Equal("page load|wrote|inner|inner load|<g>",
            Run($"<iframe id=\"f\" srcdoc=\"{WebUtility.HtmlEncode(document)}\"></iframe>", Later(declare + pages, after: 100)).Said);
    }

    /// <summary>One in a tree that is in no document loads once that is put in one. It loaded at once.</summary>
    [Theory]
    [InlineData("var e = document.createElement('iframe'); e.srcdoc = document_; e.onload = function () { say('<g>'); }; tree.appendChild(e);")]
    [InlineData("tree.innerHTML = markup;")]
    public void AFrameLoadsOnceItIsInADocument(string add)
    {
        var script = $"var document_ = {Literal(Tell("inner"))}, markup = {Literal(Srcdoc("g", Tell("inner")))}, tree = document.createElement('div');" +
                     $"{add} say('made'); setTimeout(function () {{ say('put'); document.body.appendChild(tree); }}, 100);";

        Assert.Equal("page load|made|put|inner|inner load|<g>", Run("", Later(script)).Said);
        Assert.Equal("<f>|page load|made|put|inner|inner load|<g>", Run(Srcdoc("f", "<p>text</p>" + Script(Later(script, after: 100)))).Said);
    }

    /// <summary>
    /// A frame that comes in while the documents around it are loading is waited for: by the one it comes into, if that has
    /// not loaded yet, and by those around that.
    /// </summary>
    [Theory]
    [InlineData("add();", "outer|added|inner|inner load|<g>|outer load|<f>|page load")]
    [InlineData("document.addEventListener('DOMContentLoaded', add);", "outer|added|inner|inner load|<g>|outer load|<f>|page load")]
    [InlineData("addEventListener('load', add);", "outer|outer load|added|<f>|inner|inner load|<g>|page load")]
    public void AFrameThatIsAddedWhileThePageLoadsIsWaitedFor(string when, string expected) =>
        Assert.Equal(expected, Run(Srcdoc("f", "<div id=\"d\"></div>" + Tell("outer",
            $"function add() {{ document.getElementById('d').innerHTML = {Literal(Srcdoc("g", Tell("inner")))}; say('added'); }} {when}"))).Said);

    /// <summary>One that another's <c>load</c> brings in is waited for too, in a frame and in the page.</summary>
    [Fact]
    public void AFrameThatAnothersLoadAddsIsWaitedFor()
    {
        var one = $"<iframe id=\"g\" srcdoc=\"{WebUtility.HtmlEncode(Tell("one"))}\"></iframe>";
        var adds = "document.getElementById('g').onload = function () { var e = document.createElement('iframe');" +
                   $" e.srcdoc = {Literal(Tell("two"))}; document.body.appendChild(e); }};";

        Assert.Equal("outer|one|one load|two|two load|outer load|<f>|page load", Run(Srcdoc("f", one + Tell("outer", adds))).Said);
        Assert.Equal("one|one load|two|two load|page load", Run(one, adds).Said);
    }

    /// <summary>A frame that a script adds has the functions its scripts declare when its <c>load</c> comes. It had none.</summary>
    [Fact]
    public void AFrameThatIsAddedHasItsFunctions() =>
        Assert.Equal(
            "page load|function from T",
            Run("", Later(
                "var frame = document.createElement('iframe');" +
                "frame.srcdoc = '<title>T</title><script>function hello() { return \"from \" + document.title; }<\\/script>';" +
                "frame.onload = function () { say(typeof frame.contentWindow.hello + ' ' + frame.contentWindow.hello()); };" +
                "document.body.appendChild(frame);")).Said);

    // ── Taken out ───────────────────────────────────────────────────────────

    /// <summary>
    /// A frame that is taken out before its turn does not load, and one that a script takes out while it loads loads no
    /// further: its scripts after that one do not run, and it gets no <c>load</c>. The documents around it load.
    /// </summary>
    [Theory]
    [InlineData("parent.document.getElementById('h').remove();", "outer|a|a again|a load|<g>|outer load|<f>|page load")]
    [InlineData("parent.document.getElementById('g').remove();", "outer|a|b|b load|<h>|outer load|<f>|page load")]
    [InlineData("parent.document.body.innerHTML = '';", "outer|a|outer load|<f>|page load")]
    [InlineData("top.document.getElementById('f').remove();", "outer|a|outer load|<f>|page load")]
    public void AFrameThatIsTakenOutLoadsNoFurther(string remove, string expected) =>
        Assert.Equal(expected,
            Run(Srcdoc("f", Tell("outer") + Srcdoc("g", Tell("a", remove) + Script("say('a again');")) + Srcdoc("h", Tell("b")))).Said);

    /// <summary>
    /// Once a frame is taken out of the page, or the frame around it is or goes on to another document, its timers stop and
    /// it hears nothing more, neither at its window nor at a port that the page has the other end of. They went on, and an
    /// interval kept the page from ever being done.
    /// </summary>
    [Theory]
    [InlineData("document.getElementById('f').remove();")]
    [InlineData("document.getElementById('f').contentDocument.getElementById('g').remove();")]
    [InlineData("document.getElementById('f').src = '/elsewhere';")]
    public void AFrameThatHasLeftThePageRunsNoMore(string leave)
    {
        var inner = Script(
            "setInterval(function () { say('tick'); }, 50); addEventListener('message', function (e) { say('heard ' + e.data); });" +
            "onmessage = function (e) { say('handled ' + e.data); };" +
            "var channel = new MessageChannel(); channel.port1.onmessage = function () { say('the port heard'); }; top.port = channel.port2;");
        var pending = true;
        var (said, _) = Run($"<iframe id=\"f\" src=\"/outer\"></iframe>",
            Later($"var inner = document.getElementById('f').contentWindow.frames[0]; {leave} say('left'); setTimeout(function () {{ inner.postMessage('hello', '*'); port.postMessage('hello'); }}, 100);", 120),
            session =>
            {
                var html = session.SettleLoadWindow();
                pending = session.HasPendingWork;
                return html;
            },
            ("/outer", $"<iframe id=\"g\" srcdoc=\"{WebUtility.HtmlEncode(inner)}\"></iframe>"), ("/elsewhere", "elsewhere"));

        Assert.Equal("page load|tick|tick|left", said);
        Assert.False(pending);
    }

    /// <summary>
    /// A script that keeps the window of a frame whose outer frame has gone on to another document still finds the document
    /// that it showed, and its element has no window any more. Put into the page, that loads its document anew.
    /// </summary>
    [Fact]
    public void AFrameThatWentWithItsDocumentIsKeptAsItWas() =>
        Assert.Equal(
            "inner|<f>|page load|<f>|text true true|inner",
            Run(Src("f", "/outer"),
                Later("var f = document.getElementById('f'), g = f.contentDocument.getElementById('g'), kept = g.contentWindow; f.src = '/elsewhere';" +
                      "setTimeout(function () {" +
                      " say(kept.document.body.firstChild.textContent + ' ' + (g.contentWindow === null) + ' ' + (g.contentDocument === null));" +
                      " document.body.appendChild(g); }, 200);"),
                ("/outer", $"<iframe id=\"g\" srcdoc=\"{WebUtility.HtmlEncode("<p>text</p>" + Script("say('inner');"))}\"></iframe>"),
                ("/elsewhere", "elsewhere")).Said);

    // ── Sent elsewhere ──────────────────────────────────────────────────────

    /// <summary>The next document of a frame has its frames loaded as the one before had, whichever way it comes.</summary>
    [Theory]
    [InlineData("f.src = '/next';")]
    [InlineData("f.contentWindow.location.href = '/next';")]
    [InlineData("f.contentWindow.location.replace('/next');")]
    [InlineData("f.contentDocument.forms[0].submit();")]
    public void TheFramesOfTheNextDocumentLoad(string navigate) =>
        Assert.Equal(
            "first|first load|<g>|<f>|page load|next|second|second load|<h>|next load|<f>",
            Run(Src("f", "/outer"), Later($"var f = document.getElementById('f'); {navigate}"),
                ("/outer", "<form action=\"/next\"></form>" + Srcdoc("g", Tell("first"))),
                ("/next", Tell("next") + Srcdoc("h", Tell("second")))).Said);

    /// <summary>Going back to a document loads the frames in it anew.</summary>
    [Fact]
    public void GoingBackLoadsTheFramesAgain() =>
        Assert.Equal(
            "inner|inner load|<g>|<f>|page load|next|next load|<f>|inner|inner load|<g>|<f>",
            Run(Src("f", "/outer"),
                Later("var f = document.getElementById('f'); f.contentWindow.location.href = '/next';" +
                      "setTimeout(function () { f.contentWindow.history.back(); }, 300);"),
                ("/outer", Srcdoc("g", Tell("inner"))), ("/next", Tell("next"))).Said);

    /// <summary>
    /// The documents around a frame wait until it is where its scripts send it. If they do while its document loads, that
    /// ends there: its later scripts do not run, and neither it nor its element gets a <c>load</c> for it.
    /// </summary>
    [Theory]
    [InlineData("location.href = '/two';", "outer|one|two|two load|<g>|outer load|<f>|page load")]
    [InlineData("location.replace('/two');", "outer|one|two|two load|<g>|outer load|<f>|page load")]
    [InlineData("location.href = '/between';", "outer|one|between|two|two load|<g>|outer load|<f>|page load")]
    [InlineData("addEventListener('load', function () { location.href = '/two'; });", "outer|one|again|one load|<g>|two|two load|<g>|outer load|<f>|page load")]
    [InlineData("location.href = 'javascript:void(0)';", "outer|one|again|one load|<g>|outer load|<f>|page load")]
    [InlineData("location.hash = 'part';", "outer|one|again|one load|<g>|outer load|<f>|page load")]
    public void AFrameThatSendsItselfElsewhereIsWaitedFor(string navigate, string expected) =>
        Assert.Equal(expected,
            Run(Src("f", "/outer"), "",
                ("/outer", Tell("outer") + Src("g", "/one")),
                ("/one", Tell("one", navigate) + Script("say('again');")),
                ("/between", Tell("between", "location.href = '/two';")),
                ("/two", Tell("two"))).Said);

    /// <summary>
    /// A frame that sends the one around it elsewhere, as a bank's page does in a shop's payment frame, ends the load of the
    /// document there, and gets no <c>load</c> of its own if it has not had that.
    /// </summary>
    [Theory]
    [InlineData("parent.location.href = '/two';", "outer|one|two|two load|<f>|page load")]
    [InlineData("addEventListener('load', function () { parent.location.href = '/two'; });", "outer|one|one load|<g>|two|two load|<f>|page load")]
    public void AFrameThatSendsTheOneAroundItElsewhere(string navigate, string expected) =>
        Assert.Equal(expected,
            Run(Src("f", "/outer"), "", ("/outer", Tell("outer") + Src("g", "/one")), ("/one", Tell("one", navigate)), ("/two", Tell("two"))).Said);

    /// <summary>What a frame's <c>load</c> handler sets its <c>src</c> to is waited for as well.</summary>
    [Fact]
    public void AFrameWhoseLoadSendsItElsewhereIsWaitedFor() =>
        Assert.Equal("outer|one|one load|two|two load|outer load|<f>|page load",
            Run(Src("f", "/outer"), "",
                ("/outer", Tell("outer") + "<iframe id=\"g\" src=\"/one\" onload=\"if (!this.sent) { this.sent = true; this.src = '/two'; }\"></iframe>"),
                ("/one", Tell("one")), ("/two", Tell("two"))).Said);

    /// <summary>The latest request is where a frame goes: a <c>src</c> set after its <c>location</c> was.</summary>
    [Fact]
    public void ASourceSetAfterTheLocationWins() =>
        Assert.Equal("one|one load|<f>|page load|two|two load|<f>",
            Run(Src("f", "/one"), Later("var f = document.getElementById('f'); f.contentWindow.location.href = '/never'; f.src = '/two';"),
                ("/one", Tell("one")), ("/two", Tell("two")), ("/never", Tell("never"))).Said);

    /// <summary>
    /// Two documents that send their frame to each other for ever do not keep the page from loading. They do in Chromium,
    /// where the page goes on without its <c>load</c>; here it could not.
    /// </summary>
    [Fact]
    public void AFrameThatGoesOnForEverIsNotWaitedForForEver()
    {
        var (said, asked) = Run(Src("f", "/outer"), "", static session => session.CurrentHtml(),
            ("/outer", Tell("outer") + "<iframe src=\"/a\"></iframe>"),
            ("/a", Script("addEventListener('load', function () { location.href = '/b'; });")),
            ("/b", Script("addEventListener('load', function () { location.href = '/a'; });")));

        Assert.Equal("outer|outer load|<f>|page load", said);
        Assert.InRange(asked.Length, 3, 50);
    }
}
