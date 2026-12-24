using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The root element of the page is the one that its document has now: another <c>&lt;html&gt;</c> that a script has put in
/// the place of the one the page was loaded with, or none once a script has taken it out.
/// </summary>
/// <remarks>
/// <para>
/// <b>It was the one the page was loaded with, for good.</b> A selector found what is in the new tree, and a click went up
/// through it, but <c>document.documentElement</c>, <c>document.body</c> and <c>document.title</c> were still those of the
/// old one, <c>scrollTo()</c> scrolled nothing that is on the page, and all of the window was over the old root.
/// </para>
/// <para>Every answer of a page here is Chromium's, measured over the same page in a window of 1024 by 768 pixels.</para>
/// </remarks>
public class ReplacedRootTests
{
    private const string PageUrl = "https://example.test/root";

    private const string Page =
        "<!DOCTYPE html><html id=\"old\" dir=\"ltr\"><head><title>old title</title></head>" +
        "<body id=\"old-body\"><p id=\"p\"></p><div id=\"out\"></div></body></html>";

    // replaced(answer, …) is what answer(x) says once x, another <html> with these in it, is the root of the page, and
    // rootless(answer) what it says of the page without one, which has the old root again after that.
    private const string Helpers =
        "var old = document.documentElement;" +
        "function next(head, body) { var x = document.createElement('html'); x.id = 'next'; x.setAttribute('dir', 'rtl');" +
        " x.innerHTML = '<head>' + (head || '<title>new title</title>') + '</head><body id=\"next-body\">' + (body || '') + '<div id=\"out\"></div></body>'; return x; }" +
        "function name(e) { return e ? e.id || e.nodeName : String(e); }" +
        "function replaced(answer, head, body) { var x = next(head, body); old.replaceWith(x); return answer(x); }" +
        "function rootless(answer) { old.remove(); try { return answer(); } finally { document.appendChild(old); } }" +
        "var made = false; function refused(what) { try { what(); return 'nothing thrown'; } catch (e) {" +
        " return [e.name, e.code, made, name(document.documentElement) + ',' + name(document.getElementById('p'))].join(' '); } }";

    private static string Run(string expression) => PageProbe.RunGuarded(Page, PageUrl, Helpers, expression, decode: true);

    /// <summary>What is read of the document is read of its new root, and what is written goes there.</summary>
    [Theory]
    [InlineData("replaced(x => document.documentElement === x && document.scrollingElement === x)", "true")]
    [InlineData("replaced(x => document.body === x.lastChild && document.head === x.firstChild)", "true")]
    [InlineData("replaced(() => document.title + ', ' + document.dir)", "new title, rtl")]
    [InlineData("replaced(x => (document.dir = 'auto', document.dir + ' ' + x.getAttribute('dir') + ' ' + old.getAttribute('dir')))", "auto auto ltr")]
    [InlineData("replaced(x => (document.title = 'z', document.title + ', ' + x.querySelector('title').textContent + ', ' + old.querySelector('title').textContent))", "z, z, old title")]
    [InlineData("replaced(() => ['next', 'next-body', 'old', 'p'].map(id => name(document.getElementById(id))).join())", "next,next-body,null,null")]
    [InlineData("replaced(x => [name(document.lastChild), name(document.activeElement), name(document.querySelector(':root')), old.isConnected].join())", "next,next-body,next,false")]
    [InlineData("replaced(x => (x.replaceWith(old), [name(document.documentElement), document.title, name(document.body)].join()))", "old,old title,old-body")]
    [InlineData("replaced(x => (x.lastChild.appendChild(old), [name(document.documentElement), document.title, name(document.body), name(document.getElementById('p'))].join()))", "next,new title,next-body,p")]
    public void TheDocumentAnswersForTheRootItHasNow(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>It is the root whichever way it got there.</summary>
    [Theory]
    [InlineData("old.replaceWith(x)")]
    [InlineData("document.replaceChild(x, old)")]
    [InlineData("old.remove(); document.appendChild(x)")]
    [InlineData("document.removeChild(old); document.append(x)")]
    [InlineData("old.remove(); document.insertBefore(x, null)")]
    [InlineData("old.remove(); document.replaceChildren(x)")]
    public void HoweverItGotThere(string script) =>
        Assert.Equal("true new title rtl next-body", Run(
            $"(function () {{ var x = next(); {script}; return [document.documentElement === x, document.title, document.dir, name(document.body)].join(' '); }})()"));

    /// <summary>A page without a root has nothing of what is read through it, and nothing is written there.</summary>
    [Theory]
    [InlineData("rootless(() => [document.documentElement, document.scrollingElement, document.body, document.head, document.activeElement].map(String).join())", "null,null,null,null,null")]
    [InlineData("rootless(() => '[' + document.title + '] [' + document.dir + ']')", "[] []")]
    [InlineData("rootless(() => (document.title = 'z', document.dir = 'rtl', '[' + document.title + '] [' + document.dir + ']')) + ' ' + document.title + ' ' + document.dir", "[] [] old title ltr")]
    [InlineData("rootless(() => name(document.getElementById('old')) + ' ' + name(document.querySelector('*')))", "null null")]
    [InlineData("rootless(() => document.elementFromPoint(5, 5) + ' ' + document.elementsFromPoint(5, 5).length)", "null 0")]
    [InlineData("rootless(() => (scrollTo(0, 10), scrollBy(0, 10), [scrollX, scrollY, visualViewport.pageTop, innerWidth].join()))", "0,0,0,1024")]
    [InlineData("(old.remove(), old.outerHTML = '<p>', document.appendChild(old), name(document.documentElement))", "old")]
    public void APageWithoutARootHasNothingOfIt(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>A root that is no <c>&lt;html&gt;</c> has no body and no direction of the document.</summary>
    [Fact]
    public void TheRootCanBeAnotherElement() =>
        Assert.Equal("DIV DIV null [] in it", Run(
            "(function () { var x = document.createElement('div'); x.setAttribute('dir', 'rtl'); x.innerHTML = '<title>in it</title><div id=\"out\"></div>'; x.appendChild(document.createElement('body'));" +
            " old.replaceWith(x); return [name(document.documentElement), name(document.scrollingElement), name(document.body), '[' + document.dir + ']', document.title].join(' '); })()"));

    /// <summary>Markup takes the place of no document's root, be that the page's or a frame's. The value is made a string before.</summary>
    [Theory]
    [InlineData("(old.outerHTML = '<html id=\"o\"></html>', 'nothing thrown')")]
    [InlineData("(old.outerHTML = '', 'nothing thrown')")]
    [InlineData("(document.body.appendChild(document.createElement('iframe')).contentDocument.documentElement.outerHTML = '<html></html>', 'nothing thrown')")]
    [InlineData("(document.implementation.createHTMLDocument('t').documentElement.outerHTML = '<html></html>', 'nothing thrown')")]
    public void MarkupDoesNotReplaceARoot(string expression) =>
        Assert.Equal(
            "threw NoModificationAllowedError: Failed to set the 'outerHTML' property on 'Element': This element's parent is a Document, which may not be modified.",
            Run(expression));

    /// <summary>What was refused leaves the root where it is, and so does a text.</summary>
    [Theory]
    [InlineData("refused(() => { old.outerHTML = { toString: () => (made = true, '<html id=\"o\"></html>') }; })", "NoModificationAllowedError 7 true old,p")]
    [InlineData("refused(() => { old.outerText = 'text'; })", "HierarchyRequestError 3 false old,p")]
    public void TheRootIsThereStill(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>The style sheets of the new tree go by the window that it is in.</summary>
    [Theory]
    [InlineData("(min-width: 500px)", "none")]
    [InlineData("(min-width: 5000px)", "block")]
    public void AMediaQueryOfTheNewTreeGoesByTheWindow(string query, string display) =>
        Assert.Equal(display, Run(
            $"replaced(() => getComputedStyle(document.querySelector('#m')).display, '<style>@media {query} {{ #m {{ display: none }} }}</style>', '<p id=\"m\"></p>')"));

    // ------------------------------------------------------------------ where the window is

    // On the page is a, 3,000 pixels high, and a button below it. replace('long') gives it another root, with 2,000 pixels in
    // the place of a, and replace('short') one with 500. #out goes along, for the answer.
    private const string Boxes =
        "root 0,0,1024,3020 body 0,0,1024,3020 a 0,0,1024,3000 b 0,3000,100,20 " +
        "root-long 0,0,1024,2020 body-long 0,0,1024,2020 long 0,0,1024,2000 b-long 0,2000,100,20 " +
        "root-short 0,0,1024,520 body-short 0,0,1024,520 short 0,0,1024,500 b-short 0,500,100,20";

    private const string Css = "#a { height: 3000px } #long { height: 2000px } #short { height: 500px }";

    private const string Replace =
        "var old = document.documentElement;" +
        "function replace(id) { var x = document.createElement('html'); x.id = 'root-' + id; x.innerHTML = '<head>' + document.head.innerHTML + '</head>" +
        "<body id=\"body-' + id + '\"><div id=\"' + id + '\"></div><button id=\"b-' + id + '\">x</button></body>'; x.lastChild.appendChild($('out')); old.replaceWith(x); }" +
        "function where() { var root = document.documentElement; return [page(), root && root.id + ' ' + at(root), 'old ' + at(old)].join(', '); }";

    private static string RunLaidOut(string script, Action<InteractiveSession>? during = null) =>
        LaidOutPage.Run("<div id=\"a\"></div><button id=\"b\">x</button>", Boxes, Replace + script, Css, during: during);

    /// <summary>
    /// The window scrolls over the new page, and stays where it was on the old one, as far as the new one goes. The old root
    /// is at the top.
    /// </summary>
    [Theory]
    [InlineData("replace('long'); scrollTo(0, 300); return where();", "0,300, root-long 0,300, old 0,0")]
    [InlineData("replace('long'); scrollBy(0, 100); scrollBy(0, 100); return where();", "0,200, root-long 0,200, old 0,0")]
    [InlineData("replace('long'); scrollTo(0, 99999); return where();", "0,1252, root-long 0,1252, old 0,0")]
    [InlineData("replace('long'); document.scrollingElement.scrollTop = 50; return where();", "0,50, root-long 0,50, old 0,0")]
    [InlineData("replace('long'); old.scrollTop = 50; old.scrollTo(0, 50); return where();", "0,0, root-long 0,0, old 0,0")]
    [InlineData("replace('long'); $('b-long').scrollIntoView(); return where();", "0,1252, root-long 0,1252, old 0,0")]
    [InlineData("replace('long'); $('b-long').focus(); return where() + ' ' + document.activeElement.id;", "0,1252, root-long 0,1252, old 0,0 b-long")]
    [InlineData("scrollTo(0, 300); replace('long'); return where() + ' ' + visualViewport.pageTop;", "0,300, root-long 0,300, old 0,0 300")]
    [InlineData("scrollTo(0, 2000); replace('long'); return where();", "0,1252, root-long 0,1252, old 0,0")]
    [InlineData("scrollTo(0, 2000); replace('short'); return where();", "0,0, root-short 0,0, old 0,0")]
    [InlineData("scrollTo(0, 2000); replace('long'); return rect($('b-long')) + ' ' + page();", "0,748,100,20 0,1252")]
    [InlineData("scrollTo(0, 300); old.remove(); document.appendChild(old); return where();", "0,300, root 0,300, old 0,300")]
    [InlineData("scrollTo(0, 300); old.remove(); var gone = page(); document.appendChild(old); return gone + ' ' + page();", "0,0 0,0")]
    public void TheWindowIsOnTheNewPage(string script, string expected) => Assert.Equal(expected, RunLaidOut(script));

    /// <summary>What is at a point is of the new page, where that is scrolled to.</summary>
    [Theory]
    [InlineData("replace('short'); return [hit(50, 100), hit(50, 510), hit(500, 600)].join();", "short,b-short,root-short")]
    [InlineData("replace('short'); return document.elementsFromPoint(50, 510).map(e => e.id).join('>');", "b-short>body-short>root-short")]
    [InlineData("replace('long'); scrollTo(0, 99999); return [hit(50, 740), hit(50, 760)].join();", "long,b-long")]
    [InlineData("scrollTo(0, 2000); replace('long'); return hit(50, 760);", "b-long")]
    public void WhatIsAtAPointIsOfTheNewPage(string script, string expected) => Assert.Equal(expected, RunLaidOut(script));

    /// <summary>
    /// A scroll is told at the document, once, also when the page has got another root before the next frame, or lost the one it
    /// had. So is that the new page is too short for where the window was.
    /// </summary>
    [Theory]
    [InlineData("scrollTo(0, 300); replace('long');", "scroll document 0,300 scrollend document 0,300")]
    [InlineData("scrollTo(0, 2000); replace('short');", "scroll document 0,0 scrollend document 0,0")]
    [InlineData("replace('long'); scrollTo(0, 300);", "scroll document 0,300 scrollend document 0,300")]
    [InlineData("scrollTo(0, 300); quiet(function () { replace('long'); });", "")]
    [InlineData("scrollTo(0, 2000); quiet(function () { replace('short'); });", "scroll document 0,0 scrollend document 0,0")]
    [InlineData("scrollTo(0, 300); quiet(function () { old.remove(); setTimeout(function () { document.appendChild(old); }, 100); });", "scroll document 0,0 scrollend document 0,0")]
    public void AScrollIsToldAtTheDocument(string script, string expected) =>
        Assert.Equal(expected, RunLaidOut(
            "var out = $('out'); function listen() { ['scroll', 'scrollend'].forEach(function (type) { [old, document].forEach(function (at) { at.addEventListener(type, function (e) {" +
            " out.textContent = (out.textContent + ' ' + type + ' ' + (e.target === document ? 'document' : e.target.id) + ' ' + page()).trim(); }); }); }); }" +
            // Does something once the scroll before it has been told.
            "function quiet(then) { heard = true; setTimeout(function () { listen(); then(); }, 100); } var heard = false;" +
            script + " if (!heard) listen(); return '';"));

    /// <summary>A smooth scroll goes on over the new page, and a host finds the page there.</summary>
    [Fact]
    public void ASmoothScrollGoesOnOverTheNewPage()
    {
        var scrolled = (0d, 0d);
        RunLaidOut("scrollTo({ top: 300, behavior: 'smooth' }); replace('long'); return '';", session => scrolled = session.ViewportScroll);
        Assert.Equal((0d, 300d), scrolled);
    }

    /// <summary>Where the page was is where it goes back to, also on the new one.</summary>
    [Fact]
    public void GoingBackScrollsTheNewPage()
    {
        var scrolled = (0d, 0d);
        RunLaidOut("scrollTo(0, 300); history.pushState(1, '', '#x'); replace('long'); scrollTo(0, 0); history.back(); return '';",
            session => scrolled = session.ViewportScroll);
        Assert.Equal((0d, 300d), scrolled);
    }

    // ------------------------------------------------------------------ what the user does

    private const string Rooted =
        "function root(id) { var x = document.createElement('html'); x.id = 'root'; x.innerHTML = '<body id=\"' + id + '-body\"><div id=\"' + id + '\"></div></body>';" +
        " x.lastChild.appendChild($('out')); return x; }";

    private static ComponentPage UserPage(string script = "") =>
        new("<div id=\"a\"></div>", "a 0,0,200,3000 c 0,0,200,3000", Rooted + script, size: "1024,3000");

    /// <summary>A click goes to what is on the new page, and up through that.</summary>
    [Fact]
    public void AClickGoesToTheNewPage()
    {
        using var page = UserPage();
        page.Do("document.documentElement.replaceWith(root('c')); listen('click', 'c c-body root document window');");

        Assert.Equal("click c:c, click c-body:c, click root:c, click document:c, click window:c", page.Click(50, 50).Notes());
    }

    /// <summary>A run of the wheel that scrolls the page goes on with its new root, and is heard there.</summary>
    [Fact]
    public void ARunOfTheWheelGoesOnOverTheNewPage()
    {
        using var page = UserPage("window.addEventListener('wheel', function (e) { note(e.target.id); });");
        page.Wheel(50, 50, 0, 120).Do("document.documentElement.replaceWith(root('c'))").Wheel(50, 50, 0, 120, goesOn: true).Wheel(50, 50, 0, 120, goesOn: true);

        Assert.Equal("a, c, c, 360", page.Ask("at()"));
    }

    /// <summary>The listener of a turn can take all of the page out from under the pointer. Nothing scrolls then.</summary>
    [Fact]
    public void NothingScrollsOnAPageThatIsGone()
    {
        using var page = UserPage("var gone; window.addEventListener('wheel', function () { gone = document.documentElement; gone.remove(); });");

        Assert.Equal((0d, 0d), page.Wheel(50, 50, 0, 120).Scrolled);
        Assert.Equal((0d, 0d), page.Wheel(50, 50, 0, 120, goesOn: true).Scrolled);
        Assert.Equal("0", page.Do("document.appendChild(gone)").Ask("at()"));
    }

    // ------------------------------------------------------------------ what a host draws

    /// <summary>
    /// A page that got its root from a script is drawn as one that was parsed with it. A <c>rem</c> in an SVG image went by the
    /// old root, and what is in the top layer had no backdrop.
    /// </summary>
    [Fact]
    public void ItIsDrawnAsAPageThatWasParsedSo()
    {
        const string head =
            "<title>t</title><style>:root { font-size: 20px } @media (min-width: 500px) { #m { color: red } } #z { zoom: 2; width: 10px }" +
            " #btn { anchor-name: --b } #tip { position: absolute; position-anchor: --b; left: anchor(right) } #pop { position-anchor: --b; position-area: bottom }</style>";
        const string body =
            "<p id=\"m\">m</p><button id=\"btn\">b</button><div id=\"tip\">tip</div><div id=\"pop\" popover=\"manual\">pop</div><dialog id=\"dlg\">d</dialog>" +
            "<div id=\"z\">z</div><svg width=\"10rem\" height=\"20\"><rect width=\"1rem\" height=\"5\"></rect></svg>";
        const string show = "document.querySelector('#pop').showPopover(); document.querySelector('#dlg').showModal();";

        var parsed = Drawn($"<!DOCTYPE html><html id=\"r\"><head>{head}</head><body>{body}</body></html>", show);

        Assert.Contains("width=\"200\"", parsed, StringComparison.Ordinal);
        Assert.Equal(parsed, Drawn(Page,
            $"var x = document.createElement('html'); x.id = 'r'; x.innerHTML = '<head>{head}</head><body>{body}</body>'; old.replaceWith(x); {show}"));

        // As it is drawn, and as it is after the passes that a host has the bridge make before.
        static string Drawn(string page, string script)
        {
            var factory = new CapturingBridgeFactory();
            using var session = Start(factory, script, page);
            var html = session.CurrentHtml();
            factory.Bridge!.ResolveAnimationSnapshots();
            factory.Bridge.ResolveAnchorPositions();
            return html + session.CurrentHtml();
        }
    }

    /// <summary>The passes that a host has the bridge make over a page before it draws that go over the new tree.</summary>
    [Fact]
    public void AHostsPassesGoOverTheNewPage()
    {
        var factory = new CapturingBridgeFactory();
        using var session = Start(factory,
            "replaced(function () {}, '<style>@keyframes grow { from { width: 0px } to { width: 100px } } #g { animation: grow 10s linear -5s }" +
            " #i { content: url(data:image/png,i) }</style>', '<p id=\"g\"></p><p id=\"i\">instead</p>');");

        factory.Bridge!.ResolveAnimationSnapshots();
        factory.Bridge.ResolveAnchorPositions();
        var html = session.CurrentHtml();

        Assert.Contains("width: 50px", html, StringComparison.Ordinal);
        Assert.Contains("<img src=\"data:image/png,i\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("instead", html, StringComparison.Ordinal);
    }

    /// <summary>A view transition on the new page shows what was there before.</summary>
    [Fact]
    public void AViewTransitionShowsTheNewPageAsItWas()
    {
        using var session = Start(new CapturingBridgeFactory(),
            "replaced(function () { document.startViewTransition(function () { document.querySelector('#v').textContent = 'later'; }); }," +
            " '<style>#v { view-transition-name: v }</style>', '<p id=\"v\">before</p>');");
        var html = session.CurrentHtml();

        Assert.Contains("before", html, StringComparison.Ordinal);
        Assert.Contains("later", html, StringComparison.Ordinal);
    }

    /// <summary>Nor does any of that need a root: a page without one is drawn as nothing.</summary>
    [Fact]
    public void APageWithoutARootIsDrawnAsNothing()
    {
        var factory = new CapturingBridgeFactory();
        using var session = Start(factory, "old.remove(); document.startViewTransition(function () { window.ran = true; }); document.write('<p>written</p>');");

        factory.Bridge!.ResolveAnimationSnapshots();
        factory.Bridge.ResolveAnchorPositions();

        Assert.Null(factory.Bridge.DocumentElement);
        Assert.Equal(string.Empty, factory.Bridge.Title);
        session.ScrollViewportTo(0, 10);
        Assert.Equal((0d, 0d), session.ViewportScroll);
        Assert.DoesNotContain("<html", session.CurrentHtml(), StringComparison.OrdinalIgnoreCase);
    }

    private static InteractiveSession Start(CapturingBridgeFactory factory, string script, string page = Page)
    {
        var session = new ScriptEngine(factory).ExecuteInteractive([Helpers, script], [], page, PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }

    private sealed class CapturingBridgeFactory : IDomBridgeRuntimeFactory
    {
        internal DomBridge? Bridge { get; private set; }

        public IDomBridgeRuntime Create() => Bridge = new DomBridge();
    }
}
