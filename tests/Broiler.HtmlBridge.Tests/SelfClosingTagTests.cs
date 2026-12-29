using System.Text.Json;

using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A <c>/&gt;</c> closes an element in SVG and MathML only. An HTML element stays open, and what follows is in it, up to its
/// end tag (HTML §13.2.6).
/// </summary>
/// <remarks>
/// The parser closed each element there up to Broiler.Dom.Html 0.1.0-preview.20, as XML does. So a script behind a
/// <c>&lt;template/&gt;</c> ran, which a browser leaves alone. What is expected here was measured in Chromium.
/// </remarks>
public class SelfClosingTagTests
{
    private const string PageUrl = "https://example.test/";

    /// <summary>So it is in the markup of a page, and in what a script sets.</summary>
    [Theory]
    [InlineData("<div/>x", "<div>x</div>")]
    [InlineData("<div/><div/>x", "<div><div>x</div></div>")]
    [InlineData("<div/>x</div>y", "<div>x</div>y")]
    [InlineData("<template/>x", "<template>x</template>")]
    [InlineData("<template/><p>x</p></template>y", "<template><p>x</p></template>y")]
    [InlineData("<a href=\"/x\"/>x</a>y", "<a href=\"/x\">x</a>y")]
    [InlineData("<svg><g/><circle/></svg>x", "<svg><g></g><circle></circle></svg>x")]
    public void WhatFollowsIsInTheElement(string markup, string expected)
    {
        var page = $"<!DOCTYPE html><html><body><div id=\"out\"></div><main>{markup}";

        Assert.Equal(expected, PageProbe.RunAgainst(page, PageUrl, "document.querySelector('main').innerHTML", decode: true));
        Assert.Equal(expected, PageProbe.RunAgainst(
            page, PageUrl, $"(e = document.createElement('main'), e.innerHTML = {JsonSerializer.Serialize(markup)}, e.innerHTML)", decode: true));
    }

    /// <summary>What is in a <c>&lt;template/&gt;</c> is no part of the page: a script does not find it, and one in it does not run.</summary>
    [Fact]
    public void WhatIsInATemplateIsNoPartOfThePage()
    {
        const string page =
            "<!DOCTYPE html><html><body><div id=\"out\"></div><template id=\"t\"/><p id=\"in\">x</p><script>var ran = 'inside';</script></template>" +
            "<p id=\"after\">y</p><script>var ran = 'after';</script></body></html>";

        Assert.Equal(["var ran = 'after';"], ScriptExtractionService.ExtractAll(page, PageUrl).Scripts);
        Assert.Equal("null, x, body", PageProbe.RunAgainst(page, PageUrl,
            "[document.getElementById('in'), document.getElementById('t').content.getElementById('in').textContent," +
            " document.getElementById('after').parentNode.localName].map(String).join(', ')"));
    }
}
