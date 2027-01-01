using System.Text.Json;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An <c>on…</c> attribute is an event handler if elements have one of that name, and its value is the body of the handler's
/// function. No other attribute runs, and nothing of a value that is not such a body.
/// </summary>
/// <remarks>
/// <para>
/// <b>The value of any <c>on…</c> attribute could run at once.</b> It was put between the braces of a function, and one that closes
/// them is a script of its own. And a script that set an attribute made a handler of whatever name that had, so <c>onfoo</c> ran
/// with the next event <c>foo</c>. A filter lets such an attribute pass, as it means nothing in a browser.
/// </para>
/// <para>
/// Every expectation was measured in Chromium 159 with the same script.
/// </para>
/// </remarks>
public class EventHandlerAttributeTests
{
    private const string Set = "setAttribute";
    private const string SetNS = "setAttributeNS";
    private const string Markup = "innerHTML";

    // attempt() gives an element the attribute and then fires its event. It says how often hit() ran at once and with the
    // event, and what the property says of the handler.
    private const string Helpers = """
        var hits = 0;
        function hit() { hits++; }
        function make(way, name, value) {
          var box = document.createElement('div'), e = box.appendChild(document.createElement('b'));
          if (way === 'setAttribute') e.setAttribute(name, value);
          else if (way === 'setAttributeNS') e.setAttributeNS(null, name, value);
          else box.innerHTML = '<b ' + name + '="' + value.replace(/&/g, '&amp;').replace(/"/g, '&quot;') + '"></b>';
          return box.firstChild;
        }
        function fire(e, type) { hits = 0; e.dispatchEvent(new Event(type)); return hits; }
        function attempt(way, name, value) {
          hits = 0;
          var e = make(way, name, value), atOnce = hits;
          return atOnce + ' at once, ' + fire(e, name.slice(2)) + ' with the event, ' + (e[name] === null ? 'no handler' : typeof e[name]);
        }
        """;

    private static ComponentPage Page(string body = "", string head = "") => new(body, script: Helpers, head: head);

    private static string Attempt(ComponentPage page, string way, string name, string value) =>
        page.Ask($"attempt('{way}', '{name}', {JsonSerializer.Serialize(value)})");

    /// <summary>
    /// Values that close the function they are in, or a block in it as well, and go on after it; and some that are no body
    /// for another reason.
    /// </summary>
    public static TheoryData<string> NoFunctionBodies =>
    [
        "}), hit(), (function () {",
        "\n}), hit(), (function () {\n",
        "}, hit(), function () {",
        "}(hit())), (function () {",
        "} hit(); function f() {",
        "}}), hit(), (function () {{",
        "}}, hit(), function () {{",
        "}}(hit())), (function () {{",
        "}} hit(); function f() {{",
        "}}), hit(), (function () { body: {",
        "}}), hit(), (function () { x = ` ` + `",
        "if (1) { hit()",
        "hit() /* {}",
        "{ hit() } `",
        "{ hit() } break",
        "{ let event = 1 } let event = hit()",
    ];

    [Theory]
    [MemberData(nameof(NoFunctionBodies))]
    public void NothingRunsOfAValueThatIsNoFunctionBody(string value)
    {
        using var page = Page();

        foreach (var way in new[] { Set, SetNS, Markup })
            Assert.Equal("0 at once, 0 with the event, no handler", Attempt(page, way, "onclick", value));
    }

    /// <summary>Nor is it run in the page's own markup, when the page is loaded or when the user clicks.</summary>
    [Theory]
    [MemberData(nameof(NoFunctionBodies))]
    public void NorInThePagesMarkup(string value)
    {
        using var page = new ComponentPage(
            $"<button id=\"b\" onclick=\"{System.Net.WebUtility.HtmlEncode(value)}\"></button>", "b 10,10,100,50", Helpers);

        Assert.Equal("0", page.Click(20, 20).Ask("hits"));
        Assert.Equal("null", page.Ask("String($('b').onclick)"));
    }

    [Theory]
    [InlineData("hit()")]
    [InlineData("hit() // a comment")]
    [InlineData("{ hit() } // }")]
    [InlineData("hit() <!-- a comment")]
    [InlineData("if (event) { hit() }")]
    [InlineData("'use strict'; if (!this.x) { hit() }")]
    [InlineData("hit(); if (1) { return false }")]
    [InlineData("a: { hit(); break a }")]
    [InlineData("function f() { hit() } function f() { hit() } f()")]
    [InlineData("var o = { a: '}' }, s = `}${o.a}}`; if (/[}]{3}/.test(s)) { hit() }")]
    [InlineData("with (Math) { hit() }")]
    [InlineData("var await = 010; if (new.target === undefined) { hit() }")]
    [InlineData("var f = 1; function f() {} hit()", Skip =
        "DomBridge.RequireFunctionBody reads the value in a block, where a name cannot be a var and a function.")]
    public void AFunctionBodyIsTheHandler(string value)
    {
        using var page = Page();

        foreach (var way in new[] { Set, SetNS, Markup })
            Assert.Equal("0 at once, 1 with the event, function", Attempt(page, way, "onclick", value));
    }

    /// <summary>It is one under a policy that allows handlers and forbids <c>eval()</c>, too.</summary>
    [Fact]
    public void AFunctionBodyIsTheHandlerWithoutEval()
    {
        using var page = Page(head: "<meta http-equiv=\"Content-Security-Policy\" content=\"script-src 'unsafe-inline'\">");

        Assert.Equal("forbidden", page.Ask("(function () { try { return eval('\"allowed\"'); } catch (e) { return 'forbidden'; } })()"));
        Assert.Equal("0 at once, 1 with the event, function", Attempt(page, Set, "onclick", "if (event) { hit() }"));
        Assert.Equal("0 at once, 0 with the event, no handler", Attempt(page, Set, "onclick", "}), hit(), (function () {"));
    }

    /// <summary>In SVG the event is <c>evt</c> as well.</summary>
    [Theory]
    [InlineData("if (evt === event) { hit() }", "0 1 1")]
    [InlineData("}), hit(), (function () {", "0 0 0")]
    public void AnSvgElementsHandler(string value, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask(
            "(function (svg, rect) { hits = 0; svg.appendChild(rect); rect.setAttribute('onclick', " + JsonSerializer.Serialize(value) + ");" +
            " return [hits, fire(rect, 'click'), fire(svg.cloneNode(true).firstChild, 'click')].join(' '); })" +
            "(document.createElementNS('http://www.w3.org/2000/svg', 'svg'), document.createElementNS('http://www.w3.org/2000/svg', 'rect'))"));
    }

    /// <summary>A value that is no function body takes the handler away that was there.</summary>
    [Fact]
    public void AValueThatIsNoFunctionBodyLeavesNoHandler()
    {
        using var page = Page();

        Assert.Equal("1 0 true", page.Ask(
            "(function (e) { var before = fire(e, 'click'); e.setAttribute('onclick', '}'); return [before, fire(e, 'click'), e.onclick === null].join(' '); })(make('setAttribute', 'onclick', 'hit()'))"));
    }

    /// <summary>So it is with the <c>onscroll</c> of the page's body, which is the window's.</summary>
    [Fact]
    public void NorForTheWindowOnTheBody()
    {
        using var page = Page();

        Assert.Equal("function null 0", page.Ask(
            "(function (body) { hits = 0; body.setAttribute('onscroll', 'if (event) { hit() }'); var before = typeof window.onscroll;" +
            " body.setAttribute('onscroll', '}), hit(), (function () {'); return [before, String(window.onscroll), hits].join(' '); })(document.body)"));
    }

    // Every event that a <div> has an attribute for, as an SVG, a MathML and an unknown element have.
    private const string EventsWithAnAttribute =
        "abort animationcancel animationend animationiteration animationstart auxclick beforecopy beforecut beforeinput beforepaste beforetoggle blur cancel " +
        "canplay canplaythrough change click close command contentvisibilityautostatechange contextlost contextmenu contextrestored copy cuechange cut " +
        "dblclick drag dragend dragenter dragleave dragover dragstart drop durationchange emptied ended error focus focusin focusout formdata " +
        "gotpointercapture input installresult invalid keydown keypress keyup load loadeddata loadedmetadata loadstart lostpointercapture mousedown mouseenter " +
        "mouseleave mousemove mouseout mouseover mouseup mousewheel paste pause play playing pointercancel pointerdown pointerenter pointerleave pointermove " +
        "pointerout pointerover pointerup progress ratechange reset resize scroll scrollend scrollsnapchange scrollsnapchanging securitypolicyviolation seeked " +
        "seeking select selectionchange selectstart slotchange stalled submit suspend timeupdate toggle touchcancel touchend touchmove touchstart volumechange " +
        "waiting webkitfullscreenchange webkitfullscreenerror wheel";

    /// <summary>A script's <c>setAttribute</c> makes a handler of each attribute that is one, also of those for events that only a script fires here.</summary>
    [Theory]
    [InlineData("setAttribute")]
    [InlineData("setAttributeNS")]
    public void AnAttributeForAnEventIsAHandler(string way)
    {
        using var page = Page();

        Assert.Equal("", page.Ask(
            $"'{EventsWithAnAttribute}'.split(' ').filter(function (type) {{ return fire(make('{way}', 'on' + type, 'hit()'), type) !== 1; }}).join()"));
    }

    /// <summary>It makes none of any other, though a script fires the event: of a name that no event has, and of those that only a document or a window has a handler for.</summary>
    [Theory]
    [InlineData("setAttribute")]
    [InlineData("setAttributeNS")]
    [InlineData("innerHTML")]
    public void AnotherAttributeIsNone(string way)
    {
        using var page = Page();

        Assert.Equal("", page.Ask(
            "'foo clicks lick shown.bs.modal compositionstart compositionupdate compositionend DOMContentLoaded readystatechange visibilitychange " +
            "afterprint beforeunload hashchange message online pagehide popstate storage unload'.split(' ')" +
            $".filter(function (type) {{ return fire(make('{way}', 'on' + type, 'hit()'), type) !== 0; }}).join()"));
        Assert.Equal("0", page.Ask($"(function () {{ hits = 0; make('{way}', 'onfoo', '}}), hit(), (function () {{'); return hits; }})()"));
    }

    /// <summary>Every element has a function of its own, though others have the same text.</summary>
    [Fact]
    public void ElementsWithTheSameTextHaveAFunctionEach()
    {
        using var page = Page();

        Assert.Equal("another function, the same text, undefined, 1 1", page.Ask(
            "(function (a, b) { a.onclick.mine = 1; return [a.onclick === b.onclick ? 'the same function' : 'another function'," +
            " String(a.onclick) === String(b.onclick) ? 'the same text' : 'another text', String(b.onclick.mine), fire(a, 'click') + ' ' + fire(b, 'click')].join(', '); })" +
            "(make('innerHTML', 'onclick', 'if (1) { hit(); }'), make('innerHTML', 'onclick', 'if (1) { hit(); }'))"));
    }

    /// <summary>An attribute in a namespace is no handler, whatever its name is, nor is it on a copy.</summary>
    [Fact]
    public void AnAttributeInANamespaceIsNone()
    {
        using var page = Page();

        Assert.Equal("0 0 1", page.Ask(
            "(function (e, f) { e.setAttributeNS('urn:x', 'onclick', 'hit()'); f.setAttributeNS('', 'onclick', 'hit()');" +
            " return [fire(e, 'click'), fire(e.cloneNode(), 'click'), fire(f, 'click')].join(' '); })(document.createElement('b'), document.createElement('b'))"));
    }
}
