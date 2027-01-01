namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A node that something takes out of the page is the same object to a script when it comes back, and to everyone who is told of it.
/// The components among them hear that they leave, once, and find the new content there.
/// </summary>
/// <remarks>
/// <para>
/// <b><c>innerHTML</c> made another object of it</b>, and so did <c>innerText</c>, <c>outerText</c> and the <c>innerHTML</c> of
/// a shadow root: without what a script had stored there, and for a component without its class. It never heard that it was gone,
/// and its timers went on.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages, but for what is freed, which a page there can't ask for.
/// </para>
/// </remarks>
public class RemovedNodeTests
{
    private const string Helpers =
        "var box = $('box'), told = [];" +
        "function same(x, y) { return x === y ? 'same ' + x.mark : 'other'; }" +
        "function all() { return [].join.call(arguments, ', '); }" +
        "function what(n) { return [].map.call(n.childNodes, function (c) { return c.id || (c.nodeType === 3 ? c.data : c.localName); }).join(' '); }" +
        // Makes a change and answers what components were told of it, and what is in the box then.
        "function go(change) { told = []; try { change(); } catch (e) { told.push('threw ' + e.name); } return told.join(', ') || 'nothing'; }";

    private const string Tree = "var b = $('b'), i = $('i'), t = b.firstChild; b.mark = 'b'; i.mark = 'i'; t.mark = 't';";

    private const string Component =
        "class X extends HTMLElement { constructor() { super(); told.push('made'); } connectedCallback() { told.push('+' + this.id); } disconnectedCallback() { told.push('-' + this.id); }" +
        " attributeChangedCallback(name, old, value) { told.push(name + '=' + value); } static get observedAttributes() { return ['y']; } } customElements.define('x-x', X);" +
        "function make(id) { var x = document.createElement('x-x'); x.id = x.mark = id; return x; }";

    private static ComponentPage Page(string script, string content = "<b id=\"b\">text<i id=\"i\"></i></b>", string more = "") =>
        new($"<div id=\"outer\"><div id=\"box\">{content}</div></div>{more}", script: Helpers + script);

    // ── It is the same node ──────────────────────────────────────────────────

    /// <summary>Whatever takes a node out, what was with it stays with it, and it is itself when it comes back.</summary>
    [Theory]
    [InlineData("box.innerHTML = '';")]
    [InlineData("box.innerHTML = '<u></u>';")]
    [InlineData("$('outer').innerHTML = '<div id=box></div>'; box = $('box');")]
    [InlineData("box.innerText = 'x';")]
    [InlineData("b.outerText = 'x';")]
    [InlineData("b.outerHTML = '<u></u>';")]
    [InlineData("box.textContent = '';")]
    [InlineData("box.replaceChildren();")]
    [InlineData("b.remove();")]
    public void ANodeThatComesBackIsTheSameOne(string takeOut)
    {
        using var page = Page(Tree + "var map = new Map([[b, 'in the map']]);");
        page.Do(takeOut);

        Assert.Equal("same t, same b, same i, true", page.Ask("all(same(b.firstChild, t), same(i.parentNode, b), same(b.querySelector('i'), i), b.contains(i))"));
        Assert.Equal("same b, same i, in the map", page.Ask("(box.append(b), all(same(box.lastChild, b), same($('i'), i), map.get($('b'))))"));
    }

    /// <summary>So it is in a shadow tree, in a template and in another document.</summary>
    [Theory]
    [InlineData("var owner = box.attachShadow({ mode: 'open' }), root = owner;")]
    [InlineData("var owner = document.createElement('template'), root = owner.content;")]
    [InlineData("var owner = document.implementation.createHTMLDocument('x').body, root = owner;")]
    public void SoItIsInEveryTree(string tree)
    {
        using var page = Page(tree + "owner.innerHTML = '<b><i></i></b>'; var b = root.firstChild, i = b.firstChild; b.mark = 'b'; i.mark = 'i'; owner.innerHTML = '';");

        Assert.Equal("same b, same b, same i", page.Ask("all(same(i.parentNode, b), (root.append(b), same(root.lastChild, b)), same(root.lastChild.firstChild, i))"));
    }

    /// <summary>What a script has put on a node, and what belongs to that, is there again.</summary>
    [Fact]
    public void WhatAScriptHasPutOnItIsStillThere()
    {
        using var page = Page(Tree + "b.kept = { a: 1 }; b.toString = function () { return 'mine'; }; var classes = b.classList, style = b.style; b.onclick = go; box.innerHTML = ''; box.append(b); var d = $('b');");

        Assert.Equal("1 mine true true true", page.Ask("[d.kept.a, d, d.classList === classes, d.style === style, d.onclick === go].join(' ')"));
    }

    /// <summary>A form that is taken out still knows its controls, and they know it.</summary>
    [Fact]
    public void AFormThatIsTakenOutStaysWhole()
    {
        using var page = Page(
            "var f = $('f'), n = $('n'), s = $('s'), o = $('o'); f.mark = 'f'; n.mark = 'n'; s.mark = 's'; o.mark = 'o'; n.value = 'typed'; s.value = '2'; box.innerHTML = '';",
            "<form id=\"f\"><input id=\"n\" name=\"n\"><select id=\"s\"><option id=\"o\">1</option><option>2</option></select></form>");

        Assert.Equal("same f, same n, same n, same o, same s", page.Ask("all(same(n.form, f), same(f.elements[0], n), same(f.n, n), same(s.options[0], o), same(o.parentNode, s))"));
        Assert.Equal("same n, typed 2", page.Ask("(box.append(f), all(same($('n'), n), $('n').value + ' ' + $('s').value))"));
    }

    /// <summary>A document that its frame shows no longer stays as it was, too, for a script that still holds something of it.</summary>
    [Fact]
    public void ADocumentThatItsFrameHasLeftStaysWhole()
    {
        using var page = Page("$('f').contentWindow;", more: "<iframe id=\"f\" srcdoc=\"<body><b><i></i></b></body>\"></iframe>");
        page.Do("d = $('f').contentDocument; body = d.body; b = body.firstChild; i = b.firstChild; body.mark = 'body'; b.mark = 'b'; i.mark = 'i';");
        page.Do("$('f').srcdoc = 'other';");

        Assert.Equal("false", page.Ask("$('f').contentDocument === d"));
        Assert.Equal("same body, same b, same i, same b, true", page.Ask("all(same(d.body, body), same(body.firstChild, b), same(b.firstChild, i), same(i.parentNode, b), b.ownerDocument === d)"));
        Assert.Equal("same b, same i", page.Ask("(box.append(b), all(same(box.lastChild, b), same(box.lastChild.firstChild, i)))"));
    }

    // ── Who is told gets the node itself ─────────────────────────────────────

    /// <summary>An event at a node that is out, or back, has the node itself as its target, and as this.</summary>
    [Fact]
    public void AnEventIsAtTheNodeItself()
    {
        using var page = Page(Tree + "b.addEventListener('x', function (e) { note(all(same(this, b), same(e.currentTarget, b), same(e.target, i))); });");
        page.Do("box.innerHTML = ''; i.dispatchEvent(new Event('x', { bubbles: true }));");
        Assert.Equal("same b, same b, same i", page.Notes());

        page.Do("document.addEventListener('x', function (e) { note('around ' + same(e.target, i)); }); box.append(b); $('i').dispatchEvent(new Event('x', { bubbles: true }));");
        Assert.Equal("same b, same b, same i, around same i", page.Notes());
    }

    /// <summary>A handler in the markup goes on with what it has kept on its element.</summary>
    [Fact]
    public void AHandlerInTheMarkupGoesOnCounting()
    {
        using var page = Page("var b = $('b');", "<b id=\"b\" onclick=\"this.n = (this.n || 0) + 1; note(this.n)\">x</b>");

        page.Do("b.click(); b.click(); box.innerHTML = ''; b.click(); box.append(b); $('b').click();");

        Assert.Equal("1, 2, 3, 4", page.Notes());
    }

    /// <summary>A field that has the focus is itself the target of the blur that its removal brings.</summary>
    [Fact]
    public void AFieldThatIsTakenOutIsTheTargetOfItsBlur()
    {
        using var page = Page("var b = $('b'); b.mark = 'b'; ['blur', 'focusout', 'focus'].forEach(function (type) { document.addEventListener(type, function (e) { note(type + ' ' + same(e.target, b)); }, true); });", "<input id=\"b\">");

        page.Do("b.focus(); box.innerHTML = '';");
        Assert.Equal("focus same b, blur same b, focusout same b", page.Notes());
        page.Do("box.append(b); $('b').focus();");
        Assert.Equal("focus same b", page.Notes());
        Assert.Equal("same b", page.Ask("same(document.activeElement, b)"));
    }

    /// <summary>An observer is given the nodes themselves.</summary>
    [Fact]
    public void AnObserverIsGivenTheNodesThemselves()
    {
        using var page = Page(Tree + "new MutationObserver(function (records) { records.forEach(function (r) { [].forEach.call(r.removedNodes, function (n) { note(same(n, b)); }); }); }).observe(box, { childList: true });");

        page.Do("box.innerHTML = '';");
        Assert.Equal("same b", page.Notes());
        page.Do("box.append(b);").Do("box.innerText = '';");
        Assert.Equal("same b", page.Notes());
    }

    // ── Components ───────────────────────────────────────────────────────────

    /// <summary>A component hears that it leaves, goes on as what it is, and hears that it is back.</summary>
    [Theory]
    [InlineData("box.innerHTML = '';")]
    [InlineData("box.innerHTML = '<u></u>';")]
    [InlineData("$('outer').innerHTML = '<div id=box></div>'; box = $('box');")]
    [InlineData("box.innerText = 'x';")]
    [InlineData("p.outerText = 'x';")]
    [InlineData("p.outerHTML = '<u></u>';")]
    [InlineData("box.textContent = '';")]
    [InlineData("box.replaceChildren();")]
    [InlineData("p.remove();")]
    public void AComponentHearsThatItLeaves(string takeOut)
    {
        using var page = Page(Component + "var p = make('p');");

        Assert.Equal("+p", page.Ask("go(function () { box.append(p); })"));
        Assert.Equal("-p", page.Ask($"go(function () {{ {takeOut} }})"));
        Assert.Equal("y=1", page.Ask("go(function () { p.setAttribute('y', 1); })"));
        Assert.Equal("+p", page.Ask("go(function () { box.append(p); })"));
        Assert.Equal("same p, true", page.Ask("all(same(box.lastChild, p), box.lastChild instanceof X)"));
    }

    // Three components, one of them in the first, and a last element. Each notes where it is, and what is in the box.
    private const string Three =
        "var on = {}; class Y extends HTMLElement { tell(w) { told.push(w + this.id + ' in ' + (this.parentNode ? this.parentNode.id || 'the root' : 'nothing') + ' [' + what(box) + ']'); if (on[w + this.id]) on[w + this.id].call(this); }" +
        " connectedCallback() { this.tell('+'); } disconnectedCallback() { this.tell('-'); } } customElements.define('y-y', Y);" +
        "box.innerHTML = '<y-y id=a><y-y id=b></y-y></y-y><y-y id=c></y-y><i id=d></i>'; var a = $('a'), c = $('c'), d = $('d');";

    /// <summary>
    /// Components hear of it once the new content is there, and what has come before what has gone: also from the last one that
    /// was there, and from inside another.
    /// </summary>
    [Theory]
    [InlineData("box.innerHTML = '<y-y id=e></y-y><p id=f></p>'", "+e in box [e f], -a in nothing [e f], -b in a [e f], -c in nothing [e f]")]
    [InlineData("box.innerHTML = ''", "-a in nothing [], -b in a [], -c in nothing []")]
    [InlineData("box.innerText = 'x'", "-a in nothing [x], -b in a [x], -c in nothing [x]")]
    [InlineData("a.outerText = 'x'", "-a in nothing [x c d], -b in a [x c d]")]
    [InlineData("a.outerHTML = '<y-y id=e></y-y>'", "+e in box [e c d], -a in nothing [e c d], -b in a [e c d]")]
    public void ComponentsFindTheNewContent(string change, string expected)
    {
        using var page = Page(Three);

        Assert.Equal(expected, page.Ask($"go(function () {{ {change}; }})"));
    }

    /// <summary>
    /// What a component does to the tree when it hears of it does not get into the setter's way, and no component ends with
    /// having heard what is no longer true.
    /// </summary>
    [Theory]
    [InlineData("c.remove();", "+e in box [e f], -a in nothing [e f], -b in a [e f], -c in nothing [e f]", "e f")]
    [InlineData("d.remove();", "+e in box [e f], -a in nothing [e f], -b in a [e f], -c in nothing [e f]", "e f")]
    [InlineData("box.append('new');", "+e in box [e f], -a in nothing [e f], -b in a [e f new], -c in nothing [e f new]", "e f new")]
    [InlineData("on = {}; box.append(this);", "+e in box [e f], -a in nothing [e f], +a in box [e f a], -b in a [e f a], +b in a [e f a], -c in nothing [e f a]", "e f a")]
    [InlineData("$('outer').append(c, d);", "+e in box [e f], -a in nothing [e f], -c in outer [e f], +c in outer [e f], -b in a [e f]", "e f")]
    [InlineData("on = {}; box.innerHTML = '<u id=g></u>';", "+e in box [e f], -a in nothing [e f], -e in nothing [g], -b in a [g], -c in nothing [g]", "g")]
    [InlineData("on = {}; $('outer').innerHTML = '';", "+e in box [e f], -a in nothing [e f], -e in box [e f], -b in a [e f], -c in nothing [e f]", "e f")]
    [InlineData("$('e').remove();", "+e in box [e f], -a in nothing [e f], -e in nothing [f], -b in a [f], -c in nothing [f]", "f")]
    [InlineData("throw new Error('no');", "+e in box [e f], -a in nothing [e f], -b in a [e f], -c in nothing [e f]", "e f")]
    public void WhatAComponentDoesMeanwhileIsNotInTheWay(string does, string expected, string left)
    {
        using var page = Page(Three + $"on['-a'] = function () {{ {does} }};");

        Assert.Equal(expected, page.Ask("go(function () { box.innerHTML = '<y-y id=e></y-y><p id=f></p>'; })"));
        Assert.Equal(left, page.Ask("what(box)"));
    }

    /// <summary>
    /// Nor does the handler of a field that loses the focus with it, which draws anew or takes something out: the setter threw
    /// then, and left the page half done.
    /// </summary>
    [Theory]
    [InlineData("box.innerHTML = '<u></u>';")]
    [InlineData("$('d').remove();")]
    [InlineData("this.remove();")]
    public void ABlurHandlerIsNotInTheWay(string does)
    {
        const string Field = "box.innerHTML = '<input id=a><i id=d></i>'; $('a').onblur = function () { told.push('blur'); this.onblur = null; ";
        using var page = Page($"function field() {{ {Field}{does} }}; $('a').focus(); }}");

        Assert.Equal("blur", page.Ask("(field(), go(function () { box.innerHTML = '<p id=e></p><p id=f></p>'; }))"));
        Assert.Equal("e f", page.Ask("what(box)"));
        Assert.Equal("blur", page.Ask("(field(), go(function () { box.innerText = 'x'; }))"));
        Assert.Equal("x", page.Ask("what(box)"));
    }

    /// <summary>What such a handler does elsewhere meanwhile is heard at once, as ever.</summary>
    [Fact]
    public void WhatABlurHandlerDoesElsewhereIsHeardAtOnce()
    {
        using var page = Page(Component + "var p = make('p'); $('b').onblur = function () { $('outer').append(p); told.push('then'); }; $('b').focus();", "<input id=\"b\">");

        Assert.Equal("+p, then", page.Ask("go(function () { box.innerHTML = '<u></u>'; })"));
    }

    /// <summary>A component that draws others when it is connected has each of them told once, and as they leave with it.</summary>
    [Theory]
    [InlineData("this.innerHTML = '<x-x id=c></x-x><p><x-x id=d></x-x></p>';", "+o, made, +c, made, +d", "-o, -c, -d")]
    [InlineData("this.append(make('c'));", "+o, made, +c", "-o, -c")]
    [InlineData("this.replaceChildren(make('c'));", "+o, made, +c", "-o, -c")]
    [InlineData("this.insertAdjacentHTML('beforeend', '<x-x id=c></x-x>');", "+o, made, +c", "-o, -c")]
    [InlineData("this.attachShadow({ mode: 'open' }).innerHTML = '<x-x id=c></x-x>';", "+o, made, +c", "-o, -c")]
    [InlineData("this.attachShadow({ mode: 'closed' }).append(make('c'));", "+o, made, +c", "-o, -c")]
    public void AComponentThatDrawsOthersHasEachToldOnce(string draws, string coming, string leaving)
    {
        using var page = Page(Component + $"customElements.define('x-o', class extends HTMLElement {{ connectedCallback() {{ told.push('+' + this.id); {draws} }} disconnectedCallback() {{ told.push('-' + this.id); }} }});");

        Assert.Equal(coming, page.Ask("go(function () { box.innerHTML = '<x-o id=o></x-o>'; })"));
        Assert.Equal(leaving, page.Ask("go(function () { box.innerHTML = ''; })"));
    }

    /// <summary>What a component takes out of itself as it leaves has left with it.</summary>
    [Fact]
    public void WhatALeavingComponentTakesOutHasLeftAsWell()
    {
        using var page = Page(Component + "customElements.define('x-o', class extends HTMLElement { connectedCallback() { this.innerHTML = '<x-x id=c></x-x>'; } disconnectedCallback() { told.push('-o'); this.innerHTML = ''; } });");

        Assert.Equal("made, +c", page.Ask("go(function () { box.innerHTML = '<x-o></x-o>'; })"));
        Assert.Equal("-o, -c", page.Ask("go(function () { box.innerHTML = ''; })"));
    }

    /// <summary>A component in the shadow tree of another element hears of that one's ways, and is made once its class is there.</summary>
    [Fact]
    public void AComponentInAShadowTreeComesAndLeavesWithIt()
    {
        using var page = Page(Component + "var host = document.createElement('div'), root = host.attachShadow({ mode: 'open' }); root.innerHTML = '<x-x id=c></x-x><p><x-z id=z></x-z></p>'; told = [];");

        Assert.Equal("+c", page.Ask("go(function () { box.append(host); })"));
        Assert.Equal("made z", page.Ask("go(function () { customElements.define('x-z', class extends HTMLElement { constructor() { super(); told.push('made ' + this.id); } }); })"));
        Assert.Equal("-c", page.Ask("go(function () { box.innerHTML = ''; })"));
    }

    /// <summary>Only what was in a document leaves one: what is moved about outside, or comes from a fragment, has nothing to hear.</summary>
    [Theory]
    [InlineData("box.append(p);", "+p")]
    [InlineData("box.prepend(p, 'x');", "+p")]
    [InlineData("$('b').replaceWith(p);", "+p")]
    [InlineData("var f = document.createDocumentFragment(); f.append(p); box.appendChild(f);", "+p")]
    [InlineData("loose.append(p); p.remove();", "nothing")]
    [InlineData("loose.append(p); loose.innerHTML = '';", "nothing")]
    [InlineData("loose.append(p); loose.textContent = '';", "nothing")]
    [InlineData("loose.append(p); box.append(loose);", "+p")]
    [InlineData("box.append(p); loose.append(p);", "+p, -p")]
    [InlineData("box.append(p); $('b').append(p);", "+p, -p, +p")]
    public void OnlyWhatWasInTheDocumentLeavesIt(string change, string expected)
    {
        using var page = Page(Component + "var p = make('p'), loose = document.createElement('div');");

        Assert.Equal(expected, page.Ask($"go(function () {{ {change} }})"));
    }

    // ── What nobody holds is freed ───────────────────────────────────────────

    /// <summary>
    /// The object of a node lives as long as the node, so nothing but the page may hold one that is gone. The bridge held whatever
    /// had an object, unless it was <c>innerHTML</c> that took it out, and knows more of these.
    /// </summary>
    [Theory]
    [InlineData("<p>x</p>", "e.addEventListener('click', function () { return e; }); e.kept = e;")]
    [InlineData("<f-f></f-f>", "e.kept = 1;")]
    [InlineData("<form><f-f name=\"n\"></f-f></form>", "e = e.firstChild; e.kept = 1;")]
    [InlineData("", "e = document.createElement('button', { is: 'f-b' }); box.append(e);")]
    [InlineData("<input>", "e.value = 'text'; e.setSelectionRange(1, 2);")]
    [InlineData("<input type=\"file\">", "e.kept = e.files;")]
    [InlineData("<dialog>x</dialog>", "e.showModal();")]
    [InlineData("<style>#none { color: red }</style>", "e.kept = document.styleSheets[document.styleSheets.length - 1];")]
    [InlineData("<p>x</p>", "new MutationObserver(function () { return e; }).observe(e, { childList: true });")]
    [InlineData("<iframe srcdoc=\"<p>x</p>\"></iframe>", "var d = e.contentDocument; var w = e; e = d.body.firstChild; e.kept = d; w.contentWindow.getSelection(); new MutationObserver(function () {}).observe(d.body, { childList: true }); w.srcdoc = 'other'; w.contentDocument;")]
    public void WhatNobodyHoldsIsFreed(string content, string use)
    {
        using var page = Page(
            "customElements.define('f-f', class extends HTMLElement { constructor() { super(); this.internals = this.attachInternals(); } static get formAssociated() { return true; } });" +
            "customElements.define('f-b', class extends HTMLButtonElement {}, { extends: 'button' });" +
            $"var refs = []; function one() {{ box.innerHTML = '{content.Replace("'", "\\'")}'; var e = box.firstChild; {use} refs.push(new WeakRef(e)); box.textContent = ''; }}");
        for (var i = 0; i < 12; i++)
            page.Do("one();");

        Assert.InRange(StillHeld(page), 0, 3);
    }

    /// <summary>Nor does the bridge hold the fields that the user has typed in.</summary>
    [Fact]
    public void FieldsThatTheUserTypedInAreFreed()
    {
        using var page = Page("var refs = [];");
        for (var i = 0; i < 12; i++)
        {
            page.Do("box.innerHTML = '<label><input id=n></label>'; $('n').focus();").Key("a");
            page.Do("$('n').blur(); refs.push(new WeakRef($('n'))); box.textContent = '';");
        }

        Assert.InRange(StillHeld(page), 0, 3);
    }

    // How many of the page's refs still lead somewhere. The last one or two may, to something that still looks back at them.
    private static int StillHeld(ComponentPage page)
    {
        // The page makes something first: Broiler.VM's machine code has a collector of its own, which runs once enough was made.
        page.Do("box.innerHTML = '<p>last</p>'; for (var i = 0, made; i < 50000; i++) made = { i: i };");
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        return int.Parse(page.Ask("refs.filter(function (ref) { return ref.deref(); }).length"));
    }
}
