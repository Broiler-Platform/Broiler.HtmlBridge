using System.Collections.Concurrent;
using System.Drawing;
using System.Net;
using System.Text;

using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An address written in a frame goes by the frame's document. By the page's, it told a script of another origin where
/// the page is.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every document's relative URLs resolved against the page's base.</b> A frame's link <c>next.html</c> named a
/// file beside the page, its style sheets were asked for there, and an <c>&lt;a href=""&gt;</c> in a frame of another
/// origin read the page's whole address, query included -- which <c>parent.location</c> refuses it.
/// </para>
/// <para>
/// What each address names was measured in Chromium 159, in a frame of each kind. The page's address holds the token
/// a frame of another origin must not read, but for a sandboxed <c>srcdoc</c> one, which inherits the page's base in a
/// browser too. The frame reports by <c>postMessage</c>, which any frame may.
/// </para>
/// </remarks>
public class FrameBaseUrlTests
{
    private const string PageUrl = "https://bank.test/account/4711?token=abc";

    private const string SameOrigin = "of the page's origin";
    private const string OtherOrigin = "of another origin";
    private const string Srcdoc = "srcdoc";
    private const string SandboxedSrcdoc = "sandboxed srcdoc";
    private const string Data = "data:";
    private const string SandboxedData = "sandboxed data:";

    /// <summary>The helpers of the page and of each frame. <c>link</c> is what a link to an address says it names.</summary>
    private const string Helpers =
        "function say(text) { top.postMessage(String(text), '*'); }" +
        "function make(tag, attribute, value) { var e = document.createElement(tag); e.setAttribute(attribute, value); return e; }" +
        "function link(address, d) { var a = (d || document).createElement('a'); a.setAttribute('href', address); return a.href; }" +
        "function attempt(call) { try { return call(); } catch (e) { return 'threw ' + e.name; } }";

    private static string Attributes(string kind, string html) => kind switch
    {
        SameOrigin => "src=\"/frames/inner.html?f\"",
        OtherOrigin => "src=\"https://other.test/frames/inner.html?f\"",
        Srcdoc => $"srcdoc=\"{WebUtility.HtmlEncode(html)}\"",
        SandboxedSrcdoc => $"sandbox=\"allow-scripts\" srcdoc=\"{WebUtility.HtmlEncode(html)}\"",
        Data => $"src=\"data:text/html,{Uri.EscapeDataString(html)}\"",
        SandboxedData => $"sandbox=\"allow-scripts\" src=\"data:text/html,{Uri.EscapeDataString(html)}\"",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>A document whose script has the <see cref="Helpers"/>.</summary>
    private static string Document(string script, string head = "", string body = "") =>
        $"<!DOCTYPE html><html><head>{head}</head><body>{body}<script>(function () {{{Helpers}{script}}})();</script></body></html>";

    /// <summary>
    /// A page at <see cref="PageUrl"/> with a frame of <paramref name="kind"/> that shows <paramref name="frame"/>, on
    /// a network that answers everything and notes what it was asked for.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly Site _site;
        private readonly BrowserNetworkSession _network;

        public Scene(string kind, string frame, string pageHead = "", string pageBody = "", string pageScript = ";", Dictionary<string, RectangleF>? boxes = null)
        {
            _site = new Site(frame);
            _network = new BrowserNetworkSession(new() { Handler = _site });
            var page = $"<!DOCTYPE html><html><head>{pageHead}</head><body><div id=\"out\"></div>{pageBody}" +
                       $"<iframe id=\"frame\" {Attributes(kind, frame)}></iframe></body></html>";
            const string listen =
                "var heard = []; addEventListener('message', function (e) { heard.push(e.data); document.getElementById('out').textContent = heard.join('\\n'); });";
            // The page's own modules, which give it, and with it the frame, a module loader.
            var modules = ScriptExtractionService.ExtractAll(page, PageUrl).ModuleRoots;
            Session = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
            {
                Network = _network,
                Cookies = _network,
                LayoutViewFactory = boxes is null ? null : () => new DeclaredFrameLayoutView(boxes),
            })).ExecuteInteractive([listen + Helpers, "document.getElementById('frame').contentWindow;", pageScript], [], page, PageUrl, modules)!;
            Said = PageProbe.OutOf(Session.SettleLoadWindow(), decode: true);
        }

        public InteractiveSession Session { get; }

        /// <summary>What was said, a line for each message.</summary>
        public string Said { get; }

        /// <summary>What the network was asked for besides the frame's own document, in order.</summary>
        public string[] Asked => [.. _site.Asked.Where(url => !url.EndsWith("/frames/inner.html?f", StringComparison.Ordinal))];

        public void Dispose()
        {
            Session.Dispose();
            _network.Dispose();
            _site.Dispose();
        }
    }

    private sealed class Site(string frame) : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Enqueue(request.RequestUri!.AbsoluteUri);
            var path = request.RequestUri.AbsolutePath;
            var (body, type) = path switch
            {
                "/frames/inner.html" => (frame, "text/html"),
                _ when path.EndsWith(".css", StringComparison.Ordinal) => ("p { color: rgb(1, 2, 3) }", "text/css"),
                _ when path.EndsWith(".js", StringComparison.Ordinal) => ("top.postMessage('ran " + path + "', '*');", "text/javascript"),
                _ => ("<p>another document</p>", "text/html"),
            };
            var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body, Encoding.UTF8, type) };
            response.Headers.TryAddWithoutValidation("Access-Control-Allow-Origin", "*");
            return Task.FromResult(response);
        }
    }

    private static string Said(string kind, string script, string head = "", string body = "", string pageHead = "", string pageScript = ";")
    {
        using var scene = new Scene(kind, Document(script, head, body), pageHead, pageScript: pageScript);
        return scene.Said;
    }

    // ---------------------------------------------------------------- what an address names

    private const string BesideThePage =
        "https://bank.test/account/x\nhttps://bank.test/account/4711?token=abc\nhttps://bank.test/account/4711?q\n" +
        "https://bank.test/account/4711?token=abc#h\nhttps://bank.test/abs\nhttps://bank.test/up\nhttps://host.test/p\nhttps://abs.test/p";

    /// <summary>
    /// What each shape of address names, in a frame of each kind: beside the frame's document; beside the page for a
    /// <c>srcdoc</c> frame, sandboxed too, which inherits the page's base; and nothing in a <c>data:</c> document, where
    /// it stays as written. A frame of another origin, and any <c>data:</c> one, read the page's address off the second.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin,
        "https://bank.test/frames/x\n(its own)\nhttps://bank.test/frames/inner.html?q\n(its own)#h\nhttps://bank.test/abs\nhttps://bank.test/up\nhttps://host.test/p\nhttps://abs.test/p")]
    [InlineData(OtherOrigin,
        "https://other.test/frames/x\n(its own)\nhttps://other.test/frames/inner.html?q\n(its own)#h\nhttps://other.test/abs\nhttps://other.test/up\nhttps://host.test/p\nhttps://abs.test/p")]
    [InlineData(Srcdoc, BesideThePage)]
    [InlineData(SandboxedSrcdoc, BesideThePage)]
    [InlineData(Data, "x\n\n?q\n(its own)#h\n/abs\n../up\n//host.test/p\nhttps://abs.test/p")]
    [InlineData(SandboxedData, "x\n\n?q\n(its own)#h\n/abs\n../up\n//host.test/p\nhttps://abs.test/p")]
    public void AnAddressGoesByTheFramesDocument(string kind, string expected)
    {
        const string script =
            "var shapes = ['x', '', '?q', '#h', '/abs', '../up', '//host.test/p', 'https://abs.test/p'];" +
            "function all(name) { return shapes.map(name).join('\\n').split(location.href).join('(its own)'); }" +
            "var links = all(function (s) { return link(s); });" +
            "say(links);" +
            // Every other property that says what an address names says the same; the ones that do not are listed.
            "var ways = {" +
            " 'area.href': function (s) { return make('area', 'href', s).href; }," +
            " 'link.href': function (s) { return make('link', 'href', s).href; }," +
            " 'base.href': function (s) { return make('base', 'href', s).href; }," +
            " 'img.src': function (s) { return make('img', 'src', s).src; }," +
            " 'img.currentSrc': function (s) { return make('img', 'src', s).currentSrc || make('img', 'src', s).src; }," +
            " 'script.src': function (s) { return make('script', 'src', s).src; }," +
            " 'object.data': function (s) { return make('object', 'data', s).data; }," +
            " 'a.href in a fragment': function (s) { var f = document.createRange().createContextualFragment('<b></b>'); f.firstChild.appendChild(make('a', 'href', s)); return f.firstChild.firstChild.href; }," +
            " 'a.href in the document': function (s) { return document.body.appendChild(make('a', 'href', s)).href; }" +
            "};" +
            "for (var way in ways) if (all(ways[way]) !== links) say(way + ':\\n' + all(ways[way]));";

        Assert.Equal(expected, Said(kind, script));
    }

    /// <summary>
    /// At a fragment, an empty address is still the document's without one; <c>System.Uri</c> keeps it.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin, "(its own)\n(its own)#h")]
    [InlineData(SandboxedData, "\n(its own)#h")]
    public void AnEmptyAddressHasNoFragment(string kind, string expected) =>
        Assert.Equal(
            expected,
            Said(kind, "var own = location.href; location.hash = 'here'; say((link('') + '\\n' + link('#h')).split(own).join('(its own)'));"));

    /// <summary>
    /// <c>Response.redirect()</c> resolves its address the same way, and refuses one that names nothing. It resolved
    /// against the page's URL for every caller.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin, "https://other.test/frames/x")]
    [InlineData(SandboxedSrcdoc, "https://bank.test/account/x")]
    [InlineData(SandboxedData, "threw Error")]
    public void ARedirectResponseGoesByTheFramesDocument(string kind, string expected) =>
        Assert.Equal(expected, Said(kind, "say(attempt(function () { return Response.redirect('x').headers.get('Location'); }));"));

    /// <summary>
    /// A frame's own <c>&lt;base&gt;</c> counts, in it and nowhere else: absolute anywhere, relative where there is
    /// something to be relative to. Its own <c>href</c> resolves against what the base is without it.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin, "https://frame.test/dir/", "https://frame.test/dir/x", "https://frame.test/dir/")]
    [InlineData(OtherOrigin, "sub/", "https://other.test/frames/sub/x", "https://other.test/frames/sub/")]
    [InlineData(OtherOrigin, "//cdn.test/x/", "https://cdn.test/x/x", "https://cdn.test/x/")]
    [InlineData(SandboxedSrcdoc, "https://frame.test/dir/", "https://frame.test/dir/x", "https://frame.test/dir/")]
    [InlineData(SandboxedSrcdoc, "sub/", "https://bank.test/account/sub/x", "https://bank.test/account/sub/")]
    [InlineData(SandboxedSrcdoc, "data:,x", "https://bank.test/account/x", "data:,x")] // may not set a document's base
    [InlineData(SandboxedSrcdoc, "about:blank", "x", "about:blank")] // sets one that nothing is relative to
    [InlineData(SandboxedData, "https://frame.test/dir/", "https://frame.test/dir/x", "https://frame.test/dir/")]
    [InlineData(SandboxedData, "sub/", "x", "sub/")]
    [InlineData(SandboxedData, "//cdn.test/x/", "x", "//cdn.test/x/")]
    public void AFramesOwnBaseCounts(string kind, string baseHref, string expectedLink, string expectedBase)
    {
        var said = Said(
            kind,
            "say(link('x')); say(document.querySelector('base').href);",
            head: $"<base href=\"{baseHref}\">",
            pageScript: "setTimeout(function () { say('the page: ' + link('x')); }, 0);");

        Assert.Equal($"{expectedLink}\n{expectedBase}\nthe page: https://bank.test/account/x", said);
    }

    // ---------------------------------------------------------------- what is asked for

    private const string AskForEverything =
        "getComputedStyle(document.querySelector('p')).color;" +
        "new Image().src = 'image.png';" +
        "fetch('fetched').catch(function () { });" +
        "var x = new XMLHttpRequest(); attempt(function () { x.open('GET', 'xhr'); x.send(); });" +
        "attempt(function () { navigator.sendBeacon('beacon', 'x'); });" +
        "document.querySelector('iframe').contentWindow;";

    /// <summary>
    /// What a frame loads is asked for beside its document, or where its <c>&lt;base&gt;</c> or the page's, for a
    /// <c>srcdoc</c> frame, puts it; and a relative address asks for nothing in a <c>data:</c> document, or where the
    /// <c>&lt;base&gt;</c> is nothing to be relative to. The style sheets of any frame were asked for beside the page,
    /// and only the page's <c>&lt;base&gt;</c> counted anywhere.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin, "", "", "https://other.test/frames/")]
    [InlineData(OtherOrigin, "<base href=\"/dir/\">", "", "https://other.test/dir/")]
    [InlineData(SandboxedSrcdoc, "", "", "https://bank.test/account/")]
    [InlineData(SandboxedSrcdoc, "", "<base href=\"/app/\">", "https://bank.test/app/")]
    [InlineData(SandboxedSrcdoc, "<base href=\"sub/\">", "<base href=\"/app/\">", "https://bank.test/app/sub/")]
    [InlineData(SandboxedData, "<base href=\"https://frame.test/dir/\">", "", "https://frame.test/dir/")]
    [InlineData(SandboxedData, "", "", null)]
    [InlineData(OtherOrigin, "<base href=\"about:blank\">", "", null)]
    public void WhatAFrameAsksForIsBesideItsDocument(string kind, string head, string pageHead, string? folder)
    {
        using var scene = new Scene(
            kind,
            Document(
                AskForEverything,
                head + "<link rel=\"stylesheet\" href=\"linked.css\"><style>@import 'imported.css';</style><script src=\"external.js\"></script>",
                "<p>x</p><iframe src=\"nested.html\"></iframe>"),
            pageHead);

        string[] expected = folder is null
            ? []
            : [.. new[] { "beacon", "external.js", "fetched", "image.png", "imported.css", "linked.css", "nested.html", "xhr" }.Select(name => folder + name)];
        Assert.Equal(expected, scene.Asked.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a frame of another origin reads of its own style sheets -- where they came from, and what its Resource
    /// Timing says was fetched -- does not name the page.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin, "https://other.test/frames/linked.css\nhttps://other.test/frames/imported.css\nhttps://other.test/frames/linked.css")]
    [InlineData(SandboxedData, "linked.css\n")]
    public void AFramesStyleSheetsDoNotNameThePage(string kind, string expected) =>
        Assert.Equal(
            expected,
            Said(
                kind,
                "getComputedStyle(document.querySelector('p')).color;" +
                "say(document.styleSheets[0].href);" +
                "say(performance.getEntriesByType('resource').map(function (e) { return e.name; }).sort().join('\\n'));",
                "<link rel=\"stylesheet\" href=\"linked.css\"><style>@import 'imported.css';</style>",
                "<p>x</p>"));

    /// <summary>
    /// A frame's script that has the page laid out reads the page's sheets where the page says they are. The page is
    /// laid out from a copy that belongs to no window, and whose script is running says nothing about it.
    /// </summary>
    [Fact]
    public void AFrameThatLaysThePageOutDoesNotMoveItsSheets()
    {
        using var scene = new Scene(
            SameOrigin,
            Document(
                "var link = parent.document.createElement('link'); link.rel = 'stylesheet'; link.setAttribute('href', 'page.css'); parent.document.head.appendChild(link);" +
                "say(parent.document.getElementById('box').getBoundingClientRect().width);"),
            pageBody: "<div id=\"box\">x</div>",
            boxes: new() { ["box"] = new RectangleF(0, 0, 50, 20) });

        Assert.Equal("50", scene.Said);
        Assert.Equal(["https://bank.test/account/page.css"], scene.Asked);
    }

    /// <summary>
    /// The renderer, which reads a frame's <c>&lt;base&gt;</c> itself, is told where the frame's document is.
    /// </summary>
    [Fact]
    public void TheRendererIsToldWhereTheFramesDocumentIs()
    {
        using var scene = new Scene(
            SameOrigin,
            Document("history.pushState(null, '', '/moved/here'); document.body.append('changed');", "<base href=\"sub/\">"));

        Assert.Contains("data-broiler-frame-base=\"https://bank.test/moved/here\"", scene.Session.SettleLoadWindow());
    }

    // ---------------------------------------------------------------- when

    /// <summary>
    /// A frame's base is its own URL as it is now: its <c>pushState</c> moves what its links name, and nothing of the
    /// page's; and its next frame inherits from there.
    /// </summary>
    [Fact]
    public void AFramesPushStateMovesItsBase()
    {
        const string script =
            "history.pushState(null, '', '/moved/here');" +
            "say(link('x'));" +
            "fetch('fetched').catch(function () { });" +
            "var blank = document.body.appendChild(document.createElement('iframe'));" +
            "say(link('x', blank.contentDocument));" +
            "document.head.appendChild(make('base', 'href', 'deep/'));" +
            "say(link('x'));" +
            "say(link('x', blank.contentDocument));" +
            "history.pushState(null, '', 'further');" +
            "say(location.href);" +
            "say(link('x', parent.document));";

        using var scene = new Scene(SameOrigin, Document(script));

        Assert.Equal(
            "https://bank.test/moved/x\nhttps://bank.test/moved/x\nhttps://bank.test/moved/deep/x\nhttps://bank.test/moved/x\n" +
            "https://bank.test/moved/deep/further\nhttps://bank.test/account/x",
            scene.Said);
        Assert.Equal(["https://bank.test/moved/fetched"], scene.Asked);
    }

    /// <summary>
    /// A document at no address of its own inherits the base its container's document has as it is made, that one's
    /// <c>&lt;base&gt;</c> and <c>pushState</c> included, and keeps it when they change.
    /// </summary>
    [Fact]
    public void AnInheritedBaseIsThatOfWhenTheFrameWasMade()
    {
        const string script =
            "function blank() { return document.body.appendChild(document.createElement('iframe')).contentDocument; }" +
            "var srcdoc = document.getElementById('frame').contentDocument, first = blank();" +
            "say([link('x', srcdoc), link('x', first)]);" +
            "document.querySelector('base').setAttribute('href', '/other/');" +
            "var second = blank();" +
            "say([link('x', srcdoc), link('x', first), link('x', second), link('x')]);" +
            "document.querySelector('base').remove(); history.pushState(null, '', '/pushed/place');" +
            "say([link('x', srcdoc), link('x', first), link('x', second), link('x', blank()), link('x')]);" +
            "var named = make('iframe', 'src', 'named.html'); document.body.appendChild(named); say(named.contentWindow.location.href);" +
            "var script = make('iframe', 'src', 'javascript:void 0'); document.body.appendChild(script); say(script.contentWindow.location.href + ' ' + link('x', script.contentDocument));";

        Assert.Equal(
            "https://bank.test/app/x,https://bank.test/app/x\n" +
            "https://bank.test/app/x,https://bank.test/app/x,https://bank.test/other/x,https://bank.test/other/x\n" +
            "https://bank.test/app/x,https://bank.test/app/x,https://bank.test/other/x,https://bank.test/pushed/x,https://bank.test/pushed/x\n" +
            "https://bank.test/pushed/named.html\n" +
            "about:blank https://bank.test/pushed/x",
            Said(Srcdoc, ";", pageHead: "<base href=\"/app/\">", pageScript: script));
    }

    /// <summary>
    /// A document a script kept has the base it had, though its frame shows another one or is gone; a link moved into
    /// another document goes by that one.
    /// </summary>
    [Fact]
    public void ADocumentKeepsItsBaseAndALinkDoesNot()
    {
        const string script =
            "var frame = document.getElementById('frame'), kept = frame.contentDocument, link1 = kept.body.appendChild(kept.createElement('a'));" +
            "link1.setAttribute('href', 'x'); say(link1.href);" +
            "frame.contentWindow.history.pushState(null, '', '/moved/here');" +
            "frame.srcdoc = '<p>another</p>'; say(link('x', frame.contentDocument) + ' ' + link1.href);" +
            "var second = frame.contentDocument; frame.remove(); say(link('x', second));" +
            "document.body.appendChild(link1); say(link1.href);";

        Assert.Equal(
            "https://bank.test/frames/x\n" +
            "https://bank.test/account/x https://bank.test/moved/x\n" +
            "https://bank.test/account/x\n" +
            "https://bank.test/account/x",
            Said(SameOrigin, ";", pageScript: script));
    }

    /// <summary>
    /// A document that a script made is at no address, whoever made it, so nothing in it is relative to anything but
    /// a <c>&lt;base&gt;</c> of its own -- the way to resolve one address against another without <c>URL</c>.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin)]
    [InlineData(SandboxedSrcdoc)]
    [InlineData(SandboxedData)]
    public void ADocumentAScriptMadeHasOnlyItsOwnBase(string kind) =>
        Assert.Equal(
            "x,,about:blank#h\nhttps://x.test/dir/x\nx",
            Said(
                kind,
                "var made = document.implementation.createHTMLDocument('');" +
                "say([link('x', made), link('', made), link('#h', made)]);" +
                "made.head.innerHTML = '<base href=\"https://x.test/dir/\">'; say(link('x', made));" +
                "made.head.innerHTML = '<base href=\"dir/\">'; say(link('x', made));"));

    /// <summary>A frame two deep: what a <c>srcdoc</c> frame in a <c>data:</c> one inherits is nothing, and in a network one that one's.</summary>
    [Theory]
    [InlineData(OtherOrigin, "https://other.test/frames/x https://other.test/frames/inner.html?f")]
    [InlineData(SandboxedData, "x ")]
    public void ANestedFrameInheritsFromTheFrameItIsIn(string kind, string expected) =>
        Assert.Equal(
            expected,
            Said(
                kind,
                "document.querySelector('iframe').contentWindow;",
                body: $"<iframe srcdoc=\"{WebUtility.HtmlEncode(Document("say(link('x') + ' ' + link(''));"))}\"></iframe>"));

    // ---------------------------------------------------------------- a base is not 'self'

    /// <summary>
    /// A document says what its base is, so a policy is never asked with it: under <c>'self'</c> a <c>&lt;base&gt;</c>
    /// on another site, the frame's own or the page's that it inherits, brings nothing from there. One on the same site
    /// does bring it, so it is the policy that refused.
    /// </summary>
    [Theory]
    [InlineData("<link rel='stylesheet' href='s.css'>", "getComputedStyle(document.body).color;", "s.css")]
    [InlineData("<style>@import 's.css';</style>", "getComputedStyle(document.body).color;", "s.css")]
    [InlineData("<script src='s.js'></script>", ";", "s.js")]
    [InlineData("<script src='s.js'></script><script src='t.js'></script>", ";", "s.js", "t.js")] // two are fetched ahead
    [InlineData("<script type='module' src='s.js'></script>", ";", "s.js")]
    [InlineData("<script type='module'>import './s.js';</script>", ";", "s.js")]
    [InlineData("", "import('./s.js').catch(function () { });", "s.js")]
    [InlineData("", "attempt(function () { new Worker('s.js'); });", "s.js")]
    public void ABaseDoesNotWidenAPolicy(string head, string script, params string[] names)
    {
        const string policy =
            "<meta http-equiv=\"Content-Security-Policy\" content=\"style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; worker-src 'self'\">";
        string[] Asked(string pageBase, string frameBase)
        {
            using var scene = new Scene(
                Srcdoc, Document(script, frameBase + head),
                policy + pageBase, "<script type=\"module\">0;</script>");
            return [.. scene.Asked.Order(StringComparer.Ordinal)];
        }

        Assert.Empty(Asked("", "<base href='https://evil.test/dir/'>"));
        Assert.Empty(Asked("<base href=\"https://evil.test/dir/\">", ""));
        Assert.Equal(names.Select(name => "https://bank.test/assets/" + name), Asked("", "<base href='/assets/'>"));
    }

    /// <summary>
    /// And what a policy allows is where a sheet or a script is, so a <c>&lt;base&gt;</c> on a site that it names
    /// brings them from there. A sheet was asked about as it is written, which put it beside the page.
    /// </summary>
    [Fact]
    public void ABaseOnASiteThePolicyNamesIsAllowed()
    {
        using var scene = new Scene(
            Srcdoc,
            Document(
                "getComputedStyle(document.body).color;",
                "<base href=\"https://cdn.test/x/\"><link rel=\"stylesheet\" href=\"s.css\"><script src=\"s.js\"></script>"),
            "<meta http-equiv=\"Content-Security-Policy\" content=\"style-src https://cdn.test; script-src 'unsafe-inline' https://cdn.test\">");

        Assert.Equal(["https://cdn.test/x/s.css", "https://cdn.test/x/s.js"], scene.Asked.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Nor does a <c>&lt;base&gt;</c> narrow a policy: under one on another site, <c>'self'</c> is still where the
    /// page, or the frame, is. The page's own worker was refused there.
    /// </summary>
    [Fact]
    public void ABaseDoesNotNarrowAPolicyEither()
    {
        const string elsewhere = "<base href=\"https://cdn.test/\">", start = "new Worker('https://bank.test/w.js');";
        const string policy = "<meta http-equiv=\"Content-Security-Policy\" content=\"worker-src 'self'\">";

        using (var page = new Scene(Srcdoc, Document(";"), elsewhere + policy, pageScript: start))
            Assert.Equal(["https://bank.test/w.js"], page.Asked);

        using (var frame = new Scene(Srcdoc, Document(start, elsewhere), policy))
            Assert.Equal(["https://bank.test/w.js"], frame.Asked);
    }

    /// <summary>
    /// A frame that has loaded is judged by the document it shows. A <c>&lt;base&gt;</c> added since puts what its
    /// <c>src</c> names on another site, and leaves the frame where it is.
    /// </summary>
    [Fact]
    public void ABaseAddedLaterDoesNotMoveALoadedFrame() =>
        Assert.Equal(
            "https://evil.test/x https://bank.test/frames/x",
            Said(
                SameOrigin,
                ";",
                pageScript: "document.head.appendChild(make('base', 'href', 'https://evil.test/'));" +
                            "say(link('x') + ' ' + link('x', document.getElementById('frame').contentDocument));"));

    // ---------------------------------------------------------------- where a navigation goes

    /// <summary>
    /// A frame's own navigation goes by the frame's document, however it is said, and by its <c>&lt;base&gt;</c>. A
    /// <c>srcdoc</c> frame's went to <c>about:next.html</c>, which is nothing.
    /// </summary>
    [Theory]
    [InlineData(Srcdoc, "", "location.href = 'next.html'", "https://bank.test/account/next.html")]
    [InlineData(Srcdoc, "", "location = 'next.html'", "https://bank.test/account/next.html")]
    [InlineData(Srcdoc, "", "location.assign('next.html')", "https://bank.test/account/next.html")]
    [InlineData(Srcdoc, "", "location.replace('next.html')", "https://bank.test/account/next.html")]
    [InlineData(Srcdoc, "<base href=\"https://frame.test/dir/\">", "location.href = 'next.html'", "https://frame.test/dir/next.html")]
    [InlineData(OtherOrigin, "", "location.href = 'next.html'", "https://other.test/frames/next.html")]
    [InlineData(OtherOrigin, "", "document.body.appendChild(make('a', 'href', 'next.html')).click()", "https://other.test/frames/next.html")]
    [InlineData(OtherOrigin, "", "document.body.appendChild(make('form', 'action', 'next.html')).submit()", "https://other.test/frames/next.html?")]
    [InlineData(OtherOrigin, "<base href=\"/dir/\">", "document.body.appendChild(make('form', 'action', 'next.html')).submit()", "https://other.test/dir/next.html?")]
    [InlineData(OtherOrigin, "<base href=\"/dir/\">", "if (!name) { name = 'once'; document.body.appendChild(make('form', 'action', '')).submit(); }", "https://other.test/frames/inner.html?")]
    public void AFrameNavigatesFromWhereItIs(string kind, string head, string navigate, string expected)
    {
        using var scene = new Scene(kind, Document("setTimeout(function () { " + navigate + "; }, 0);", head));

        Assert.Equal([expected], scene.Asked);
        Assert.Null(scene.Session.TakePendingNavigation());
    }

    /// <summary>
    /// A URL that one document's script gives another's <c>location</c> goes by the document that gives it: the page
    /// sends its frame to a file beside the page, and a frame sends the page to one beside the frame's document.
    /// </summary>
    [Fact]
    public void ANavigationGoesByTheDocumentThatStartsIt()
    {
        using (var scene = new Scene(SameOrigin, Document(";"), pageScript: "document.getElementById('frame').contentWindow.location = 'next.html';"))
            Assert.Equal(["https://bank.test/account/next.html"], scene.Asked);

        using (var scene = new Scene(SameOrigin, Document("top.location = 'next.html';")))
            Assert.Equal("https://bank.test/frames/next.html", scene.Session.TakePendingNavigation()?.Url);
    }

    /// <summary>
    /// A link to a fragment moves within the frame's document. It loaded the page into the frame, the fragment being
    /// one of the page's address.
    /// </summary>
    [Theory]
    [InlineData(OtherOrigin)]
    [InlineData(SandboxedData)]
    public void ALinkToAFragmentStaysInTheFrame(string kind)
    {
        using var scene = new Scene(kind, Document(
            "addEventListener('hashchange', function () { say('at ' + location.hash); });" +
            "setTimeout(function () { document.body.appendChild(make('a', 'href', '#here')).click(); }, 0);"));

        Assert.Equal("at #here", scene.Said);
        Assert.Empty(scene.Asked);
    }

    /// <summary>
    /// A bare fragment that a script gives <c>location</c> is one of the document in hand, whatever the base. In a
    /// browser it goes by the base too, which shows the page itself in a <c>srcdoc</c> frame.
    /// </summary>
    [Theory]
    [InlineData(Srcdoc, "", "location.href = '#here'", "about:srcdoc#here")]
    [InlineData(Srcdoc, "", "location.replace('#here')", "about:srcdoc#here")]
    [InlineData(SameOrigin, "<base href=\"/dir/\">", "location = '#here'", "https://bank.test/frames/inner.html?f#here")]
    public void AScriptsFragmentIsTheDocumentsInHand(string kind, string head, string navigate, string expected)
    {
        using var scene = new Scene(kind, Document(
            "addEventListener('hashchange', function () { say(location.href); }); setTimeout(function () { " + navigate + "; }, 0);", head));

        Assert.Equal(expected, scene.Said);
        Assert.Empty(scene.Asked);
    }

    /// <summary>
    /// Nowhere is where an address goes that names nothing in the document it is written in; it is not one of the
    /// document around that.
    /// </summary>
    [Theory]
    [InlineData("location.href = 'x'")]
    [InlineData("document.body.appendChild(make('a', 'href', 'x')).click()")]
    [InlineData("document.body.appendChild(make('form', 'action', 'x')).submit()")]
    [InlineData("var f = document.body.appendChild(make('form', 'action', 'x')); f.target = '_top'; f.submit()")]
    [InlineData("var f = document.body.appendChild(make('form', 'action', 'x')); f.method = 'post'; f.submit()")]
    [InlineData("document.body.appendChild(make('iframe', 'src', 'x')).contentWindow")]
    [InlineData("import('./x.js').catch(function () { })")]
    public void AnAddressThatNamesNothingGoesNowhere(string navigate)
    {
        using var scene = new Scene(Data, Document(
            "setTimeout(function () { " + navigate + "; setTimeout(function () { say('still here'); }, 10); }, 0);"));

        Assert.Equal("still here", scene.Said);
        Assert.Empty(scene.Asked);
        Assert.Null(scene.Session.TakePendingNavigation());
    }

    /// <summary>
    /// The document a <c>javascript:</c> URL's string makes in a <c>data:</c> frame is that frame's still: at its
    /// address, and of its opaque origin, which has no storage. It had the page's base, origin and storage.
    /// </summary>
    [Fact]
    public void AJavaScriptUrlsDocumentIsTheFramesStill()
    {
        var made = Document("say(link('x') + ' ' + attempt(function () { return localStorage.length; }));");
        var said = Said(Data, "location.href = 'javascript:' + encodeURIComponent(" + System.Text.Json.JsonSerializer.Serialize("'" + made.Replace("'", "\\'") + "'") + ");");

        Assert.Equal("x threw SecurityError", said);
    }

    /// <summary>
    /// A <c>srcdoc</c> frame that moved to a fragment shows its <c>srcdoc</c>, there, when it is loaded again; and one
    /// at a URL its <c>pushState</c> moved it to loads that.
    /// </summary>
    [Fact]
    public void AFrameReloadsWhereItIs()
    {
        static string Reloading(string move) => Document(
            "say(location.href + ' ' + document.querySelectorAll('p').length);" +
            "if (!top.once) { top.once = true; setTimeout(function () { " + move + "; location.reload(); }, 0); }",
            body: "<p>x</p>");

        using (var scene = new Scene(Srcdoc, Reloading("location.hash = 'here'")))
            Assert.Equal("about:srcdoc 1\nabout:srcdoc#here 1", scene.Said);

        using (var scene = new Scene(SameOrigin, Reloading("history.pushState(null, '', '/moved/here')")))
            Assert.Equal(["https://bank.test/moved/here"], scene.Asked);
    }
}
