using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>@scope</c> in <c>getComputedStyle</c> (CSS Cascade 6 §"scoped-styles"), and above all one that does not say
/// where it starts: that is for the element around its <c>&lt;style&gt;</c> or <c>&lt;link&gt;</c>, which only the
/// bridge knows and passes to the engine with each sheet.
/// </summary>
/// <remarks>
/// Every answer is Chromium 159's. The pages use <c>order</c>, as nothing inherits it and nothing else sets it.
/// </remarks>
public class ScopedStyleTests
{
    private const string PageUrl = "https://example.test/scoped-styles";

    // The order of every element with an id, in the page and in its open shadow trees. The bridge has none for an
    // element that no rule gives one, where a browser says 0.
    private const string Helpers = """
        function orders() {
          var found = [];
          (function walk(tree) {
            Array.prototype.forEach.call(tree.querySelectorAll('*'), function (e) {
              if (e.id && e.id !== 'out' && e.localName !== 'style') found.push(e.id + '=' + (getComputedStyle(e).order || 0));
              if (e.shadowRoot) walk(e.shadowRoot);
            });
          })(document);
          return found.join(' ');
        }
        function byId(id) { return document.getElementById(id); }
        """;

    private static string Run(string body, string script = "orders()", string head = "") => PageProbe.RunGuarded(
        $"<!DOCTYPE html><html><head>{head}</head><body>{body}<div id=\"out\"></div></body></html>", PageUrl, Helpers, script);

    /// <summary>The scope of a sheet's own <c>@scope</c> is the element that its <c>&lt;style&gt;</c> is in.</summary>
    [Theory]
    [InlineData("<div id=a><style>@scope { p { order: 1 } :scope { order: 2 } }</style><p id=b></p></div><p id=c></p>", "a=2 b=1 c=0")]
    [InlineData("<div id=a><style>@scope { order: 3; & > p { order: 4 } }</style><p id=b></p></div><p id=c></p>", "a=3 b=4 c=0")]
    [InlineData("<div id=a><p id=b></p><div class=l><p id=c></p></div><style>@scope to (.l) { p { order: 1 } }</style></div>", "a=0 b=1 c=0")]
    [InlineData("<div class=w><div id=a><style>@scope (.w) { @scope { p { order: 1 } } }</style><p id=b></p></div><p id=c></p></div>", "a=0 b=1 c=0")]
    [InlineData("<div id=a><style>@scope (.w) { @scope { p { order: 1 } } }</style><div class=w><p id=b></p></div></div>", "a=0 b=0")]
    // The nearer one wins, wherever it is in the page.
    [InlineData(
        "<div><div><style>@scope { p { order: 2 } }</style><p id=a></p></div><p id=b></p><style>@scope { p { order: 1 } }</style></div>" +
        "<style>p { order: 9 }</style>", "a=2 b=1")]
    public void WithoutAStartItIsForTheElementAroundTheStyle(string body, string orders) => Assert.Equal(orders, Run(body));

    /// <summary>So a sheet in the head has nothing on the page to apply to, unless it says where it starts.</summary>
    [Theory]
    [InlineData("@scope { :scope, * { order: 1 } }", "a=0 b=0 c=0")]
    [InlineData("@scope (.card) { :scope, * { order: 1 } }", "a=1 b=1 c=1")]
    [InlineData("@scope (.card) to (.slot) { :scope, * { order: 1 } }", "a=1 b=0 c=0")]
    public void InTheHeadItHasToSayWhereItStarts(string css, string orders) =>
        Assert.Equal(orders, Run("<div id=a class=card><div id=b class=slot><p id=c></p></div></div>", head: $"<style>{css}</style>"));

    [Fact]
    public void ALinkedSheetIsForTheElementAroundTheLink() => Assert.Equal(
        "a=2 b=1 c=0",
        Run($"<div id=a><link rel=stylesheet href=\"{CspFixture.DataUrl("@scope { p { order: 1 } :scope { order: 2 } }")}\"><p id=b></p></div><p id=c></p>"));

    /// <summary>An imported sheet has no element of its own, and that of the sheet that imports it counts.</summary>
    [Fact]
    public void AnImportedSheetIsForTheElementAroundTheStyleThatImportsIt() => Assert.Equal(
        "a=2 b=1 c=0",
        Run($"<div id=a><style>@import url({CspFixture.DataUrl("@scope { p { order: 1 } :scope { order: 2 } }")});</style><p id=b></p></div><p id=c></p>"));

    /// <summary>The styles have been read before, so that the page has them all resolved when the <c>&lt;style&gt;</c> moves.</summary>
    [Theory]
    [InlineData("byId('c').appendChild(byId('s'))", "a=0 b=0 c=0 d=1")]
    [InlineData("byId('b').appendChild(byId('s'))", "a=0 b=0 c=0 d=0")]
    [InlineData("byId('s').remove()", "a=0 b=0 c=0 d=0")]
    [InlineData("byId('c').appendChild(byId('a'))", "c=0 d=0 a=0 b=1")]
    [InlineData("byId('c').appendChild(byId('s').cloneNode(true))", "a=0 b=1 c=0 d=1")]
    public void ItMovesWithTheStyle(string move, string orders) => Assert.Equal(
        $"a=0 b=1 c=0 d=0 | {orders}",
        Run(
            "<div id=a><style id=s>@scope { p { order: 1 } }</style><p id=b></p></div><div id=c><p id=d></p></div>",
            $"(function () {{ var before = orders(); {move}; return before + ' | ' + orders(); }})()"));

    /// <summary>A rule list that a script has edited is still that of the same <c>&lt;style&gt;</c>.</summary>
    [Fact]
    public void AnInsertedScopeIsForTheElementAroundTheStyle() => Assert.Equal(
        "a=0 b=0 c=0 | a=2 b=1 c=0 | a=0 b=0 c=0",
        Run(
            "<div id=a><style id=s></style><p id=b></p></div><p id=c></p>",
            """
            (function () {
              var sheet = document.styleSheets[0], seen = [orders()];
              sheet.insertRule('@scope { p { order: 1 } :scope { order: 2 } }', 0);
              seen.push(orders());
              sheet.deleteRule(0);
              seen.push(orders());
              return seen.join(' | ');
            })()
            """));

    [Fact]
    public void InAComponentItIsForTheElementAroundTheStyleToo() => Assert.Equal(
        "h=0 a=2 b=1",
        Run(
            "<div id=h><template shadowrootmode=open><section id=a><style>@scope { p { order: 1 } :scope { order: 2 } }</style>" +
            "<p id=b></p></section></template></div>"));
}
