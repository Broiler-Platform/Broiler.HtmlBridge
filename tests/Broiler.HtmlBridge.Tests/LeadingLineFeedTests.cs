using System.Net;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A code block that begins with an empty line. The parser drops the line feed right after a <c>&lt;pre&gt;</c> tag
/// (HTML §13.2.6.4.7), so a page that the renderer parses again has one more there, and a script does not see it.
/// </summary>
public class LeadingLineFeedTests
{
    private const string Set = "document.getElementById('c').textContent = '\\na';";

    private static string Render(string body, string script) =>
        PageProbe.Render([script], $"<!DOCTYPE html><html><body>{body}<div id=\"out\"></div></body></html>", "https://example.com/index.html");

    [Theory]
    [InlineData("<pre id=\"c\">\n\na</pre>", "")]
    [InlineData("<pre id=\"c\"></pre>", Set)]
    public void ThePageThatIsDrawnKeepsTheEmptyLine(string body, string script)
    {
        Assert.Contains("<pre id=\"c\">\n\na</pre>", Render(body, script));
    }

    [Fact]
    public void AFrameThatIsDrawnKeepsTheEmptyLine()
    {
        var html = Render("<iframe id=\"f\" srcdoc=\"<pre id='c'></pre>\"></iframe>",
            Set.Replace("document.", "document.getElementById('f').contentDocument.", StringComparison.Ordinal));

        Assert.Contains("<pre id=\"c\">\n\na</pre>", WebUtility.HtmlDecode(html));
    }

    [Theory]
    [InlineData("innerHTML", "\"\\na\"")]
    [InlineData("outerHTML", "\"<pre id=\\\"c\\\">\\na</pre>\"")]
    public void AScriptSeesOnlyWhatIsThere(string property, string expected)
    {
        var script = $"{Set} document.getElementById('out').textContent = (document.getElementById('c').{property} === {expected});";

        Assert.Equal("true", PageProbe.OutOf(Render("<pre id=\"c\"></pre>", script)));
    }
}
