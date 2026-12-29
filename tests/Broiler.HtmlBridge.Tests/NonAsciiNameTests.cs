using static Broiler.HtmlBridge.Tests.FrameScene;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The name of an element, an attribute, an event or a DOCTYPE is the same in any ASCII case and in no other, as in HTML and
/// the DOM. One with U+212A KELVIN SIGN in it is not the one with a <c>k</c> there.
/// </summary>
/// <remarks>
/// <para>
/// <b>It was.</b> The bridge lower-cased names with <see cref="string.ToLowerInvariant()"/>, and in JavaScript with
/// <c>toLowerCase()</c>. Both make a <c>k</c> of that sign. So <c>setAttribute</c> with <c>onclic</c> and the sign set the
/// click handler, after a filter that looks the name up had seen an attribute that means nothing, as it does in a browser.
/// And an element <c>lin</c> with the sign had what a <c>link</c> has.
/// </para>
/// <para>
/// Broiler.Dom did the same up to 0.1.0-preview.20. So the attribute was a handler where the parser made it, or a copy of
/// the element had it.
/// </para>
/// </remarks>
public class NonAsciiNameTests
{
    private const string Set = "setAttribute('";
    private const string SetNS = "setAttributeNS(null, '";

    /// <summary>A page with a field <c>#b</c>, for the user to click and to type in.</summary>
    private static ComponentPage Page(string attributes = "") => new($"<input id=\"b\" {attributes}>", "b 10,10,100,50");

    private static string ClickAndType(ComponentPage page) => page.Click(20, 20).Key("a").Notes();

    /// <summary>The user clicks the field and presses a key in it, and neither runs what the attribute says.</summary>
    [Theory]
    [InlineData(Set, "onclic\u212A")]
    [InlineData(SetNS, "onclic\u212A")]
    [InlineData(Set, "on\u212Aeydown")]
    [InlineData(SetNS, "on\u212Aeydown")]
    public void AnAttributeWithTheSignIsNoHandler(string set, string name)
    {
        using var page = Page();
        page.Do($"$('b').{set}{name}', 'note(event.type)');");

        Assert.Equal("", ClickAndType(page));
        Assert.Equal("true", page.Ask("$('b').onclick === null && $('b').onkeydown === null"));
    }

    /// <summary>One without it is, in any ASCII case.</summary>
    [Theory]
    [InlineData(Set, "onclick", "onkeydown")]
    [InlineData(Set, "ONCLICK", "ONKEYDOWN")]
    [InlineData(Set, "OnClick", "onKeyDown")]
    [InlineData(SetNS, "onclick", "onkeydown")]
    public void AHandlerThatAScriptSets(string set, string click, string key)
    {
        using var page = Page();
        page.Do($"$('b').{set}{click}', 'note(event.type)'); $('b').{set}{key}', 'note(event.type)');");

        Assert.Equal("click, keydown", ClickAndType(page));
    }

    /// <summary>So is one in the markup.</summary>
    [Theory]
    [InlineData("onclick", "onkeydown")]
    [InlineData("ONCLICK", "ONKEYDOWN")]
    [InlineData("OnClick", "onKeyDown")]
    public void AHandlerInTheMarkup(string click, string key)
    {
        using var page = Page($"{click}=\"note(event.type)\" {key}=\"note(event.type)\"");

        Assert.Equal("click, keydown", ClickAndType(page));
    }

    /// <summary>
    /// One with the sign in the markup of the page is none, after a filter has let it pass. Neither is it in a copy of the
    /// element, or in what a script makes of its markup. The one without the sign runs in each.
    /// </summary>
    [Theory]
    [InlineData("onclic\u212A", "")]
    [InlineData("onclick", "ran, ran, ran")]
    public void TheMarkupHasAHandlerOnlyByItsName(string name, string expected)
    {
        using var page = new ComponentPage($"<p id=\"b\" {name}=f()>x</p>", "b 10,10,100,50", "function f() { note('ran'); }");
        page.Click(20, 20).Do(
            "$('b').cloneNode(true).click();" +
            "var parsed = document.createElement('div'); parsed.innerHTML = $('b').outerHTML; parsed.firstChild.click();");

        Assert.Equal(expected, page.Notes());
        Assert.Equal($"{expected.Length > 0}, {expected.Length > 0}, f()", page.Ask(
            $"[$('b').onclick !== null, $('b').hasAttribute('onclick'), $('b').getAttribute('{name}')].join(', ')"), ignoreCase: true);
    }

    /// <summary>
    /// Nor is what belongs to another attribute. Only ASCII white space divides two, and a name can begin with an <c>=</c>.
    /// </summary>
    [Theory]
    [InlineData("title=x\u00A0onclick=f()")]
    [InlineData("title=\"x\"\u00A0onclick=f()")]
    [InlineData("=\"a\"onclick=f()")]
    public void WhatIsNoAttributeOfItsOwnIsNoHandler(string attributes)
    {
        using var page = new ComponentPage($"<p id=\"b\" {attributes}>x</p>", "b 10,10,100,50", "function f() { note('ran'); }");

        Assert.Equal("", page.Click(20, 20).Notes());
        Assert.Equal("false", page.Ask("$('b').onclick !== null || $('b').hasAttribute('onclick')"));
    }

    /// <summary>The attribute has the name that it was given, and is not found by the other one.</summary>
    [Theory]
    [InlineData(Set, "onclic\u212A", "onclick")]
    [InlineData(SetNS, "onclic\u212A", "onclick")]
    [InlineData(Set, "on\u212Aeydown", "onkeydown")]
    [InlineData(SetNS, "on\u212Aeydown", "onkeydown")]
    public void AnAttributeKeepsItsName(string set, string name, string other)
    {
        using var page = Page();

        Assert.Equal($"{name} {name} f() false null", page.Ask(
            $"(function (e) {{ e.{set}{name}', 'f()'); return [e.getAttributeNames(), e.attributes[0].name, e.getAttribute('{name}')," +
            $" e.hasAttribute('{other}'), String(e.getAttribute('{other}'))].join(' '); }})(document.createElement('p'))"));
    }

    /// <summary>
    /// An element with the sign is an unknown one like any other, and neither is nor has anything of a <c>link</c> or a <c>track</c>:
    /// its interface, those of the three it is an instance of, and those of a link's members that it has.
    /// </summary>
    [Theory]
    [InlineData("lin\u212A", "HTMLUnknownElement|HTMLUnknownElement|")]
    [InlineData("LIN\u212A", "HTMLUnknownElement|HTMLUnknownElement|")]
    [InlineData("trac\u212A", "HTMLUnknownElement|HTMLUnknownElement|")]
    [InlineData("linx", "HTMLUnknownElement|HTMLUnknownElement|")]
    [InlineData("link", "HTMLLinkElement|HTMLLinkElement|href rel sheet")]
    [InlineData("LINK", "HTMLLinkElement|HTMLLinkElement|href rel sheet")]
    [InlineData("track", "HTMLTrackElement|HTMLTrackElement|")]
    public void AnElementWithTheSignIsUnknown(string tag, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask(
            "(function (e) { return [e.constructor.name," +
            " ['HTMLLinkElement', 'HTMLTrackElement', 'HTMLUnknownElement'].filter(function (name) { return e instanceof window[name]; }).join(' ')," +
            $" ['href', 'rel', 'sheet'].filter(function (name) {{ return name in e; }}).join(' ')].join('|'); }})(document.createElement('{tag}'))"));
    }

    /// <summary>An element with a name that HTML has is an instance of its interface, and is not unknown.</summary>
    [Fact]
    public void AnElementIsAnInstanceOfItsInterface()
    {
        using var page = Page();

        Assert.Equal("", page.Ask(
            "('a area article audio b base blockquote body br button canvas caption code col colgroup data datalist del details dialog dir div dl embed fieldset font form frame " +
            "frameset h1 h6 head hr html iframe img input ins kbd label legend li link listing map mark marquee menu meta meter object ol optgroup option output p param picture " +
            "pre progress q script section select slot source span strike style table tbody td template textarea tfoot th thead time title tr track ul video wbr xmp').split(' ')" +
            ".filter(function (tag) { var e = document.createElement(tag); return !(e instanceof window[e.constructor.name]) || e instanceof HTMLUnknownElement; }).join()"));
        Assert.Equal("true,true,false", page.Ask(
            "['audio', 'video', 'source'].map(function (tag) { return document.createElement(tag) instanceof HTMLMediaElement; }).join()"));
    }

    /// <summary>An element of an XML document, which the bridge makes itself, keeps its name.</summary>
    [Fact]
    public void AnElementOfAnXhtmlFrameKeepsItsName()
    {
        using var scene = new FrameScene(SameOriginXhtml, Xhtml("say(document.body.firstChild.localName);", body: "<lin\u212A/>"));

        Assert.Equal("lin\u212A", scene.Said);
    }

    /// <summary>So does a DOCTYPE that a script makes.</summary>
    [Theory]
    [InlineData("\u212A")]
    [InlineData("\u00C9")]
    public void ADoctypeKeepsItsName(string name)
    {
        using var page = Page();

        Assert.Equal(name, page.Ask($"document.implementation.createDocumentType('{name}', '', '').name"));
    }
}
