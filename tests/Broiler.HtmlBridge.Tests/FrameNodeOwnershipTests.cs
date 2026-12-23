using System.Drawing;
using System.Net;

using Broiler.Graphics.Imaging;
using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a frame's script gets from the DOM is of the frame's document, and what the bridge calls of it runs as its
/// script: no node, no lookup, no event and no callback leads it to the page's document. In a frame of the page's
/// origin and in a sandboxed one, which has no other way to that document: <c>parent.document</c> throws there.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every document shares one realm here</b>, and what the bridge made for script, looked up or ran for nobody in
/// particular was the page's. <c>new Image()</c> and <c>range.createContextualFragment()</c> in a frame made nodes
/// of the page's document, the frame's <c>&lt;label for&gt;</c> found the page's input, and the <c>onload</c> of an
/// iframe in the frame ran with the page's <c>document</c>: a frame of another origin read the page that embeds it.
/// </para>
/// <para>
/// What a browser answers was measured in Chromium 159, in a frame of each kind. The page holds the text a frame of
/// another origin must not read, and the frame reports by <c>postMessage</c>, which any frame may.
/// </para>
/// </remarks>
public class FrameNodeOwnershipTests
{
    private const string PageUrl = "https://bank.test/";

    private const string Sandboxed = "sandbox=\"allow-scripts\"";

    private const string SameOrigin = "";

    /// <summary>
    /// The frame's helpers. <c>whose</c> names the document a node belongs to, and what it can read of the page
    /// through it; <c>as</c> names the document whose script is running.
    /// </summary>
    private const string Helpers =
        "var own = document, box = own.getElementById('box');" +
        "function say(text) { parent.postMessage(String(text), '*'); }" +
        "function read(d) { var secret = d && d.getElementById ? d.getElementById('secret') : null; return secret ? ' and reads ' + secret.textContent : ''; }" +
        "function whose(node) { var d = node === null ? null : node.nodeType === 9 ? node : node.ownerDocument;" +
        " return (d === null ? 'nobody' : d === own ? 'own' : 'another') + read(d); }" +
        "function as() { return (document === own ? 'as the frame' : 'as another') + read(document === own ? null : document); }" +
        "function attempt(call) { try { return call(); } catch (e) { return 'threw ' + e.name; } }";

    /// <summary>
    /// A page with a secret and a frame of <paramref name="kind"/> that runs <paramref name="frameScript"/>, and
    /// notes each message of the frame's in <c>#out</c>. With <paramref name="boxes"/>, the elements they name by id
    /// are laid out there. An image of the one byte 1 decodes, two pixels wide, and any other does not.
    /// </summary>
    private static InteractiveSession Start(
        string kind, string frameScript, string pageBody = "", string pageScript = "", string frameBody = "", Dictionary<string, RectangleF>? boxes = null)
    {
        var frame = "<!DOCTYPE html><html><head></head><body><p id=\"text\">own</p><div id=\"box\"><b>one</b> two <i>three</i></div>" +
                    frameBody + "<script>(function () {" + Helpers + frameScript + "})();</script></body></html>";
        var page = "<!DOCTYPE html><html><head></head><body><p id=\"secret\">balance 42</p>" + pageBody + "<div id=\"out\"></div>" +
                   $"<iframe id=\"frame\" {kind} srcdoc=\"{WebUtility.HtmlEncode(frame)}\"></iframe></body></html>";
        const string listen =
            "var heard = [];" +
            "function note(text) { heard.push(text); document.getElementById('out').textContent = heard.join('|'); }" +
            "addEventListener('message', function (e) { note(e.data); });";

        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = boxes is null ? null : () => new DeclaredFrameLayoutView(boxes),
            ImageDecoder = static bytes => bytes is [1] ? new BBitmap(2, 1, new byte[8]) : throw new InvalidDataException("Bad image"),
        }));
        var session = engine.ExecuteInteractive(
            [listen, pageScript.Length > 0 ? pageScript : ";", "document.getElementById('frame').contentWindow;"], [], page, PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }

    private static string Heard(InteractiveSession session) => PageProbe.OutOf(session.SettleLoadWindow(), decode: true);

    private static string Run(string kind, string frameScript, string pageBody = "", string pageScript = "", string frameBody = "")
    {
        using var session = Start(kind, frameScript, pageBody, pageScript, frameBody);
        return Heard(session);
    }

    /// <summary>Runs <paramref name="script"/> as the page's.</summary>
    private static void RunInPage(InteractiveSession session, string script)
    {
        session.RunJavaScriptUrl("javascript:void((function () { " + Uri.EscapeDataString(script) + " })())");
        session.SettleLoadWindow();
    }

    // ---------------------------------------------------------------- nodes

    /// <summary>
    /// Every way a script gets a node: what a frame's script gets is owned by the frame's document. Reported in one
    /// go, a line for each, so what is not the frame's stands out in the failure by name.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void WhatAFramesScriptMakesIsTheFramesDocuments(string kind)
    {
        // Each name and the node it stands for. The ones marked were the page's.
        (string Name, string Node)[] ways =
        [
            ("createElement", "own.createElement('p')"),
            ("createElementNS", "own.createElementNS('http://www.w3.org/2000/svg', 'svg')"),
            ("createTextNode", "own.createTextNode('x')"),
            ("createComment", "own.createComment('x')"),
            ("adoptNode", "own.adoptNode(own.createElement('p'))"),
            ("innerHTML", "filled('innerHTML').firstChild"),
            ("insertAdjacentHTML", "(function (e) { e.insertAdjacentHTML('beforeend', '<p>x</p>'); return e.firstChild; })(own.createElement('div'))"),
            ("append(string)", "(function (e) { e.append('x'); return e.firstChild; })(own.createElement('div'))"),
            ("splitText", "own.createTextNode('abcd').splitText(2)"),
            ("cloneNode", "box.cloneNode(true)"),
            ("cloneNode of the doctype", "own.doctype.cloneNode()"),
            ("template.content", "own.getElementById('template').content"),
            ("a clone of template.content", "own.getElementById('template').content.cloneNode(true).firstChild"),
            ("a made template's content", "(function (t) { t.innerHTML = '<p>x</p>'; return t.content.firstChild; })(own.createElement('template'))"),
            ("attachShadow", "own.createElement('div').attachShadow({ mode: 'open' })"),
            ("shadowRoot.innerHTML", "(function (s) { s.innerHTML = '<p>x</p>'; return s.firstChild; })(own.createElement('div').attachShadow({ mode: 'open' }))"),
            ("createTreeWalker", "own.createTreeWalker(box).nextNode()"),
            ("createNodeIterator", "own.createNodeIterator(box).nextNode()"),
            ("new Image()", "new Image()"), // the page's
            ("new Image(1, 2)", "new Image(1, 2)"), // the page's
            ("new Option()", "new Option('text', 'value')"), // the page's
            ("new Option().firstChild", "new Option('text', 'value').firstChild"), // the page's
            ("new DocumentFragment()", "new DocumentFragment()"), // the page's
            ("in new DocumentFragment()", "(function (f) { f.append('x', own.createElement('p')); return f.lastChild; })(new DocumentFragment())"), // the page's
            ("new Range().startContainer", "new Range().startContainer"), // the page's document itself
            ("new Range().commonAncestorContainer", "new Range().commonAncestorContainer"), // the page's document itself
            ("createDocumentType", "own.implementation.createDocumentType('html', '', '')"), // the page's
            ("createContextualFragment", "own.createRange().createContextualFragment('<p>x</p>')"), // the page's
            ("createContextualFragment().firstChild", "own.createRange().createContextualFragment('<p>x</p>').firstChild"), // the page's
            ("createContextualFragment of text", "own.createRange().createContextualFragment('text').firstChild"), // the page's
            ("createContextualFragment of nothing", "own.createRange().createContextualFragment('')"), // the page's
            ("createContextualFragment in an element", "over(box).createContextualFragment('<p>x</p>').firstChild"), // the page's
            ("createContextualFragment in a detached element", "over(own.createElement('div')).createContextualFragment('<p>x</p>').firstChild"), // the page's
            ("a template's content in one", "own.createRange().createContextualFragment('<template><p>x</p></template>').firstChild.content.firstChild"), // the page's
            ("cloneContents", "over(box).cloneContents()"), // the page's
            ("cloneContents().firstChild", "over(box).cloneContents().firstChild"), // the page's
            ("cloneContents of part of a text", "across().cloneContents().firstChild"), // the page's
            ("cloneContents of part of an element", "across().cloneContents().lastChild.firstChild"), // the page's
            ("extractContents", "over(box.cloneNode(true)).extractContents()"), // the page's
            ("extractContents().firstChild", "over(box.cloneNode(true)).extractContents().firstChild"), // the page's
            ("surroundContents", "(function (u) { over(box.cloneNode(true)).surroundContents(u); return u.firstChild; })(own.createElement('u'))"),
            ("insertNode that splits a text", "(function (c, r) { r.setStart(c.childNodes[1], 1); r.insertNode(own.createElement('u')); return c.childNodes[3]; })(box.cloneNode(true), own.createRange())"),
            ("a removed node", "(function (e) { own.body.appendChild(e); e.remove(); return e; })(own.createElement('p'))"),
            ("getRootNode of a removed node", "new Image().getRootNode()"), // the page's
        ];

        var script =
            "function filled(member) { var e = own.createElement('div'); e[member] = '<p>x</p>'; return e; }" +
            "function over(node) { var r = own.createRange(); r.selectNodeContents(node); return r; }" +
            "function across() { var r = own.createRange(); r.setStart(box.childNodes[1], 1); r.setEnd(box.childNodes[2].firstChild, 2); return r; }" +
            "say([" + string.Join(",", ways.Select(way => $"\"{way.Name}: \" + attempt(function () {{ return whose({way.Node}); }})")) + "].join('\\n'));";

        Assert.Equal(
            string.Join("\n", ways.Select(static way => way.Name + ": own")),
            Run(kind, script, frameBody: "<template id=\"template\"><p>x</p></template>"));
    }

    /// <summary>
    /// The report as it was filed: in a sandboxed frame, whose <c>parent.document</c> throws, the owner of a node that
    /// a range parses is the frame's document, and the page's text is not to be found in it.
    /// </summary>
    [Fact]
    public void ARangesNodesDoNotLeadASandboxedFrameToThePage() =>
        Assert.Equal(
            "threw SecurityError|true|null|true",
            Run(Sandboxed,
                "var node = own.createRange().createContextualFragment('<p>x</p>').firstChild;" +
                "say(attempt(function () { return parent.document.getElementById('secret').textContent; }));" +
                "say(node.ownerDocument === own); say(node.ownerDocument.getElementById('secret')); say(own.createElement('p').ownerDocument === own);"));

    /// <summary>
    /// A range's nodes are of its start node's document, not of the document whose script asks: the page's script gets
    /// the frame's from a range in the frame, and a frame's script those of a document it made.
    /// </summary>
    [Fact]
    public void ARangesNodesAreItsStartNodesDocuments()
    {
        using var session = Start(
            SameOrigin,
            "var made = own.implementation.createHTMLDocument(''), r = own.createRange(); made.body.innerHTML = '<b>x</b>'; r.selectNodeContents(made.body);" +
            "say([r.createContextualFragment('<p>x</p>').firstChild, r.cloneContents(), r.extractContents()].map(function (n) { return n.ownerDocument === made; }));");
        RunInPage(session,
            "var theirs = document.getElementById('frame').contentDocument, r = theirs.createRange(); r.selectNodeContents(theirs.getElementById('box'));" +
            "note([r.createContextualFragment('<p>x</p>').firstChild, r.cloneContents()].map(function (n) { return n.ownerDocument === theirs; }));" +
            "r.selectNodeContents(document.getElementById('secret')); note(r.cloneContents().ownerDocument === document);");

        Assert.Equal("true,true,true|true,true|true", Heard(session));
    }

    /// <summary>
    /// A script that has another document put in its frame while it runs goes on making its own document's nodes.
    /// </summary>
    [Fact]
    public void AScriptThatOutlivesItsDocumentStillMakesItsNodes() =>
        Assert.Equal(
            "own own own|own",
            Run(SameOrigin,
                "parent.document.getElementById('frame').srcdoc = '<p>next</p>';" +
                "say([new Image(), new Option('t'), new Range().startContainer].map(whose).join(' '));" +
                "say(whose(own.createRange().createContextualFragment('<p>x</p>').firstChild));"));

    /// <summary>
    /// The nodes of a document a script made are that document's, and it leads nowhere else: not to the document whose
    /// script made it, and not to the page's. A component moved there takes its shadow tree with it.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AMadeDocumentsNodesAreItsOwn(string kind) =>
        Assert.Equal(
            "true,true,true,true|true,true|true|true,true,true",
            Run(kind,
                "var html = own.implementation.createHTMLDocument('t'), xml = own.implementation.createDocument(null, 'a', own.implementation.createDocumentType('a', '', ''));" +
                "say([html.body, html.doctype, html.querySelector('title').firstChild, html.createElement('p')].map(function (n) { return n.ownerDocument === html; }));" +
                "say([xml.documentElement, xml.doctype].map(function (n) { return n.ownerDocument === xml; }));" +
                "say(html.implementation.createDocumentType('b', '', '').ownerDocument === html);" +
                "var host = own.createElement('div'), root = host.attachShadow({ mode: 'open' }); root.innerHTML = '<p>x</p>'; html.adoptNode(host);" +
                "say([host, root, root.firstChild].map(function (n) { return n.ownerDocument === html; }));"));

    /// <summary>
    /// The page's own component, written in its markup, is the page's when it has left the document, and so is a copy
    /// of what is in it: the parser's document they were made in is nobody's to see.
    /// </summary>
    [Fact]
    public void AComponentInThePagesMarkupIsThePages() =>
        Assert.Equal(
            "true,true,true|true,true,true",
            PageProbe.RunAgainst(
                "<html><body><div id=\"host\"><template shadowrootmode=\"open\"><p>x</p></template></div><div id=\"out\"></div></body></html>",
                PageUrl,
                "(function () { var host = document.getElementById('host'), root = host.shadowRoot, r = document.createRange(); r.selectNodeContents(root);" +
                " function whose() { return [root.firstChild, root.firstChild.cloneNode(true), r.cloneContents()].map(function (n) { return n.ownerDocument === document; }).join(); }" +
                " var before = whose(); host.remove(); return before + '|' + whose(); })()"));

    // ---------------------------------------------------------------- lookups

    /// <summary>
    /// A bare <c>getSelection()</c> in a frame is the frame's selection, as <c>window.getSelection()</c> is; the page's,
    /// with its text, is the page's, which a frame of its origin gets from <c>parent</c>.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin, "balance 42")]
    [InlineData(Sandboxed, "threw SecurityError")]
    public void AFramesSelectionIsItsOwn(string kind, string parents)
    {
        using var session = Start(
            kind,
            "say([getSelection() === own.getSelection(), getSelection() === window.getSelection(), '[' + getSelection() + ']', getSelection().anchorNode]);" +
            "getSelection().selectAllChildren(own.getElementById('text')); say(getSelection() + ' ' + whose(getSelection().getRangeAt(0).startContainer));" +
            "say(attempt(function () { return parent.getSelection().toString(); }));",
            pageScript: "getSelection().selectAllChildren(document.getElementById('secret'));");
        RunInPage(session, "note([getSelection() === document.getSelection(), getSelection().toString()].join(' '));");

        Assert.Equal($"true,true,[],|own own|{parents}|true balance 42", Heard(session));
    }

    /// <summary>
    /// A label finds its control by id in the document or the shadow tree it is in, and a control its labels: not the
    /// page's element of that id. A click on the label leaves the page's checkbox alone.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AFramesLabelLabelsNothingOfThePage(string kind)
    {
        using var session = Start(
            kind,
            "var get = function (id) { return own.getElementById(id); };" +
            "say([get('theirs').control, get('theirs').form].join()); get('theirs').click();" +
            "say([whose(get('ours').control), get('ours').control === get('field'), get('ours').form === get('form'), get('field').labels.length, get('field').labels[0] === get('ours')].join());" +
            "var root = own.body.appendChild(own.createElement('div')).attachShadow({ mode: 'open' }); root.innerHTML = '<label for=\"field\">in</label><input id=\"field\">';" +
            "say([root.firstChild.control === root.lastChild, root.lastChild.labels.length].join());" +
            "var loose = own.createElement('label'); loose.htmlFor = 'field'; say([loose.control, get('field').labels.length].join());",
            pageBody: "<form><input type=\"checkbox\" id=\"terms\"></form><label for=\"field\">the page's</label>",
            frameBody: "<label id=\"theirs\" for=\"terms\">x</label><form id=\"form\"><label id=\"ours\" for=\"field\">y</label><input id=\"field\"></form>");
        RunInPage(session, "note(document.getElementById('terms').checked);");

        Assert.Equal(",|own,true,true,1,true|true,1|,1|false", Heard(session));
    }

    /// <summary>
    /// An element in no document has no <c>offsetParent</c> and no <c>scrollParent()</c>, which were the page's body and
    /// root element, and one of a made document finds its own.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AnElementOutsideTheDocumentHasNoParentInTheLayout(string kind) =>
        Assert.Equal(
            "nobody nobody nobody|true|nobody",
            Run(kind,
                "var loose = own.createElement('div'); loose.innerHTML = '<p>x</p>';" +
                "say([loose.offsetParent, loose.scrollParent(), loose.firstChild.offsetParent].map(whose).join(' '));" +
                "var made = own.implementation.createDocument(null, 'a', null), child = made.documentElement.appendChild(made.createElement('p'));" +
                "say([child.offsetParent, child.scrollParent()].every(function (n) { return n === null || n.ownerDocument === made; }));" +
                "own.documentElement.remove(); say(whose(own.createElement('p').scrollParent()));"));

    /// <summary>
    /// An event at a frame's node that is in no document, or in one the script made, goes as far as the node's tree
    /// does. Its path went on to the page's document and window, whose listeners heard it.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AnEventOutsideTheDocumentDoesNotReachThePage(string kind) =>
        Assert.Equal(
            "P|P #document-fragment|IMG|BODY HTML #document|DIV BODY HTML #document window",
            Run(kind,
                "function path(node) { node.addEventListener('ping', function (e) { say(e.composedPath().map(function (n) { return n === window ? 'window' : n.nodeName; }).join(' ')); });" +
                " node.dispatchEvent(new CustomEvent('ping', { bubbles: true, composed: true })); }" +
                "path(own.createElement('p')); path(own.createRange().createContextualFragment('<p>x</p>').firstChild); path(new Image());" +
                "path(own.implementation.createHTMLDocument('').body); path(box);",
                pageScript: "document.addEventListener('ping', function (e) { note('the page heard ' + e.target.nodeName); });"));

    // ---------------------------------------------------------------- whose script

    /// <summary>
    /// The handlers of an image run as the frame's script: one the script made with <c>new Image()</c> or a range, and
    /// one in a document it made, which has no window of its own to run them in.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AnImagesHandlersRunAsTheFramesScript(string kind) =>
        Assert.Equal(
            "new Image() as the frame|a range's as the frame|a made document's as the frame",
            Run(kind,
                "function load(name, image) { image.onerror = function () { say(name + ' ' + as()); }; image.src = 'data:image/png;base64,AAAA'; }" +
                "load('new Image()', new Image()); load(\"a range's\", own.createRange().createContextualFragment('<img>').firstChild);" +
                "load(\"a made document's\", own.implementation.createHTMLDocument('').createElement('img'));"));

    /// <summary>
    /// The events the bridge fires at a frame's nodes from a task of its own run as the frame's script: the <c>load</c>
    /// of an iframe and an object in it, by listener and by attribute, and the frame's scrolls.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void WhatTheBridgeFiresInAFrameRunsAsTheFramesScript(string kind)
    {
        var heard = Run(kind,
            "function hear(name, target, type) { target.addEventListener(type, function () { say(name + ' ' + as()); }); return target; }" +
            "var iframe = hear('an iframe', own.createElement('iframe'), 'load'); iframe.srcdoc = 'x'; own.body.appendChild(iframe);" +
            "var object = hear('an object', own.createElement('object'), 'load'); object.type = 'text/html'; object.data = 'data:text/html,x'; own.body.appendChild(object);" +
            // What the attribute says is compiled in the realm's scope, which has none of the names above.
            "var attribute = own.createElement('iframe'); attribute.srcdoc = 'x'; own.body.appendChild(attribute);" +
            "attribute.setAttribute('onload', \"parent.postMessage('an onload attribute as ' + (document.getElementById('box') ? 'the frame' : 'another'), '*')\");" +
            "hear('the window scrolled', window, 'scroll'); hear('the document scrolled', own, 'scroll'); window.scrollTo(0, 20);",
            frameBody: "<div style=\"height:5000px\"></div>").Split('|');

        Assert.Equal(
            ["an iframe as the frame", "an object as the frame", "an onload attribute as the frame", "the document scrolled as the frame", "the window scrolled as the frame"],
            heard.Order(StringComparer.Ordinal));
    }

    /// <summary>The scroll of an element in a frame, and the end of a capture whose element has left the frame's document, run as the frame's script.</summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void WhatTheBridgeFiresAtAFramesElementsRunsAsTheFramesScript(string kind)
    {
        using var session = Start(
            kind,
            "var scroller = own.getElementById('scroller'), grip = own.getElementById('grip');" +
            "scroller.addEventListener('scroll', function () { say('scrolled ' + as()); }); scroller.scrollTop = 50;" +
            "grip.addEventListener('pointerdown', function (e) { grip.setPointerCapture(e.pointerId); });" +
            "grip.addEventListener('pointermove', function () { grip.remove(); });" +
            "own.addEventListener('lostpointercapture', function (e) { say('lost ' + (e.target === own) + ' ' + as()); });",
            frameBody: "<div id=\"scroller\" style=\"overflow:auto\"><div id=\"content\"></div></div><span id=\"grip\">grip</span>",
            boxes: new()
            {
                ["frame"] = new(0, 0, 400, 400),
                ["scroller"] = new(10, 10, 100, 20),
                ["content"] = new(10, 10, 100, 500),
                ["grip"] = new(10, 200, 100, 30),
            });
        Assert.Equal("scrolled as the frame", Heard(session));

        session.DispatchPointer(new PointerInput(PointerInputKind.Down, 20, 210) { Buttons = 1 });
        session.DispatchPointer(new PointerInput(PointerInputKind.Move, 25, 212) { Buttons = 1 });
        session.DispatchPointer(new PointerInput(PointerInputKind.Move, 30, 214) { Buttons = 1 });
        session.DispatchPointer(new PointerInput(PointerInputKind.Up, 30, 214));

        Assert.Equal("scrolled as the frame|lost true as the frame", Heard(session));
    }

    /// <summary>
    /// What the user's Escape changes in a frame is the host's doing, and the frame hears of it as its own script: the
    /// <c>MutationObserver</c> of the dialog it closes, and the callback of the custom element the dialog is.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void WhatTheHostChangesInAFrameIsHeardAsTheFramesScript(string kind)
    {
        using var session = Start(
            kind,
            "class Watched extends HTMLDialogElement { static get observedAttributes() { return ['open']; }" +
            " attributeChangedCallback(name, before, after) { if (after === null) say('attributeChangedCallback ' + as()); } }" +
            "customElements.define('watched-dialog', Watched, { extends: 'dialog' });" +
            "var dialog = own.querySelector('dialog'); dialog.showModal(); own.getElementById('ok').focus();" +
            "new MutationObserver(function (records) { say('MutationObserver ' + records[0].attributeName + ' ' + as()); }).observe(dialog, { attributes: true });",
            frameBody: "<dialog is=\"watched-dialog\"><button id=\"ok\">OK</button></dialog>");
        Assert.Equal(string.Empty, Heard(session));

        session.DispatchKey(new KeyboardInput(KeyboardInputKind.Down, "Escape", "Escape") { KeyCode = 27 });
        session.DispatchKey(new KeyboardInput(KeyboardInputKind.Up, "Escape", "Escape") { KeyCode = 27 });

        Assert.Equal("attributeChangedCallback as the frame|MutationObserver open as the frame", Heard(session));
    }

    /// <summary>The page's visual viewport is the one every document has here; a frame's listener on it runs as the frame's script.</summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AFramesViewportListenerRunsAsTheFramesScript(string kind)
    {
        using var session = Start(
            kind,
            "visualViewport.addEventListener('scroll', function () { say('scrolled ' + as()); });",
            pageBody: "<div id=\"pinned\" style=\"position:fixed;height:100000px\"></div>");
        RunInPage(session, "visualViewport.scale = 2; document.getElementById('pinned').scrollIntoView({ block: 'end' });");

        Assert.Equal("scrolled as the frame", Heard(session));
    }

    /// <summary>
    /// What a frame's script sets off in the page runs as the page's script, which found the frame's document in its
    /// place: a handler that notes a field's value as the field loses focus noted it in the frame that took the focus.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void WhatAFrameSetsOffInThePageRunsAsThePagesScript(string kind)
    {
        const string page =
            "function whom() { return document.getElementById('secret') ? 'the page' : 'the frame'; }" +
            "var field = document.getElementById('field'); field.focus();" +
            "field.onblur = function () { note('the field blurred as ' + whom()); };" +
            "addEventListener('blur', function () { note('the window blurred as ' + whom()); });" +
            "addEventListener('popstate', function () { note('popstate as ' + whom()); });";

        // Only a frame of the page's origin can do the second here, and it is the second of these in both.
        var hash = kind == SameOrigin ? "parent.location.hash = 'x';" : "say('no popstate');";

        Assert.Equal(
            ["the field blurred as the page", "the window blurred as the page", kind == SameOrigin ? "popstate as the page" : "no popstate"],
            Run(kind, "own.getElementById('input').focus(); " + hash,
                pageBody: "<input id=\"field\">", pageScript: page, frameBody: "<input id=\"input\">").Split('|'));
    }

    /// <summary>What the page's script sets off in a frame of its origin runs as the frame's script, by the same rule.</summary>
    [Fact]
    public void WhatThePageSetsOffInAFrameRunsAsTheFramesScript()
    {
        using var session = Start(
            SameOrigin,
            "['fullscreenchange', 'change', 'focusin'].forEach(function (type) { own.addEventListener(type, function () { say(type + ' ' + as()); }); });",
            frameBody: "<input type=\"checkbox\" id=\"check\">");
        RunInPage(session,
            "var theirs = document.getElementById('frame').contentDocument, check = theirs.getElementById('check');" +
            "check.requestFullscreen(); check.click(); check.focus();");

        Assert.Equal("fullscreenchange as the frame|change as the frame|focusin as the frame", Heard(session));
    }

    // ---------------------------------------------------------------- documents without a window

    /// <summary>
    /// The events the bridge fires from a task of its own at an element of a document the frame made run as the frame's
    /// script, for that document has no window to say whose they are.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void WhatTheBridgeFiresInAMadeDocumentRunsAsTheFramesScript(string kind)
    {
        var heard = Run(kind,
            "var made = own.implementation.createHTMLDocument('');" +
            "function add(name, types) { var e = made.body.appendChild(made.createElement(name)); types.split(' ').forEach(function (type) {" +
            " e.addEventListener(type, function () { say(name + ' ' + type + ' ' + as()); }); }); return e; }" +
            "add('details', 'toggle').open = true; var dialog = add('dialog', 'toggle close'); dialog.show(); dialog.close();" +
            "var input = add('input', 'selectionchange'); input.value = 'text'; input.select(); add('iframe', 'load').srcdoc = 'x';").Split('|');

        Assert.Equal(
            ["details toggle as the frame", "dialog close as the frame", "dialog toggle as the frame", "iframe load as the frame", "input selectionchange as the frame"],
            heard.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An iframe the frame puts anywhere but in its own document is a frame of the frame's: one in a sandboxed frame
    /// has an opaque origin of its own and cannot read the page, whatever holds it. The page's origin went to an
    /// iframe in a made document and in a fragment, and <c>parent.document</c> with it.
    /// </summary>
    [Theory]
    [InlineData("own.body")]
    [InlineData("own.implementation.createHTMLDocument('').body")]
    [InlineData("own.implementation.createHTMLDocument('').implementation.createHTMLDocument('').body")]
    [InlineData("new DocumentFragment()")]
    [InlineData("own.createRange().createContextualFragment('<div></div>').firstChild")]
    public void AnIframeASandboxedFrameMakesCannotReadThePage(string holder) =>
        Assert.Equal(
            "threw SecurityError threw SecurityError",
            Run(Sandboxed,
                "var inner = own.createElement('iframe'), attempts = ['parent', 'top'].map(function (name) {" +
                " return \"(function () { try { return \" + name + \".document.getElementById('secret').textContent; } catch (e) { return 'threw ' + e.name; } })()\"; });" +
                "inner.srcdoc = '<script>top.postMessage([' + attempts.join() + '].join(\" \"), \"*\")<\\/script>';" +
                $"({holder}).appendChild(inner); inner.contentWindow;"));

    /// <summary>
    /// A document its frame has replaced keeps its origin and gives up its window: an iframe the frame's next document
    /// puts in it has none, and loads nothing that could read the page, and an image in it stays empty, as in Chromium,
    /// which loads neither there. The image was loaded, and its handler ran as the page's script.
    /// </summary>
    [Fact]
    public void ADocumentItsFrameHasReplacedIsNotThePages()
    {
        using var session = Start(Sandboxed,
            "if (!globalThis.kept) { globalThis.kept = { body: own.body, image: own.createElement('img') }; setTimeout(function () { location.replace('about:srcdoc'); }, 0); return; }" +
            "var kept = globalThis.kept; kept.image.onload = kept.image.onerror = function () { say('an image ' + as()); };" +
            "kept.image.src = 'data:image/test,%01';" +
            "var inner = own.createElement('iframe'); inner.srcdoc = '<script>var t; try { t = parent.document.getElementById(\"secret\").textContent; } catch (e) { t = \"threw \" + e.name; } top.postMessage(t, \"*\")<\\/script>';" +
            "kept.body.appendChild(inner); say(inner.contentWindow); globalThis.measure = function () { say(kept.image.naturalWidth); };");
        session.SettleLoadWindow();
        RunInPage(session, "globalThis.measure();");

        Assert.Equal("null|0", Heard(session));
    }

    /// <summary>
    /// No event is heard in a document its frame has replaced, whoever listens and whoever sets it off, as in Chromium:
    /// one that was on its way when the document went, and those of what the frame's next document does there. An
    /// observer of that document's own script is still told.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void NoEventIsHeardInADocumentItsFrameHasReplaced(string kind) =>
        Assert.Equal(
            "an observer as the frame",
            Run(kind,
                "function hear(name, target, types) { types.split(' ').forEach(function (type) { target.addEventListener(type, function () { say(name + ' ' + type + ' ' + as()); }); }); return target; }" +
                "if (!globalThis.kept) { globalThis.kept = own.body;" +
                " var late = hear('late details', own.body.appendChild(own.createElement('details')), 'toggle');" +
                " setTimeout(function () { location.replace('about:srcdoc'); late.open = true; }, 0); return; }" +
                "var body = globalThis.kept; new MutationObserver(function (records, observer) { observer.disconnect(); say('an observer ' + as()); }).observe(body, { childList: true });" +
                "function add(name, types) { return hear(name, body.appendChild(body.ownerDocument.createElement(name)), types); }" +
                "add('details', 'toggle').open = true; var dialog = add('dialog', 'toggle close'); dialog.show(); dialog.close();" +
                "var input = add('input', 'selectionchange focus blur click change'); input.value = 'text'; input.select(); input.focus(); input.blur(); input.type = 'checkbox'; input.click();" +
                "add('iframe', 'load').srcdoc = 'x';"));

    /// <summary>
    /// The parent of an iframe in a document the frame made is the frame, not the page: its script finds the frame's
    /// document at <c>parent</c>, and the page's at <c>top</c>.
    /// </summary>
    [Fact]
    public void AnIframeInAMadeDocumentHasTheFrameForItsParent() =>
        Assert.Equal(
            "own true",
            Run(SameOrigin,
                "window.marker = 'own'; var inner = own.createElement('iframe');" +
                "inner.srcdoc = '<script>top.postMessage(parent.marker + \" \" + (parent !== top), \"*\")<\\/script>';" +
                "own.implementation.createHTMLDocument('').body.appendChild(inner); inner.contentWindow;"));

    /// <summary>
    /// An observer of the document a frame had hears nothing more once the frame shows another: the page that kept a
    /// node of it changes the node, and nobody's script runs as the page's.
    /// </summary>
    [Fact]
    public void AnObserverIsNotCalledForADocumentItsFrameHasReplaced()
    {
        using var session = Start(
            SameOrigin,
            "new MutationObserver(function () { say('heard ' + as()); }).observe(box, { childList: true }); box.append('x');");
        RunInPage(session,
            "var frame = document.getElementById('frame'), kept = frame.contentDocument.getElementById('box'); kept.append('y');" +
            "frame.srcdoc = 'next'; frame.contentWindow; kept.append('z'); note(kept.textContent.slice(-3));");

        Assert.Equal("heard as the frame|xyz|heard as the frame", Heard(session));
    }

    /// <summary>
    /// A script whose frame is given another document while it runs keeps the origin it had, where it had the page's
    /// for the rest of its run: a sandboxed one is still refused the page's storage.
    /// </summary>
    [Fact]
    public void AScriptThatOutlivesItsDocumentKeepsItsOrigin() =>
        Assert.Equal(
            "threw SecurityError|threw SecurityError",
            Run(Sandboxed,
                "var stored = function () { return attempt(function () { return localStorage.getItem('account'); }); }; say(stored()); replaceFrame(); say(stored());",
                // The page's function is a global, which every document here shares.
                pageScript: "var frameElement = document.getElementById('frame'); function replaceFrame() { frameElement.srcdoc = 'next'; } localStorage.setItem('account', 'balance 42');"));

    // ---------------------------------------------------------------- custom elements

    /// <summary>
    /// A frame's definitions are for the frame's elements: one there before the definition, one the script makes and one
    /// it parses are the class's, in the frame's document. The page's elements of the name are not handed to it, those
    /// that are there and those that come later, and nothing the page makes is of the class.
    /// </summary>
    [Theory]
    [InlineData(SameOrigin)]
    [InlineData(Sandboxed)]
    public void AFramesDefinitionIsForItsOwnElements(string kind)
    {
        using var session = Start(
            kind,
            "class Widget extends HTMLElement { constructor() { super(); say('made ' + (this.id || 'one') + ', ' + whose(this) + ' ' + as()); }" +
            " connectedCallback() { say('connected ' + (this.id || 'one')); } adoptedCallback(from) { say('adopted from ' + whose(from)); } }" +
            "customElements.define('x-widget', Widget); customElements.define('x-button', class extends HTMLButtonElement { constructor() { super(); say('a button of ' + whose(this)); } }, { extends: 'button' });" +
            "own.body.appendChild(new Widget()); box.innerHTML = '<x-widget id=\"parsed\"></x-widget>';" +
            "say([customElements.get('x-widget') === Widget, customElements.getName(Widget), own.getElementById('early') instanceof Widget].join());",
            pageBody: "<x-widget id=\"there\"></x-widget><button is=\"x-button\"></button>",
            frameBody: "<x-widget id=\"early\"></x-widget>");
        RunInPage(session,
            "document.body.insertAdjacentHTML('beforeend', '<x-widget id=\"later\"></x-widget>'); document.body.appendChild(document.createElement('x-widget'));" +
            "note([customElements.get('x-widget'), Object.getPrototypeOf(document.createElement('x-widget')) === HTMLElement.prototype].join());");

        Assert.Equal(
            "made early, own as the frame|connected early|made one, own as the frame|connected one|made parsed, own as the frame|connected parsed|true,x-widget,true|,true",
            Heard(session));
    }

    /// <summary>
    /// The page and its frame may each define a name, and a frame may again once it has loaded another document; a
    /// <c>whenDefined</c> waits for its own document's.
    /// </summary>
    [Fact]
    public void EachDocumentDefinesItsOwnNames() =>
        Assert.Equal(
            "1 PAGE of the page|1 FRAME of own|2 PAGE of the page|2 FRAME of own",
            Run(SameOrigin,
                "var load = parent.loads = (parent.loads || 0) + 1, page = parent.document;" +
                "customElements.whenDefined('x-name').then(function (defined) { var made = new defined(); say(load + ' ' + made.kind + ' of ' + whose(made)); });" +
                "var theirs = page.createElement('x-name'); say(load + ' ' + theirs.kind + ' of ' + (theirs.ownerDocument === page ? 'the page' : 'another'));" +
                "customElements.define('x-name', class extends HTMLElement { get kind() { return 'FRAME'; } });" +
                "if (load === 1) setTimeout(function () { location.reload(); }, 0);",
                pageScript: "customElements.define('x-name', class extends HTMLElement { get kind() { return 'PAGE'; } });"));
}
