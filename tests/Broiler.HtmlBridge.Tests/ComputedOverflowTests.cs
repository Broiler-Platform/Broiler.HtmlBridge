using Broiler.CSS.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What <c>getComputedStyle()</c> says of the <c>overflow</c> of an element, by which scripts look for the box that
/// scrolls another one. It says what the box does, as in Chromium: whether it scrolls and clips goes by the same
/// (<see cref="ScrollRuleTests"/>, <see cref="HitTestOverflowClipTests"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>It said what the style engine has.</b> That neither took an <c>overflow</c> apart nor made <c>visible</c> beside
/// an axis that scrolls <c>auto</c>, and it has nothing of the user agent's sheet. So <c>overflowY</c> was
/// <c>visible</c> for a box with <c>overflow: auto</c> or <c>overflow-x: hidden</c> and for a modal dialog, and a
/// script went past each of them.
/// </para>
/// <para>
/// Every expectation was measured in Chromium 159 over the same page.
/// </para>
/// </remarks>
public class ComputedOverflowTests
{
    private const string PageUrl = "https://example.test/overflow";

    // say(e) is overflowX, overflowY [overflow] of an element, which has to be the same in every way a page asks for it.
    private const string Helpers = """
        function $(id) { return document.getElementById(id); }
        function say(e) {
          var s = getComputedStyle(e), t = getComputedStyle(e, null);
          var one = s.overflowX + ', ' + s.overflowY + ' [' + s.overflow + ']';
          var two = t.getPropertyValue('overflow-x') + ', ' + t.getPropertyValue('overflow-y') + ' [' + t.getPropertyValue('overflow') + ']';
          return one === two ? one : one + ' and ' + two;
        }
        function limits(e) { var s = getComputedStyle(e); return s.maxWidth + ' / ' + s.maxHeight; }
        """;

    private static string Run(string body, string script, string html = "", string css = "") => PageProbe.RunGuarded(
        $"<!DOCTYPE html><html {html}><head><style>{css}</style></head>{body}<div id=\"out\"></div></body></html>", PageUrl,
        Helpers, $"(function () {{ {script} }})()", decode: true);

    /// <summary>
    /// <c>visible</c> beside an axis that scrolls is <c>auto</c>, and <c>overflow</c> has one value when it is the same
    /// on both. That goes for any element, also for one the <c>overflow</c> does nothing for.
    /// </summary>
    [Theory]
    [InlineData("", "visible, visible [visible]")]
    [InlineData("overflow: auto", "auto, auto [auto]")]
    [InlineData("overflow: Hidden", "hidden, hidden [hidden]")]
    [InlineData("overflow: hidden scroll", "hidden, scroll [hidden scroll]")]
    [InlineData("overflow: visible hidden", "auto, hidden [auto hidden]")]
    [InlineData("overflow: auto visible", "auto, auto [auto]")]
    [InlineData("overflow-x: hidden", "hidden, auto [hidden auto]")]
    [InlineData("overflow-y: scroll", "auto, scroll [auto scroll]")]
    [InlineData("overflow-x: scroll; overflow-y: visible", "scroll, auto [scroll auto]")]
    [InlineData("overflow-x: clip", "clip, visible [clip visible]")]
    [InlineData("overflow-x: clip; overflow-y: hidden", "clip, hidden [clip hidden]")]
    [InlineData("overflow: auto clip", "auto, clip [auto clip]")]
    [InlineData("overflow: clip", "clip, clip [clip]")]
    [InlineData("overflow: hidden; overflow-x: visible", "auto, hidden [auto hidden]")]
    [InlineData("overflow: initial", "visible, visible [visible]")]
    public void WhatABoxIsDeclaredToDo(string style, string expected) =>
        Assert.Equal(expected, Run(
            $"<body style=\"{style}\"><div id=\"b\" style=\"{style}\">x</div><p><span id=\"i\" style=\"{style}\">x</span></p>" +
            $"<div id=\"n\" style=\"display: none; {style}\">x</div><div id=\"r\" style=\"display: table-row; {style}\">x</div>",
            "return [document.documentElement, document.body, $('b'), $('i'), $('n'), $('r')].map(say)" +
            ".filter(function (v, i, all) { return all.indexOf(v) === i; }).join(' and ');",
            html: $"style=\"{style}\""));

    /// <summary>
    /// The user agent's sheet has a modal dialog, a popover and a text area scroll what does not fit in them, and a list
    /// box its rows. What the page says of an axis counts before that. A dialog that is not modal is a box like any
    /// other, and a text area is never <c>visible</c>.
    /// </summary>
    [Theory]
    [InlineData("a modal dialog", "", "auto, auto [auto]")]
    [InlineData("a modal dialog", "overflow: visible", "visible, visible [visible]")]
    [InlineData("a modal dialog", "overflow: initial", "visible, visible [visible]")]
    [InlineData("a modal dialog", "overflow-x: hidden", "hidden, auto [hidden auto]")]
    [InlineData("a modal dialog", "overflow-x: clip", "clip, auto [clip auto]")]
    [InlineData("a dialog that was modal", "", "visible, visible [visible]")]
    [InlineData("a dialog that is not modal", "", "visible, visible [visible]")]
    [InlineData("a dialog that is not modal", "overflow-x: hidden", "hidden, auto [hidden auto]")]
    [InlineData("a dialog that is written open", "", "visible, visible [visible]")]
    [InlineData("a closed dialog", "", "visible, visible [visible]")]
    [InlineData("a closed dialog", "overflow: auto", "auto, auto [auto]")]
    [InlineData("a closed popover", "", "auto, auto [auto]")]
    [InlineData("a closed popover", "overflow: visible", "visible, visible [visible]")]
    [InlineData("an open popover", "", "auto, auto [auto]")]
    [InlineData("an open popover", "overflow-y: clip", "auto, clip [auto clip]")]
    [InlineData("a text area", "", "auto, auto [auto]")]
    [InlineData("a text area", "overflow: hidden", "hidden, hidden [hidden]")]
    [InlineData("a text area", "overflow: visible", "auto, auto [auto]")]
    [InlineData("a text area", "overflow: clip visible", "clip, auto [clip auto]")]
    [InlineData("a list box", "", "hidden, scroll [hidden scroll]")]
    [InlineData("a list box", "overflow: auto", "auto, auto [auto]")]
    [InlineData("a list box", "overflow: visible", "visible, visible [visible]")]
    [InlineData("a list box", "overflow-x: visible", "auto, scroll [auto scroll]")]
    [InlineData("a list box", "overflow-y: clip", "hidden, clip [hidden clip]")]
    [InlineData("a list box", "writing-mode: vertical-rl", "scroll, hidden [scroll hidden]")]
    [InlineData("a list box for several", "", "hidden, scroll [hidden scroll]")]
    public void WhatTheUserAgentsSheetGives(string what, string style, string expected)
    {
        var (markup, script) = what switch
        {
            "a modal dialog" => ("<dialog id=\"e\" STYLE>x</dialog>", "$('e').showModal();"),
            "a dialog that was modal" => ("<dialog id=\"e\" STYLE>x</dialog>", "$('e').showModal(); $('e').close();"),
            "a dialog that is not modal" => ("<dialog id=\"e\" STYLE>x</dialog>", "$('e').show();"),
            "a dialog that is written open" => ("<dialog id=\"e\" open STYLE>x</dialog>", ""),
            "a closed dialog" => ("<dialog id=\"e\" STYLE>x</dialog>", ""),
            "a closed popover" => ("<div id=\"e\" popover STYLE>x</div>", ""),
            "an open popover" => ("<div id=\"e\" popover STYLE>x</div>", "$('e').showPopover();"),
            "a text area" => ("<textarea id=\"e\" STYLE>x</textarea>", ""),
            "a list box" => ("<select id=\"e\" size=\"3\" STYLE><option>x</option></select>", ""),
            "a list box for several" => ("<select id=\"e\" multiple STYLE><option>x</option></select>", ""),
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        };

        Assert.Equal(expected, Run("<body>" + markup.Replace("STYLE", $"style=\"{style}\"", StringComparison.Ordinal), script + " return say($('e'));"));
    }

    /// <summary>A table does not scroll, and says so whatever it is told. It can cut off what is in it, on both axes or by <c>clip</c>.</summary>
    [Theory]
    [InlineData("overflow: auto", "visible, visible [visible]")]
    [InlineData("overflow: scroll", "visible, visible [visible]")]
    [InlineData("overflow-x: auto", "visible, visible [visible]")]
    [InlineData("overflow-x: hidden", "visible, visible [visible]")]
    [InlineData("overflow: hidden scroll", "visible, visible [visible]")]
    [InlineData("overflow: clip hidden", "visible, visible [visible]")]
    [InlineData("overflow: hidden", "hidden, hidden [hidden]")]
    [InlineData("overflow: clip", "clip, clip [clip]")]
    [InlineData("overflow-x: clip", "clip, visible [clip visible]")]
    public void ATable(string style, string expected) =>
        Assert.Equal($"{expected} | {expected}", Run(
            $"<body><table id=\"t\" style=\"{style}\"><tr><td>x</td></tr></table><div id=\"d\" style=\"display: inline-table; {style}\">x</div>",
            "return say($('t')) + ' | ' + say($('d'));"));

    /// <summary>It does so: what is too wide for a table is hit beside it, and a script does not scroll it, unless it is <c>hidden</c> on both axes.</summary>
    [Theory]
    [InlineData("overflow: visible", "c 0")]
    [InlineData("overflow: auto", "c 0")]
    [InlineData("overflow: hidden scroll", "c 0")]
    [InlineData("overflow-x: hidden", "c 0")]
    [InlineData("overflow: hidden", "body 50")]
    [InlineData("overflow: clip", "body 0")]
    public void WhatATableLetsOut(string style, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"t\" style=\"display: table; table-layout: fixed; width: 100px; height: 40px; {style}\"><div id=\"c\" style=\"width: 300px; height: 20px\"></div></div>",
            "root 0,0,1024,40 body 0,0,1024,40 t 0,0,100,40 c 0,0,300,20",
            "var t = $('t'); t.scrollLeft = 50; return document.elementFromPoint(200, 10).id + ' ' + t.scrollLeft;"));

    /// <summary>A list box cuts off the rows that do not fit in it, which were hit below it.</summary>
    [Theory]
    [InlineData("", "o1 root")]
    [InlineData("overflow: visible", "o1 o7")]
    public void WhatAListBoxLetsOut(string style, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            $"<select id=\"b\" size=\"3\" style=\"width: 100px; height: 50px; box-sizing: border-box; {style}\">" +
            string.Concat(Enumerable.Range(1, 9).Select(static row => $"<option id=\"o{row}\">x</option>")) + "</select>",
            "root 0,0,1024,50 body 0,0,1024,50 b 0,0,100,50 " + string.Join(' ', Enumerable.Range(1, 9).Select(static row => $"o{row} 0,{(row - 1) * 16},100,16")),
            "return [10, 100].map(function (y) { return document.elementFromPoint(50, y).id; }).join(' ');",
            "select { display: block; margin: 0; padding: 0; border: 0 } option { height: 16px; padding: 0; min-height: 0 }"));

    /// <summary>
    /// What is inherited is what the parent computes to: also the <c>auto</c> beside the axis it declares, which its own
    /// styles do not have.
    /// </summary>
    [Theory]
    [InlineData("overflow: auto", "overflow: inherit", "auto, auto [auto]")]
    [InlineData("overflow: hidden scroll", "overflow: inherit", "hidden, scroll [hidden scroll]")]
    [InlineData("overflow: hidden scroll", "overflow-y: inherit", "auto, scroll [auto scroll]")]
    [InlineData("overflow-x: hidden", "overflow: inherit", "hidden, auto [hidden auto]")]
    [InlineData("overflow-x: hidden", "overflow-x: inherit", "hidden, auto [hidden auto]")]
    [InlineData("overflow-x: hidden", "overflow-y: inherit", "auto, auto [auto]")]
    [InlineData("overflow-x: hidden", "overflow: inherit; overflow-x: visible", "auto, auto [auto]")]
    [InlineData("overflow-y: scroll", "overflow-x: inherit", "auto, auto [auto]")]
    [InlineData("overflow-x: clip", "overflow: inherit", "clip, visible [clip visible]")]
    [InlineData("overflow-x: clip", "overflow-y: inherit", "visible, visible [visible]")]
    [InlineData("display: table; overflow: auto", "overflow: inherit", "visible, visible [visible]")]
    [InlineData("overflow: hidden", "", "visible, visible [visible]")]
    public void WhatAChildInherits(string parent, string child, string expected) =>
        Assert.Equal(expected, Run($"<body><div style=\"{parent}\"><div id=\"e\" style=\"{child}\">x</div></div>", "return say($('e'));"));

    /// <summary>
    /// What a dialog has from the user agent's sheet is inherited like the rest. In a component an element inherits from
    /// the host, and what is in a slot from the slot, by <c>inherit</c> as well.
    /// </summary>
    [Fact]
    public void WhatIsInheritedFromADialogAndInAComponent()
    {
        Assert.Equal("visible, visible [visible] | auto, auto [auto]", Run(
            "<body><dialog id=\"d\"><p id=\"e\" style=\"overflow: inherit\">x</p></dialog>",
            "var before = say($('e')); $('d').showModal(); return before + ' | ' + say($('e'));"));

        Assert.Equal("hidden, auto [hidden auto] flex | visible, visible [visible] contents", Run(
            "<body><div id=\"h\" style=\"overflow-x: hidden; display: flex\"><template shadowrootmode=\"open\">" +
            "<p id=\"t\" style=\"overflow: inherit; display: inherit\"><slot></slot></p></template><b id=\"s\" style=\"overflow: inherit; display: inherit\">x</b></div>",
            "return [$('h').shadowRoot.querySelector('#t'), $('s')].map(function (e) { return say(e) + ' ' + getComputedStyle(e).display; }).join(' | ');"));
    }

    /// <summary>The axes have flow-relative names, too: in vertical text <c>overflow-inline</c> is that of the lines, down the page.</summary>
    [Theory]
    [InlineData("horizontal-tb", "hidden, auto auto")]
    [InlineData("vertical-rl", "auto, hidden hidden")]
    public void TheFlowRelativeNames(string writingMode, string expected) =>
        Assert.Equal(expected, Run($"<body><div id=\"e\" style=\"writing-mode: {writingMode}; overflow-x: hidden\">x</div>",
            "var s = getComputedStyle($('e')); return s.overflowInline + ', ' + s.overflowBlock + ' ' + s.getPropertyValue('overflow-block');"));

    /// <summary>
    /// A modal dialog leaves 6 pixels and twice its font size of the window free, by the user agent's sheet, where the
    /// page sets no limit of its own.
    /// </summary>
    [Theory]
    [InlineData("", "calc(100% - 38px) / calc(100% - 38px)")]
    [InlineData("font-size: 20px", "calc(100% - 46px) / calc(100% - 46px)")]
    [InlineData("font-size: 1.5em", "calc(100% - 54px) / calc(100% - 54px)")]
    [InlineData("font-size: 13.3333px", "calc(100% - 32.6666px) / calc(100% - 32.6666px)")]
    [InlineData("zoom: 2", "calc(100% - 38px) / calc(100% - 38px)")]
    [InlineData("max-width: 500px", "500px / calc(100% - 38px)")]
    [InlineData("max-width: none; max-height: 50%", "none / 50%")]
    [InlineData("max-width: initial", "none / calc(100% - 38px)")]
    [InlineData("max-inline-size: 300px", "300px / calc(100% - 38px)")]
    [InlineData("writing-mode: vertical-rl; max-inline-size: 300px", "calc(100% - 38px) / 300px")]
    public void TheLimitsOfAModalDialog(string style, string expected) =>
        Assert.Equal(expected, Run($"<body><dialog id=\"e\" style=\"{style}\">x</dialog>", "$('e').showModal(); return limits($('e'));"));

    /// <summary>Only while it is modal. They have flow-relative names as well.</summary>
    [Fact]
    public void ADialogHasLimitsWhileItIsModal()
    {
        Assert.Equal("none / none | calc(100% - 66px) / calc(100% - 66px) | none / none | none / none", Run(
            "<body style=\"font-size: 30px\"><dialog id=\"e\">x</dialog>",
            "var e = $('e'), said = [limits(e)]; e.showModal(); said.push(limits(e)); e.close(); said.push(limits(e)); e.show(); said.push(limits(e)); return said.join(' | ');"));

        Assert.Equal("calc(100% - 38px) / 500px", Run(
            "<body><dialog id=\"e\" style=\"writing-mode: vertical-rl; max-width: 500px\">x</dialog>",
            "$('e').showModal(); var s = getComputedStyle($('e')); return s.maxInlineSize + ' / ' + s.maxBlockSize;"));
    }

    /// <summary>The elements of a frame, asked by the page and by the window of the frame.</summary>
    [Fact]
    public void TheElementsOfAFrame() =>
        Assert.Equal(
            "hidden, auto [hidden auto] | clip, clip [clip] | hidden, auto [hidden auto] | auto, auto [auto] | auto, auto [auto] | hidden, scroll [hidden scroll] | same | calc(100% - 38px) / calc(100% - 38px)",
            Run("<body><iframe id=\"f\"></iframe>", """
                var d = $('f').contentDocument;
                d.open();
                d.write('<!DOCTYPE html><html style="overflow-x: hidden"><body style="overflow: clip"><div id="t" style="overflow-x: hidden">x</div>' +
                  '<dialog id="d">x</dialog><textarea id="a"></textarea><select id="s" size="3"><option>x</option></select></body></html>');
                d.close();
                d.getElementById('d').showModal();
                var all = [d.documentElement, d.body].concat(['t', 'd', 'a', 's'].map(function (id) { return d.getElementById(id); }));
                var same = all.every(function (e) {
                  var s = $('f').contentWindow.getComputedStyle(e);
                  return say(e) === s.overflowX + ', ' + s.overflowY + ' [' + s.overflow + ']';
                });
                return all.map(say).concat(same ? 'same' : 'not the same', limits(d.getElementById('d'))).join(' | ');
                """));

    /// <summary>It is asked again after a class, a style or an attribute has changed.</summary>
    [Fact]
    public void ItCanChange() =>
        Assert.Equal(
            "hidden, auto [hidden auto] | auto, clip [auto clip] | auto, scroll [auto scroll] | visible, visible [visible] | auto, auto [auto]",
            Run("<body><div id=\"e\" class=\"a\">x</div>",
                "var e = $('e'), said = [say(e)];" +
                "e.className = 'b'; said.push(say(e));" +
                "e.style.overflowY = 'scroll'; said.push(say(e));" +
                "e.style.cssText = ''; e.className = ''; said.push(say(e));" +
                "e.setAttribute('popover', ''); said.push(say(e));" +
                "return said.join(' | ');",
                css: ".a { overflow-x: hidden } .b { overflow: auto clip }"));

    /// <summary>
    /// The box that scrolls each of six elements, as the libraries of pages look for it. They went past <c>b</c> and the
    /// dialog, stopped at a table that does not scroll, and with <c>overflowY</c> alone found next to none.
    /// </summary>
    [Theory]
    [InlineData("var s = getComputedStyle(e); return s.overflow + s.overflowY + s.overflowX;")]
    [InlineData("var s = getComputedStyle(e, null); return s.getPropertyValue('overflow') + s.getPropertyValue('overflow-y') + s.getPropertyValue('overflow-x');")]
    [InlineData("return getComputedStyle(e).overflowY;")]
    public void HowPagesLookForTheBoxThatScrolls(string overflowOf) =>
        Assert.Equal("b a a e f none", Run(
            "<body><div id=\"a\" style=\"overflow: auto\"><div id=\"b\" style=\"overflow-x: hidden\"><p id=\"p1\">x</p></div>" +
            "<div id=\"c\" style=\"overflow-x: clip\"><p id=\"p2\">x</p></div><table id=\"d\" style=\"overflow: auto\"><tr><td id=\"p3\">x</td></tr></table>" +
            "<div id=\"e\" style=\"overflow-y: scroll\"><span id=\"p4\">x</span></div></div><dialog id=\"f\"><p id=\"p5\">x</p></dialog><p id=\"p6\">x</p>",
            $"function overflowOf(e) {{ {overflowOf} }}" +
            "$('f').showModal();" +
            "return ['p1', 'p2', 'p3', 'p4', 'p5', 'p6'].map(function (id) {" +
            " for (var e = $(id).parentElement; e; e = e.parentElement) if (/(auto|scroll|overlay)/.test(overflowOf(e))) return e.id;" +
            " return 'none'; }).join(' ');"));

    /// <summary>Whether the style engine takes <c>overlay</c> for <c>auto</c>. Broiler.CSS 0.1.0-preview.20 drops it.</summary>
    public static bool EngineKnowsOverlay => CssDeclarationValidator.IsAcceptableDeclarationValue("overflow", "overlay");

    /// <summary><c>overlay</c> is an old word for <c>auto</c>. Pages still have it after a value for other browsers.</summary>
    [Theory(Skip = "The Broiler.CSS in use drops an overflow of overlay as invalid, as 0.1.0-preview.20 does.", SkipUnless = nameof(EngineKnowsOverlay))]
    [InlineData("overflow: overlay", "auto, auto [auto]")]
    [InlineData("overflow: hidden; overflow: overlay", "auto, auto [auto]")]
    [InlineData("overflow: hidden overlay", "hidden, auto [hidden auto]")]
    [InlineData("overflow-y: overlay", "auto, auto [auto]")]
    public void AnOverlay(string style, string expected) =>
        Assert.Equal($"{expected} | {expected}", Run($"<body><div id=\"e\" style=\"{style}\">x</div>",
            "return say($('e')) + ' | ' + say(document.documentElement);", css: $"html {{ {style} }}"));

    /// <summary>
    /// Whether the style engine takes an <c>overflow</c> apart in the cascade, where alone it shows which of two
    /// declarations is the later one. Broiler.CSS 0.1.0-preview.20 does not.
    /// </summary>
    public static bool EngineCascadesOverflow
    {
        get
        {
            var declared = new Dictionary<string, string> { ["overflow"] = "hidden" };
            CssStyleEngine.ExpandShorthands(declared);
            return declared.Count > 1;
        }
    }

    /// <summary>The later of <c>overflow</c> and <c>overflow-y</c> counts, as when a page that scrolls is held still with a class.</summary>
    [Theory(Skip = "In the Broiler.CSS in use overflow-y counts before overflow wherever it is, as in 0.1.0-preview.20.", SkipUnless = nameof(EngineCascadesOverflow))]
    [InlineData("overflow-y: scroll; overflow: hidden", "hidden, hidden [hidden]")]
    [InlineData("overflow: hidden; overflow-y: scroll", "hidden, scroll [hidden scroll]")]
    [InlineData("overflow-x: hidden; overflow: initial", "visible, visible [visible]")]
    public void TheLaterDeclaration(string declarations, string expected) =>
        Assert.Equal(expected, Run("<body><div id=\"e\">x</div>", "return say($('e'));", css: $"#e {{ {declarations} }}"));
}
