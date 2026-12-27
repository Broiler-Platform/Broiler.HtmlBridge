using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>replaceChildren</c> of a shadow root, of a document fragment and of an element: every child goes, and what it is
/// given comes, in one step.
/// </summary>
/// <remarks>
/// <b>Only elements had it</b>, so that a component which draws itself by <c>this.shadowRoot.replaceChildren(…)</c>
/// stopped with a <c>TypeError</c>. And an element that was given itself, or what it is in, never came back: the page
/// stood still for good. It is one method for all three now.
/// </remarks>
public class ReplaceChildrenTests
{
    /// <summary>
    /// <c>fresh()</c> makes the target <c>T</c>, with <c>k1</c>, a text and <c>k2</c>, in which <c>k3</c> is. In the page, in <c>stage</c>,
    /// are <c>p1</c>, <c>p2</c> and what the target is in, <c>around</c>. <c>G</c> is a fragment with <c>g1</c> and <c>g2</c>.
    /// </summary>
    private const string Target =
        "var stage, around, T, G, p1, p2, k1, k2, k3;" +
        "function make(name, id, html) { var e = document.createElement(name); if (id) e.id = id; if (html) e.innerHTML = html; return e; }" +
        "function told(n) { return !n ? 'nothing' : n === T ? 'T' : n === document ? 'document' : n.nodeType === 3 ? \"'\" + n.data + \"'\" : n.nodeType === 8 ? '<!' + n.data + '>' : n.id || n.nodeName.toLowerCase(); }" +
        "function inside(n) { return [].map.call(n.childNodes, told).join(' ') || '-'; } function where() { return [].map.call(arguments, function (n) { return told(n.parentNode); }).join(' '); }" +
        "function fresh(html) { if (!stage) document.body.insertBefore(stage = make('div', 'stage'), document.body.firstChild); stage.textContent = '';" +
        " stage.append(p1 = make('b', 'p1'), p2 = make('b', 'p2')); G = document.createDocumentFragment(); G.append(make('s', 'g1'), 'g', make('s', 'g2'));" +
        " if (kind === 'fragment') { T = document.createDocumentFragment(); around = stage; }" +
        " else { stage.append(around = make('x-c', 'around', '<b id=\"light\"></b>')); T = kind === 'shadow root' ? around.attachShadow({ mode: 'open' }) : around.appendChild(make('p', 'e')); }" +
        " var from = make('div', '', html || '<i id=\"k1\"></i>txt<i id=\"k2\"><span id=\"k3\"></span></i>'); while (from.firstChild) T.appendChild(from.firstChild);" +
        " k1 = T.querySelector('#k1'); k2 = T.querySelector('#k2'); k3 = T.querySelector('#k3'); }" +
        "function thrown(f) { try { f(); return ''; } catch (e) { return e.name + ', '; } }" +
        // What is in a fresh target after it was given what args() answers.
        "function after(args) { fresh(); return thrown(function () { T.replaceChildren.apply(T, args()); }) + inside(T); }" +
        "function style(css) { var e = make('style'); e.textContent = css; return e; } function display(e) { return getComputedStyle(e).display; }";

    private static ComponentPage Page(string kind, string body = "", string script = "", string head = "") =>
        new(body, script: $"var kind = '{kind}';{Target}{script}", head: head);

    /// <summary>What was in it is out, and the arguments are in it, in their order. What is no node is taken for a text.</summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("fragment")]
    [InlineData("element")]
    public void EveryChildGoesAndWhatItIsGivenComes(string kind)
    {
        using var page = Page(kind);

        Assert.Equal("- nothing", page.Ask("after(() => []) + ' ' + where(k1)"));
        Assert.Equal("'new'", page.Ask("after(() => ['new'])"));
        Assert.Equal("'5' 'null' 'undefined' 'true' 'text' '1,2' ''", page.Ask("after(() => [5, null, undefined, true, { toString: () => 'text' }, [1, 2], ''])"));
        Assert.Equal("p2 'x' p1 <!c>, T T", page.Ask("after(() => [p2, 'x', p1, document.createComment('c')]) + ', ' + where(p1, p2)"));
        Assert.Equal("k2 k1", page.Ask("after(() => [k2, k1])"));
        Assert.Equal("k3 k2, T T -", page.Ask("after(() => [k3, k2]) + ', ' + where(k3, k2) + ' ' + inside(k2)"));
        Assert.Equal("k1 'txt' k2", page.Ask("after(() => T.childNodes)"));
        Assert.Equal("p2 p1", page.Ask("after(() => [p1, p2, p1])"));
        Assert.Equal("'x' g1 'g' g2 p1, -", page.Ask("after(() => ['x', G, p1]) + ', ' + inside(G)"));
        Assert.Equal("undefined 0 replaceChildren", page.Ask("(fresh(), [String(T.replaceChildren('x')), T.replaceChildren.length, T.replaceChildren.name].join(' '))"));
    }

    /// <summary>A shadow root or a fragment stands for what is in it, also when it is the target itself.</summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("fragment")]
    public void AFragmentThatIsGivenItselfKeepsItsChildren(string kind)
    {
        using var page = Page(kind);

        Assert.Equal("k1 'txt' k2", page.Ask("after(() => [T])"));
        Assert.Equal("'x' k1 'txt' k2", page.Ask("after(() => ['x', T])"));
        Assert.Equal("o1 o2, -", page.Ask("(function () { var o = make('x-o').attachShadow({ mode: 'closed' }); o.innerHTML = '<b id=o1></b><b id=o2></b>'; return after(() => [o]) + ', ' + inside(o); })()"));
    }

    /// <summary>
    /// What the target is in can't go into it: neither the host of a shadow tree nor what that is in, nor a template into its
    /// own content. A document and its type go nowhere. The target keeps its children, and the page goes on.
    /// </summary>
    [Theory]
    [InlineData("shadow root", "[around]")]
    [InlineData("shadow root", "[stage]")]
    [InlineData("shadow root", "[document.body]")]
    [InlineData("shadow root", "[document]")]
    [InlineData("shadow root", "[document.doctype]")]
    [InlineData("element", "[T]")]
    [InlineData("element", "[around]")]
    [InlineData("element", "[document.body]")]
    [InlineData("element", "[document]")]
    [InlineData("element", "[document.doctype]")]
    [InlineData("fragment", "[document]")]
    [InlineData("fragment", "[document.doctype]")]
    public void WhatItIsInCannotComeIn(string kind, string args)
    {
        using var page = Page(kind);

        Assert.Equal("HierarchyRequestError, k1 'txt' k2", page.Ask($"after(() => {args})"));
        Assert.Equal("true document stage 'txt'", page.Ask("[!!document.doctype, where(document.documentElement), where(p1), T.textContent && \"'\" + T.textContent + \"'\"].join(' ')"));
        Assert.Equal("inline", page.Ask("display(p1)"));
    }

    /// <summary>The same for what is further in: in another component in there, in an element in it, in a template.</summary>
    [Theory]
    [InlineData("shadow root", "k3", "around")]
    [InlineData("shadow root", "k3", "k2")]
    [InlineData("shadow root", "k3.attachShadow({ mode: 'closed' })", "k3")]
    [InlineData("shadow root", "k3.attachShadow({ mode: 'closed' })", "around")]
    [InlineData("shadow root", "(T.append(x), x.content)", "around")]
    [InlineData("element", "k3", "k2")]
    [InlineData("fragment", "k3", "k2")]
    [InlineData("fragment", "x.content", "x")]
    [InlineData("fragment", "x.content.firstChild", "x")]
    [InlineData("fragment", "x.content.firstChild.attachShadow({ mode: 'open' })", "x")]
    [InlineData("fragment", "x.content", "stage")]
    [InlineData("fragment", "x.content.firstChild", "outer")]
    public void NorCanItFurtherIn(string kind, string target, string node)
    {
        const string templates = "var x = make('template', 'x', '<span id=\"in\"></span>'), outer = make('template', 'outer'); stage.append(outer);";
        using var page = Page(kind);

        page.Do($"fresh(); {templates} {(node == "outer" ? "outer.content" : "stage")}.append(x); var place = {node}.parentNode, target = {target}; " +
                $"note(thrown(() => target.replaceChildren({node})) + ({node}.parentNode === place) + ' ' + !!stage.cloneNode(true) + ' ' + display(p1));");
        Assert.Equal("HierarchyRequestError, true true inline", page.Notes());
    }

    /// <summary>One that can't go in stays where it is. Of several, all have left their places when one of them can't.</summary>
    [Theory]
    [InlineData("shadow root", "around", "stage")]
    [InlineData("fragment", "document", "nothing")]
    [InlineData("element", "document.doctype", "document")]
    public void OfSeveralAllHaveLeftTheirPlacesWhenOneIsRefused(string kind, string refused, string place)
    {
        using var page = Page(kind);

        Assert.Equal($"HierarchyRequestError, k1 'txt' k2, {place}", page.Ask($"after(() => [{refused}]) + ', ' + where({refused})"));
        Assert.Equal("HierarchyRequestError, k1 'txt' k2, nothing nothing", page.Ask($"after(() => [p1, {refused}, p2]) + ', ' + where(p1, p2)"));
    }

    /// <summary>All arguments are read before anything moves, and one that can't be made a string throws.</summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("fragment")]
    public void AnArgumentThatThrowsLeavesEverythingWhereItIs(string kind)
    {
        using var page = Page(kind);

        Assert.Equal("TypeError, k1 'txt' k2, stage", page.Ask("after(() => [p1, Symbol('x')]) + ', ' + where(p1)"));
        Assert.Equal("RangeError, k1 'txt' k2, stage", page.Ask("after(() => [p1, { toString() { throw new RangeError('no'); } }]) + ', ' + where(p1)"));
    }

    /// <summary>
    /// The components that go are told first, then those that come, and both find the new children there: it is one change,
    /// and not one for each child.
    /// </summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("element")]
    public void ComponentsAreToldWhenAllOfItIsDone(string kind)
    {
        using var page = Page(kind, script:
            "customElements.define('x-t', class extends HTMLElement { connectedCallback() { note('+' + this.id + ': ' + inside(T)); } disconnectedCallback() { note('-' + this.id + ': ' + inside(T)); } });");
        page.Do("fresh(); T.textContent = ''; ['k1', 'k2'].forEach(id => T.appendChild(make('x-t', id)));");
        Assert.Equal("+k1: k1, +k2: k1 k2", page.Notes());

        page.Do("T.replaceChildren(make('x-t', 'n1'), 'x', make('x-t', 'n2'));");
        Assert.Equal("-k1: n1 'x' n2, -k2: n1 'x' n2, +n1: n1 'x' n2, +n2: n1 'x' n2", page.Notes());
        page.Do("T.replaceChildren();");
        Assert.Equal("-n1: -, -n2: -", page.Notes());
    }

    /// <summary>The frames that come out of a template load, as those do that <c>appendChild</c> puts there.</summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("element")]
    public void TheFramesThatComeLoad(string kind)
    {
        const string onload = "onload=\"loaded.push(this.contentDocument.body.innerHTML)\"";
        using var page = Page(kind, $"<template id=\"t\"><iframe srcdoc=\"one\" {onload}></iframe><p><iframe srcdoc=\"two\" {onload}></iframe></p></template>", "var loaded = [];");

        Assert.Equal("one two", page.Do("fresh();").Do("T.replaceChildren($('t').content.cloneNode(true));").Ask("loaded.sort().join(' ')"));
    }

    /// <summary>So does a style sheet, once it is in the page.</summary>
    [Fact]
    public void AStyleSheetThatComesLoads()
    {
        using var page = Page("element", "<template id=\"t\"><link rel=\"stylesheet\" href=\"data:text/css,%23k1{display:flex}\" onload=\"note('loaded')\"></template>");

        Assert.Equal("loaded, flex", page.Do("fresh(); T.replaceChildren(k1, $('t').content.cloneNode(true));").Ask("display(k1)"));
    }

    /// <summary>Of the checked radio buttons that come, the last one of a group stays checked, wherever in it they are.</summary>
    [Theory]
    [InlineData("shadow root", "replaceChildren")]
    [InlineData("shadow root", "appendChild")]
    [InlineData("element", "replaceChildren")]
    [InlineData("element", "appendChild")]
    public void OfCheckedRadioButtonsTheLastOneStaysChecked(string kind, string method)
    {
        using var page = Page(kind, "<template id=\"t\"><input type=\"radio\" name=\"a\" checked><p><input type=\"radio\" name=\"a\" checked><input type=\"radio\" name=\"a\" checked></p><input type=\"radio\" name=\"a\"><input type=\"radio\" name=\"b\" checked></template>");

        Assert.Equal("false false true false true", page.Do($"fresh(); T.{method}($('t').content.cloneNode(true));").Ask("[].map.call(T.querySelectorAll('input'), e => e.checked).join(' ')"));
    }

    /// <summary>The style follows: of what comes, of what that leaves behind where it was, and of what stays.</summary>
    [Theory]
    [InlineData("shadow root", "p1, p2", "grid table", "inline block")]
    [InlineData("fragment", "p2", "table", "block")]
    [InlineData("element", "p1, p2, k2", "grid table inline", "grid block flex")]
    public void TheStyleFollows(string kind, string elements, string before, string after)
    {
        using var page = Page(kind, head: "<style>#p1 { display: grid } #p1 + #p2 { display: table } #p2:first-child { display: block } #p1 + #k2 { display: flex }</style>");
        page.Do("fresh();");

        Assert.Equal(before, page.Ask($"[{elements}].map(display).join(' ')"));
        Assert.Equal(after, page.Do("T.replaceChildren(p1, k2);").Ask($"[{elements}].map(display).join(' ')"));
    }

    /// <summary>With the style sheets of a shadow tree come and go their rules, for what is in it and for what a slot of it shows.</summary>
    [Fact]
    public void TheRulesOfAShadowTreeGoWithItsStyleSheets()
    {
        using var page = Page("shadow root");
        page.Do("fresh(); T.replaceChildren(style('style + i { display: table } p + i { display: flex } ::slotted(b) { display: grid }'), k1, make('slot'));");

        Assert.Equal("table", page.Ask("display(k1)"));
        Assert.Equal("grid", page.Ask("display($('light'))"));
        Assert.Equal("flex", page.Do("T.replaceChildren(T.firstChild, make('p'), k1);").Ask("display(k1)"));
        Assert.Equal("inline", page.Do("T.replaceChildren(k1);").Ask("display(k1)"));
    }

    /// <summary>What goes loses the focus, is no popover on top any more, and is where a range has begun no more.</summary>
    [Fact]
    public void WhatGoesLetsGo()
    {
        using var page = Page("shadow root", script: "var range = document.createRange();");
        page.Do("fresh('<button id=\"k1\"></button><i id=\"k2\"><button id=\"k3\"></button></i>'); k1.popover = 'auto'; k1.showPopover(); k3.focus(); k3.addEventListener('blur', () => note('blur')); range.setStart(k3, 0); range.setEnd(T, 2);");

        Assert.Equal("around>k3 true", page.Ask("focused() + ' ' + k1.matches(':popover-open')"));
        Assert.Equal("blur, body false T 0 T 0", page.Do("T.replaceChildren(k2, k1);").Ask("[focused(), k1.matches(':popover-open'), told(range.startContainer), range.startOffset, told(range.endContainer), range.endOffset].join(' ')"));
    }

    /// <summary>What came from another document belongs to this one then.</summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("fragment")]
    public void WhatComesFromAnotherDocumentIsAdopted(string kind)
    {
        using var page = Page(kind);

        Assert.Equal("false true", page.Ask("(function () { fresh(); var e = document.implementation.createHTMLDocument('x').createElement('b'), was = e.ownerDocument === document; T.replaceChildren(e); return was + ' ' + (e.ownerDocument === document); })()"));
    }

    /// <summary>A handler that takes away what is to come, as it loses the focus there, makes it a <c>NotFoundError</c> of the page.</summary>
    [Theory]
    [InlineData("shadow root")]
    [InlineData("element")]
    public void WhatIsTakenAwayMeanwhileIsNotFound(string kind)
    {
        using var page = Page(kind);

        page.Do("fresh(); var f = make('button', 'f'); stage.append(f); f.addEventListener('blur', () => G.append(f)); f.focus(); try { T.replaceChildren(f, 'x'); } catch (e) { note(e.name + ' ' + (e instanceof DOMException) + ' ' + inside(T)); }");
        Assert.Equal("NotFoundError true k1 'txt' k2", page.Notes());
    }

    /// <summary>What it is mostly for: a component that draws itself anew, from its constructor on, in an open tree or a closed one.</summary>
    [Theory]
    [InlineData("open")]
    [InlineData("closed")]
    public void AComponentDrawsItselfAnew(string mode)
    {
        using var page = new ComponentPage(
            "<template id=\"t\"><style>button { position: fixed; left: 10px; top: 10px; width: 50px; height: 20px } b { display: block }</style><button id=\"go\">x</button><b></b></template><x-own id=\"h\"></x-own>",
            "go 10,10,50,20",
            "customElements.define('x-own', class extends HTMLElement { constructor() { super(); this.count = 0; this.tree = this.attachShadow({ mode: '" + mode + "' }); if (!this.shadowRoot) closedRoots.push(this.tree); this.draw(); }" +
            " draw() { var parts = $('t').content.cloneNode(true); parts.querySelector('b').textContent = this.count; parts.querySelector('button').addEventListener('click', () => { this.count++; this.draw(); });" +
            " this.tree.replaceChildren(parts); note(this.tree.childNodes.length + ' ' + this.tree.querySelector('b').textContent + ' ' + getComputedStyle(this.tree.querySelector('b')).display); } });");

        Assert.Equal("3 0 block", page.Notes());
        Assert.Equal("3 1 block, 3 2 block", page.Click(20, 20).Click(20, 20).Notes());
    }

    /// <summary>A component in a frame has it, for the frame's scripts.</summary>
    [Fact]
    public void AComponentInAFrameDrawsItself()
    {
        using var page = new ComponentPage(
            "<iframe id=\"f\" srcdoc=\"<body><b id='a'>x</b><x-c id='g'></x-c><script>var g = document.getElementById('g'), tree = g.attachShadow({ mode: 'open' }), found = [];" +
            " tree.replaceChildren('one', document.getElementById('a')); found.push(tree.innerHTML, document.body.contains(tree.lastChild)); try { tree.replaceChildren(g); } catch (e) { found.push(e.name); }</script></body>\"></iframe>",
            script: "$('f').contentWindow;");

        Assert.Equal("one<b id=\"a\">x</b> false HierarchyRequestError", page.Ask("$('f').contentWindow.found.join(' ')"));
    }
}
