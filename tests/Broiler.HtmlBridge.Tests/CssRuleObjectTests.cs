using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The <c>CSSRule</c> objects a page reads out of <c>cssRules</c> — which rules are there, what
/// <c>type</c> each answers, and the members each kind carries — asserted from page script, written before
/// the bridge's string-based rule builder was replaced by one that reads only the parsed
/// <c>Broiler.CSS</c> rule model.
/// <para>
/// <b>Why these were written first.</b> The bridge used to build a rule object two ways: from the parsed
/// model for the rule kinds <c>CssomRuleMetadata</c> names, and from the rule's <em>text</em> for
/// everything else, by matching a list of at-rule prefixes. Text that matched no prefix became a
/// <c>CSSStyleRule</c> whose selector was the at-rule's own prelude, so <c>@container</c>, <c>@scope</c>,
/// <c>@starting-style</c> and <c>@-webkit-keyframes</c> all reported <c>type</c> 1; and a prefix match
/// misfiled unrelated names (<c>@mediaeval</c> was an <c>@media</c> rule with the media text
/// <c>eval</c>). The same text path built every rule a page inserted through a nested
/// <c>cssRules.insertRule</c>. Most tests here failed against that builder; each says what it used to
/// answer.
/// </para>
/// <para>
/// <b>Two kinds of test live here, and the name says which.</b> A test without a prefix pins behaviour
/// that moved toward CSSOM and Chromium, and asserts their answer wherever the bridge can reach it; where
/// part of what it asserts still differs, its comment names that part and what Chromium does instead.
/// Several insert through the list-level <c>cssRules.insertRule</c> the bridge offers, which Chromium's
/// <c>CSSRuleList</c> does not have; their Chromium counterpart is the rule's own <c>insertRule</c>. The
/// tests named <c>Characterization_</c> pin what the bridge delivers where the whole answer is still known
/// to differ from Chromium, because reaching Chromium needs something the consumed <c>Broiler.CSS</c>
/// package does not have (a rule kind) or is a separate piece of work (<c>CSSGroupingRule.insertRule</c>,
/// <c>CSSKeyframesRule.appendRule</c>). Each says what Chromium does instead.
/// </para>
/// <para>
/// The insertion half — <c>insertRule</c> at sheet and rule-list level, <c>deleteRule</c>, and
/// <c>cssText</c> round trips — is in <c>CssRuleObjectTests.Insertion.cs</c>.
/// </para>
/// </summary>
public partial class CssRuleObjectTests
{
    private const string PageUrl = "https://example.test/css-rules";

    /// <summary>
    /// Two author sheets, each read by its <c>id</c> through <c>sheetOf</c> so neither test depends on the
    /// other's position in <c>document.styleSheets</c>. <c>#members</c> holds the statement and descriptor
    /// at-rules whose members are compared; its <c>@import</c> is a <c>data:</c> URL so nothing is fetched,
    /// and its <c>@namespace</c> rules sit in their own sheet because a default namespace is per sheet.
    /// <c>#mapped</c> puts an at-rule CSSOM does not expose between two rules for <c>#mapped-probe</c>, so a
    /// CSSOM index and a model index differ and the cascade shows which rule an index reached.
    /// </summary>
    private const string PageHtml =
        "<!DOCTYPE html><html><head>" +
        "<style id=\"members\">@import url(\"data:text/css,p{}\") screen; " +
        "@namespace url(http://example.test/default); @namespace svg url(http://www.w3.org/2000/svg); " +
        "@font-face { font-family: Probe; } @page :first { margin-top: 1in; }</style>" +
        "<style id=\"mapped\">#mapped-probe { color: rgb(0, 0, 255); } @-ms-viewport { width: device-width; } " +
        "#mapped-probe { color: rgb(255, 0, 0); }</style>" +
        "</head><body><div id=\"mapped-probe\"></div><div id=\"out\"></div></body></html>";

    /// <summary>
    /// Page-global helpers the scripts below share, run as their own script ahead of the probe.
    /// <c>sheet</c> is a constructed sheet over some text, which is what most tests read because it needs
    /// no markup; <c>sheetOf</c> finds an element-backed sheet by its owner's <c>id</c>;
    /// <c>describeRule</c> spells a rule as its type, its selector (<c>-</c> when it has none) and its
    /// media text when it has one, and names a missing rule rather than throwing on it; <c>describeRules</c>
    /// spells a list of them, and <c>describeTree</c> one with the rules in each, where a
    /// <c>CSSNestedDeclarations</c> is <c>0:-</c> with its text.
    /// </summary>
    private const string Helpers = """
        function sheet(text) {
          var s = new CSSStyleSheet();
          s.replaceSync(text);
          return s;
        }
        function sheetOf(id) {
          var list = document.styleSheets;
          for (var i = 0; i < list.length; i++) {
            var s = list[i] || list.item(i);
            if (s && s.ownerNode && s.ownerNode.id === id) return s;
          }
          return null;
        }
        function describeRule(r) {
          if (r === null) return 'null';
          if (r === undefined) return 'undefined';
          return r.type + ':' + (r.selectorText === undefined ? '-' : r.selectorText) +
                 (r.media !== undefined ? '/media=' + r.media : '');
        }
        function describeRules(rules) {
          var parts = [];
          for (var i = 0; i < rules.length; i++) parts.push(describeRule(rules[i]));
          return parts.join(' ');
        }
        function describeTree(rules) {
          var parts = [];
          for (var i = 0; i < rules.length; i++) {
            var r = rules[i];
            parts.push(describeRule(r) + (r.type === 0 && r.style ? '{' + r.style.cssText + '}' : '') +
                       (r.cssRules && r.cssRules.length ? '(' + describeTree(r.cssRules) + ')' : ''));
          }
          return parts.join(' ');
        }
        """;

    /// <summary>
    /// A throw is written to <c>#out</c> too, as <see cref="NodeRelationshipCanonicalTests"/> does:
    /// several members below are absent on one side of the change, and a script that died on one would
    /// otherwise leave <c>#out</c> empty with no word of where. Decoded, because the answers quote CSS
    /// strings and the serializer writes '"' in text as an entity.
    /// </summary>
    private static string Run(string script) =>
        PageProbe.RunGuarded(PageHtml, PageUrl, Helpers, script, decode: true);

    // ── Which rules are in cssRules ───────────────────────────────────────────────────────────────

    [Fact]
    public void UnknownAtRulesAndCharsetAreNotInCssRulesAndIndicesSkipThem()
    {
        // CSSOM "parse a CSS rule" produces no rule for an at-rule the UA does not support or for one
        // missing the block its grammar requires, and CSS Syntax 3 §8.2 says @charset is not a rule at
        // all, so Chromium's cssRules holds .a and .b and nothing else. This used to answer
        //   len=7 2:- 1:.a 1:- 4:-/media=print 4:-/media=eval 1:@-ms-viewport 1:.b
        // — a CSSCharsetRule, '@foo bar;' as a type-1 rule with no selector, a blockless @media rule,
        // '@mediaeval' prefix-matched
        // into an @media rule with media 'eval', and '@-ms-viewport' as a style rule selecting itself —
        // and item(1) was .a and deleteRule(1) removed it, because indices were positions in the parsed
        // model. The hidden
        // rules stay in that model (see the element-sheet test below); only the CSSOM view skips them.
        Assert.Equal(
            "len=2 1:.a 1:.b item1=1:.b item2=null afterDelete=len=1 1:.a",
            Run("""
                (function () {
                  var s = sheet('@charset "utf-8"; .a { color: red; } @foo bar; @media print; @mediaeval { } ' +
                                '@-ms-viewport { width: device-width; } .b { color: blue; }');
                  function describe() {
                    var r = s.cssRules, parts = ['len=' + r.length];
                    for (var i = 0; i < r.length; i++) parts.push(describeRule(r[i]));
                    return parts.join(' ');
                  }
                  var before = describe();
                  var items = ' item1=' + describeRule(s.cssRules.item(1)) + ' item2=' + describeRule(s.cssRules.item(2));
                  s.deleteRule(1);
                  return before + items + ' afterDelete=' + describe();
                })()
                """));
    }

    [Fact]
    public void AnElementSheetsInsertAndDeleteIndicesSkipHiddenRulesInTheCascadeToo()
    {
        // The <style>-backed sheet has its own index sync, and its rules are the list the renderer and
        // getComputedStyle read, so this is where an index that means the wrong rule shows up as the wrong
        // color. Index 2 is the end of Chromium's two-rule list, so the inserted green rule lands last and
        // wins; deleteRule(1) removes the red rule. This used to answer
        //   before=rgb(255, 0, 0) len=3 insertedAt=2 afterInsert=rgb(255, 0, 0) afterDelete=rgb(255, 0, 0)
        //   len=3 kept=rgb(0, 0, 255),rgb(255, 0, 0)
        // — index 2 was a model index, so the insert landed ahead of the red rule, and deleteRule(1) removed
        // the hidden @-ms-viewport rule instead of a rule the page could see. The hidden rule is still in
        // the list the cascade reads; only the indices skip it.
        Assert.Equal(
            "before=rgb(255, 0, 0) len=2 insertedAt=2 afterInsert=rgb(0, 128, 0) afterDelete=rgb(0, 128, 0) " +
            "len=2 kept=rgb(0, 0, 255),rgb(0, 128, 0)",
            Run("""
                (function () {
                  var s = sheetOf('mapped'), p = document.getElementById('mapped-probe');
                  function color() { return getComputedStyle(p).color; }
                  var before = color(), len = s.cssRules.length;
                  var at = s.insertRule('#mapped-probe { color: rgb(0, 128, 0); }', 2);
                  var afterInsert = color();
                  s.deleteRule(1);
                  var r = s.cssRules;
                  return 'before=' + before + ' len=' + len + ' insertedAt=' + at + ' afterInsert=' + afterInsert +
                         ' afterDelete=' + color() + ' len=' + r.length +
                         ' kept=' + r[0].style.color + ',' + r[r.length - 1].style.color;
                })()
                """));
    }

    // ── Rules nested in a style rule ──────────────────────────────────────────────────────────────
    //
    // The consumed parser flattens CSS Nesting, and the nested rules stand behind the rule they are in, where
    // the cascade reads them. The answers below are Chromium's.

    /// <summary>
    /// Runs <paramref name="body"/> as a function of <c>s</c>, a sheet with the text <paramref name="css"/>: that
    /// of a <c>&lt;style&gt;</c> in the page, or a constructed one. There is an <c>i.inner</c> in a <c>div.n</c>,
    /// and <c>color()</c> answers the color of the <c>i</c>, or nothing for a constructed sheet, which
    /// <c>getComputedStyle</c> does not read.
    /// </summary>
    private static string RunSheet(string kind, string css, string body) => Run($$"""
        (function () {
          var outer = document.createElement('div'), inner = document.createElement('i'), s;
          outer.className = 'n';
          inner.className = 'inner';
          outer.appendChild(inner);
          document.body.appendChild(outer);
          if ('{{kind}}' === 'constructed') {
            s = sheet('{{css}}');
          } else {
            var style = document.createElement('style');
            style.id = 'probed';
            style.textContent = '{{css}}';
            document.head.appendChild(style);
            s = sheetOf('probed');
          }
          function color() { return '{{kind}}' === 'constructed' ? '' : getComputedStyle(inner).color; }
          {{body}}
        })()
        """);

    [Theory]
    [InlineData("style")]
    [InlineData("constructed")]
    public void ARuleNestedInAStyleRuleIsNotOneOfTheSheet(string kind)
    {
        // This used to answer 1:.a 1:.a .b 1:.a 1:.c / 1:.a 1:.a 1:.c: the nested rule and the color behind it
        // were rules of the sheet, and deleteRule(1) removed the nested one instead of .c.
        Assert.Equal(
            "1:.a 1:.c / 1:.a",
            RunSheet(kind, ".a { .b { top: 0 } color: red } .c { top: 0 }", """
                var before = describeRules(s.cssRules);
                s.deleteRule(1);
                return before + ' / ' + describeRules(s.cssRules);
                """));
    }

    [Theory]
    [InlineData(".a { .b { .d { top: 0 } color: red } .e { top: 0 } } .c { top: 0 }")]
    [InlineData(".a { @media all { .b { .d { top: 0 } } color: red } } .c { top: 0 }")]
    // Neither is valid in a style rule. The browser drops them.
    [InlineData(".a { @font-face { font-family: Probe } @layer x; .b { top: 0 } } .c { top: 0 }")]
    // The end of the text closes what is open.
    [InlineData(".a { top: 0 } .c { .b { top: 0")]
    public void WhateverIsInAStyleRuleIsNotOneOfTheSheet(string css) =>
        Assert.Equal("1:.a 1:.c", RunSheet("style", css, "return describeRules(s.cssRules);"));

    [Theory]
    [InlineData(".n { & .inner { color: rgb(1, 1, 1) } }")]
    [InlineData(".n { @media all { & .inner { color: rgb(1, 1, 1) } } }")]
    [InlineData(".n { @scope (&) { .inner { color: rgb(1, 1, 1) } } }")]
    public void ARuleIsDeletedWithWhatIsNestedInIt(string css) =>
        // This used to answer 2 rgb(1, 1, 1) / 1 rgb(1, 1, 1).
        Assert.Equal(
            "1 rgb(1, 1, 1) / 0 rgb(0, 0, 0)",
            RunSheet("style", css, """
                var before = s.cssRules.length + ' ' + color();
                s.deleteRule(0);
                return before + ' / ' + s.cssRules.length + ' ' + color();
                """));

    [Theory]
    [InlineData("@media all")]
    [InlineData("@supports (top: 0)")]
    [InlineData("@layer x")]
    [InlineData("@container (width > 0px)")]
    [InlineData("@scope (.x)")]
    [InlineData("@starting-style")]
    public void ARuleNestedInAStyleRuleIsNotOneOfTheGroupingRuleAroundThem(string group) =>
        // Each used to have the .a .b between the two. The last is a group that a page inserts, in another one.
        Assert.Equal(
            "1:.a 1:.c / 1:.a 1:.c / 1:.a 1:.c",
            RunSheet("style", group + " { .a { .b { top: 0 } } .c { top: 0 } }", $$"""
                var text = '{{group}} { .a { .b { top: 0 } } .c { top: 0 } }';
                s.insertRule(text, 1);
                s.insertRule('@media all { ' + text + ' }', 2);
                return describeRules(s.cssRules[0].cssRules) + ' / ' + describeRules(s.cssRules[1].cssRules) + ' / ' +
                       describeRules(s.cssRules[2].cssRules[0].cssRules);
                """));

    [Theory]
    [InlineData("style", "rgb(3, 3, 3)", "rgb(2, 2, 2)", "rgb(1, 1, 1)", "rgb(4, 4, 4)", "rgb(4, 4, 4)", "rgb(0, 0, 0)")]
    [InlineData("constructed", "", "", "", "", "", "")]
    public void AnIndexBehindARuleWithNestedOnesIsThatOfTheRuleAPageSeesThere(
        string kind, string all, string withoutTheLast, string nestedOnly, string inserted, string withoutTheFirst, string none)
    {
        // The rules for the i weigh the same, nested or not, so its color is that of the last one in the sheet.
        // It used to stay rgb(3, 3, 3) through every step: each index was one short, for the nested rule in
        // front, so no delete reached the last rule, and the insert landed ahead of it.
        Assert.Equal(
            $".n .n .inner .n .inner {all} / .n .n .inner {withoutTheLast} / .n {nestedOnly} / " +
            $"at=1 .n .n {inserted} / .n {withoutTheFirst} /  {none}",
            RunSheet(kind,
                ".n { .inner { color: rgb(1, 1, 1) } } .n .inner { color: rgb(2, 2, 2) } .n .inner { color: rgb(3, 3, 3) }", """
                function state() {
                  var list = [];
                  for (var i = 0; i < s.cssRules.length; i++) list.push(s.cssRules[i].selectorText);
                  return list.join(' ') + ' ' + color();
                }
                var steps = [state()];
                s.deleteRule(2);
                steps.push(state());
                s.deleteRule(1);
                steps.push(state());
                var at = s.insertRule('.n { .inner { color: rgb(4, 4, 4) } }', 1);
                steps.push('at=' + at + ' ' + state());
                s.deleteRule(0);
                steps.push(state());
                s.deleteRule(0);
                steps.push(state());
                return steps.join(' / ');
                """));
    }

    [Fact]
    public void AWriteToAStyleKeepsTheRuleTogetherWithTheOnesNestedInIt()
    {
        // The write replaces the rule in the sheet's list (StyleSheetRuleModel), and in a grouping rule it
        // rebuilds that around the replaced one. The nested rules still belong to the one in its place.
        Assert.Equal(
            "1:.n 4:-/media=all 1:.n 1:.c rgb(3, 3, 3) / 1:.n rgb(2, 2, 2) /  rgb(0, 0, 0)",
            RunSheet("style",
                ".n { .inner { color: rgb(2, 2, 2) } } @media all { .n { .inner { color: rgb(3, 3, 3) } } .c { top: 0 } }", """
                s.cssRules[0].style.color = 'rgb(8, 8, 8)';
                s.cssRules[1].cssRules[0].style.color = 'rgb(9, 9, 9)';
                var written = describeRules(s.cssRules) + ' ' + describeRules(s.cssRules[1].cssRules) + ' ' + color();
                s.deleteRule(1);
                var first = describeRules(s.cssRules) + ' ' + color();
                s.deleteRule(0);
                return written + ' / ' + first + ' / ' + describeRules(s.cssRules) + ' ' + color();
                """));
    }

    [Fact]
    public void ACloneOfAStyleSeesItsNestedRulesTheSameAndKeepsThemWhenItsSourceDeletesThem()
    {
        // The two sheets have the same rule objects in lists of their own.
        Assert.Equal(
            "source=1:.c clone=1:.n 1:.c rgb(2, 2, 2) / clone=1:.c rgb(0, 0, 0)",
            RunSheet("style", ".n { .inner { color: rgb(2, 2, 2) } } .c { top: 0 }", """
                var element = s.ownerNode.cloneNode(true);
                element.id = 'clone';
                document.head.appendChild(element);
                var clone = sheetOf('clone');
                s.deleteRule(0);
                var kept = 'source=' + describeRules(s.cssRules) + ' clone=' + describeRules(clone.cssRules) + ' ' + color();
                clone.deleteRule(0);
                return kept + ' / clone=' + describeRules(clone.cssRules) + ' ' + color();
                """));
    }

    [Fact]
    public void ADeleteTakesTheNestedRulesAlongAndNoHiddenRuleBehindThem()
    {
        // The cascade still reads the @custom-media, which Chromium does not have, and so has no color here.
        Assert.Equal(
            "1:.a 1:.c 4:-/media=(--any) rgb(1, 2, 3) / 1:.c 4:-/media=(--any) rgb(1, 2, 3)",
            RunSheet("style",
                ".a { .b { top: 0 } } @custom-media --any all; .c { top: 0 } @media (--any) { .inner { color: rgb(1, 2, 3) } }", """
                var before = describeRules(s.cssRules) + ' ' + color();
                s.deleteRule(0);
                return before + ' / ' + describeRules(s.cssRules) + ' ' + color();
                """));
    }

    [Fact]
    public void ARuleNestedInAKeyframeIsNotAKeyframe()
    {
        // A keyframe holds nothing but declarations. This used to answer 25%|25% .b|50%.
        Assert.Equal(
            "25%|50%",
            RunSheet("style", "@keyframes spin { 25% { top: 0; .b { top: 1px } } 50% { top: 2px } }", """
                var list = s.cssRules[0].cssRules, keys = [];
                for (var i = 0; i < list.length; i++) keys.push(list[i].keyText);
                return keys.join('|');
                """));
    }

    [Theory]
    [InlineData("style")]
    [InlineData("constructed")]
    public void AStyleRulesCssRulesHasWhatIsNestedInIt(string kind) =>
        // It used to be undefined. The nested rules were in the sheet's list instead.
        Assert.Equal(
            "1:.a(1:& .b 0:-{color: red;}) 1:.c",
            RunSheet(kind, ".a { .b { top: 0 } color: red } .c { top: 0 }", "return describeTree(s.cssRules);"));

    [Theory]
    [InlineData(".b", "& .b")]
    [InlineData("div", "& div")]
    [InlineData("> .b", "& > .b")]
    [InlineData("& > .b", "& > .b")]
    [InlineData("&", "&")]
    [InlineData("&.b", "&.b")]
    [InlineData(".x &", ".x &")]
    [InlineData(":is(&, .x)", ":is(&, .x)")]
    [InlineData(".b, + .c", "& .b, & + .c")]
    public void ANestedRulesSelectorIsTheOneWrittenWithTheNestingSelectorItMayLeaveOut(string written, string expected) =>
        // The model has the absolute selector, such as :is(.a, .d) .b for the first.
        Assert.Equal(
            expected,
            RunSheet("style", ".a, .d { " + written + " { top: 0 } }", "return s.cssRules[0].cssRules[0].selectorText;"));

    [Theory]
    [InlineData(".a { .b { .c { } color: red } .d { } }", "1:.a(1:& .b(1:& .c 0:-{color: red;}) 1:& .d)")]
    [InlineData(
        ".a { @media all { color: red; .b { .c { } } color: blue } }",
        "1:.a(4:-/media=all(0:-{color: red;} 1:& .b(1:& .c) 0:-{color: blue;}))")]
    [InlineData(
        ".a { @supports (top: 0) { @container (width > 0px) { color: red } } }", "1:.a(12:-(0:-(0:-{color: red;})))")]
    [InlineData("@media all { .a::before { & { } color: red } }", "4:-/media=all(1:.a::before(1:& 0:-{color: red;}))")]
    // What is directly in an @scope is relative to the scoping root, and not to the rule around the @scope.
    [InlineData(
        ".a { @scope (.x) { .b { .c { } } > .d { } & { } color: red } }",
        "1:.a(0:-(1:.b(1:& .c) 1:> .d 1:& 0:-{color: red;}))")]
    [InlineData("@scope (.x) { color: red; & .b { } }", "0:-(0:-{color: red;} 1:& .b)")]
    [InlineData(".a { @font-face { font-family: Probe } @layer x; .b { } }", "1:.a(1:& .b)")]
    [InlineData(".a { .b { } --x: { a: b } }", "1:.a(1:& .b 0:-{--x: { a: b };})")]
    [InlineData(".a { .b { top: 0", "1:.a(1:& .b)")]
    public void EachRuleHasTheRulesDirectlyInIt(string css, string expected) =>
        Assert.Equal(expected, RunSheet("style", css, "return describeTree(s.cssRules);"));

    [Fact]
    public void ANestedRuleKnowsTheRuleAndTheSheetItIsIn()
    {
        // The list has the members of a CSSRuleList and no others. Unlike the bridge's lists of a grouping rule,
        // it offers no insertRule or deleteRule, which are the rule's own in Chromium.
        Assert.Equal(
            "parent=true,true,true sheet=true,true same=true,true none=null,undefined edits=undefined,undefined " +
            "declarations=undefined,undefined empty=0",
            RunSheet("style", ".n { .inner { top: 0 } color: red } .c { }", """
                var rule = s.cssRules[0], list = rule.cssRules, nested = list[0], declarations = list[1];
                return 'parent=' + (nested.parentRule === rule) + ',' + (declarations.parentRule === rule) + ',' +
                       (rule.parentRule === null) +
                       ' sheet=' + (nested.parentStyleSheet === s) + ',' + (declarations.parentStyleSheet === s) +
                       ' same=' + (rule.cssRules === list) + ',' + (list.item(1) === declarations) +
                       ' none=' + list.item(2) + ',' + list[2] +
                       ' edits=' + typeof list.insertRule + ',' + typeof list.deleteRule +
                       ' declarations=' + declarations.selectorText + ',' + declarations.cssRules +
                       ' empty=' + s.cssRules[1].cssRules.length;
                """));
    }

    [Theory]
    [InlineData(".n { .inner { color: rgb(1, 1, 1) } }", "s.cssRules[0].cssRules[0]", "1:.n")]
    [InlineData(".inner { &.x { } color: rgb(1, 1, 1) }", "s.cssRules[0].cssRules[1]", "1:.inner")]
    [InlineData(".n { @media all { .inner { color: rgb(1, 1, 1) } } }", "s.cssRules[0].cssRules[0].cssRules[0]", "1:.n")]
    [InlineData(".n { i { &.inner { color: rgb(1, 1, 1) } } }", "s.cssRules[0].cssRules[0].cssRules[0]", "1:.n")]
    [InlineData(".n { @scope (.inner) { & { color: rgb(1, 1, 1) } } }", "s.cssRules[0].cssRules[0].cssRules[0]", "1:.n")]
    [InlineData(
        "@media all { .n { .inner { color: rgb(1, 1, 1) } } }", "s.cssRules[0].cssRules[0].cssRules[0]", "4:-/media=all")]
    public void AWriteToANestedRulesStyleAppliesAndTheRuleStaysNested(string css, string rule, string entry)
    {
        // The write puts a new rule in the place of the nested one, and of the group around it. Both have to be
        // nested ones again, or they would turn up in the sheet and outlive the rule they are in. And their text
        // has nothing but the color changed, with the selectors as they are written.
        Assert.Equal(
            $"rgb(1, 1, 1) / rgb(9, 9, 9) true {entry} 1:.c / rgb(8, 8, 8) {entry} / rgb(0, 0, 0) ",
            RunSheet("style", css + " .c { }", $$"""
                var held = {{rule}}, before = color(), text = s.cssRules[0].cssText;
                {{rule}}.style.color = 'rgb(9, 9, 9)';
                var written = color() + ' ' + (s.cssRules[0].cssText === text.replace('rgb(1, 1, 1)', 'rgb(9, 9, 9)')) +
                              ' ' + describeRules(s.cssRules);
                s.deleteRule(1);
                held.style.color = 'rgb(8, 8, 8)';
                var again = color() + ' ' + describeRules(s.cssRules);
                s.deleteRule(0);
                return before + ' / ' + written + ' / ' + again + ' / ' + color() + ' ' + describeRules(s.cssRules);
                """));
    }

    [Theory]
    [InlineData("style")]
    [InlineData("constructed")]
    public void ARuleHasTheSameObjectEachTimeItIsRead(string kind) =>
        // Each read of cssRules, and each insert, used to build another one for every rule of the sheet, so this
        // answered false false false undefined.
        Assert.Equal(
            "true true true 1 1:.x 1:.a 4:-/media=all 1:.c / 1:.a 1:.c keys=0,1",
            RunSheet(kind, ".a { color: red } @media all { .b { color: red } } .c { .d { color: red } }", """
                var list = s.cssRules, a = list[0], media = list[1], b = media.cssRules[0], c = list[2], d = c.cssRules[0];
                function same(at) {
                  return s.cssRules === list && list[at] === a && list.item(at + 1) === media && list[at + 1].cssRules[0] === b &&
                         list[at + 2] === c && list[at + 2].cssRules[0] === d;
                }
                a.mark = 1;
                var read = same(0);
                [a, b, c, d].forEach(function (rule) { rule.style.color = 'blue'; });
                var written = same(0);
                s.insertRule('.x { }', 0);
                var moved = same(1) + ' ' + s.cssRules[1].mark + ' ' + describeRules(list);
                s.deleteRule(2);
                s.deleteRule(0);
                return [read, written, moved, '/', describeRules(list), 'keys=' +
                        Object.keys(list).filter(function (key) { return key >= 0; })].join(' ');
                """));

    [Fact]
    public void APageCannotPutAnythingInThePlaceOfARule() =>
        Assert.Equal(
            "true TypeError 1:.a",
            RunSheet("style", ".a { }", """
                var a = s.cssRules[0], thrown = 'nothing';
                s.cssRules[0] = 5;
                var kept = s.cssRules[0] === a;
                try { (function () { 'use strict'; s.cssRules[0] = 5; })(); } catch (e) { thrown = e.name; }
                return kept + ' ' + thrown + ' ' + describeRules(s.cssRules);
                """));

    [Fact]
    public void TheCssTextOfAStyleRuleHasWhatIsNestedInIt()
    {
        // Line breaks included. It used to be '.a { color: red; }'.
        Assert.Equal(
            ".a {\n  color: red;\n  & .b {\n  left: 1px;\n  & > .c { right: 1px; }\n}\n  left: 2px;\n}",
            RunSheet("style", ".a { color: red; .b { left: 1px; > .c { right: 1px } } left: 2px }",
                "return s.cssRules[0].cssText;"));
    }

    [Theory]
    [InlineData(".a { @scope (.x) { } }", "s.cssRules[0].cssRules[0]", "@scope (& .x)")]
    [InlineData(".a { @scope (.x, > .y) to (> .z) { } }", "s.cssRules[0].cssRules[0]", "@scope (& .x, & > .y) to (> .z)")]
    [InlineData(".a { @scope to (.z) { } }", "s.cssRules[0].cssRules[0]", "@scope to (.z)")]
    [InlineData("@scope (& .x) { @scope (.y) { } }", "s.cssRules[0]", "@scope (& .x)")]
    [InlineData("@scope (.x) { @scope (& .y) { } }", "s.cssRules[0].cssRules[0]", "@scope (& .y)")]
    public void AnScopeHasTheSelectorsThatAreWritten(string css, string rule, string expected) =>
        // The model of the first has @scope (.a .x). In the cssText of the rule for .a that would be .a .a .x.
        Assert.Equal(expected, RunSheet("style", css, $"return {rule}.cssText.split(' {{')[0];"));

    [Theory]
    [InlineData("style.textContent = css;")]
    [InlineData("sheetOf('original').insertRule(css, 0);")]
    public void ASheetCopiedByItsRulesCssTextStylesTheSame(string fill)
    {
        // A page that takes its styles along, to a popup or into an image, joins the cssText of the rules. The
        // nested ones are only in that of the rule around them now that they are no rules of the sheet.
        Assert.Equal(
            "rgb(1, 2, 3)|rgb(7, 8, 9)|rgb(4, 5, 6) same " +
            "1:.n(1:& .inner 4:-/media=all(1:.x & 0:-{background-color: rgb(7, 8, 9);}) " +
            "0:-(0:-{color: rgb(4, 5, 6) !important;}))",
            RunNested($$"""
                var css = '.n { color: rgb(1, 2, 3); .inner { color: rgb(1, 1, 1) } ' +
                          '@media all { .x & { top: 0 } background-color: rgb(7, 8, 9) } ' +
                          '@scope (> .inner) { color: rgb(4, 5, 6) !important } }';
                var style = document.createElement('style'), copy = document.createElement('style');
                style.id = 'original';
                copy.id = 'copy';
                document.head.appendChild(style);
                {{fill}}
                var s = sheetOf('original'), before = read(), text = '';
                for (var i = 0; i < s.cssRules.length; i++) text += s.cssRules[i].cssText;
                document.head.removeChild(style);
                copy.textContent = text;
                document.head.appendChild(copy);
                return before + (read() === before ? ' same ' : ' now ' + read() + ' ') + describeTree(sheetOf('copy').cssRules);
                """));
    }

    [Fact]
    public void ARuleInsertedIntoAGroupingRulesListHasWhatIsNestedInIt() =>
        // Chromium answers this when the rule goes in through m.insertRule. The nested rule is only on that
        // object, as the inserted one is (Characterization_ANestedInsertLivesOnlyOnTheRuleObjectItWasMadeThrough).
        Assert.Equal(
            "1:.n(1:& .inner 0:-{color: red;}) 1:.a",
            RunSheet("constructed", "@media all { .a { } }", """
                var m = s.cssRules[0];
                m.cssRules.insertRule('.n { .inner { top: 0 } color: red }', 0);
                return describeTree(m.cssRules);
                """));

    // ── Rule kinds the legacy constants do not name ───────────────────────────────────────────────

    [Fact]
    public void ContainerScopeAndStartingStyleAreGroupingRulesWithTheirOwnRuleLists()
    {
        // Chromium exposes CSSContainerRule, CSSScopeRule and CSSStartingStyleRule as grouping rules: type
        // 0 (the CSSOM getter's answer for every rule without a legacy constant), a cssRules list of their
        // children, and conditionText on @container, which includes the container name. The consumed
        // Broiler.CSS has no CssomRuleType member for any of them, so the bridge recognises them by name.
        // This used to answer
        //   1|@container card (min-width: 100px)|noList|undefined 1|@scope (.x)|noList|undefined
        //   1|@starting-style|noList|undefined noList 3 scope=@scope (.x) {  } starting=@starting-style {  }
        // — each was a CSSStyleRule whose selector was its own prelude, with no children and so no child
        // text in its cssText. Chromium inserts
        // through c.insertRule on the rule itself; CSSRuleList has no insertRule there, and moving it onto
        // the rule is outside this change.
        Assert.Equal(
            "0|noSelector|1:.a|card (min-width: 100px) 0|noSelector|1:.b|undefined 0|noSelector|1:.c|undefined " +
            "1:.k:true:true 3 scope=@scope (.x) { .b { color: blue; } } starting=@starting-style { .c { opacity: 0; } }",
            Run("""
                (function () {
                  var s = sheet('@container card (min-width: 100px) { .a { color: red; } } ' +
                                '@scope (.x) { .b { color: blue; } } @starting-style { .c { opacity: 0; } }');
                  function d(r) {
                    return r.type + '|' + (r.selectorText === undefined ? 'noSelector' : r.selectorText) + '|' +
                           (r.cssRules === undefined ? 'noList' : r.cssRules.length + ':' + r.cssRules[0].selectorText) +
                           '|' + r.conditionText;
                  }
                  var rules = s.cssRules, described = [d(rules[0]), d(rules[1]), d(rules[2])], c = rules[0];
                  var texts = ' scope=' + rules[1].cssText + ' starting=' + rules[2].cssText;
                  var inserted = c.cssRules === undefined ? 'noList'
                    : c.cssRules.insertRule('.k { color: green }', 1) + ':' + c.cssRules[1].selectorText + ':' +
                      (c.cssRules[1].parentRule === c) + ':' + (c.cssRules[1].parentStyleSheet === s);
                  return described.join(' ') + ' ' + inserted + ' ' + s.cssRules.length + texts;
                })()
                """));
    }

    [Fact]
    public void VendorPrefixedKeyframesIsAKeyframesRule()
    {
        // Chromium parses @-webkit-keyframes as an alias of @keyframes: a CSSKeyframesRule (type 7) with
        // its name and its keyframes, whose cssText keeps the prefix. This used to answer
        //   1|undefined|noList|-|@-webkit-keyframes spin {  }
        // — a style rule selecting '@-webkit-keyframes spin', which is what a page's animation-library
        // feature check found. Chromium's cssText is multi-line and writes the keys as 0% and 100%; that
        // format is not asserted here.
        Assert.Equal(
            "7|spin|2|from,to|@-webkit-keyframes spin { from { color: red; } to { color: blue; } }",
            Run("""
                (function () {
                  var r = sheet('@-webkit-keyframes spin { from { color: red; } to { color: blue; } }').cssRules[0];
                  var list = r.cssRules;
                  return r.type + '|' + r.name + '|' + (list === undefined ? 'noList' : list.length) + '|' +
                         (list === undefined ? '-' : list[0].keyText + ',' + list[1].keyText) + '|' + r.cssText;
                })()
                """));
    }

    [Fact]
    public void AtRulesShippedWithoutALegacyTypeAreOpaqueRules()
    {
        // @position-try, @view-transition and @font-palette-values are in Chromium's cssRules with type 0,
        // and @font-feature-values with FONT_FEATURE_VALUES_RULE (14, css-fonts-4). The bridge gives them
        // their type and cssText, and @position-try its style: the descriptor block, the one member of
        // these that worked before and that Chromium has too (top=0px). Chromium has no style on the other
        // three. Their own members (CSSPositionTryRule.name, CSSViewTransitionRule.navigation,
        // CSSFontPaletteValuesRule.fontFamily, the feature-value maps) are a remaining gap. This used to
        // answer
        //   len=4 types=1,1,1,1 selectors=@position-try --p,@view-transition,@font-palette-values --pal,
        //   @font-feature-values Probe styles=object,object,object,object texts=... /
        //   @font-feature-values Probe {  }
        // — every one a style rule selecting its own prelude, whose cssText kept a declaration block and
        // lost a rule block.
        Assert.Equal(
            "len=4 types=0,0,0,14 selectors=undefined,undefined,undefined,undefined " +
            "styles=object,undefined,undefined,undefined top=0px texts=@position-try --p { top: 0px; } / " +
            "@view-transition { navigation: auto; } / @font-palette-values --pal { font-family: Probe; } / " +
            "@font-feature-values Probe { @styleset { nice: 1; } }",
            Run("""
                (function () {
                  var r = sheet('@position-try --p { top: 0px; } @view-transition { navigation: auto; } ' +
                                '@font-palette-values --pal { font-family: Probe; } ' +
                                '@font-feature-values Probe { @styleset { nice: 1; } }').cssRules;
                  var types = [], selectors = [], styles = [], texts = [];
                  for (var i = 0; i < r.length; i++) {
                    types.push(r[i].type);
                    selectors.push(String(r[i].selectorText));
                    styles.push(typeof r[i].style);
                    texts.push(r[i].cssText);
                  }
                  return 'len=' + r.length + ' types=' + types.join(',') + ' selectors=' + selectors.join(',') +
                         ' styles=' + styles.join(',') + ' top=' + r[0].style.getPropertyValue('top') +
                         ' texts=' + texts.join(' / ');
                })()
                """));
    }

    [Fact]
    public void RuleTypeIsTheCssomConstantOrZero()
    {
        // CSSOM's type getter answers NAMESPACE_RULE 10; css-counter-styles-3 defines COUNTER_STYLE_RULE 11
        // and css-conditional-3 SUPPORTS_RULE 12; @layer (block and statement) and @property have no
        // constant and answer 0 in Chromium. This used to answer 9,10,11,12,12,25,4,1 — the consumed
        // CssomRuleType's own numbering, under which a page testing type === 12 for @supports found
        // @layer instead. The enum is unchanged; the bridge maps it to the IDL constants.
        Assert.Equal(
            "10,11,12,0,0,0,4,1",
            Run("""
                (function () {
                  var r = sheet('@namespace svg url(http://www.w3.org/2000/svg); ' +
                                '@counter-style c { system: cyclic; symbols: x; } @supports (color: red) { } ' +
                                '@layer l { } @layer m; @property --p { syntax: "*"; inherits: true; } ' +
                                '@media print { } .a { color: red; }').cssRules;
                  var types = [];
                  for (var i = 0; i < r.length; i++) types.push(r[i].type);
                  return types.join(',');
                })()
                """));
    }

    [Fact]
    public void AtRuleMembersAreTheSameFromSheetTextAndFromANestedInsert()
    {
        // The statement and descriptor at-rules a page reads members off, from <style> text and again
        // after inserting each one's cssText into an @media rule's list. The nested copy used to come from
        // the text builder and now comes from the same parsed-model builder as the sheet's own; the
        // members already agreed for these well-formed inputs, and still do. The namespace rules used to
        // answer type 9 (see RuleTypeIsTheCssomConstantOrZero). Two remaining gaps are asserted here: the
        // default namespace's prefix is undefined where Chromium answers '', and the nested half inserts
        // @import and @namespace into a grouping rule, which Chromium's CSSGroupingRule.insertRule (and
        // CSSOM's "insert a CSS rule") rejects with a HierarchyRequestError. Chromium also writes
        // @namespace cssText with url("..."), which is not asserted.
        Assert.Equal(
            "3|data:text/css,p{}|screen|@import url(\"data:text/css,p{}\") screen; " +
            "10|undefined|http://example.test/default 10|svg|http://www.w3.org/2000/svg " +
            "5|Probe|@font-face { font-family: Probe; } 6|:first|1in|@page :first { margin-top: 1in; } nested=same",
            Run("""
                (function () {
                  function desc(x) {
                    switch (x.type) {
                      case 3: return x.type + '|' + x.href + '|' + x.media + '|' + x.cssText;
                      case 5: return x.type + '|' + x.style.getPropertyValue('font-family') + '|' + x.cssText;
                      case 6: return x.type + '|' + x.selectorText + '|' + x.style.getPropertyValue('margin-top') +
                                     '|' + x.cssText;
                      default: return x.type + '|' + String(x.prefix) + '|' + x.namespaceURI;
                    }
                  }
                  var r = sheetOf('members').cssRules, own = [];
                  for (var i = 0; i < r.length; i++) own.push(desc(r[i]));
                  var m = sheet('@media screen { }').cssRules[0], nested = 'same';
                  for (var j = 0; j < r.length; j++) m.cssRules.insertRule(r[j].cssText, m.cssRules.length);
                  for (var k = 0; k < r.length; k++) {
                    var copy = desc(m.cssRules[k]);
                    if (copy !== own[k] && nested === 'same') nested = own[k] + ' vs ' + copy;
                  }
                  return own.join(' ') + ' nested=' + nested;
                })()
                """));
    }
}
