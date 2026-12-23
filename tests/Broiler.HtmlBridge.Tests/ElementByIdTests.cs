namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>document.getElementById()</c> finds the root element of the page by its id as any other. It looked in what is
/// below the root alone, though a selector, a name and a class found it, and so did a frame's document.
/// </summary>
/// <remarks>Every expected answer is Chromium's, measured on the same page.</remarks>
public class ElementByIdTests
{
    private const string Page = "<!DOCTYPE html><html id=\"r\"><body><p id=\"p\"></p><div id=\"out\"></div></body></html>";
    private const string Helpers = "function named(id) { var e = document.getElementById(id); return e && e.nodeName; }";

    [Theory]
    [InlineData("named('r')", "HTML")]
    [InlineData("named('p')", "P")]
    [InlineData("named('')", "null")]
    [InlineData("(document.getElementById('p').id = 'r', named('r'))", "HTML")]
    [InlineData("(document.documentElement.id = 'z', named('z') + ' ' + named('r'))", "HTML null")]
    public void TheRootElementIsFoundByItsId(string expression, string expected) =>
        Assert.Equal(expected, PageProbe.RunGuarded(Page, "https://example.test/ids", Helpers, expression));
}
