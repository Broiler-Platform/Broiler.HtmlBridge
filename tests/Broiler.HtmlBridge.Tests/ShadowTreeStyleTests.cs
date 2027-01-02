using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a script reads of the styles of a component: <c>getComputedStyle</c> of its host, of the elements of
/// its shadow tree and of what is in its slots.
/// </summary>
/// <remarks>
/// <para>
/// <b>A shadow tree had next to no styles.</b> Each topmost element of one was a style scope of its own: a
/// <c>&lt;style&gt;</c> beside it was not in that scope, nothing came down from the host or from a slot, and
/// no <c>:host</c>, <c>::slotted()</c> or <c>::part()</c> rule reached an element. One engine now styles a
/// document with all of its shadow trees, and is told which tree each sheet is in
/// (DomBridge/ComputedStyle.cs).
/// </para>
/// <para>
/// Every expectation is Chromium's for the same page.
/// </para>
/// </remarks>
public class ShadowTreeStyleTests
{
    private const string PageUrl = "https://example.test/components";

    private const string Helpers = """
        function $(selector) { return document.querySelector(selector); }
        function c(element) {
          var color = getComputedStyle(element).color;
          return { 'rgb(0, 128, 0)': 'green', 'rgb(255, 0, 0)': 'red', 'rgb(0, 0, 255)': 'blue', 'rgb(0, 0, 0)': '-' }[color] || color;
        }
        function component(css, html, mode) {
          var host = document.createElement('div'), root = host.attachShadow({ mode: mode || 'open' });
          root.innerHTML = '<style>' + css + '</style>' + html;
          return [host, root];
        }
        """;

    private static string Run(string body, string script) => PageProbe.RunGuarded(
        $"<html><body>{body}<div id=\"out\"></div></body></html>", PageUrl, Helpers, $"(function () {{ {script} }})()");

    /// <summary>
    /// The colours of the host, an element in it, what is in its slot, an element of a component in it, and
    /// an element of the page outside of it.
    /// </summary>
    [Theory]
    [InlineData("", "b { GREEN }", "- green - - -")]
    [InlineData("b { RED }", "", "- - - - red")]
    [InlineData("x-h { GREEN }", "", "green green green green -")]
    [InlineData("", ":host { GREEN }", "green green green green -")]
    [InlineData("x-h { BLUE }", ":host { GREEN }", "blue blue blue blue -")]
    [InlineData("x-h { BLUE }", ":host { GREEN !important }", "green green green green -")]
    [InlineData("", "::slotted(i) { GREEN }", "- - green - -")]
    [InlineData("i { BLUE }", "::slotted(i) { GREEN }", "- - blue - -")]
    [InlineData("", "slot { GREEN }", "- - green - -")]
    [InlineData("", "i { RED }", "- - - - -")]
    [InlineData("x-h::part(label) { GREEN }", "b { RED }", "- green - - -")]
    [InlineData("x-h::part(handed) { GREEN }", "", "- - - green -")]
    [InlineData("x-h::part(inner) { RED }", "", "- - - - -")]
    [InlineData("", "x-i::part(inner) { GREEN }", "- - - green -")]
    [InlineData(":host, ::slotted(i), slot { RED }", "", "- - - - -")]
    [InlineData("x-h { --c: rgb(0, 128, 0) }", "b { color: var(--c, red) }", "- green - - -")]
    [InlineData("", "@media (min-width: 1px) { b { GREEN } }", "- green - - -")]
    [InlineData("", ":host(.on) b { RED } :host(x-h) b { GREEN }", "- green - - -")]
    [InlineData("x-h { GREEN } x-h * { RED }", "", "green green red green -")]
    [InlineData("@layer a { ::part(label) { GREEN } }", "#none, b { RED }", "- green - - -")]
    public void APageAndItsComponentsStyleWhatIsTheirs(string page, string component, string colors) =>
        Assert.Equal(colors, Run(
            $"""
            <style>{Css(page)}</style>
            <x-h><template shadowrootmode="open"><style>{Css(component)}</style>
              <p><b part="label">in</b></p><slot></slot>
              <x-i exportparts="inner: handed"><template shadowrootmode="open"><em part="inner">deep</em></template></x-i>
            </template><i>slotted</i></x-h><b>page</b>
            """,
            """
            var host = $('x-h'), root = host.shadowRoot;
            return [host, root.querySelector('b'), host.querySelector('i'),
                    root.querySelector('x-i').shadowRoot.querySelector('em'), $('body > b')].map(c).join(' ');
            """));

    private static string Css(string css) => css
        .Replace("GREEN", "color: rgb(0, 128, 0)").Replace("RED", "color: rgb(255, 0, 0)").Replace("BLUE", "color: rgb(0, 0, 255)");

    [Fact]
    public void AClassOfTheHostIsNoticed() =>
        Assert.Equal("- green -", Run("", """
            const [h, r] = component(':host(.on) b { color: rgb(0, 128, 0) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            h.className = 'on';
            const two = c(b);
            h.className = '';
            return [one, two, c(b)].join(' ')
            """));

    [Fact]
    public void AClassInTheComponentIsNoticed() =>
        Assert.Equal("- green -", Run("", """
            const [h, r] = component('.x { color: rgb(0, 128, 0) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            b.className = 'x';
            const two = c(b);
            b.className = '';
            return [one, two, c(b)].join(' ')
            """));

    [Fact]
    public void TheTextOfItsSheetIsNoticed() =>
        Assert.Equal("red green blue", Run("", """
            const [h, r] = component('b { color: rgb(255, 0, 0) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            s.textContent = 'b { color: rgb(0, 128, 0) }';
            const two = c(b);
            s.firstChild.data = 'b { color: rgb(0, 0, 255) }';
            return [one, two, c(b)].join(' ')
            """));

    [Fact]
    public void ASheetTakenOutAndAnotherPutInAreNoticed() =>
        Assert.Equal("red - green", Run("", """
            const [h, r] = component('b { color: rgb(255, 0, 0) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            s.remove();
            const two = c(b);
            const t = document.createElement('style');
            t.textContent = 'b { color: rgb(0, 128, 0) }';
            r.append(t);
            return [one, two, c(b)].join(' ')
            """));

    [Fact]
    public void ASheetOfThePageReachesItThroughPartAlone() =>
        Assert.Equal("red red green", Run("", """
            const [h, r] = component('b { color: rgb(255, 0, 0) }', '<p><b part=l>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            const t = document.createElement('style');
            t.textContent = 'b { color: rgb(0, 0, 255) }';
            document.body.append(t);
            const two = c(b);
            t.textContent = '::part(l) { color: rgb(0, 128, 0) }';
            return [one, two, c(b)].join(' ')
            """));

    [Fact]
    public void ANewPartIsNoticed() =>
        Assert.Equal("- green -", Run("<style>::part(l) { color: rgb(0, 128, 0) }</style>", """
            const [h, r] = component('', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            b.setAttribute('part', 'l');
            const two = c(b);
            b.removeAttribute('part');
            return [one, two, c(b)].join(' ')
            """));

    [Fact]
    public void ItInheritsFromTheStyleAttributeOfTheHost() =>
        Assert.Equal("red green", Run("", """
            const [h, r] = component(':host { color: rgb(255, 0, 0) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            h.style.color = 'rgb(0, 128, 0)';
            return [one, c(b)].join(' ')
            """));

    [Fact]
    public void ItInheritsAVariableOfTheHost() =>
        Assert.Equal("red green", Run("", """
            const [h, r] = component('b { color: var(--c, rgb(255, 0, 0)) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            h.style.setProperty('--c', 'rgb(0, 128, 0)');
            return [one, c(b)].join(' ')
            """));

    [Fact]
    public void WhatMovesToAnotherSlotInheritsFromThatOne() =>
        Assert.Equal("green blue green", Run("", """
            const [h, r] = component('div { color: rgb(0, 128, 0) } span { color: rgb(0, 0, 255) }', '<b></b><div><slot name=a></slot></div><span><slot name=b></slot></span>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            const p = document.createElement('p');
            p.slot = 'a';
            p.setAttribute('slot', 'a');
            h.append(p);
            const x = c(p);
            p.setAttribute('slot', 'b');
            const y = c(p);
            r.querySelector('div slot').setAttribute('name', 'b');
            return [x, y, c(p)].join(' ')
            """));

    [Fact]
    public void WhatMovesToAnotherComponentTakesItsStyles() =>
        Assert.Equal("green blue", Run("", """
            const [h, r] = component('b { color: rgb(0, 128, 0) }', '<p><b>x</b></p>', 'open');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            const [k, t] = component('b { color: rgb(0, 0, 255) }', '<i></i>');
            document.body.append(k);
            t.append(b);
            return [one, c(b)].join(' ')
            """));

    [Fact]
    public void ReadingItBeforeItIsInsertedLeavesNothingBehind() =>
        Assert.Equal("green blue", Run("<section style=\"color: rgb(0, 128, 0)\"></section>", """
            const [h, r] = component('u { color: rgb(0, 0, 255) }', '<b>x</b><u>y</u>');
            c(r.querySelector('b'));
            c(r.querySelector('u'));
            $('section').append(h);
            return c(r.querySelector('b')) + ' ' + c(r.querySelector('u'))
            """));

    [Fact]
    public void AClosedTreeIsStyledAsWell() =>
        Assert.Equal("green blue", Run("", """
            const [h, r] = component('b { color: rgb(0, 128, 0) } :host { color: rgb(0, 0, 255) }', '<p><b>x</b></p>', 'closed');
            document.body.append(h);
            const s = r.querySelector('style'), b = r.querySelector('b');
            const one = c(b);
            return one + ' ' + c(h)
            """));

    [Fact]
    public void AShadowRootAttachedLaterTakesTheLightChildrenIn() =>
        Assert.Equal("- green", Run("<div id=h><i>x</i></div>", """
            const one = c($('#h i'));
            const r = $('#h').attachShadow({ mode: 'open' });
            r.innerHTML = '<style>slot { color: rgb(0, 128, 0) }</style><slot></slot>';
            return one + ' ' + c($('#h i'))
            """));

    [Fact]
    public void AComponentInAFrameIsStyledByItsOwnDocument() =>
        Assert.Equal("green blue", Run("<iframe></iframe>", """
            const d = $('iframe').contentDocument;
            d.body.innerHTML = '<div></div>';
            const r = d.querySelector('div').attachShadow({ mode: 'open' });
            r.innerHTML = '<style>b { color: rgb(0, 128, 0) } :host { color: rgb(0, 0, 255) }</style><b>x</b><i>y</i>';
            return c(r.querySelector('b')) + ' ' + c(r.querySelector('i'))
            """));

    [Fact]
    public void ACustomElementIsStyledFromItsConstructor() =>
        Assert.Equal("blue green blue red", Run("<style>x-t::part(l) { color: rgb(0, 128, 0) }</style>", """
            customElements.define('x-t', class extends HTMLElement { constructor() { super(); this.attachShadow({ mode: 'open' }).innerHTML = '<style>:host { color: rgb(0, 0, 255) } ::slotted(i) { color: rgb(255, 0, 0) }</style><b part=l>x</b><u>y</u><slot></slot>'; } });
            const e = document.createElement('x-t');
            e.innerHTML = '<i>z</i>';
            document.body.append(e);
            const r = e.shadowRoot;
            return [c(e), c(r.querySelector('b')), c(r.querySelector('u')), c(e.firstChild)].join(' ')
            """));

    /// <summary>A frame in a component is as wide as the component's sheet makes it, in units of the page's viewport.</summary>
    [Theory]
    [InlineData("60vw", "inline-block inline-block")]
    [InlineData("1vw", "block inline-block")]
    public void AFrameInAComponentIsSizedByIt(string width, string displays) =>
        Assert.Equal(displays, Run("", $"const width = '{width}';" + """
            const [h, r] = component('iframe { width: ' + width + '; height: 50vh }', '<iframe></iframe>');
            document.body.append(h);
            const d = r.querySelector('iframe').contentDocument;
            d.body.innerHTML = '<style media="(min-width: 400px)">p { display: inline-block }</style>' +
              '<style media="(min-width: 5px)">i { display: inline-block }</style><p></p><i></i>';
            return [d.querySelector('p'), d.querySelector('i')].map(e => getComputedStyle(e).display).join(' ');
            """));

    /// <summary>A component has no style before it is in the page, though its own sheets come with it.</summary>
    [Fact]
    public void AComponentIsStyledInThePage() =>
        Assert.Equal("[][] green blue", Run("<style>b { color: red }</style>", """
            const [h, r] = component('b { color: rgb(0, 128, 0) } :host { color: rgb(0, 0, 255) }', '<b>x</b>');
            const b = r.querySelector('b'), before = '[' + c(b) + '][' + c(h) + ']';
            document.body.append(h);
            return before + ' ' + c(b) + ' ' + c(h);
            """));

    /// <summary>A slot has no box of its own, in a component or out of one, unless a rule gives it one.</summary>
    [Fact]
    public void ASlotHasNoBoxOfItsOwn() =>
        Assert.Equal("contents contents block", Run("<slot></slot>", """
            const [h, r] = component('.box { display: block }', '<slot></slot><slot class="box"></slot>');
            document.body.append(h);
            return [r.querySelector('slot'), $('slot'), r.querySelector('.box')].map(e => getComputedStyle(e).display).join(' ');
            """));

    /// <summary>An <c>@scope</c> that does not say where it starts starts at the parent of its <c>&lt;style&gt;</c>, also once that moved.</summary>
    [Fact]
    public void AScopeWithoutAStartStartsWhereItsSheetIs() =>
        Assert.Equal("blue green - - | - - blue green", Run(
            Css("<div id=a><style>@scope { :scope { BLUE } b { GREEN } }</style><b>x</b></div><div id=z><b>x</b></div>"), """
            const colors = () => [$('#a'), $('#a b'), $('#z'), $('#z b')].map(c).join(' ');
            const one = colors();
            $('#z').append($('style'));
            return one + ' | ' + colors();
            """));

    /// <summary>At the top of a component that is its host. A scope that starts further down is nearer to what is there.</summary>
    [Fact]
    public void AScopeOfAComponentStartsAtItsHost() =>
        Assert.Equal("green blue red -", Run("<b>x</b>", Css("""
            const [h, r] = component('@scope { :scope { GREEN } b { BLUE } }', '<p><style>@scope { b { RED } }</style><b>x</b></p><b>x</b>');
            document.body.append(h);
            return [h, r.lastChild, r.querySelector('p b'), $('body > b')].map(c).join(' ');
            """)));

    [Fact]
    public void ThePseudoElementsOfAComponentAreStyled() =>
        Assert.Equal("\"x\" rgb(0, 128, 0)", PageProbe.RunAgainst(
            "<html><body><x-h><template shadowrootmode=\"open\"><style>b::before { content: \"x\"; color: rgb(0, 128, 0) }</style>" +
            "<b></b></template></x-h><div id=\"out\"></div></body></html>",
            PageUrl,
            "(function (s) { return s.content + ' ' + s.color; })(getComputedStyle(document.querySelector('x-h').shadowRoot.querySelector('b'), '::before'))",
            decode: true));
}
