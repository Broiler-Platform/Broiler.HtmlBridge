namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What <c>null</c> makes of a property: it clears what Web IDL says that it clears, and is a word like any other elsewhere.
/// </summary>
/// <remarks>
/// <para>
/// <b>It was written as the word "null"</b>, into fields, elements, texts and styles alike. An element that was hidden with
/// <c>style.display = 'none'</c> stayed hidden after <c>style.display = null</c>, as "null" is no value of <c>display</c>, and a file
/// field, which takes nothing but the empty string, threw.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages.
/// </para>
/// </remarks>
public class NullValueTests
{
    private const string Script =
        "var e = $('e'), s = e.style, rule = $('sheet').sheet.cssRules[0], x;" +
        "function made(tag, more) { var x = document.createElement(tag); for (var n in more) x[n] = more[n]; return x; }" +
        "function all() { return [].join.call(arguments, ', '); }" +
        "function coloured() { return getComputedStyle(e).color !== getComputedStyle(document.body).color; }";

    private static ComponentPage Page() =>
        new("<div id=\"box\"><p id=\"e\">x</p></div>", script: Script, head: "<style id=\"sheet\">.k { color: red; width: 5px }</style>");

    // ── What it clears ───────────────────────────────────────────────────────

    /// <summary>An element, a shadow tree and a template are empty then, and with <c>outerHTML</c> the element is gone.</summary>
    [Theory]
    [InlineData("(e.innerHTML = null, all(e.innerHTML, e.childNodes.length))", ", 0")]
    [InlineData("(e.innerHTML = '<b>x</b>y', e.firstChild.outerHTML = null, e.innerHTML)", "y")]
    [InlineData("(x = made('div').attachShadow({ mode: 'open' }), x.innerHTML = 'x', x.innerHTML = null, x.childNodes.length)", "0")]
    [InlineData("(x = made('template'), x.innerHTML = '<b>x</b>', x.innerHTML = null, x.content.childNodes.length)", "0")]
    [InlineData("(e.innerText = null, e.childNodes.length)", "0")]
    [InlineData("(e.textContent = null, e.childNodes.length)", "0")]
    public void NullLeavesAnElementEmpty(string expression, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask(expression));
    }

    /// <summary>So is a text or a comment. <c>nodeValue</c> is empty for <c>undefined</c> as well, and <c>data</c> is not.</summary>
    [Theory]
    [InlineData("data", "null", ", 0")]
    [InlineData("nodeValue", "null", ", 0")]
    [InlineData("textContent", "null", ", 0")]
    [InlineData("nodeValue", "undefined", ", 0")]
    [InlineData("data", "undefined", "undefined, 9")]
    public void NullLeavesATextEmpty(string property, string value, string expected)
    {
        using var page = Page();

        foreach (var node in new[] { "e.firstChild", "document.createTextNode('x')", "document.createComment('x')" })
            Assert.Equal(expected, page.Ask($"(x = {node}, x.{property} = {value}, all(x.data, x.length))"));
    }

    /// <summary>A field is empty, whatever it was filled by, and its attribute stays as it is.</summary>
    [Theory]
    [InlineData("(x = made('input', { value: 'x' }), x.value = null, x.value)", "")]
    [InlineData("(x = made('input', { type: 'number', value: 5 }), x.value = null, x.value)", "")]
    [InlineData("(x = made('input', { defaultValue: 'x' }), x.value = null, all(x.value, x.getAttribute('value')))", ", x")]
    [InlineData("(x = made('input', { type: 'file' }), x.value = null, all(x.value, x.files.length))", ", 0")]
    [InlineData("(x = made('textarea', { value: 'x' }), x.value = null, x.value)", "")]
    [InlineData("(x = made('textarea', { textContent: 'x' }), x.value = null, all(x.value, x.textContent))", ", x")]
    [InlineData("(x = made('form', { innerHTML: '<input name=q value=x>' }), x.q.value = null, new FormData(x).get('q') === '')", "true")]
    [InlineData("(x = made('input'), x.value = undefined, x.value)", "undefined")]
    public void NullLeavesAFieldEmpty(string expression, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask(expression));
    }

    /// <summary>A declaration is gone, by whichever name and way it was made, in a rule as well.</summary>
    [Theory]
    [InlineData("(s.color = 'red', s.color = null, all(s.color, s.length, coloured()))", ", 0, false")]
    [InlineData("(s.display = 'none', s.display = null, all(s.display, getComputedStyle(e).display))", ", block")]
    [InlineData("(s['background-color'] = 'red', s.backgroundColor = null, all(s['background-color'], s.length))", ", 0")]
    [InlineData("(s.cssFloat = 'left', s.cssFloat = null, all(s.cssFloat, s.length))", ", 0")]
    [InlineData("(s.cssFloat = 'left', s.float = null, all(s.cssFloat, s.length))", ", 0")]
    [InlineData("(s.webkitTransform = 'none', s.webkitTransform = null, s.length)", "0")]
    [InlineData("(s.setProperty('color', 'red'), s.setProperty('color', null), s.length)", "0")]
    [InlineData("(s.setProperty('--x', 'a'), s.setProperty('--x', null), all(s.getPropertyValue('--x'), s.length))", ", 0")]
    [InlineData("(s.setProperty('color', 'red', null), all(s.color, s.getPropertyPriority('color')))", "red, ")]
    [InlineData("(s.color = 'red', s.width = '5px', e.style = null, all(s.color, s.length, coloured()))", ", 0, false")]
    [InlineData("(rule.style.color = null, all(rule.style.color, rule.style.length))", ", 1")]
    [InlineData("(rule.style.setProperty('width', null), all(rule.style.width, rule.style.length))", ", 1")]
    [InlineData("(rule.style.cssFloat = 'left', rule.style.cssFloat = null, all(rule.style.cssFloat, rule.style.length))", ", 2")]
    [InlineData("(rule.style.setProperty('color', 'blue', null), rule.style.color)", "blue")]
    [InlineData("(rule.style.setProperty('color', 'blue', undefined), rule.style.color)", "blue")]
    public void NullTakesADeclarationAway(string expression, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask(expression));
    }

    /// <summary>What was hidden is there again, and can be pressed.</summary>
    [Fact]
    public void WhatWasHiddenIsThereAgain()
    {
        using var page = new ComponentPage("<div id=\"outer\"><button id=\"b\">b</button></div>", "outer 0,0,200,100 b 10,10,100,30", "listen('click', 'outer');");

        Assert.Equal("click outer:outer", page.Do("$('b').style.display = 'none'").Click(20, 20).Notes());
        Assert.Equal("click outer:b", page.Do("$('b').style.display = null").Click(20, 20).Notes());
    }

    /// <summary>
    /// An attribute that can be absent is, for <c>undefined</c> too: with <c>crossorigin="null"</c> an image is fetched with CORS.
    /// </summary>
    [Theory]
    [InlineData("img", "crossOrigin", "null")]
    [InlineData("img", "crossOrigin", "undefined")]
    [InlineData("script", "crossOrigin", "null")]
    [InlineData("script", "crossOrigin", "undefined")]
    [InlineData("div", "popover", "null")]
    [InlineData("div", "popover", "undefined")]
    public void NullTakesAnAttributeAway(string tag, string property, string value)
    {
        using var page = Page();

        Assert.Equal("true, false, true, true, false", page.Ask(
            $"(x = made('{tag}'), all(x.{property} === null, x.hasAttribute('{property}'), (x.{property} = '', x.hasAttribute('{property}')), (x.{property} = {value}, x.{property} === null), x.hasAttribute('{property}')))"));
    }

    /// <summary>To the size of an image it is the number 0, as is anything that is no number.</summary>
    [Theory]
    [InlineData("null", "0")]
    [InlineData("undefined", "0")]
    [InlineData("'wide'", "0")]
    [InlineData("'7.8'", "7")]
    [InlineData("12", "12")]
    public void AnImageTakesANumber(string value, string expected)
    {
        using var page = Page();

        Assert.Equal($"{expected}, {expected}", page.Ask($"(x = made('img'), x.width = {value}, x.height = {value}, all(x.getAttribute('width'), x.getAttribute('height')))"));
    }

    // ── Where it is a word ───────────────────────────────────────────────────

    /// <summary>Everywhere else it is the word "null", in Chromium too.</summary>
    [Theory]
    [InlineData("(x = made('option'), x.value = null, x.value)")]
    [InlineData("(x = made('button'), x.value = null, x.value)")]
    [InlineData("(x = made('select', { innerHTML: '<option>a<option>null' }), x.value = null, x.options[x.selectedIndex].text)")]
    [InlineData("(x = made('input'), x.defaultValue = null, x.defaultValue)")]
    [InlineData("(e.className = null, e.className)")]
    [InlineData("(e.title = null, e.title)")]
    [InlineData("(e.setAttribute('data-x', null), e.dataset.x)")]
    [InlineData("(e.dataset.x = null, e.dataset.x)")]
    [InlineData("(e.innerHTML = '', e.append(null), e.innerHTML)")]
    [InlineData("(e.innerHTML = '', e.insertAdjacentHTML('beforeend', null), e.innerHTML)")]
    [InlineData("(x = made('script'), x.text = null, x.text)")]
    [InlineData("(x = made('iframe'), x.width = null, x.width)")]
    [InlineData("document.createTextNode(null).data")]
    public void ElsewhereItIsAWord(string expression)
    {
        using var page = Page();

        Assert.Equal("null", page.Ask(expression));
    }
}
