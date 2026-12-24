using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>document.replaceChild(node, child)</c>, with which a script gives the page another root element, among others.
/// </summary>
/// <remarks>
/// <para>
/// <b>The document had no such method</b>, though <c>removeChild</c>, <c>appendChild</c> and <c>insertBefore</c> were there. A
/// script that called it stopped with a <c>TypeError</c>.
/// </para>
/// <para>Every expected answer is Chromium's, measured on the same page.</para>
/// </remarks>
public class DocumentReplaceChildTests
{
    private const string PageUrl = "https://example.test/replace-child";

    private const string Page =
        "<!DOCTYPE html><html id=\"old\"><head><title>t</title></head><body id=\"b\"><p id=\"p\"></p><div id=\"out\"></div></body></html>";

    // does(…) is what document.replaceChild answers to these, or throws, and what the document has in it then. The page has its old
    // root again after that, for the answer to be written.
    private const string Helpers =
        "var old = document.documentElement, body = document.body, type = document.doctype;" +
        "function name(n) { return n ? n.id || n.nodeName : String(n); }" +
        "function html(id) { var x = document.createElement('html'); x.id = id || 'next'; return x; }" +
        "function comment() { return document.createComment('c'); }" +
        "function pieces() { var f = document.createDocumentFragment(); f.append.apply(f, arguments); return f; }" +
        "function kids() { return [].map.call(document.childNodes, name).join(); }" +
        "function does(node, child) { var answer; try { answer = name(document.replaceChild(node, child)); } catch (e) { answer = e.name + ' ' + e.code; }" +
        " answer += ' | ' + kids(); while (document.lastChild) document.removeChild(document.lastChild); document.append(type, old); old.append(body); return answer; }";

    private static string Run(string expression) => PageProbe.RunGuarded(Page, PageUrl, Helpers, expression, decode: true);

    /// <summary>It is there, takes the place of the child in the document, and answers that.</summary>
    [Theory]
    [InlineData("[typeof document.replaceChild, document.replaceChild.length, document.replaceChild.name].join()", "function,2,replaceChild")]
    [InlineData("does(html(), old)", "old | html,next")]
    [InlineData("does(old, old)", "old | html,old")]
    [InlineData("does(comment(), old)", "old | html,#comment")]
    [InlineData("does(comment(), type)", "html | #comment,old")]
    [InlineData("does(document.implementation.createDocumentType('svg', '', ''), type)", "html | svg,old")]
    [InlineData("does(document.implementation.createDocumentType('html', '', ''), old)", "HierarchyRequestError 3 | html,old")]
    [InlineData("(old.remove(), does(html(), document.appendChild(comment())))", "#comment | html,next")]
    [InlineData("(document.insertBefore(comment(), old), does(old.previousSibling, old))", "old | html,#comment")]
    [InlineData("does(document.body, old)", "old | html,b")]
    [InlineData("does(document.implementation.createHTMLDocument('t').documentElement, old)", "old | html,HTML")]
    public void WhatItIsGivenTakesThePlaceOfTheChild(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>What is in a fragment takes the place, and that can be nothing.</summary>
    [Theory]
    [InlineData("does(pieces(html()), old)", "old | html,next")]
    [InlineData("does(pieces(comment(), html(), comment()), old)", "old | html,#comment,next,#comment")]
    [InlineData("does(pieces(), old)", "old | html")]
    [InlineData("does(pieces(html(), html('z')), old)", "HierarchyRequestError 3 | html,old")]
    [InlineData("does(pieces('text'), old)", "HierarchyRequestError 3 | html,old")]
    public void AFragmentStandsForWhatIsInIt(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>
    /// A document has one element and one doctype, that before the other, and no text. What may not be there is refused, and
    /// what is no child of the document before that.
    /// </summary>
    [Theory]
    [InlineData("does(html(), type)", "HierarchyRequestError 3 | html,old")]
    [InlineData("does(html(), document.appendChild(comment()))", "HierarchyRequestError 3 | html,old,#comment")]
    [InlineData("does(old, document.appendChild(comment()))", "HierarchyRequestError 3 | html,old,#comment")]
    [InlineData("does(document.createTextNode('text'), old)", "HierarchyRequestError 3 | html,old")]
    [InlineData("does(document, old)", "HierarchyRequestError 3 | html,old")]
    [InlineData("(document.insertBefore(comment(), type), old.remove(), does(html(), document.firstChild))", "HierarchyRequestError 3 | #comment,html")]
    [InlineData("does(html(), document.body)", "NotFoundError 8 | html,old")]
    [InlineData("does(html(), html())", "NotFoundError 8 | html,old")]
    [InlineData("does(document.createTextNode('text'), document.body)", "NotFoundError 8 | html,old")]
    [InlineData("does(null, old)", "TypeError undefined | html,old")]
    [InlineData("does('text', old)", "TypeError undefined | html,old")]
    [InlineData("does(html(), null)", "TypeError undefined | html,old")]
    public void WhatMayNotBeThereIsRefused(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>In these words.</summary>
    [Theory]
    [InlineData("document.replaceChild(html(), type)", "threw HierarchyRequestError: Failed to execute 'replaceChild' on 'Node': Only one element on document allowed.")]
    [InlineData("document.replaceChild(document.implementation.createDocumentType('html', '', ''), old)", "threw HierarchyRequestError: Failed to execute 'replaceChild' on 'Node': Only one doctype on document allowed.")]
    [InlineData("document.replaceChild(document.createTextNode('text'), old)", "threw HierarchyRequestError: Failed to execute 'replaceChild' on 'Node': Nodes of type '#text' may not be inserted inside nodes of type '#document'.")]
    [InlineData("document.replaceChild(document, old)", "threw HierarchyRequestError: Failed to execute 'replaceChild' on 'Node': Nodes of type '#document' may not be inserted inside nodes of type '#document'.")]
    [InlineData("document.replaceChild(html(), document.body)", "threw NotFoundError: Failed to execute 'replaceChild' on 'Node': The node to be replaced is not a child of this node.")]
    [InlineData("document.replaceChild(html())", "threw TypeError: Failed to execute 'replaceChild' on 'Node': 2 arguments required, but only 1 present.")]
    [InlineData("document.replaceChild({}, old)", "threw TypeError: Failed to execute 'replaceChild' on 'Node': parameter 1 is not of type 'Node'.")]
    [InlineData("document.replaceChild(html(), undefined)", "threw TypeError: Failed to execute 'replaceChild' on 'Node': parameter 2 is not of type 'Node'.")]
    public void AndToldWhy(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>
    /// A script that comes with the new root runs, on the new page. The old one can be gone before it is replaced, by the
    /// <c>blur</c> of what had the focus in it. Then there is nothing to replace.
    /// </summary>
    [Theory]
    [InlineData("(function () { var x = html(), s = document.createElement('script'); s.textContent = 'window.ran = document.documentElement.id'; x.appendChild(s); return does(x, old) + ' ' + window.ran; })()", "old | html,next next")]
    [InlineData("(function () { var i = body.appendChild(document.createElement('input')); i.focus(); i.onblur = function () { old.remove(); }; return does(html(), old); })()", "NotFoundError 8 | html")]
    public void WhatHappensOnTheWay(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>What is refused stays where it was.</summary>
    [Fact]
    public void WhatIsRefusedStaysWhereItWas() =>
        Assert.Equal("HierarchyRequestError b", Run(
            "(function () { var p = document.getElementById('p'); try { document.replaceChild(p, type); } catch (e) { return e.name + ' ' + name(p.parentNode); } })()"));
}
