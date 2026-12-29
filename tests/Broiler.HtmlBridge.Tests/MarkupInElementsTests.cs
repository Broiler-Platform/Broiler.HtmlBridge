namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What becomes of the markup that a script puts into an element, whichever element that is and whichever way it goes in.
/// </summary>
/// <remarks>
/// <para>
/// <b>Much of it was lost.</b> The parser had the element open, so a tag that ends such an element in a page, as a <c>div</c> does
/// an open <c>p</c>, ended this one, and what came after it was thrown away. So was what a table does not take, such as a text.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages.
/// </para>
/// </remarks>
public class MarkupInElementsTests
{
    private const string Helpers =
        "var box = $('box'), e = $('e'), b = $('b'), told = [];" +
        "function made(tag, markup) { var x = document.createElement(tag); x.innerHTML = markup; return x; }" +
        "function put(tag, markup) { return made(tag, markup).innerHTML; }" +
        "function all() { return [].join.call(arguments, ', '); }";

    private const string Paragraph = "<p id=\"e\">1<b id=\"b\">2</b>3</p>";
    private const string Rows = "<table><tbody id=\"e\"><tr id=\"b\"><td>2</td></tr></tbody></table>";

    private static ComponentPage Page(string content = "", string script = "") =>
        new($"<div id=\"box\">{content}</div>", script: Helpers + script);

    // ── Whatever the element ─────────────────────────────────────────────────

    /// <summary>What ends an element in a page, or can't be in it, does not end the one that a script fills.</summary>
    [Theory]
    [InlineData("p", "<div>a</div>b", "<div>a</div>b")]
    [InlineData("p", "<p>a<p>b", "<p>a</p><p>b</p>")]
    [InlineData("p", "<ul><li>a<li>b</ul>c", "<ul><li>a</li><li>b</li></ul>c")]
    [InlineData("p", "<table><tr><td>a</table>b", "<table><tbody><tr><td>a</td></tr></tbody></table>b")]
    [InlineData("p", "a<h2>b</h2><hr>c", "a<h2>b</h2><hr>c")]
    [InlineData("p", "<div>a</p>b</div>c", "<div>a<p></p>b</div>c")]
    [InlineData("li", "<li>a</li>b", "<li>a</li>b")]
    [InlineData("li", "a<li>b<li>c", "a<li>b</li><li>c</li>")]
    [InlineData("dt", "a<dd>b", "a<dd>b</dd>")]
    [InlineData("dd", "<dt>a<dd>b</dd>c", "<dt>a</dt><dd>b</dd>c")]
    [InlineData("option", "<option>a<option>b", "<option>a</option><option>b</option>")]
    [InlineData("optgroup", "<optgroup><option>a</optgroup>b", "<optgroup><option>a</option></optgroup>b")]
    [InlineData("head", "<div>a</div>b", "<div>a</div>b")]
    [InlineData("head", " <meta name=\"a\"> b", " <meta name=\"a\"> b")]
    [InlineData("td", "<td>a</td>b", "ab")]
    [InlineData("td", "<tr><td>a</td></tr>b", "ab")]
    [InlineData("td", "<p>a<table><tr><td>b</table>c", "<p>a</p><table><tbody><tr><td>b</td></tr></tbody></table>c")]
    [InlineData("th", "a<th>b", "ab")]
    [InlineData("caption", "<caption>a</caption>b", "ab")]
    [InlineData("section", "a</section></div>b", "ab")]
    [InlineData("x-x", "a</x-x></div>b", "ab")]
    public void AllOfItIsThere(string tag, string markup, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"put('{tag}', '{markup}')"));
    }

    /// <summary>A table keeps what it does not take, before the rows or after them, and makes the parts that have no tag.</summary>
    [Theory]
    [InlineData("table", "Loading", "Loading")]
    [InlineData("table", "<p>No data</p>", "<p>No data</p>")]
    [InlineData("table", "a<tr><td>b</td></tr>c", "a<tbody><tr><td>b</td></tr></tbody>c")]
    [InlineData("table", "<tr><td>a</td></tr>b<tr><td>c</td></tr>", "<tbody><tr><td>a</td></tr><tr><td>c</td></tr></tbody>b")]
    [InlineData("table", "<td>a</td>b<td>c</td>", "<tbody><tr><td>a</td><td>c</td></tr></tbody>b")]
    [InlineData("table", "<caption>a</caption>b<tr><td>c", "<caption>a</caption>b<tbody><tr><td>c</td></tr></tbody>")]
    [InlineData("table", "<tr><td>a</td></tr><caption>b</caption><td>c", "<tbody><tr><td>a</td></tr></tbody><caption>b</caption><tbody><tr><td>c</td></tr></tbody>")]
    [InlineData("table", "<tr><td>a</td></tr><tfoot><tr><td>b", "<tbody><tr><td>a</td></tr></tbody><tfoot><tr><td>b</td></tr></tfoot>")]
    [InlineData("table", "<col><col>a<col><tr><td>b", "<colgroup><col><col></colgroup>a<colgroup><col></colgroup><tbody><tr><td>b</td></tr></tbody>")]
    [InlineData("table", "<col><tr><td>a</td></tr><col><tr><td>b", "<colgroup><col></colgroup><tbody><tr><td>a</td></tr></tbody><colgroup><col></colgroup><tbody><tr><td>b</td></tr></tbody>")]
    [InlineData("table", "<col><colgroup><col></colgroup><col><tr>", "<colgroup><col></colgroup><colgroup><col></colgroup><colgroup><col></colgroup><tbody><tr></tr></tbody>")]
    [InlineData("table", "<svg></svg><tr><td>a", "<svg></svg><tbody><tr><td>a</td></tr></tbody>")]
    [InlineData("table", "<table><tr><td>a</td></tr>", "<tbody><tr><td>a</td></tr></tbody>")]
    [InlineData("table", "<tr><td>a<table><tr><td>b</table>c<td>d", "<tbody><tr><td>a<table><tbody><tr><td>b</td></tr></tbody></table>c</td><td>d</td></tr></tbody>")]
    [InlineData("tbody", "Loading", "Loading")]
    [InlineData("tbody", "<tr><td>a</td></tr><div>b</div><tr><td>c</td></tr>", "<tr><td>a</td></tr><div>b</div><tr><td>c</td></tr>")]
    [InlineData("tbody", "<td>a<th>b<tr><td>c", "<tr><td>a</td><th>b</th></tr><tr><td>c</td></tr>")]
    [InlineData("tbody", "<td>a</td>b<td>c</td><tr></tr><td>d", "<tr><td>a</td><td>c</td></tr>b<tr></tr><tr><td>d</td></tr>")]
    [InlineData("tbody", "<tbody><tr><td>a</td></tr></tbody>b", "<tr><td>a</td></tr>b")]
    [InlineData("tbody", "<caption>a</caption><col><tr><td>b", "a<tr><td>b</td></tr>")]
    [InlineData("tbody", "<tr>a<td>b</td></tr>", "<tr><td>b</td></tr>a")]
    [InlineData("thead", "a<th>b", "a<tr><th>b</th></tr>")]
    [InlineData("tfoot", "<td>a</td>b", "<tr><td>a</td></tr>b")]
    [InlineData("tr", "Loading", "Loading")]
    [InlineData("tr", "a<td>b</td>c", "a<td>b</td>c")]
    [InlineData("tr", "<tr><td>a</td></tr><tr><td>b</td></tr>", "<td>a</td><td>b</td>")]
    public void ATableKeepsWhatItDoesNotTake(string tag, string markup, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"put('{tag}', '{markup}')"));
    }

    /// <summary>
    /// The markup of a page is no other case, and nor is a table in what a script sets. What a table does not take goes in
    /// front of it, and of the parts of one without a table only the content stays.
    /// </summary>
    [Theory]
    [InlineData("a<tr>b", "ab")]
    [InlineData("a<td>b</td>c", "abc")]
    [InlineData("<table><tr>a<td>b</td></tr></table>", "a<table><tbody><tr><td>b</td></tr></tbody></table>")]
    [InlineData("<table><tr><td>a</td></tr>b</table>", "b<table><tbody><tr><td>a</td></tr></tbody></table>")]
    [InlineData("<table><tr><input><td>a</td></tr></table>", "<input><table><tbody><tr><td>a</td></tr></tbody></table>")]
    [InlineData("<table><tr><input type=\"hidden\"><td>a</td></tr></table>", "<table><tbody><tr><input type=\"hidden\"><td>a</td></tr></tbody></table>")]
    [InlineData("<table><tr><form><td>a</td></form></tr></table>", "<table><tbody><tr><form></form><td>a</td></tr></tbody></table>")]
    public void APageAndAScriptGetTheSameTable(string markup, string expected)
    {
        using var page = Page(markup);

        Assert.Equal(expected, page.Ask("box.innerHTML"));
        Assert.Equal(expected, page.Ask($"put('div', '{markup}')"));
    }

    /// <summary>What may stand between the parts of a table stays right there.</summary>
    [Theory]
    [InlineData("table", " <tr> <td>a</td> </tr> <!--b--><script>c<\\/script><tr><td>d", " <tbody><tr> <td>a</td> </tr> <!--b--><script>c</script><tr><td>d</td></tr></tbody>")]
    [InlineData("table", "<col> <!--a--><template>b</template><col>", "<colgroup><col> <!--a--><template>b</template><col></colgroup>")]
    [InlineData("table", "<col><script>a<\\/script><col>", "<colgroup><col></colgroup><script>a</script><colgroup><col></colgroup>")]
    [InlineData("table", "<tr></tr><input type=\"HIDDEN\"><input><tr></tr>", "<tbody><tr></tr><input type=\"HIDDEN\"><tr></tr></tbody><input>")]
    [InlineData("tbody", "<td>a</td> <template>b</template><style>c</style>", "<tr><td>a</td> <template>b</template><style>c</style></tr>")]
    [InlineData("tr", "<td>a</td> <!--b--><p>c</p><td>d", "<td>a</td> <!--b--><p>c</p><td>d</td>")]
    public void WhatMayStandBetweenRowsStaysThere(string tag, string markup, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"put('{tag}', '{markup}')"));
    }

    /// <summary>A space that does not break is a text like any other, and the texts that meet are one.</summary>
    [Fact]
    public void ATextIsOneText()
    {
        using var page = Page();

        Assert.Equal("2, true", page.Ask("(x = made('table', '<tr></tr>&nbsp;<tr></tr>'), all(x.rows.length, x.lastChild.data === '\\u00a0'))"));
        Assert.Equal("1, abc", page.Ask("(x = made('td', 'a<td>b</td>c'), all(x.childNodes.length, x.firstChild.data))"));
        Assert.Equal("1, ab", page.Ask("(x = made('tr', 'a</tr>b'), all(x.childNodes.length, x.firstChild.data))"));
    }

    /// <summary>So it is with a row that is in no table. Chromium leaves its tags out, but not what is in it.</summary>
    [Theory]
    [InlineData("div", "a<tr>b")]
    [InlineData("p", "<tr>a</tr>b")]
    [InlineData("td", "<p><tbody>a</tbody></p>b")]
    [InlineData("select", "<option>a</option>b")]
    public void ARowInNoTableKeepsItsText(string tag, string markup)
    {
        using var page = Page();

        Assert.Equal("ab", page.Ask($"made('{tag}', '{markup}').textContent"));
    }

    /// <summary>What is parsed in a way of its own still is.</summary>
    [Theory]
    [InlineData("div", "a</div>b<p>c<p>d", "2, ab<p>c</p><p>d</p>")]
    [InlineData("body", "<p>a</body>b", "1, <p>ab</p>")]
    [InlineData("html", "<title>a</title><p>b", "2, <head><title>a</title></head><body><p>b</p></body>")]
    [InlineData("select", "<option>a<option>b", "2, <option>a</option><option>b</option>")]
    [InlineData("colgroup", "<col><col>", "2, <col><col>")]
    [InlineData("template", "<tr><td>a</td></tr>b", "0, <tr><td>a</td></tr>b")]
    [InlineData("textarea", "<p>a</p>", "0, &lt;p&gt;a&lt;/p&gt;")]
    [InlineData("title", "<b>a</b>", "0, &lt;b&gt;a&lt;/b&gt;")]
    [InlineData("style", "<b>a</b>", "0, <b>a</b>")]
    [InlineData("script", "<b>a</b>", "0, <b>a</b>")]
    [InlineData("iframe", "<p>a</p>", "0, <p>a</p>")]
    [InlineData("noscript", "<p>a</p>", "0, <p>a</p>")]
    [InlineData("xmp", "<p>a</p>", "0, <p>a</p>")]
    public void WhatHasRulesOfItsOwnKeepsThem(string tag, string markup, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"(x = made('{tag}', '{markup}'), all(x.children.length, x.innerHTML))"));
    }

    /// <summary>
    /// An element that contains only text has all of the markup as its text, its own end tag too. What came behind that was
    /// markup, so what a script had set on a text area made a picture with a handler.
    /// </summary>
    [Theory]
    [InlineData("textarea", "&lt;/textarea&gt;&lt;i&gt;a&lt;/i&gt;")]
    [InlineData("title", "&lt;/title&gt;&lt;i&gt;a&lt;/i&gt;")]
    [InlineData("style", "</style><i>a</i>")]
    [InlineData("xmp", "</xmp><i>a</i>")]
    public void NothingGetsOutOfAText(string tag, string expected)
    {
        using var page = Page();

        Assert.Equal($"0, {expected}", page.Ask($"(x = made('{tag}', '</{tag}><i>a</i>'), all(x.children.length, x.innerHTML))"));
    }

    /// <summary>What a script puts into a drawing is drawn, and not what it puts into an element that is only called so.</summary>
    [Theory]
    [InlineData("document.createElementNS('http://www.w3.org/2000/svg', 'g')", "http://www.w3.org/2000/svg, <circle></circle>a")]
    [InlineData("document.createElement('svg')", "http://www.w3.org/1999/xhtml, <circle></circle>a")]
    [InlineData("document.createElement('math')", "http://www.w3.org/1999/xhtml, <circle></circle>a")]
    public void ADrawingHoldsADrawing(string element, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"(x = {element}, x.innerHTML = '<circle></circle>a', all(x.firstChild.namespaceURI, x.innerHTML))"));
    }

    // ── Whichever way ────────────────────────────────────────────────────────

    /// <summary>It all gets into a paragraph, and into a list item, by any of the ways.</summary>
    [Theory]
    [InlineData("e.innerHTML = markup", "<p>a</p>b")]
    [InlineData("e.insertAdjacentHTML('afterbegin', markup)", "<p>a</p>b1<b id=\"b\">2</b>3")]
    [InlineData("e.insertAdjacentHTML('beforeend', markup)", "1<b id=\"b\">2</b>3<p>a</p>b")]
    [InlineData("b.insertAdjacentHTML('beforebegin', markup)", "1<p>a</p>b<b id=\"b\">2</b>3")]
    [InlineData("b.insertAdjacentHTML('afterend', markup)", "1<b id=\"b\">2</b><p>a</p>b3")]
    [InlineData("b.outerHTML = markup", "1<p>a</p>b3")]
    [InlineData("r = document.createRange(), r.selectNode(b), e.append(r.createContextualFragment(markup))", "1<b id=\"b\">2</b>3<p>a</p>b")]
    [InlineData("e = e.attachShadow({ mode: 'open' }), e.innerHTML = markup", "<p>a</p>b")]
    public void EveryWayLeadsIntoAParagraph(string way, string expected)
    {
        using var page = Page(Paragraph, "var markup = '<p>a</p>b';");

        Assert.Equal(expected, page.Ask($"({way}, e.innerHTML)"));
    }

    /// <summary>And into a table.</summary>
    [Theory]
    [InlineData("e.innerHTML = markup", "<tr><td>a</td></tr>b")]
    [InlineData("e.insertAdjacentHTML('afterbegin', markup)", "<tr><td>a</td></tr>b<tr id=\"b\"><td>2</td></tr>")]
    [InlineData("e.insertAdjacentHTML('beforeend', markup)", "<tr id=\"b\"><td>2</td></tr><tr><td>a</td></tr>b")]
    [InlineData("b.insertAdjacentHTML('beforebegin', markup)", "<tr><td>a</td></tr>b<tr id=\"b\"><td>2</td></tr>")]
    [InlineData("b.insertAdjacentHTML('afterend', markup)", "<tr id=\"b\"><td>2</td></tr><tr><td>a</td></tr>b")]
    [InlineData("b.outerHTML = markup", "<tr><td>a</td></tr>b")]
    [InlineData("r = document.createRange(), r.selectNode(b), e.append(r.createContextualFragment(markup))", "<tr id=\"b\"><td>2</td></tr><tr><td>a</td></tr>b")]
    public void EveryWayLeadsIntoATable(string way, string expected)
    {
        using var page = Page(Rows, "var markup = '<tr><td>a</td></tr>b';");

        Assert.Equal(expected, page.Ask($"({way}, e.innerHTML)"));
    }

    // ── What is made of it ───────────────────────────────────────────────────

    /// <summary>The parts of a table that have no tag are parts like the others.</summary>
    [Fact]
    public void WhatIsMadeIsATable()
    {
        using var page = Page("", "var t = made('table', '<col><td colspan=\"2\">a'), g = t.firstChild, s = t.lastChild; box.append(t);");

        Assert.Equal("COLGROUP, TBODY, TR, 1, 1, 1", page.Ask("all(g.tagName, s.tagName, s.firstChild.tagName, t.tBodies.length, t.rows.length, t.rows[0].cells.length)"));
        Assert.Equal("http://www.w3.org/1999/xhtml, true, true, true", page.Ask("all(s.namespaceURI, s.ownerDocument === document, s instanceof HTMLTableSectionElement, t.rows[0] instanceof HTMLTableRowElement)"));
        Assert.Equal("true, true, 0", page.Ask("all(document.querySelector('tbody > tr > td') === t.rows[0].cells[0], document.querySelector('colgroup') === g, (t.deleteRow(0), t.rows.length))"));
    }

    /// <summary>A script in the markup does not run, and a handler does.</summary>
    [Theory]
    [InlineData("p", "<div><script>told.push(\\'ran\\')<\\/script><i onclick=\"told.push(\\'pressed\\')\">a</i></div>")]
    [InlineData("tr", "<td><script>told.push(\\'ran\\')<\\/script><i onclick=\"told.push(\\'pressed\\')\">a</i></td>b")]
    public void AHandlerInItRunsAndAScriptDoesNot(string tag, string markup)
    {
        using var page = Page();

        Assert.Equal("pressed", page.Ask($"(box.append(made('{tag}', '{markup}')), box.querySelector('i').click(), told.join())"));
    }

    /// <summary>A component in the markup is made once, and told once that it is there.</summary>
    [Theory]
    [InlineData("p", "<div><x-x></x-x></div>")]
    [InlineData("table", "<td><x-x></x-x></td>a")]
    public void AComponentInItIsMadeOnce(string tag, string markup)
    {
        using var page = Page("", "customElements.define('x-x', class extends HTMLElement { constructor() { super(); told.push('made'); } connectedCallback() { told.push('in ' + this.parentNode.localName); } });");
        var parent = tag == "p" ? "div" : "td";

        Assert.Equal($"made,in {parent}", page.Ask($"(x = document.createElement('{tag}'), box.append(x), x.innerHTML = '{markup}', told.join())"));
    }
}
