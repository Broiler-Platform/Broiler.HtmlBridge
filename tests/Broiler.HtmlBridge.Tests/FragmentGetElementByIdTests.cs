using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>getElementById</c> of a shadow root and of a document fragment: the first element with the id in that tree, and in
/// no other.
/// </summary>
/// <remarks>
/// <b>There was none.</b> Only a document had it, so that a component which looks for its parts by
/// <c>this.shadowRoot.getElementById</c> stopped with a <c>TypeError</c>, mostly in its constructor.
/// </remarks>
public class FragmentGetElementByIdTests
{
    /// <summary><c>find(root, 'a b')</c> tells what each id finds there, by its title if it has one, and <c>-</c> for nothing.</summary>
    private const string Find =
        "function find(root, ids) { return ids.split(' ').map(function (id) { return told(root.getElementById(id)); }).join(' '); }" +
        "function told(e) { return e === null ? '-' : e.title || e.id; } function thrown(f) { try { return 'answered ' + told(f()); } catch (e) { return e.name; } }" +
        "function fragment(html) { var t = document.createElement('template'); t.innerHTML = html; return t.content; } var R = $('h').shadowRoot;";

    private static readonly string Component =
        "<b id=\"a\" title=\"page\">x</b><x-c id=\"h\">" +
        Tree("<i id=\"i\"><b id=\"a\" title=\"first\">x</b></i><b id=\"a\" title=\"second\">x</b>" +
             $"<x-d id=\"n\">{Tree("<b id=\"deep\">x</b>")}<b id=\"light\">x</b></x-d>" +
             "<template id=\"t\"><b id=\"inert\">x</b></template><slot id=\"s\"></slot><svg><rect id=\"r\"></rect></svg>") +
        "<b id=\"slotted\">x</b></x-c>";

    private static ComponentPage Page(string script = "") => new(Component, script: Find + script);

    /// <summary>
    /// It finds what is in its own tree, and of two with one id the first. What is in a component in that, in the content of
    /// a template or in the page is in another tree, also when a slot shows it.
    /// </summary>
    [Fact]
    public void AShadowRootFindsWhatIsInItsTree()
    {
        using var page = Page();

        Assert.Equal("i first n light t s r", page.Ask("find(R, 'i a n light t s r')"));
        Assert.Equal("- - - - -", page.Ask("find(R, 'deep inert slotted h nothing')"));
        Assert.Equal("deep - -", page.Ask("find($('n').shadowRoot, 'deep light a')"));
        Assert.Equal("page slotted - -", page.Ask("find(document, 'a slotted i deep')"));
        Assert.Equal("true true 1", page.Ask("[R.getElementById('i') === R.querySelector('#i'), R.getElementById('i') === $('i'), R.getElementById.length].join(' ')"));
    }

    /// <summary>The id is taken as it is written, made a string of what is none. Nothing has an empty one.</summary>
    [Theory]
    [InlineData("'a'", "small")]
    [InlineData("'A'", "big")]
    [InlineData("' a '", "with spaces")]
    [InlineData("'#a'", "-")]
    [InlineData("'a b'", "-")]
    [InlineData("''", "-")]
    [InlineData("1", "one")]
    [InlineData("null", "called null")]
    [InlineData("undefined", "called undefined")]
    [InlineData("{ toString: function () { return 'a'; } }", "small")]
    public void TheIdIsTakenAsItIsWritten(string id, string found)
    {
        const string elements =
            "<b id=\"\" title=\"empty\"></b><b id=\"A\" title=\"big\"></b><b id=\"a\" title=\"small\"></b><b id=\" a \" title=\"with spaces\"></b><b id=\"b\"></b>" +
            "<b id=\"1\" title=\"one\"></b><b id=\"null\" title=\"called null\"></b><b id=\"undefined\" title=\"called undefined\"></b>";
        using var page = new ComponentPage($"<x-c id=\"h\">{Tree(elements)}</x-c>", script: Find);

        Assert.Equal(found, page.Ask($"told(R.getElementById({id}))"));
        Assert.Equal(found, page.Ask($"told(fragment('{elements}').getElementById({id}))"));
    }

    /// <summary>Without an id it throws, and so it does with one that cannot be made a string.</summary>
    [Theory]
    [InlineData("", "TypeError")]
    [InlineData("Symbol('a')", "TypeError")]
    [InlineData("{ toString: function () { throw new RangeError('no'); } }", "RangeError")]
    public void WhatIsNoIdThrows(string id, string error)
    {
        using var page = Page();

        Assert.Equal($"{error} {error}", page.Ask($"thrown(function () {{ return R.getElementById({id}); }}) + ' ' + thrown(function () {{ return document.createDocumentFragment().getElementById({id}); }})"));
    }

    /// <summary>It answers for the tree as it is when it is asked, and that of a component that is in no page too.</summary>
    [Fact]
    public void ItFindsWhatIsThereNow()
    {
        using var page = Page();

        Assert.Equal("second", page.Do("R.getElementById('a').remove()").Ask("find(R, 'a')"));
        Assert.Equal("- second", page.Do("R.getElementById('a').id = 'b'").Ask("find(R, 'a b')"));
        Assert.Equal("new", page.Do("var u = document.createElement('u'); u.id = 'new'; R.append(u)").Ask("find(R, 'new')"));
        Assert.Equal("- again", page.Do("R.getElementById('new').setAttribute('id', 'again')").Ask("find(R, 'new again')"));
        Assert.Equal("- again", page.Do("$('h').append(R.getElementById('again'))").Ask("find(R, 'again') + ' ' + find(document, 'again')"));
        Assert.Equal("- fresh", page.Do("R.innerHTML = '<p><b id=\"fresh\">x</b></p>'").Ask("find(R, 'i fresh')"));
        Assert.Equal("fresh", page.Do("$('h').remove()").Ask("find(R, 'fresh')"));
    }

    /// <summary>A fragment has it as well, wherever it comes from. Once it is put into the page it is empty.</summary>
    [Fact]
    public void AFragmentFindsWhatIsInIt()
    {
        using var page = Page("var range = document.createRange(); range.selectNodeContents($('i')); var parts = fragment('<i><b id=\"k\" title=\"one\">x</b></i><b id=\"k\" title=\"two\">x</b>');");

        Assert.Equal("one -", page.Ask("find(parts, 'k a')"));
        Assert.Equal("inert", page.Ask("find($('t').content, 'inert')"));
        Assert.Equal("first", page.Ask("find(range.cloneContents(), 'a')"));
        Assert.Equal("q", page.Ask("find(range.createContextualFragment('<b id=\"q\">x</b>'), 'q')"));
        Assert.Equal("-", page.Ask("find(document.createDocumentFragment(), 'a')"));
        Assert.Equal("- one", page.Do("document.body.append(parts)").Ask("find(parts, 'k') + ' ' + find(document, 'k')"));
    }

    /// <summary>What it is mostly for: a component finds its parts as it is made, in an open tree or a closed one.</summary>
    [Theory]
    [InlineData("open")]
    [InlineData("closed")]
    public void AComponentFindsItsParts(string mode)
    {
        using var page = new ComponentPage("<x-own id=\"h\"></x-own>", "h 0,0,100,50 go 10,10,50,20",
            "customElements.define('x-own', class extends HTMLElement { constructor() { super(); var tree = this.attachShadow({ mode: '" + mode + "' });" +
            " if (tree.mode === 'closed') closedRoots.push(tree); tree.innerHTML = '<button id=\"go\">x</button><output id=\"count\">0</output>'; var count = tree.getElementById('count');" +
            " tree.getElementById('go').addEventListener('click', function () { count.value = +count.value + 1; note('pressed ' + count.value); }); } });");

        Assert.Equal("pressed 1, pressed 2", page.Click(20, 20).Click(20, 20).Notes());
    }

    /// <summary>A component in a frame has it, for the frame's scripts.</summary>
    [Fact]
    public void AComponentInAFrameFindsItsParts()
    {
        using var page = new ComponentPage(
            "<iframe id=\"f\" srcdoc=\"<body><b id='a' title='frame'>x</b><x-c id='g'></x-c><script>var tree = document.getElementById('g').attachShadow({ mode: 'open' });" +
            " tree.innerHTML = '<b id=a title=tree>x</b>'; var found = [tree.getElementById('a').title, document.getElementById('a').title, tree.getElementById('g')].join(' ');</script></body>\"></iframe>",
            script: "$('f').contentWindow;");

        Assert.Equal("tree frame ", page.Ask("$('f').contentWindow.found"));
    }
}
