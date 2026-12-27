using Broiler.HtmlBridge;
using Xunit;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Tests verifying that the HTML User Agent stylesheet property defaults
/// (from Broiler.CSS.Dom.CssUserAgentDefaults.PropertyValues) are correctly
/// applied by the bridge and surfaced through getComputedStyle.
/// </summary>
public class UserAgentPropertyDefaultsTests
{
    private static string RunScript(string pageHtml, string script)
    {
        var html = new ScriptEngine().Execute(
            [$"document.getElementById('out').textContent = String({script});"],
            pageHtml,
            "https://example.test/ua-defaults");
        Assert.NotNull(html);
        var match = System.Text.RegularExpressions.Regex.Match(html, @"<div id=""out"">(.*?)</div>");
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    [Theory]
    [InlineData("pre", "monospace", "pre")]
    [InlineData("xmp", "monospace", "pre")]
    [InlineData("listing", "monospace", "pre")]
    public void GetComputedStyle_ReflectsPreformattedDefaults(string tag, string expectedFont, string expectedWhiteSpace)
    {
        var page = $"<!DOCTYPE html><html><body><{tag} id=\"target\">test</{tag}><div id=\"out\"></div></body></html>";
        var font = RunScript(page, "getComputedStyle(document.getElementById('target')).fontFamily");
        var ws = RunScript(page, "getComputedStyle(document.getElementById('target')).whiteSpace");

        Assert.Equal(expectedFont, font);
        Assert.Equal(expectedWhiteSpace, ws);
    }

    [Fact]
    public void GetComputedStyle_ReflectsTextareaDefaults()
    {
        var page = "<!DOCTYPE html><html><body><textarea id=\"target\">test</textarea><div id=\"out\"></div></body></html>";
        var ws = RunScript(page, "getComputedStyle(document.getElementById('target')).whiteSpace");

        Assert.Equal("pre-wrap", ws);
    }

    /// <summary>
    /// Many pages ask for the style of the element itself with a <c>null</c> for the pseudo-element. They got it
    /// without what the user agent's sheet and the <c>dir</c> attribute give the element.
    /// </summary>
    [Theory]
    [InlineData("null")]
    [InlineData("undefined")]
    [InlineData("''")]
    public void GetComputedStyle_TakesNullForTheElementItself(string pseudoElement)
    {
        var page = "<!DOCTYPE html><html><body><div id=\"target\" dir=\"rtl\">test</div><div id=\"out\"></div></body></html>";
        var style = $"getComputedStyle(document.getElementById('target'), {pseudoElement})";

        Assert.Equal("block rtl", RunScript(page, $"{style}.display + ' ' + {style}.direction"));
    }

    [Fact]
    public void GetComputedStyle_AuthorStyleOverridesDefaults()
    {
        var page = "<!DOCTYPE html><html><head><style>pre { font-family: sans-serif; white-space: normal; }</style></head><body><pre id=\"target\">test</pre><div id=\"out\"></div></body></html>";
        var font = RunScript(page, "getComputedStyle(document.getElementById('target')).fontFamily");
        var ws = RunScript(page, "getComputedStyle(document.getElementById('target')).whiteSpace");

        Assert.Equal("sans-serif", font);
        Assert.Equal("normal", ws);
    }

    private const string TargetBoxSizing = "getComputedStyle(document.getElementById('target')).boxSizing";

    private static string PageWith(string target, string css = "") =>
        $"<!DOCTYPE html><html><head><style>{css}</style></head><body>{target}<div id=\"out\"></div></body></html>";

    [Theory]
    [InlineData("<button id=target>b</button>", "border-box")]
    [InlineData("<select id=target><option>o</option></select>", "border-box")]
    [InlineData("<table id=target><tr><td>c</td></tr></table>", "border-box")]
    [InlineData("<input id=target type=button>", "border-box")]
    [InlineData("<input id=target type=checkbox>", "border-box")]
    [InlineData("<input id=target type=color>", "border-box")]
    [InlineData("<input id=target type=radio>", "border-box")]
    [InlineData("<input id=target type=reset>", "border-box")]
    [InlineData("<input id=target type=search>", "border-box")]
    [InlineData("<input id=target type=SUBMIT>", "border-box")]
    [InlineData("<input id=target>", "content-box")]
    [InlineData("<input id=target type=''>", "content-box")]
    [InlineData("<input id=target type=date>", "content-box")]
    [InlineData("<input id=target type=file>", "content-box")]
    [InlineData("<input id=target type=image>", "content-box")]
    [InlineData("<input id=target type=number>", "content-box")]
    [InlineData("<input id=target type=password>", "content-box")]
    [InlineData("<input id=target type=text>", "content-box")]
    [InlineData("<textarea id=target></textarea>", "content-box")]
    [InlineData("<button><span id=target>b</span></button>", "content-box")] // it does not inherit
    public void GetComputedStyle_ReflectsBoxSizingDefaults(string target, string expected) =>
        Assert.Equal(expected, RunScript(PageWith(target), TargetBoxSizing));

    [Fact]
    public void GetComputedStyle_GivesNoInputDefaultsToAnInputThatIsNotHtml() =>
        Assert.Equal("content-box", RunScript(
            PageWith("<svg id=host></svg>"),
            """
            (function () {
                var input = document.createElementNS('http://www.w3.org/2000/svg', 'input');
                input.setAttribute('type', 'submit');
                document.getElementById('host').appendChild(input);
                return getComputedStyle(input).boxSizing;
            })()
            """));

    [Theory]
    [InlineData("<button id=target>b</button>")]
    [InlineData("<select id=target></select>")]
    [InlineData("<table id=target></table>")]
    [InlineData("<input id=target type=submit>")]
    public void GetComputedStyle_AuthorBoxSizingOverridesDefaults(string target)
    {
        Assert.Equal("content-box", RunScript(PageWith(target, "#target { box-sizing: content-box }"), TargetBoxSizing));
        Assert.Equal("content-box", RunScript(PageWith(target, "* { box-sizing: initial }"), TargetBoxSizing));
        Assert.Equal("content-box", RunScript(PageWith(target.Replace("id=target", "id=target style='box-sizing: content-box'")), TargetBoxSizing));
    }

    /// <summary>The style is read before the change as well, so that an answer kept from then shows.</summary>
    [Theory]
    [InlineData("input.type = 'submit'", "text", "content-box border-box")]
    [InlineData("input.type = 'text'", "submit", "border-box content-box")]
    [InlineData("input.setAttribute('type', 'checkbox')", "text", "content-box border-box")]
    [InlineData("input.setAttributeNS(null, 'type', 'radio')", "text", "content-box border-box")]
    [InlineData("input.getAttributeNode('type').value = 'search'", "text", "content-box border-box")]
    [InlineData("input.attributes.type.nodeValue = 'search'", "text", "content-box border-box")]
    [InlineData("input.removeAttribute('type')", "color", "border-box content-box")]
    [InlineData("input.toggleAttribute('type')", "reset", "border-box content-box")]
    public void GetComputedStyle_FollowsAChangeOfTheInputType(string change, string type, string expected) =>
        Assert.Equal(expected, RunScript(
            PageWith($"<input id=target type={type}>"),
            $$"""
            (function () {
                var input = document.getElementById('target');
                var before = {{TargetBoxSizing}};
                {{change}};
                return before + ' ' + {{TargetBoxSizing}};
            })()
            """));
}
