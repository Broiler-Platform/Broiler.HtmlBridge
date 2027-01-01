namespace Broiler.HtmlBridge.Tests;

/// <summary>A style gives a script its keywords in lower case, however the page has written them (CSSOM §6.7.2).</summary>
/// <remarks>
/// <para>
/// <b>It gave them as they were written.</b> A page that asks whether <c>style.display</c> is "none" did not find the
/// <c>NONE</c> of its own style sheet.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages.
/// </para>
/// </remarks>
public class StyleKeywordCaseTests
{
    /// <summary>
    /// <c>said</c> declares something in every way that a page has: in the <c>style</c> of an element, in a rule, in one that is
    /// in another, and in a keyframe, each as a text, with <c>setProperty()</c> and as an attribute of the style. It answers
    /// with what they all say, or with all that they say if that is not the same. A keyframe cannot have an animation.
    /// </summary>
    private const string Script =
        "var e = $('e'), s = e.style, sheet = document.getElementById('sheet').sheet;" +
        "function rule(text) { while (sheet.cssRules.length) sheet.deleteRule(0); sheet.insertRule(text, 0); return sheet.cssRules[0]; }" +
        "function styleOf(rule) { return rule.style || rule.cssRules[0].style; }" +
        "function said(name, value) {" +
        " var text = name + ': ' + value, found = [], isCustom = name.indexOf('--') === 0;" +
        " function ask(style) { found.push(style.getPropertyValue(name)); if (!isCustom) found.push(style[name]); }" +
        " function declare(style) { ask(style); style.cssText = ''; style.cssText = text; ask(style);" +
        " style.cssText = ''; style.setProperty(name, value, 'important'); ask(style);" +
        " if (!isCustom) { style.cssText = ''; style[name] = value; ask(style); } }" +
        " e.setAttribute('style', text); declare(s);" +
        " ['#e { * }', '@media all { #e { * } }', '@keyframes k { from { * } }'].slice(0, name.indexOf('animation') ? 3 : 2)" +
        ".forEach(function (around) { declare(styleOf(rule(around.replace('*', text)))); });" +
        " return found.filter(function (v, i) { return found.indexOf(v) === i; }).join(' | '); }";

    private static ComponentPage Page() => new("<p id=\"e\">x</p>", script: Script, head: "<style id=\"sheet\"></style>");

    [Theory]
    [InlineData("display", "Inline-Block", "inline-block")]
    [InlineData("float", "LEFT", "left")]
    [InlineData("position", "ABSOLUTE", "absolute")]
    [InlineData("text-align", "CENTER", "center")]
    [InlineData("overflow", "Hidden SCROLL", "hidden scroll")]
    [InlineData("color", "CurrentColor", "currentcolor")]
    [InlineData("fill", "NONE", "none")]
    [InlineData("-webkit-line-clamp", "NONE", "none")]
    [InlineData("display", "INHERIT", "inherit")]
    [InlineData("--own", "INHERIT", "inherit")]
    // Next to one may be something that stays as it is.
    [InlineData("animation-name", "NONE, Slide", "none, Slide")]
    [InlineData("font-family", "Serif, Serifa, \\\"SERIF\\\"", "serif, Serifa, \"SERIF\"")]
    [InlineData("cursor", "url(\\\"A.cur\\\"), POINTER", "url(\"A.cur\"), pointer")]
    public void AKeywordIsInLowerCase(string property, string value, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"said('{property}', \"{value}\")"));
    }

    [Theory]
    [InlineData("animation-name", "Slide")]
    [InlineData("counter-reset", "Item 1")]
    [InlineData("grid-area", "Main")]
    [InlineData("list-style-type", "Mine")]
    [InlineData("will-change", "Left")]
    [InlineData("content", "\\\"BLOCK\\\"")]
    [InlineData("--own", "BLOCK")]
    [InlineData("color", "var(--Own, RED)")]
    public void WhatIsNoKeywordStaysAsItIsWritten(string property, string value)
    {
        using var page = Page();

        Assert.Equal(value.Replace("\\", ""), page.Ask($"said('{property}', \"{value}\")"));
    }

    /// <summary>So it is in all else that says what is declared.</summary>
    [Theory]
    [InlineData("s.cssText", "display: block; float: left; --own: BLOCK;")]
    [InlineData("s.cssFloat", "left")]
    [InlineData("s.removeProperty('display')", "block")]
    [InlineData("(s.cssText = 'border: 1px SOLID', s.borderTopStyle)", "solid")]
    [InlineData("rule('#e { display: BLOCK; --own: BLOCK }').cssText", "#e { display: block; --own: BLOCK; }")]
    [InlineData("rule('#e { display: BLOCK }').style.removeProperty('display')", "block")]
    [InlineData("rule('#e { float: LEFT }').style.cssFloat", "left")]
    [InlineData("rule('@page { margin: AUTO }').style.cssText", "margin: auto;")]
    [InlineData("rule('@position-try --p { width: AUTO }').style.cssText", "width: auto;")]
    public void SoItIsInWhateverSaysWhatIsDeclared(string expression, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"(s.cssText = 'display: BLOCK; float: LEFT; --own: BLOCK', {expression})"));
    }

    /// <summary>The attribute is the page's own text until a script changes the style.</summary>
    [Fact]
    public void TheAttributeIsAsThePageHasWrittenIt()
    {
        using var page = Page();

        Assert.Equal("display: BLOCK, block, display: BLOCK", page.Ask("(e.setAttribute('style', 'display: BLOCK'), [e.getAttribute('style'), s.display, e.getAttribute('style')].join(', '))"));
        Assert.Equal("display: block; float: left", page.Ask("(s.cssFloat = 'LEFT', e.getAttribute('style').replace(/;$/, ''))"));
    }

    /// <summary>
    /// To write back what a rule says is no edit, so the renderer goes on with the text of the page
    /// (<see cref="CssRuleStyleWriteThroughTests.AnInvalidOrUnchangedWriteLeavesTheSheetAsAuthored"/>).
    /// </summary>
    [Fact]
    public void ToWriteBackWhatARuleSaysIsNoEdit()
    {
        const string Sheet = "#e { display: BLOCK; animation-name: Slide; }";
        string Written(string script) => PageProbe.StyleTextOf(
            PageProbe.Render([$"var style = document.getElementById('sheet').sheet.cssRules[0].style; {script}"],
                $"<!DOCTYPE html><html><head><style id=\"sheet\">{Sheet}</style></head><body><p id=\"e\">x</p></body></html>", "https://example.test/"), "sheet");

        Assert.Equal(Sheet, Written("style.display = style.display; style.setProperty('display', 'Block'); style.cssText = style.cssText;"));
        Assert.NotEqual(Sheet, Written("style.display = 'FLEX';"));
        // A name is another one in another case.
        Assert.NotEqual(Sheet, Written("style.animationName = 'slide';"));
    }
}
