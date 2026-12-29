namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An event handler goes with its <c>on…</c> attribute. Once a script has removed that, or has emptied it, nothing runs any more
/// of what it said.
/// </summary>
/// <remarks>
/// <para>
/// <b>The handler stayed.</b> Only another value took its place. <c>e.removeAttribute('onclick')</c> took the attribute away, and
/// the next click ran what it had said. So it was after <c>e.setAttribute('onclick', '')</c>. That is how a filter makes elements
/// safe that are in a page already.
/// </para>
/// <para>
/// Every expectation was measured in Chromium 159 with the same script. The property of an emptied attribute is not among them: it is
/// <c>null</c> here, and there a function that does nothing.
/// </para>
/// </remarks>
public class EventHandlerRemovalTests
{
    // left() is how often a click runs hit(), and ten times that other(), and what the property says of the handler.
    private const string Helpers = """
        var hits = 0;
        function hit() { hits++; }
        function other() { hits += 10; }
        function plain() { return document.createElement('b'); }
        function made(how) {
          var box = document.createElement('div');
          if (how === 'markup') box.innerHTML = '<b onclick="hit()"></b>';
          else box.appendChild(plain()).setAttribute('onclick', 'hit()');
          return box.firstChild;
        }
        function click(e) { hits = 0; e.dispatchEvent(new Event('click')); return hits; }
        function left(e) { return click(e) + ' ' + (e.onclick === null ? null : typeof e.onclick); }
        """;

    private static string Ask(string expression)
    {
        using var page = new ComponentPage("", script: Helpers);
        return page.Ask(expression);
    }

    /// <summary>However a script removes the attribute, and whether a script or the markup had set it.</summary>
    [Theory]
    [InlineData("e.removeAttribute('onclick')")]
    [InlineData("e.removeAttribute('ONCLICK')")]
    [InlineData("e.removeAttributeNS(null, 'onclick')")]
    [InlineData("e.removeAttributeNS('', 'onclick')")]
    [InlineData("e.removeAttributeNode(e.getAttributeNode('onclick'))")]
    [InlineData("e.attributes.removeNamedItem('onclick')")]
    [InlineData("e.attributes.removeNamedItemNS(null, 'onclick')")]
    [InlineData("e.toggleAttribute('onclick')")]
    [InlineData("e.toggleAttribute('onclick', false)")]
    [InlineData("e.onclick = other; e.removeAttribute('onclick')")]
    public void AHandlerGoesWithItsAttribute(string removal) =>
        Assert.Equal("1 function, 0 null; 1 function, 0 null", Ask(
            $"['script', 'markup'].map(function (how) {{ var e = made(how), before = left(e); {removal}; return before + ', ' + left(e); }}).join('; ')"));

    /// <summary>So nothing runs of an attribute that is empty now.</summary>
    [Theory]
    [InlineData("e.setAttribute('onclick', '')")]
    [InlineData("e.setAttributeNS(null, 'onclick', '')")]
    [InlineData("e.getAttributeNode('onclick').value = ''")]
    [InlineData("e.toggleAttribute('onclick'); e.toggleAttribute('onclick')")]
    [InlineData("e.onclick = other; e.setAttribute('onclick', '')")]
    public void AnEmptiedAttributeRunsNothing(string change) =>
        Assert.Equal("1, 0 []; 1, 0 []", Ask(
            $"['script', 'markup'].map(function (how) {{ var e = made(how), before = click(e); {change}; return before + ', ' + click(e) + ' [' + e.getAttribute('onclick') + ']'; }}).join('; ')"));

    /// <summary>The user's click does not run it either, on what the page has in its markup.</summary>
    [Theory]
    [InlineData("removeAttribute('onclick')")]
    [InlineData("setAttribute('onclick', '')")]
    public void NorDoesTheUsersClick(string change)
    {
        using var page = new ComponentPage("<button id=\"b\" onclick=\"note('ran')\"></button>", "b 10,10,100,50");

        Assert.Equal("ran", page.Click(20, 20).Notes());
        Assert.Equal("", page.Do($"$('b').{change};").Click(20, 20).Notes());
    }

    /// <summary>What a removal has nothing to do with stays: the property's handler where there is no attribute, a listener, another attribute's handler, and what is set after it.</summary>
    [Theory]
    [InlineData("var e = plain(); e.onclick = hit; e.removeAttribute('onclick')", "1 function")]
    [InlineData("var e = made(); e.addEventListener('click', other); e.removeAttribute('onclick')", "10 null")]
    [InlineData("var e = made(); e.setAttribute('onkeydown', 'other()'); e.removeAttribute('onkeydown')", "1 function")]
    [InlineData("var e = made(); e.removeAttribute('onclick'); e.setAttribute('onclick', 'other()')", "10 function")]
    [InlineData("var e = made(); e.removeAttribute('onclick'); e.onclick = other", "10 function")]
    [InlineData("var e = made(); e.toggleAttribute('onclick', true)", "1 function")]
    [InlineData("var e = made(); e.removeAttributeNS('urn:x', 'onclick')", "1 function")]
    [InlineData("var e = made(); e.removeAttributeNS(null, 'ONCLICK')", "1 function")]
    public void WhatIsNotTheAttributesStays(string script, string expected) =>
        Assert.Equal(expected, Ask($"(function () {{ {script}; return left(e); }})()"));

    /// <summary><c>removeAttributeNS</c> takes the attribute of its namespace, and not another one with the same name before it.</summary>
    [Theory]
    [InlineData("null", "0 null, null other()")]
    [InlineData("'urn:x'", "1 function, hit() null")]
    public void TheAttributeOfTheNamespaceGoes(string ns, string expected) =>
        Assert.Equal(expected, Ask(
            "(function (e) { e.setAttributeNS('urn:x', 'onclick', 'other()'); e.setAttributeNS(null, 'onclick', 'hit()');" +
            $" e.removeAttributeNS({ns}, 'onclick'); return left(e) + ', ' + e.getAttributeNS(null, 'onclick') + ' ' + e.getAttributeNS('urn:x', 'onclick'); }})(plain())"));

    /// <summary>The <c>onscroll</c> of the page's body is the window's, and goes from there.</summary>
    [Theory]
    [InlineData("body.setAttribute('onscroll', 'hit()'); body.removeAttribute('onscroll')", "0")]
    [InlineData("body.setAttribute('onscroll', 'hit()'); body.setAttribute('onscroll', '')", "0")]
    [InlineData("window.onscroll = hit; body.removeAttribute('onscroll')", "1")]
    public void SoDoesTheWindowsOnTheBody(string script, string expected) =>
        Assert.Equal(expected, Ask($"(function (body) {{ {script}; hits = 0; window.dispatchEvent(new Event('scroll')); return hits; }})(document.body)"));

    /// <summary>A handler that a listener of the same event takes away does not run any more, here one of an SVG element.</summary>
    [Fact]
    public void AHandlerThatIsRemovedMeanwhile() =>
        Assert.Equal("1 0", Ask(
            "(function (svg, rect) { svg.appendChild(rect); svg.setAttribute('onclick', 'hit()');" +
            " function run() { hits = 0; rect.dispatchEvent(new Event('click', { bubbles: true })); return hits; }" +
            " var before = run(); rect.addEventListener('click', function () { svg.removeAttribute('onclick'); }); return before + ' ' + run(); })" +
            "(document.createElementNS('http://www.w3.org/2000/svg', 'svg'), document.createElementNS('http://www.w3.org/2000/svg', 'rect'))"));
}
