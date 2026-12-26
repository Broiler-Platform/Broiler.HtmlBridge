using System.Net;
using System.Text;
using Broiler.HtmlBridge;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The <c>load</c> and <c>error</c> of links to style sheets: whichever way a link gets its sheet, it is told once, in a task of
/// its own.
/// </summary>
/// <remarks>
/// <para>
/// A link was told only if it came with <c>appendChild</c> or had its <c>href</c> or <c>rel</c> set as a property, and that was
/// inside of the call. A page that adds its sheet another way, or says what to do afterwards, and goes on once it is there, never
/// went on. In a frame no link was told at all.
/// </para>
/// <para>
/// An expectation is what the page has noted, and in brackets which of the sheets <c>a</c>, <c>b</c> and <c>c</c> apply in the end.
/// Each makes a flex box of the element of its name. Chromium gives the same for each of these pages.
/// </para>
/// </remarks>
public class LinkLoadTests
{
    private const string Link = "<link id=\"l\" rel=\"stylesheet\" href=\"/a.css\">", Component = "<div id=\"h\"><template shadowrootmode=\"open\"><p>x</p></template></div>";

    /// <summary>
    /// <c>fresh</c> makes a link that notes what it is told, <c>plain</c> one that does not, and <c>listen</c> has any element note it.
    /// <c>later</c> runs something once all that is due now has been done.
    /// </summary>
    private const string Helpers =
        "var log = [], l = document.getElementById('l'), d = document.getElementById('d'), head = document.head;" +
        "function note(text) { log.push(text); }" +
        "function listen(e, name) { ['load', 'error'].forEach(function (type) { e.addEventListener(type, function () { note((name || '') + type); }); }); return e; }" +
        "function plain(href) { var e = document.createElement('link'); e.rel = 'stylesheet'; e.href = href; return e; }" +
        "function fresh(href, name) { return listen(plain(href), name); }" +
        "function component(content) { var e = document.createElement('div'); e.attachShadow({ mode: 'open' }).append(content); return e; }" +
        "function later(what) { setTimeout(what, 100); }" +
        "function on() { return ['a', 'b', 'c'].filter(function (id) { return getComputedStyle(document.getElementById(id)).display === 'flex'; }).join(''); }" +
        "function tell() { document.getElementById('out').textContent = log.join(', ') + ' [' + on() + ']'; }";

    private const string New = "var n = fresh('/b.css'); ", Preload = New + "n.rel = 'preload'; n.as = 'style'; ", Markup = "'<link rel=stylesheet href=/b.css onload=note(\"load\")>'";

    /// <summary>What a script does in a page that has been loaded, with <see cref="Link"/> and <see cref="Component"/> in it, and what comes of it.</summary>
    public static TheoryData<string, string> Changes => new()
    {
        // A link that comes, whichever way.
        { New + "head.appendChild(n);", "load [ab]" },
        { New + "head.insertBefore(n, l);", "load [ab]" },
        { New + "head.append(n);", "load [ab]" },
        { New + "head.prepend(n);", "load [ab]" },
        { New + "l.before(n);", "load [ab]" },
        { New + "l.after(n);", "load [ab]" },
        { New + "l.replaceWith(n);", "load [b]" },
        { New + "head.replaceChild(n, l);", "load [b]" },
        { New + "d.replaceChildren(n);", "load [ab]" },
        { New + "head.insertAdjacentElement('beforeend', n);", "load [ab]" },
        { New + "var f = document.createDocumentFragment(); f.append(n); head.append(f);", "load [ab]" },
        { New + "var r = document.createRange(); r.selectNodeContents(d); r.insertNode(n);", "load [ab]" },
        { New + "var e = document.createElement('div'); e.append(n); d.append(e);", "load [ab]" },
        { "d.innerHTML = " + Markup + ";", "load [ab]" },
        { "d.outerHTML = " + Markup + ";", "load [ab]" },
        { "d.insertAdjacentHTML('beforeend', " + Markup + ");", "load [ab]" },
        { "head.append(listen(plain('/b.css').cloneNode()));", "load [ab]" },

        // Also in a component.
        { New + "d.append(component(n));", "load [a]" },
        { New + "d.append(component(component(n)));", "load [a]" },
        { New + "var e = component('x'); e.append(n); d.append(e);", "load [ab]" },
        { New + "d.attachShadow({ mode: 'open' }).append(n);", "load [a]" },
        { "d.attachShadow({ mode: 'open' }).innerHTML = " + Markup + ";", "load [a]" },
        { New + "document.getElementById('h').shadowRoot.appendChild(n);", "load [a]" },
        { New + "var e = component(n); d.append(e); later(function () { note('moved'); document.body.append(e); });", "load, moved, load [a]" },

        // One that gets another sheet.
        { "listen(l).href = '/b.css';", "load [b]" },
        { "listen(l).setAttribute('href', '/b.css');", "load [b]" },
        { "listen(l).getAttributeNode('href').value = '/b.css';", "load [b]" },
        { "listen(l).removeAttribute('href'); l.setAttribute('href', '/b.css');", "load [b]" },
        { "var n = listen(document.createElement('link')); n.href = '/b.css'; head.append(n); n.rel = 'stylesheet';", "load [ab]" },
        { "var n = listen(document.createElement('link')); n.href = '/b.css'; head.append(n); n.setAttribute('rel', 'stylesheet');", "load [ab]" },
        { "var n = listen(document.createElement('link')); n.rel = 'stylesheet'; head.append(n); n.setAttribute('href', '/b.css');", "load [ab]" },
        { "listen(l).disabled = true; l.disabled = false;", "load [a]" },
        { "listen(l).remove(); head.append(l);", "load [a]" },

        // It is told once for all that a script does at a time.
        { "listen(l).href = '/b.css'; l.href = '/c.css';", "load [c]" },
        { "listen(l).href = '/b.css'; l.href = '/a.css';", "load [a]" },
        { "listen(l).href = '/b.css'; later(function () { l.href = '/c.css'; });", "load, load [c]" },
        { New + "head.append(n); n.remove(); head.append(n);", "load [ab]" },
        { "head.append(fresh('/b.css', 'b '), fresh('/c.css', 'c '));", "b load, c load [abc]" },

        // Whether the sheet applies does not matter, only whether it is there.
        { New + "n.media = 'print'; head.append(n);", "load [a]" },
        { New + "n.rel = 'alternate stylesheet'; n.title = 'x'; head.append(n);", "load [a]" },
        { "head.append(fresh('/empty.css'));", "load [a]" },
        { "head.append(fresh('data:text/css,%23b{display:flex}'));", "load [ab]" },
        { "head.append(fresh('/missing.css'));", "error [a]" },

        // A sheet that is only loaded for later, and becomes one that applies.
        { Preload + "head.append(n);", "load [a]" },
        { Preload + "n.href = '/missing.css'; head.append(n);", "error [a]" },
        { Preload + "n.as = ''; head.append(n); n.setAttribute('as', 'style');", "load [a]" },
        { Preload + "n.media = 'print'; head.append(n); later(function () { note('all'); n.media = 'all'; });", "all, load [a]" },
        { Preload + "head.append(n); later(function () { note('next'); n.href = '/c.css'; });", "load, next, load [a]" },
        { Preload + "head.append(n); later(function () { note('moved'); document.body.append(n); });", "load, moved, load [a]" },
        { "var n = plain('/b.css'); n.rel = 'preload'; n.as = 'style'; n.onload = function () { n.onload = null; n.rel = 'stylesheet'; note('load'); }; head.append(n);", "load [ab]" },

        // Nothing to tell.
        { New, " [a]" },
        { New + "document.createElement('template').content.append(n);", " [a]" },
        { New + "document.implementation.createHTMLDocument('').head.append(n);", " [a]" },
        { New + "n.disabled = true; head.append(n);", " [a]" },
        { Preload + "n.rel = 'icon'; head.append(n);", " [a]" },
        { New + "n.rel = 'preload'; head.append(n);", " [a]" },
        { Preload + "n.type = 'text/less'; head.append(n);", " [a]" },
        { New + "n.href = ''; head.append(n);", " [a]" },
        { New + "head.append(n); n.remove();", " [a]" },
        { "listen(l).href = '/a.css'; l.media = 'all'; l.title = 'x'; l.rel = 'stylesheet';", " [a]" },

        // moveBefore() moves it as it is, but not what a component moves when it hears of that.
        { "var sheet = listen(l).sheet; document.body.moveBefore(l, null); note(String(l.sheet === sheet));", "true [a]" },
        { New + "head.append(n); document.body.moveBefore(n, null);", "load [ab]" },
        { "listen(l); customElements.define('x-m', class extends HTMLElement { connectedCallback() { if (this.moves) document.body.append(l); } }); var m = document.createElement('x-m'); d.append(m); m.moves = true; document.body.moveBefore(m, null);", "load [a]" },

        // It is told later than the call that adds it, and after what has been waiting already.
        { "var n = plain('/b.css'); head.appendChild(n); n.onload = function () { note('load ' + on()); };", "load ab [ab]" },
        { "var n = plain('/b.css'); head.appendChild(n); new Promise(function (go) { n.addEventListener('load', go); }).then(function () { note('went on'); });", "went on [ab]" },
        { "Promise.resolve().then(function () { note('job'); }); setTimeout(function () { note('timer'); }, 0); head.append(fresh('/b.css')); note('added'); later(function () { note('later'); });", "added, job, timer, load, later [ab]" },
        { "var n = plain('/b.css'); n.onload = function () { note('b'); throw new Error('x'); }; head.append(n, fresh('/c.css', 'c '));", "b, c load [abc]" },
        { "Promise.resolve().then(function () { note('job'); }); var f = document.createElement('iframe'); f.srcdoc = '<link rel=stylesheet href=/b.css onload=\"\">'; d.append(f); f.contentDocument; note('script');", "script, job [a]" },
        { "var n = plain('/b.css'); n.onload = function (e) { note([e.type, e.bubbles, e.cancelable, e.isTrusted, e.target === n, this === n, e instanceof Event].join(' ')); }; head.append(n);", "load false false true true true true [ab]" },
    };

    [Theory]
    [MemberData(nameof(Changes))]
    public void ALinkIsToldOnceItsSheetIsThere(string script, string told)
    {
        using var server = Server();
        Assert.Equal(told, Told(server, Link, $"<div id=\"d\"></div>{Component}", $"addEventListener('load', function () {{ later(function () {{ {script} }}); }});"));
    }

    /// <summary>What a page has in its head, what its script does while it is loading, and what comes of it.</summary>
    public static TheoryData<string, string, string> Loading => new()
    {
        { Link, "head.append(fresh('/b.css'));", "load, window [ab]" },
        { Link, "document.addEventListener('DOMContentLoaded', function () { note('ready'); head.append(fresh('/b.css')); });", "ready, load, window [ab]" },
        { Link, "var n = plain('/b.css'); n.onload = function () { note('b'); head.append(fresh('/c.css', 'c ')); }; head.append(n);", "b, c load, window [abc]" },
        { "<link rel=\"stylesheet\" media=\"print\" href=\"/b.css\" onload=\"this.media='all'\">", "", "window [b]" },
        { Link, "new Promise(function (go) { var n = plain('/b.css'); n.onload = go; head.appendChild(n); }).then(function () { note('went on'); });", "went on, window [ab]" },
        { Link, "(async function () { for (const href of ['/b.css', '/c.css']) { const n = plain(href); await new Promise(function (go) { n.onload = go; head.append(n); }); note(href); } })();", "/b.css, /c.css, window [abc]" },
        { "", "document.addEventListener('DOMContentLoaded', async function () { await null; note('job'); head.append(fresh('/b.css')); });", "job, load, window [b]" },
        { "<meta http-equiv=\"Content-Security-Policy\" content=\"style-src 'none'\">", "head.append(fresh('/b.css'));", "error, window []" },
    };

    /// <summary>The links that are there while a page is loading are told before the page itself has been loaded.</summary>
    [Theory]
    [MemberData(nameof(Loading))]
    public void ThePageWaitsForItsLinks(string head, string script, string told)
    {
        using var server = Server();
        Assert.Equal(told, Told(server, head, "", $"addEventListener('load', function () {{ note('window'); }}); {script}"));
    }

    /// <summary>But not for ever: one that gives itself another address whenever it is told is left to its tasks.</summary>
    [Fact]
    public void ThePageDoesNotWaitForALinkThatNeverStops()
    {
        using var server = Server();
        var told = Told(server, Link, "",
            "var n = plain('/b.css'), times = 0; n.onload = function () { if (++times < 200) n.href = 'data:text/css,%23b{display:flex}/*' + times + '*/'; }; head.append(n);" +
            "addEventListener('load', function () { note(times < 200 ? 'window' : 'window, too late'); later(function () { note(times); }); });");

        Assert.Equal("window, 200 [ab]", told);
    }

    /// <summary>
    /// The usual way to load a sheet without holding up the page: until it is there, the link only preloads it. The renderer gets it
    /// as a sheet, too. It works in a frame that runs no script otherwise as well.
    /// </summary>
    [Fact]
    public void ASheetThatIsPreloadedComesToApply()
    {
        const string preload = "<link rel='preload' as='style' href='/b.css' onload=\"this.onload=null;this.rel='stylesheet'\">";
        using var server = Server();
        using var session = Start(server, preload, $"<iframe id=\"f\" srcdoc=\"{WebUtility.HtmlEncode(preload)}&lt;p id=b&gt;\"></iframe>", "later(tell);");

        Assert.Equal(" [b]", PageProbe.OutOf(session.CurrentHtml()));
        Assert.Equal(2, WebUtility.HtmlDecode(session.CurrentHtml()).Split("<link rel=\"stylesheet\" as=\"style\" href=\"/b.css\"").Length - 1);
    }

    /// <summary>What a frame's document holds, what a script of the page does once all is loaded, and what comes of it.</summary>
    public static TheoryData<string, string, string> Frames => new()
    {
        { "<link rel=stylesheet href=/b.css onload=parent.note('load')>", "", "load, frame [a]" },
        { "<link rel=stylesheet href=/missing.css onerror=parent.note('error')>", "", "error, frame [a]" },
        { "<script>var n = document.createElement('link'); n.rel = 'stylesheet'; n.href = '/b.css'; n.onload = function () { parent.note('load'); }; document.head.append(n); addEventListener('load', function () { parent.note('its window'); });</script>", "", "load, its window, frame [a]" },
        { "<body id=inner><link rel=stylesheet href=/b.css onload=parent.note(document.body.id)>", "", "inner, frame [a]" },
        { "<script>document.addEventListener('load', function (e) { parent.note(e.target.rel); }, true);</script><link rel=stylesheet href=/b.css>", "", "stylesheet, frame [a]" },
        { "<p>x</p>", "document.getElementById('f').contentDocument.head.innerHTML = \"<link rel=preload as=style href=/b.css media='(max-width: 400px)' onload=parent.note('narrow')><link rel=preload as=style href=/c.css media='(min-width: 401px)' onload=parent.note('wide')>\";", "frame, narrow [a]" },
        { "<p>x</p>", "var f = document.getElementById('f'), i = f.contentDocument, n = listen(i.createElement('link')); n.rel = 'stylesheet'; n.href = '/b.css'; i.head.append(n);", "frame, load [a]" },
        { "<p>x</p>", "var f = document.getElementById('f'), i = f.contentDocument, n = listen(i.createElement('link')); n.rel = 'stylesheet'; n.href = '/b.css'; f.remove(); i.head.append(n);", "frame [a]" },
        { "<p>x</p>", "var f = document.getElementById('f'), i = f.contentDocument; f.onload = null; i.open(); i.write(" + Markup.Replace("note", "parent.note") + "); i.close();", "frame, load [a]" },
        { "<p>x</p>", "var f = document.createElement('iframe'); document.body.append(f); f.contentDocument.head.innerHTML = " + Markup.Replace("note", "parent.note") + ";", "frame, load [a]" },
    };

    [Theory]
    [MemberData(nameof(Frames))]
    public void ALinkInAFrameIsTold(string document, string script, string told)
    {
        using var server = Server();
        Assert.Equal(told, Told(server, Link, Frame(document), $"addEventListener('load', function () {{ later(function () {{ {script} }}); }});"));
    }

    /// <summary>One that takes its frame out of the page ends the load there: no other link is told, nor the window, nor the frame.</summary>
    [Fact]
    public void ALinkCanTakeItsFrameOutOfThePage()
    {
        const string document = "<link rel=stylesheet href=/b.css onload=parent.gone()><link rel=stylesheet href=/c.css onload=parent.note('second')>" +
            "<script>addEventListener('load', function () { parent.note('its window'); });</script>";
        using var server = Server();

        // In the frame's script, the name `document` is that of the frame's.
        Assert.Equal("gone [a]", Told(server, Link, Frame(document), "var page = document; function gone() { note('gone'); page.getElementById('f').remove(); }"));
    }

    /// <summary>
    /// The network is asked for each sheet once, and for none of a frame in which nothing can hear of it: the renderer loads that.
    /// </summary>
    [Fact]
    public void EachSheetIsAskedForOnce()
    {
        using var server = Server();
        Told(server, Link, Frame("<link rel=stylesheet href=/c.css><link rel=stylesheet href=/empty.css>"), "for (var i = 0; i < 3; i++) head.append(fresh('/b.css'));");

        Assert.Equal(["/a.css", "/b.css"], server.RequestedPaths());
        Assert.Equal((1, 1), (server.RequestCount("/a.css"), server.RequestCount("/b.css")));
    }

    /// <summary>The sheets of links that come together are fetched at the same time.</summary>
    [Theory]
    [InlineData("", "setTimeout(function () { ['b', 'c'].forEach(function (name) { var e = document.createElement('link'); e.rel = 'stylesheet'; e.href = name; document.head.append(e); }); }, 100);")]
    [InlineData("<iframe srcdoc=\"<link rel=stylesheet href=b><link rel=stylesheet href=c><script>;</script>\"></iframe>", ";")]
    public void SheetsThatComeTogetherAreFetchedAtTheSameTime(string body, string script)
    {
        using var site = new MeetingPlace();
        using var network = new BrowserNetworkSession(new() { Handler = site });
        using var session = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { Network = network, Cookies = network }))
            .ExecuteInteractive([script], [], $"<!DOCTYPE html><html><head></head><body>{body}</body></html>", "https://example.test/", []);
        session!.SettleLoadWindow();

        Assert.Equal((2, 0), (site.Came, site.LeftAlone));
    }

    /// <summary>A site that answers a request once there is another one, or after a long time alone.</summary>
    private sealed class MeetingPlace : HttpMessageHandler
    {
        private readonly TaskCompletionSource _met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _came, _leftAlone;

        public int Came => _came;

        public int LeftAlone => _leftAlone;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _came) == 2)
                _met.SetResult();
            // The page waits on the thread that this was called on.
            if (await Task.WhenAny(_met.Task, Task.Delay(TimeSpan.FromSeconds(20), cancellationToken)).ConfigureAwait(false) != _met.Task)
                Interlocked.Increment(ref _leftAlone);
            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent("", Encoding.UTF8, "text/css") };
        }
    }

    private static string Frame(string document) =>
        $"<iframe id=\"f\" onload=\"note('frame')\" srcdoc=\"{WebUtility.HtmlEncode(document)}\"></iframe>";

    private static LoopbackStyleServer Server() => new(new Dictionary<string, string>
    {
        ["/a.css"] = "#a{display:flex}",
        ["/b.css"] = "#b{display:flex}",
        ["/c.css"] = "#c{display:flex}",
        ["/empty.css"] = "",
    });

    private static string Told(LoopbackStyleServer server, string head, string body, string script)
    {
        using var session = Start(server, head, body, script + " addEventListener('load', function () { setTimeout(tell, 400); });");
        return PageProbe.OutOf(session.CurrentHtml(), decode: true);
    }

    private static InteractiveSession Start(LoopbackStyleServer server, string head, string body, string script)
    {
        var session = new ScriptEngine().ExecuteInteractive(
            [Helpers, script], [],
            $"<!DOCTYPE html><html><head>{head}</head><body><p id=\"a\"></p><p id=\"b\"></p><p id=\"c\"></p>{body}<div id=\"out\"></div></body></html>",
            server.PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }
}
