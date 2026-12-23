using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a script can ask a slot, <c>assignedNodes()</c> and <c>assignedElements()</c>, and what is in one, <c>assignedSlot</c>;
/// the <c>slot</c> of an element; and the <c>slotchange</c> that tells a slot of a change.
/// </summary>
/// <remarks>
/// <b>There was none of it.</b> A component that reads what it was given by its slot stopped with a <c>TypeError</c>, one that
/// waits for a <c>slotchange</c> waited forever, and <c>element.slot = "title"</c> put an element nowhere.
/// </remarks>
public class SlotTests
{
    private const string Helpers =
        "function make(name, id, html) { var e = document.createElement(name); if (id) e.id = id; if (html) e.innerHTML = html; return e; }" +
        "function into(slot, e) { e.setAttribute('slot', slot); return e; }" +
        "function told(n) { return !n ? 'nothing' : n.nodeType === 3 ? \"'\" + n.data + \"'\" : n.nodeType === 8 ? '<!' + n.data + '>' : n.nodeType === 11 ? told(n.host) + '#' : n === document ? 'document' : n.id || n.nodeName.toLowerCase(); }" +
        "function all(nodes) { return [].map.call(nodes, told).join(' ') || '-'; }" +
        "function thrown(f) { try { return all(f()); } catch (e) { return e.name; } }" +
        // A component that a script makes.
        "function component(id, tree, light, mode) { var c = make('x-c', id, light), root = c.attachShadow({ mode: mode || 'open' }); if (mode === 'closed') closedRoots.push(root); root.innerHTML = tree; return c; }" +
        // Each slotchange that comes by one of these is noted, with what its slot has by then.
        "function hear() { [].forEach.call(arguments, function (e) { e.addEventListener('slotchange', function (v) { note(told(e) + (v.target === e ? '' : ' of ' + told(v.target)) + ': ' + all(v.target.assignedNodes())); }); }); }";

    /// <summary>A page with <paramref name="component"/>, an expression, in it, called <c>c</c>.</summary>
    private static ComponentPage Page(string component, string script = "") =>
        new("<div id=\"stage\"></div>", script: $"{Helpers}var c = {component}; document.getElementById('stage').append(c);{script}");

    /// <summary>A component with the slots <c>s</c>, and <c>n</c> of that name. In them are <c>a</c> and <c>b</c>.</summary>
    private const string Two = "component('c', '<slot id=\"s\"></slot><slot id=\"n\" name=\"n\"></slot>', '<i id=\"a\"></i><i id=\"b\" slot=\"n\"></i>')";

    /// <summary>
    /// It answers the elements and texts for it, in their order, and no comment. Of two slots with a name the first one gets
    /// all, and what asks for a slot there is none of is in none.
    /// </summary>
    [Fact]
    public void ASlotAnswersWhatIsAssignedToIt()
    {
        using var page = Page(
            "component('c', '<slot id=\"s\"><u></u></slot><slot id=\"n\" name=\"n\"></slot><slot id=\"n2\" name=\"n\"></slot><slot id=\"e\" name=\"e\"></slot>'," +
            " ' <i id=\"a\"></i>one<!--no--><i id=\"b\" slot=\"n\"></i>two<i id=\"d\" slot=\"nowhere\"></i><i id=\"e1\" slot=\"n\"></i>')");

        Assert.Equal("' ' a 'one' 'two'", page.Ask("all($('s').assignedNodes())"));
        Assert.Equal("a", page.Ask("all($('s').assignedElements())"));
        Assert.Equal("b e1 / - / -", page.Ask("['n', 'n2', 'e'].map(id => all($(id).assignedNodes())).join(' / ')"));
        Assert.Equal("true true false 0 0", page.Ask("[$('s').assignedNodes()[1] === $('a'), Array.isArray($('s').assignedElements()), $('s').assignedNodes() === $('s').assignedNodes(), $('s').assignedNodes.length, $('s').assignedElements.length].join(' ')"));
        Assert.Equal("false", page.Ask("'assignedNodes' in $('a')"));
        Assert.Equal("a / b e1", page.Do("$('n').name = 'x'; $('s').remove(); c.shadowRoot.append(make('slot', 's2'));").Ask("all($('s2').assignedElements()) + ' / ' + all($('n2').assignedNodes())"));
    }

    /// <summary>
    /// Flattened, it answers what it shows: its own content when nothing is for it, and what a slot shows that is in it.
    /// A slot that is in no shadow tree is an element like any other.
    /// </summary>
    [Fact]
    public void FlattenedItAnswersWhatItShows()
    {
        using var page = Page("component('c', '<x-i id=\"i\"><slot id=\"o\"></slot><b id=\"own\"></b></x-i>', '<slot id=\"p\"><i id=\"q\"></i></slot>t')",
            "$('i').attachShadow({ mode: 'open' }).innerHTML = '<slot id=\"in\"><u id=\"f\"></u>text<!--no--></slot>'; function both(id) { return all($(id).assignedNodes()) + ' / ' + all($(id).assignedNodes({ flatten: true })); }");

        Assert.Equal("o own / p 't' own", page.Ask("both('in')"));
        Assert.Equal("p 't' / p 't'", page.Ask("both('o')"));
        Assert.Equal("- / -", page.Ask("both('p')"));
        Assert.Equal("o own / own", page.Do("c.textContent = '';").Ask("both('in')"));
        Assert.Equal("o own / g 'x' own", page.Do("$('o').innerHTML = '<u id=\"g\"></u>x<!--no-->';").Ask("both('in')"));
        Assert.Equal("o / -", page.Do("$('own').remove(); $('o').textContent = '';").Ask("both('in')"));
        Assert.Equal("- / f 'text'", page.Do("$('o').remove();").Ask("both('in')"));
        Assert.Equal("f", page.Ask("all($('in').assignedElements({ flatten: true }))"));
    }

    /// <summary>The option is one of an object, and only an object or nothing is taken for that.</summary>
    [Theory]
    [InlineData("undefined", "-")]
    [InlineData("null", "-")]
    [InlineData("{}", "-")]
    [InlineData("{ flatten: false }", "-")]
    [InlineData("{ flatten: '' }", "-")]
    [InlineData("{ flatten: 1 }", "f")]
    [InlineData("{ flatten: 'no' }", "f")]
    [InlineData("{ flatten: 0n }", "-")]
    [InlineData("5", "TypeError")]
    [InlineData("'flatten'", "TypeError")]
    [InlineData("{ get flatten() { throw new RangeError('no'); } }", "RangeError")]
    public void ItTakesOneOption(string options, string answer)
    {
        using var page = Page("component('c', '<slot id=\"s\"><u id=\"f\"></u></slot>', '')");

        Assert.Equal($"{answer} {answer}", page.Ask($"thrown(() => $('s').assignedNodes({options})) + ' ' + thrown(() => $('s').assignedElements({options}))"));
    }

    /// <summary>An element and a text know the slot they are in, unless its tree is closed. A comment is in none.</summary>
    [Fact]
    public void WhatIsInASlotKnowsIt()
    {
        using var page = Page("component('c', '<slot id=\"s\"><u id=\"f\"></u></slot><slot id=\"n\" name=\"n\"></slot>', '<i id=\"a\"><b id=\"deep\"></b></i>text<!--no--><i id=\"b\" slot=\"n\"></i><i id=\"d\" slot=\"nowhere\"></i>')",
            "var shut = component('k', '<slot></slot>', '<i></i>text', 'closed');");

        Assert.Equal("s s n", page.Ask("[$('a'), c.childNodes[1], $('b')].map(n => told(n.assignedSlot)).join(' ')"));
        Assert.Equal("nothing nothing nothing nothing", page.Ask("[$('deep'), $('d'), $('f'), c].map(n => told(n.assignedSlot)).join(' ')"));
        Assert.Equal("true false", page.Ask("('assignedSlot' in document.createTextNode('x')) + ' ' + ('assignedSlot' in c.childNodes[2])"));
        Assert.Equal("null null 'text'", page.Ask("shut.firstChild.assignedSlot + ' ' + shut.lastChild.assignedSlot + ' ' + all(closedRoots[0].firstChild.assignedNodes().slice(1))"));
        Assert.Equal("s", page.Do("$('a').assignedSlot = null;").Ask("told($('a').assignedSlot)"));
    }

    /// <summary><c>slot</c> is the attribute of that name. An element that gets another one is in another slot, and has its style from there.</summary>
    [Fact]
    public void AnElementIsPutIntoASlotByItsName()
    {
        using var page = Page("component('c', '<style>slot[name]::slotted(i) { display: flex } slot:not([name])::slotted(i) { display: grid }</style><slot id=\"s\"></slot><slot id=\"n\" name=\"n\"></slot>', '<i id=\"a\"></i>')",
            "function where() { return [$('a').slot || '-', $('a').getAttribute('slot'), told($('a').assignedSlot), getComputedStyle($('a')).display].join(' '); }");

        Assert.Equal("-  s grid", page.Ask("where()"));
        Assert.Equal("n n n flex", page.Do("$('a').slot = 'n';").Ask("where()"));
        Assert.Equal("null null nothing", page.Do("$('a').slot = null;").Ask("where().split(' ', 3).join(' ')"));
        Assert.Equal("true q", page.Ask("(function () { var g = document.createElementNS('http://www.w3.org/2000/svg', 'g'); g.slot = 'q'; return ('slot' in Element.prototype) + ' ' + g.getAttribute('slot'); })()"));
    }

    /// <summary>
    /// What it is mostly for: a component that listens from its constructor on is told of what it was given first, and
    /// can read it when it comes into the page.
    /// </summary>
    [Fact]
    public void AComponentIsToldOfWhatItIsGivenFirst()
    {
        using var page = new ComponentPage("<div id=\"stage\"><x-late id=\"l\"><i id=\"a\"></i>t</x-late></div>", script: Helpers +
            "class Own extends HTMLElement { constructor() { super(); this.attachShadow({ mode: 'open' }).innerHTML = '<slot id=\"s\"></slot>'; this.read = this.shadowRoot.firstChild; hear(this.read); }" +
            " connectedCallback() { note('connected: ' + all(this.read.assignedNodes())); } }");

        page.Do("customElements.define('x-late', class extends Own {}); customElements.define('x-early', class extends Own {}); note('defined');");
        Assert.Equal("connected: a 't', defined, s: a 't'", page.Notes());
        page.Do("var e = document.createElement('x-early'); e.append('x'); note('filled'); $('stage').append(e); note('in the page');");
        Assert.Equal("filled, connected: 'x', in the page, s: 'x'", page.Notes());
        page.Do("var e = document.createElement('x-early'); $('stage').append(e); note('in the page');");
        Assert.Equal("connected: -, in the page", page.Notes());
    }

    /// <summary>
    /// A slot is told when what is assigned to it changes: by what comes to the component and goes, by the name that asks for,
    /// and by the slots there are. Whatever is undone at once counts, too. What is in no slot does not.
    /// </summary>
    [Theory]
    [InlineData("c.append(make('i', 'd'))", "s: a d")]
    [InlineData("c.prepend('text')", "s: 'text' a")]
    [InlineData("c.append(make('i', 'd'), into('n', make('i', 'e')))", "s: a d, n: b e")]
    [InlineData("$('a').remove()", "s: -")]
    [InlineData("$('a').replaceWith(make('i', 'd'), 'x')", "s: d 'x'")]
    [InlineData("c.textContent = ''", "s: -, n: -")]
    [InlineData("c.innerHTML = '<i id=\"d\"></i>'", "s: d, n: -")]
    [InlineData("$('stage').append($('b'))", "n: -")]
    [InlineData("var d = make('i', 'd'); c.append(d); d.remove()", "s: a")]
    [InlineData("c.append($('a'))", "s: a")]
    [InlineData("c.append(document.createComment('d'))", "")]
    [InlineData("c.append(into('nowhere', make('i', 'd')))", "")]
    [InlineData("$('a').textContent = 'text'; $('a').id = 'a2'", "")]
    [InlineData("$('a').slot = 'n'", "s: -, n: a b")]
    [InlineData("$('b').removeAttribute('slot')", "n: -, s: a b")]
    [InlineData("$('b').setAttribute('slot', 'nowhere')", "n: -")]
    [InlineData("$('b').slot = 'n'", "")]
    [InlineData("$('a').slot = ''", "s: a")]
    [InlineData("$('n').name = 'other'", "n: -")]
    [InlineData("$('s').name = 'n'", "s: b, n: -")]
    [InlineData("$('s').remove()", "s: -")]
    [InlineData("root.append($('s'))", "s: a")]
    [InlineData("root.append(more)", "")]
    [InlineData("root.prepend(more)", "more: a, s: -")]
    [InlineData("root.append(more); $('s').remove()", "s: -, more: a")]
    [InlineData("var p = make('p'); p.append(more, $('n')); root.prepend(p)", "n: b, more: a, s: -")]
    [InlineData("root.replaceChildren(more)", "s: -, n: -, more: a")]
    public void ASlotIsToldWhenWhatIsAssignedToItChanges(string change, string heard)
    {
        using var page = Page(Two);
        page.Do("root = c.shadowRoot; more = make('slot', 'more'); hear($('s'), $('n'), more);").Notes();

        Assert.Equal(heard, page.Do(change + ";").Notes());
    }

    /// <summary>One that nothing is assigned to is told when its own content changes, and no slot in the page is told of anything.</summary>
    [Fact]
    public void ASlotIsToldOfItsOwnContentWhileItShowsThat()
    {
        using var page = Page("component('c', '<slot id=\"s\"></slot>', '')", "var bare = make('slot', 'bare'); $('stage').append(bare);");
        page.Do("hear($('s'), bare);").Notes();

        Assert.Equal("s: -", page.Do("$('s').append(make('b'));").Notes());
        Assert.Equal("", page.Do("$('s').append(document.createComment('no')); $('s').firstChild.append('deeper');").Notes());
        Assert.Equal("s: -", page.Do("$('s').textContent = '';").Notes());
        Assert.Equal("s: 'x'", page.Do("c.append('x');").Notes());
        Assert.Equal("", page.Do("$('s').append(make('b')); bare.append(make('b')); bare.name = 'x'; bare.remove();").Notes());
    }

    /// <summary>Each slot is told once of all that a script does, in the order in which they first changed.</summary>
    [Fact]
    public void EachIsToldOnceInTheOrderOfTheFirstChange()
    {
        using var page = Page("component('c', '<slot id=\"x\" name=\"x\"></slot><slot id=\"y\" name=\"y\"></slot><slot id=\"s\"></slot>', '')", "var d = component('d', '<slot id=\"t\"></slot>', ''); $('stage').append(d);");
        page.Do("hear($('x'), $('y'), $('s'), $('t'));").Notes();

        Assert.Equal("t: '1' '4', s: '2', y: i1, x: i2", page.Do("d.append('1'); c.append('2'); c.append(into('y', make('i', 'i1'))); c.append(into('x', make('i', 'i2'))); d.append('4');").Notes());
        Assert.Equal("x: -, t: '1' '4' '5', s: -, y: -", page.Do("c.append(into('x', make('i', 'i3'))); d.append('5'); c.textContent = '';").Notes());
    }

    /// <summary>A slot that comes into a slot of another component is told before that one, and after it when it goes.</summary>
    [Fact]
    public void ASlotInASlotIsToldInItsTurn()
    {
        using var page = Page("component('c', '<x-i id=\"i\"></x-i>', 'x')", "$('i').attachShadow({ mode: 'open' }).innerHTML = '<slot id=\"in\"></slot>'; var o = make('slot', 'o');");
        page.Do("hear($('in'), o);").Notes();

        Assert.Equal("o: 'x', in of o: 'x', in: o", page.Do("$('i').append(o);").Notes());
        Assert.Equal("in: -, o: -", page.Do("o.remove();").Notes());
    }

    /// <summary>It is told in a microtask, at the place of the first change among the promises, and of a change that a listener makes in another.</summary>
    [Fact]
    public void ItIsToldInAMicrotask()
    {
        using var page = Page(Two);
        page.Do("hear($('s'), $('n'));").Notes();

        page.Do("Promise.resolve().then(() => note('before')); c.append('1'); Promise.resolve().then(() => note('after')); c.append('2'); queueMicrotask(() => note('last')); note('done');");
        Assert.Equal("done, before, s: a '1' '2', after, last", page.Notes());
        page.Do("setTimeout(() => note('timeout'), 0); Promise.resolve().then(() => { c.append('3'); Promise.resolve().then(() => note('inner')); note('changed'); });");
        Assert.Equal("changed, s: a '1' '2' '3', inner, timeout", page.Notes());
        page.Do("c.textContent = '';").Notes();
        page.Do("$('s').addEventListener('slotchange', () => { if (c.childNodes.length < 3) c.append(String(c.childNodes.length)); }); c.append('0');");
        Assert.Equal("s: '0', s: '0' '1', s: '0' '1' '2'", page.Notes());
    }

    /// <summary>It bubbles in its shadow tree and not out of it, but to a slot that the one it is at is in. There is nothing to prevent.</summary>
    [Fact]
    public void TheEventStaysInTheComponent()
    {
        using var page = Page("component('c', '<x-i id=\"i\"><slot id=\"o\"></slot></x-i>', '')", "$('i').attachShadow({ mode: 'open' }).innerHTML = '<slot id=\"in\"></slot>';");
        page.Do("hear($('o'), $('in'), $('i').shadowRoot, $('i'), c.shadowRoot, c, $('stage'), document); $('o').addEventListener('slotchange', e => note([e.type, e.bubbles, e.composed, e.cancelable, e.isTrusted, e.constructor === Event, e.eventPhase, all(e.composedPath())].join(' ')));").Notes();

        Assert.Equal("o: 'x', slotchange true false false true true 2 o in i# i c#, in of o: 'x', i# of o: 'x', i of o: 'x', c# of o: 'x'", page.Do("c.append('x');").Notes());
        Assert.Equal("in: o b, i# of in: o b", page.Do("$('i').append(make('b'));").Notes());
    }

    /// <summary>It has a handler as well: of an element, by its property or its attribute, and of a shadow root.</summary>
    [Fact]
    public void ItHasAHandler()
    {
        using var page = Page("component('c', '<slot id=\"s\"></slot><slot id=\"n\" name=\"n\" onslotchange=\"note(\\'attribute \\' + this.id + \\' \\' + event.type)\"></slot>', '')");

        Assert.Equal("attribute n slotchange", page.Do("c.append(into('n', make('i')));").Notes());
        page.Do("$('s').onslotchange = function (e) { note('property ' + this.id + ' ' + (e.target === this)); }; c.shadowRoot.onslotchange = e => note('root ' + e.target.id); c.append('x');");
        Assert.Equal("property s true, root s", page.Notes());
        page.Do("$('s').onslotchange = null; c.append('y');");
        Assert.Equal("root s", page.Notes());
        Assert.Equal("null function true true true", page.Ask("[String($('s').onslotchange), typeof $('n').onslotchange, 'onslotchange' in document.body, 'onslotchange' in document, 'onslotchange' in window].join(' ')"));
    }

    /// <summary>It does not leave its component. A slot that has left that for the page is heard there, by the window as well.</summary>
    [Fact]
    public void TheWindowHearsASlotThatIsInThePage()
    {
        using var page = Page("component('c', '<slot id=\"s\"></slot>', 'x')", "var s = $('s'); addEventListener('slotchange', e => note(e.target.id));");

        Assert.Equal("", page.Do("c.append('y');").Notes());
        Assert.Equal("s", page.Do("$('stage').append(s);").Notes());
    }

    /// <summary>A listener that throws keeps nobody else from being told.</summary>
    [Fact]
    public void AListenerThatThrowsKeepsNobodyFromBeingTold()
    {
        using var page = Page(Two);
        page.Do("$('s').addEventListener('slotchange', () => { throw new Error('no'); }); hear($('s'), $('n'));").Notes();

        Assert.Equal("s: a d, n: b e", page.Do("c.append(make('i', 'd'), into('n', make('i', 'e')));").Notes());
    }

    /// <summary>A component that is written in the page is told of what its host gets later, and not of what that came with.</summary>
    [Fact]
    public void AComponentInTheMarkupIsToldOfLaterChanges()
    {
        using var page = new ComponentPage($"<x-c id=\"c\">{Tree("<slot id=\"s\"></slot><slot id=\"n\" name=\"n\"></slot>")}<i id=\"a\"></i><i id=\"b\" slot=\"n\"></i></x-c>", script: Helpers + "hear($('s'), $('n')); note(all($('s').assignedNodes()));");

        Assert.Equal("a", page.Notes());
        Assert.Equal("s: a d", page.Do("$('c').append(make('i', 'd'));").Notes());
        Assert.Equal("n: -, s: a b d", page.Do("$('b').removeAttribute('slot');").Notes());
        Assert.Equal("s: -", page.Do("$('c').textContent = '';").Notes());
    }

    /// <summary>In a tree whose slots a script is to fill by itself, nothing is assigned by name.</summary>
    [Fact]
    public void NothingIsAssignedByNameWhereAScriptDoesThat()
    {
        using var page = new ComponentPage("<x-c id=\"c\"><i id=\"a\"></i></x-c>", script: Helpers +
            "var c = $('c'); c.attachShadow({ mode: 'open', slotAssignment: 'manual' }).innerHTML = '<slot id=\"s\"></slot>'; hear($('s'));");

        Assert.Equal("- nothing", page.Ask("all($('s').assignedNodes()) + ' ' + told($('a').assignedSlot)"));
        Assert.Equal("", page.Do("c.append('x'); $('a').remove();").Notes());
    }

    /// <summary>In a frame, a listener is the frame's script.</summary>
    [Fact]
    public void InAFrameTheListenerIsTheFramesScript()
    {
        using var page = new ComponentPage(
            "<iframe id=\"f\" srcdoc=\"<body id='inner'><x-c id='g'><i></i></x-c><script>var g = document.getElementById('g'), tree = g.attachShadow({ mode: 'open' }), found = [];" +
            " tree.innerHTML = '<slot></slot>'; tree.firstChild.addEventListener('slotchange', function () { found.push(document.body.id + this.assignedElements().length); });</script></body>\"></iframe>",
            script: "$('f').contentWindow;");

        Assert.Equal("inner1", page.Ask("$('f').contentWindow.found.join(' ')"));
        Assert.Equal("inner1 inner2", page.Do("var d = $('f').contentDocument; d.getElementById('g').append(d.createElement('i'));").Ask("$('f').contentWindow.found.join(' ')"));
    }

    /// <summary>A frame that changes a component of the page and then goes elsewhere takes nothing with it: that change is told of, and the next.</summary>
    [Fact]
    public void AFrameThatGoesElsewhereSilencesNobody()
    {
        using var page = new ComponentPage(
            "<div id=\"stage\"></div><iframe id=\"f\" srcdoc=\"<body><script>function go() { setTimeout(function () { parent.c.append('x'); parent.document.getElementById('f').srcdoc = 'other'; }, 0); }</script></body>\"></iframe>",
            script: Helpers + "var c = component('c', '<slot id=\"s\"></slot>', ''); $('stage').append(c); hear($('s')); $('f').contentWindow;");

        Assert.Equal("s: 'x'", page.Do("$('f').contentWindow.go();").Notes());
        Assert.Equal("s: 'x' 'y'", page.Do("c.append('y');").Notes());
    }

    /// <summary>A strip of tabs that makes its buttons from what it is given, and shows them again when there is one more.</summary>
    [Fact]
    public void AComponentFollowsWhatItIsGiven()
    {
        using var page = new ComponentPage("<x-tabs id=\"t\"> <p title=\"one\"></p> <p title=\"two\"></p> </x-tabs><button id=\"add\">x</button>", "add 0,100,50,20",
            "customElements.define('x-tabs', class extends HTMLElement { constructor() { super(); const root = this.attachShadow({ mode: 'open' }); root.innerHTML = '<nav></nav><slot></slot>'; const [nav, slot] = root.children;" +
            " slot.addEventListener('slotchange', () => { nav.replaceChildren(...slot.assignedElements().map(p => { const b = document.createElement('button'); b.textContent = p.title; return b; })); note([...nav.children].map(b => b.textContent).join('|')); }); } });" +
            "$('add').addEventListener('click', () => $('t').append(Object.assign(document.createElement('p'), { title: 'three' })));");

        Assert.Equal("one|two", page.Notes());
        Assert.Equal("one|two|three", page.Click(10, 110).Notes());
        Assert.Equal("two|three", page.Do("$('t').querySelector('p').remove();").Notes());
    }
}
