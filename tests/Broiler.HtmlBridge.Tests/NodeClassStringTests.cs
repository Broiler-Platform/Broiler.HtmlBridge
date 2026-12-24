namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A node says what it is to <c>Object.prototype.toString</c>, by which libraries tell a form or another element from a plain object:
/// axios sends the fields of a form that it is handed. It was "[object Object]" for all of them. Measured in Chromium.
/// </summary>
public class NodeClassStringTests
{
    private const string Tags =
        "a abbr address area article aside audio b base blockquote body br button canvas caption center cite code col colgroup data datalist dd del details dfn dialog dir div dl dt em " +
        "embed fieldset figcaption figure font footer form frame frameset h1 h2 h6 head header hr html i iframe img input ins kbd label legend li link listing main map mark marquee menu " +
        "meta meter nav noscript object ol optgroup option output p param picture plaintext pre progress q s script section select slot small source span strong style sub summary sup " +
        "table tbody td template textarea tfoot th thead time title tr track u ul var video wbr x-y";

    private static ComponentPage Page() =>
        new("<div id=\"box\"></div>", script: "function what(o) { return Object.prototype.toString.call(o).slice(8, -1); }");

    /// <summary>It is the name of its interface.</summary>
    [Fact]
    public void AnElementIsItsInterface()
    {
        using var page = Page();

        Assert.Equal("", page.Ask($"'{Tags}'.split(' ').filter(function (t) {{ var e = document.createElement(t); return what(e) !== e.constructor.name; }}).join()"));
        Assert.Equal("HTMLFormElement,HTMLInputElement,HTMLElement,HTMLElement,HTMLImageElement,HTMLOptionElement", page.Ask(
            "['form', 'input', 'section', 'x-y'].map(function (t) { return what(document.createElement(t)); }).concat(what(new Image()), what(new Option())).join()"));
    }

    [Fact]
    public void SoAreTheOtherNodes()
    {
        using var page = Page();

        Assert.Equal("HTMLDocument,Text,Comment,DocumentFragment,Attr", page.Ask(
            "[document, document.createTextNode(''), document.createComment(''), document.createDocumentFragment(), document.createAttribute('a')].map(what).join()"));
        Assert.Equal("[object HTMLDivElement] [object HTMLParagraphElement]", page.Ask("[$('box'), document.createElement('p')].join(' ')"));
    }

    /// <summary>A component can say something else.</summary>
    [Fact]
    public void AComponentIsWhatItSays()
    {
        using var page = Page();

        Assert.Equal("HTMLElement,mine", page.Ask(
            "(customElements.define('x-a', class extends HTMLElement {}), customElements.define('x-b', class extends HTMLElement { get [Symbol.toStringTag]() { return 'mine'; } })," +
            " ['x-a', 'x-b'].map(function (t) { return what(document.createElement(t)); }).join())"));
    }
}
