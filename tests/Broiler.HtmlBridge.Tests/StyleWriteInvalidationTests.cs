using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A script's write of a class or an inline style restyles whatever it can reach, without the page being gone through
/// for its style sheets again.
/// </summary>
public class StyleWriteInvalidationTests
{
    private const string Tree =
        "<div><p class='a'>x<p><span class='b'>y<i>z</i></span><p class='c'><span></span></p><div><p></p><p class='b'></p></div></div>";

    /// <summary>
    /// After each of many writes, every style is the one that the page has once everything is resolved anew, which moving
    /// a part of it has the bridge do.
    /// </summary>
    [Theory]
    [InlineData(".a { color: red; display: flex } .b { font-size: 2em; display: none } .a .b { color: blue } .a + .b { width: 9px } .a ~ * .c { color: green }")]
    [InlineData(".a:has(.b) { color: red; display: grid } p:has(+ .c) { width: 1px } .c { color: inherit; display: inherit }")]
    [InlineData(".a { --x: 1px; overflow: hidden } .b { overflow: inherit; width: var(--x) } [style] .c { color: red } [style*=blue] + p { display: inline-block }")]
    [InlineData(":nth-child(2 of .a) { color: red } .a { container-type: inline-size; width: 300px } .b { container-type: inline-size; width: 90px } @container (width > 200px) { p { display: inline } }")]
    public void EveryStyleFollowsTheWritesOfClassesAndInlineStyles(string css) => Assert.Equal("70 writes, wrong after none", Run(css,
        "<main>" + string.Concat(Enumerable.Repeat(Tree, 4)) + "</main>",
        """
        var main = document.querySelector('main'), all = Array.from(document.querySelectorAll('body, main, main *')), wrong = [], seed = 7;
        var classes = ['', '', '', 'a', 'b', 'c', 'a b', 'x'], styles = ['', 'color: blue', 'display: none', 'width: 5px', '--x: 7px'];
        function random(n) { seed = (seed * 1103515245 + 12345) % 2147483648; return Math.floor(seed / 65536) % n; }
        function dump() {
            return all.map(function (e) {
                var style = getComputedStyle(e);
                return ['color', 'display', 'font-size', 'width', 'overflow-x', '--x', 'overlay'].map(function (p) { return style.getPropertyValue(p); }).join() + e.clientTop;
            }).join();
        }
        for (var i = 0; i < 70; i++) {
            var e = all[random(all.length)];
            switch (random(6)) {
                case 0: e.className = classes[random(8)]; break;
                case 1: e.classList.toggle('abc'[random(3)]); break;
                case 2: e.setAttribute('class', classes[random(8)]); break;
                case 3: e.style.cssText = styles[random(5)]; break;
                case 4: e.style.color = ['red', 'blue', ''][random(3)]; break;
                case 5: e.setAttribute('style', styles[random(5)]); break;
            }
            var actual = dump();
            document.body.insertBefore(main, null);
            if (actual !== dump()) wrong.push(i);
        }
        out(i + ' writes, wrong after ' + (wrong.join() || 'none'));
        """));

    /// <summary>The page has its sheets looked for again after any other change, also right behind such a write.</summary>
    [Theory]
    [InlineData("var s = document.createElement('style'); s.textContent = 'p { color: rgb(1, 2, 3) }'; document.head.appendChild(s);")]
    [InlineData("document.getElementById('off').setAttribute('media', 'all');")]
    [InlineData("document.getElementById('off').media = 'all';")]
    [InlineData("document.getElementById('empty').textContent = 'p { color: rgb(1, 2, 3) }';")]
    [InlineData("document.getElementById('empty').sheet.insertRule('p { color: rgb(1, 2, 3) }', 0);")]
    [InlineData("document.getElementById('empty').firstChild.data = 'p { color: rgb(1, 2, 3) }';")]
    public void ASheetThatComesAfterAWriteIsFound(string change) => Assert.Equal("rgb(9, 9, 9) rgb(1, 2, 3)", Run(
        "p { color: rgb(9, 9, 9) }",
        "<style id='off' media='print'>p { color: rgb(1, 2, 3) }</style><style id='empty'> </style><p id='p'></p>",
        "var p = document.getElementById('p'); function color() { return getComputedStyle(p).color; }" +
        "color(); p.className = 'a'; p.style.width = '1px'; var before = color(); p.className = 'b';" + change + "p.className = 'c'; out(before + ' ' + color());"));

    [Fact]
    public void AShadowTreeThatComesAfterAWriteIsStyledByItsSheet() => Assert.Equal("rgb(9, 9, 9) rgb(1, 2, 3) rgb(9, 9, 9)", Run(
        "p { color: rgb(9, 9, 9) }",
        "<p id='p'></p><div id='host'></div>",
        "var p = document.getElementById('p'); function color(e) { return getComputedStyle(e).color; } var before = color(p); p.className = 'a'; color(p);" +
        "var root = document.getElementById('host').attachShadow({ mode: 'open' }); root.innerHTML = '<style>p { color: rgb(1, 2, 3) }</style><p></p>';" +
        "p.className = 'b'; out(before + ' ' + color(root.querySelector('p')) + ' ' + color(p));"));

    /// <summary>What the engine does not hear of from the document, or hears of too early.</summary>
    [Theory]
    // The attribute reads the same, and the declarations are in another order.
    [InlineData("", "<p id='p'></p>", "p.style.cssText = 'margin: 1px; margin-top: 5px'; var a = top(); p.style.cssText = 'margin-top: 5px; margin: 1px'; out(a + ' ' + top());", "5px 1px")]
    // A reaction to the attribute asks for the style in the middle of the write, and what it is told does not stay.
    [InlineData("", "<x-p id='p'><i></i></x-p>",
        "color(); var seen = []; customElements.define('x-p', class extends HTMLElement { static observedAttributes = ['style', 'class']; attributeChangedCallback() { color(); } });" +
        "p.setAttribute('style', 'color: red'); seen.push(color()); p.setAttribute('style', 'color: blue'); seen.push(color()); p.style.color = 'lime'; seen.push(color()); out(seen.join(' '));",
        "red blue lime")]
    // A rule goes by a sibling, and the one asked about was resolved before.
    [InlineData("i { display: block } .a + p i { display: flex }", "<b id='p'></b><p><i></i></p>",
        "function shown() { return getComputedStyle(document.querySelector('p i')).display; } var a = shown(); p.className = 'a'; var b = shown(); p.removeAttribute('class'); out([a, b, shown()].join(' '));", "block flex block")]
    // A tree in no document is styled by an engine of its own.
    [InlineData(".a i { display: flex }", "<p id='p'><i></i></p>",
        "var d = document.createElement('div'); d.innerHTML = '<i></i>'; function shown(e) { return getComputedStyle(e.querySelector('i')).display; } shown(p); shown(d);" +
        "d.className = 'a'; var a = shown(p); p.className = 'a'; var b = shown(p); document.body.append(d); out([a, b, shown(d)].join(' '));", "inline flex flex")]
    public void AWriteThatTheEngineMayMissIsFollowed(string css, string body, string script, string expected) => Assert.Equal(expected, Run(css, body,
        "var p = document.getElementById('p'); function top() { return getComputedStyle(p).marginTop; } function color() { return getComputedStyle(p.querySelector('i')).color; }" + script));

    /// <summary>The size of a frame is the viewport of its document, which no change in that document tells of.</summary>
    [Fact]
    public void WhatIsInAFrameFollowsAWriteOfTheFramesStyle() => Assert.Equal("block flex block", Run("",
        "<iframe id='f' style='width: 100px; height: 100px' srcdoc='<style>@media (min-width: 300px) { p { display: flex } }</style><p></p>'></iframe>",
        "window.onload = function () { var f = document.getElementById('f'); function shown() { var w = f.contentWindow; return w.getComputedStyle(w.document.querySelector('p')).display; }" +
        "var a = shown(); f.style.width = '400px'; var b = shown(); f.setAttribute('style', 'width: 90px; height: 90px'); out([a, b, shown()].join(' ')); };"));

    /// <summary>A window of another size has other media queries, and a write of a class does not stand in for that.</summary>
    [Fact]
    public void EveryStyleFollowsTheSizeOfTheWindow()
    {
        const string Shown = "getComputedStyle($('b')).display";
        using var page = new ComponentPage("<p id='a'></p><div><p id='b'></p></div>", head: "<style>@media (min-width: 700px) { p { display: flex } }</style>");
        var before = page.Resize(800, 600).Ask(Shown);
        var narrow = page.Resize(600, 600).Do("$('a').className = 'x'").Ask(Shown);
        Assert.Equal(("flex", "block", "flex"), (before, narrow, page.Resize(800, 600).Ask(Shown)));
    }

    private static string Run(string css, string body, string script)
    {
        using var session = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredBoxLayoutView(new Dictionary<string, System.Drawing.RectangleF>()),
        })).ExecuteInteractive(
            ["function out(text) { document.getElementById('out').textContent = text; }" + script],
            [],
            $"<html><head><style>{css}</style></head><body><div id='out'></div>{body}</body></html>",
            "https://example.test/style-writes");
        Assert.NotNull(session);
        return PageProbe.OutOf(session.SettleLoadWindow(), decode: true);
    }
}
