namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What an id names: the element <c>getElementById</c> finds, in the page's document, in a frame's and in one that a
/// script made, and the form of a control that has a <c>form</c> attribute, as in Chromium.
/// </summary>
/// <remarks>
/// <para>
/// <b>The page's <c>getElementById</c> searched from the root element that the page was loaded with.</b> Once a script had
/// replaced that, the elements found were those of the tree that was gone. In every document an empty id found the first
/// element with an <c>id=""</c>. And a button whose <c>form</c> named the root was one of a form further down that had
/// the same id.
/// </para>
/// <para>
/// Every expected answer here is Chromium's, measured on the same page.
/// </para>
/// </remarks>
public class ElementIdTests
{
    private const string PageUrl = "https://example.test/ids";

    // root is the root element the page is loaded with, and another('html') one that is in no document yet, with the id
    // next. It has an #out of its own, for the probe to write to once it is the document's.
    private const string Helpers =
        "var root = document.documentElement;" +
        "function another(tag) { var e = document.createElement(tag); e.id = 'next';" +
        " e.appendChild(document.createElement('body')).innerHTML = '<b id=\"b\">x</b><div id=\"out\"></div>'; return e; }" +
        "function say(e) { return e === null ? 'null' : e.localName + '#' + e.id; }";

    /// <summary>What <paramref name="script"/>, the body of a function, answers on the page.</summary>
    private static string Run(string script, string body = "", string html = "") =>
        PageProbe.RunGuarded(
            $"<!DOCTYPE html><html {html}><head></head><body>{body}<div id=\"out\"></div></body></html>",
            PageUrl, Helpers, $"(function () {{ {script} }})()");

    /// <summary>
    /// An element without an id has the empty string for one, as it has for a class or a title. It was <c>null</c>, which
    /// no script expects: <c>e.id.length</c> threw, and <c>'#' + e.id</c> named an element with the id <c>null</c>.
    /// </summary>
    [Theory]
    [InlineData("p")]
    [InlineData("document.documentElement")]
    [InlineData("document.createElement('p')")]
    [InlineData("document.createElementNS('http://www.w3.org/2000/svg', 'rect')")]
    [InlineData("document.querySelector('svg g')")]
    [InlineData("document.querySelector('template').content.firstChild")]
    [InlineData("p.cloneNode(true)")]
    [InlineData("(p.innerHTML = '<b>x</b>', p.firstChild)")]
    [InlineData("document.querySelector('iframe').contentDocument.body")]
    [InlineData("document.querySelector('iframe').contentDocument.createElement('p')")]
    [InlineData("document.implementation.createDocument(null, 'made', null).documentElement")]
    [InlineData("(p.id = 'a', p.removeAttribute('id'), p)")]
    [InlineData("(p.setAttributeNS('urn:x', 'x:id', 'a'), p)")]
    public void AnElementWithoutAnIdHasAnEmptyOne(string element) =>
        Assert.Equal("string [] false null", Run(
            $"var p = document.querySelector('p'), e = {element};" +
            "return [typeof e.id, '[' + e.id + ']', e.hasAttribute('id'), String(e.getAttribute('id'))].join(' ');",
            "<p>x</p><svg><g></g></svg><template><i></i></template><iframe srcdoc=\"<body>x</body>\"></iframe>"));

    /// <summary>Setting it sets the attribute, to the string that the value is, and what goes by ids follows.</summary>
    [Theory]
    [InlineData("'a'", "a")]
    [InlineData("''", "")]
    [InlineData("7", "7")]
    [InlineData("null", "null")]
    [InlineData("undefined", "undefined")]
    public void SettingTheIdSetsTheAttribute(string value, string expected) =>
        Assert.Equal($"[{expected}] [{expected}] true {(expected.Length > 0 ? "true true" : "false false")}", Run(
            $"var p = document.querySelector('p'); p.id = 'before'; p.id = {value};" +
            "return ['[' + p.id + ']', '[' + p.getAttribute('id') + ']', p.hasAttribute('id')," +
            " document.getElementById(p.id) === p, p.id !== '' && document.querySelector('[id=\"' + p.id + '\"]') === p].join(' ');",
            "<p>x</p>"));

    /// <summary>The root is found by the id it has, whether the markup gave it that or a script.</summary>
    [Theory]
    [InlineData("id=\"root\"", "", "root", "true")]
    [InlineData("", "root.id = 'late'", "late", "true")]
    [InlineData("", "root.setAttribute('id', 'late')", "late", "true")]
    [InlineData("id=\"root\"", "root.id = 'late'", "late", "true")]
    [InlineData("id=\"root\"", "root.id = 'late'", "root", "null")]
    [InlineData("id=\"root\"", "root.removeAttribute('id')", "root", "null")]
    [InlineData("id=\"root\"", "", "ROOT", "null")]
    public void TheRootIsFoundByItsId(string html, string script, string id, string expected) =>
        Assert.Equal(expected, Run($"{script}; var e = document.getElementById('{id}'); return e && e === root;", html: html));

    /// <summary>Of the elements with an id the first in the document is found, and the root is before all others.</summary>
    [Theory]
    [InlineData("id=\"a\"", "", "html#a")]
    [InlineData("", "root.id = 'a'", "html#a")]
    [InlineData("id=\"a\"", "root.id = 'late'", "p#a")]
    [InlineData("id=\"a\"", "root.removeAttribute('id')", "p#a")]
    public void TheRootIsBeforeAnotherElementWithItsId(string html, string script, string expected) =>
        Assert.Equal(expected, Run($"{script}; return say(document.getElementById('a'));", "<p id=\"a\">x</p>", html));

    /// <summary>An element with an empty <c>id</c> has none, in any document. A space is an id like others.</summary>
    [Theory]
    [InlineData("document")]
    [InlineData("document.getElementById('f').contentDocument")]
    [InlineData("document.implementation.createHTMLDocument('made')")]
    public void AnEmptyIdFindsNothing(string document) =>
        Assert.Equal("null null p# ", Run(
            $"var d = {document}; d.body.insertAdjacentHTML('beforeend', '<p id=\"\">x</p><p id>x</p><p id=\" \">x</p>');" +
            "var below = say(d.getElementById('')); d.documentElement.id = '';" +
            "return [below, say(d.getElementById('')), say(d.getElementById(' '))].join(' ');",
            "<iframe id=\"f\" srcdoc=\"<html><body>x</body></html>\"></iframe>"));

    /// <summary>Once a script has put another element in the place of the root, the ids are those of the new tree.</summary>
    [Theory]
    [InlineData("html", "root.replaceWith(next)")]
    [InlineData("html", "root.remove(); document.appendChild(next)")]
    [InlineData("html", "document.removeChild(root); document.append(next)")]
    [InlineData("html", "root.replaceWith(next); next.replaceWith(root); root.replaceWith(next); root.id = 'late'")]
    [InlineData("div", "root.replaceWith(next)")]
    public void AReplacedRootTakesItsIdsAlong(string tag, string replace) =>
        Assert.Equal("true true null null null", Run(
            $"var next = another('{tag}'); {replace};" +
            "return [document.getElementById('next') === next, document.getElementById('b') === next.querySelector('b')]" +
            ".concat(['root', 'late', 'a'].map(function (id) { return say(document.getElementById(id)); })).join(' ');",
            "<p id=\"a\">x</p>", "id=\"root\""));

    /// <summary>A document has no ids while it has no root, and those of the root it is given back.</summary>
    [Fact]
    public void ARemovedRootTakesItsIdsAlong() =>
        Assert.Equal("null null, html#root p#a", Run(
            "function both() { return say(document.getElementById('root')) + ' ' + say(document.getElementById('a')); }" +
            "root.remove(); var without = both(); document.appendChild(root); return without + ', ' + both();",
            "<p id=\"a\">x</p>", "id=\"root\""));

    /// <summary>A frame's document and one a script made find their own root, also another one, and not the page's.</summary>
    [Theory]
    [InlineData("document.getElementById('f').contentDocument")]
    [InlineData("document.implementation.createHTMLDocument('made')")]
    [InlineData("document.implementation.createDocument(null, 'made', null)")]
    public void EveryDocumentFindsItsOwnRoot(string document) =>
        Assert.Equal("true null, null true, html#root", Run(
            $"var d = {document}, own = d.documentElement, next = d.createElement('html'); own.setAttribute('id', 'own'); next.setAttribute('id', 'next');" +
            "var before = (d.getElementById('own') === own) + ' ' + d.getElementById('root'); own.replaceWith(next);" +
            "return [before, d.getElementById('own') + ' ' + (d.getElementById('next') === next), say(document.getElementById('root'))].join(', ');",
            "<iframe id=\"f\" srcdoc=\"<html><body>x</body></html>\"></iframe>", "id=\"root\""));

    /// <summary>
    /// An element that comes out of a shadow tree is found by the id it has, and not by one it had there, though it
    /// changed while the tree was not in the document.
    /// </summary>
    [Fact]
    public void AnElementOutOfAShadowTreeIsFoundByTheIdItHasNow() =>
        Assert.Equal("null p#now", Run(
            "var h = document.getElementById('h'), p = document.createElement('p'); h.attachShadow({ mode: 'open' }).appendChild(p); p.id = 'then';" +
            "h.remove(); p.id = 'now'; document.body.appendChild(p);" +
            "return say(document.getElementById('then')) + ' ' + say(document.getElementById('now'));",
            "<div id=\"h\"></div>"));

    /// <summary>What else goes by an id finds the root.</summary>
    [Theory]
    [InlineData("document.querySelector('#root')")]
    [InlineData("document.getElementsByTagName('*').namedItem('root')")]
    [InlineData("(location.hash = '#root', document.querySelector(':target'))")]
    [InlineData("document.getElementById('b').popoverTargetElement")]
    public void WhatElseGoesByAnIdFindsTheRoot(string expression) =>
        Assert.Equal("true", Run($"return {expression} === root;", "<button id=\"b\" popovertarget=\"root\">x</button>", "id=\"root\" popover"));

    /// <summary>
    /// The <c>form</c> of a control names the first element with that id. When that is the root, or anything else
    /// that is no form, the control has none, also where a form further down has the id.
    /// </summary>
    [Theory]
    [InlineData("", "", "submit, reset, submit, data")]
    [InlineData("id=\"f\"", "", "NotFoundError, NotFoundError")]
    [InlineData("", "<p id=\"f\">x</p>", "NotFoundError, NotFoundError")]
    public void AControlHasNoFormWhenTheIdItNamesIsOnSomethingElse(string html, string before, string expected) =>
        Assert.Equal(expected, Run(
            "var form = document.querySelector('form'), button = document.querySelector('button'), log = [];" +
            "form.addEventListener('submit', function (e) { e.preventDefault(); log.push('submit'); });" +
            "form.addEventListener('reset', function () { log.push('reset'); });" +
            "button.click(); document.querySelector('[type=reset]').click();" +
            "try { form.requestSubmit(button); } catch (e) { log.push(e.name); }" +
            "try { new FormData(form, button); log.push('data'); } catch (e) { log.push(e.name); }" +
            "return log.join(', ');",
            $"{before}<form id=\"f\"></form><button form=\"f\">x</button><button form=\"f\" type=\"reset\">x</button>", html));
}
