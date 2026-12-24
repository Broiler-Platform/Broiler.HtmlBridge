namespace Broiler.HtmlBridge.Tests;

/// <summary>What <c>element.style</c> says is what is declared, whoever has declared it, and how.</summary>
/// <remarks>
/// <para>
/// <b>It said what was assigned to it last.</b> That was kept on the object next to the declarations, and was read first. So after
/// <c>style.color = 'red'</c> it went on to say "red" when something else had changed the style. And what a script had set
/// stayed in effect when the <c>style</c> attribute was removed.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages.
/// </para>
/// </remarks>
public class InlineStyleAnswerTests
{
    private const string Script =
        "var e = $('e'), s = e.style;" +
        "function all() { return [].map.call(arguments, function (v) { return typeof v === 'string' ? '\"' + v + '\"' : String(v); }).join(', '); }" +
        "function coloured() { return getComputedStyle(e).color !== getComputedStyle(document.body).color; }" +
        "function namesOf(value) { var found = []; for (var k in s) if (s[k] === value) found.push(k); return found.join(); }";

    private static ComponentPage Page() => new("<div id=\"box\"><p id=\"e\">x</p></div>", script: Script);

    /// <summary>Whatever changes the style, it says so.</summary>
    [Theory]
    [InlineData("s.setProperty('color', 'blue')", "\"blue\"")]
    [InlineData("s.cssText = 'color: blue'", "\"blue\"")]
    [InlineData("e.style = 'color: blue'", "\"blue\"")]
    [InlineData("e.setAttribute('style', 'color: blue')", "\"blue\"")]
    [InlineData("e.attributes.style.value = 'color: blue'", "\"blue\"")]
    [InlineData("s['color'] = 'blue'", "\"blue\"")]
    [InlineData("s.removeProperty('color')", "\"\"")]
    [InlineData("s.setProperty('color', '')", "\"\"")]
    [InlineData("s.cssText = ''", "\"\"")]
    [InlineData("e.setAttribute('style', '')", "\"\"")]
    public void ItSaysWhatHasChanged(string change, string expected)
    {
        using var page = Page();

        Assert.Equal($"{expected}, {expected}", page.Ask($"(s.color = 'red', {change}, all(s.color, s.getPropertyValue('color')))"));
    }

    /// <summary>Both names of a property are one.</summary>
    [Fact]
    public void BothNamesAreOneProperty()
    {
        using var page = Page();

        Assert.Equal("\"blue\", \"blue\"", page.Ask("(s.backgroundColor = 'red', s['background-color'] = 'blue', all(s.backgroundColor, s['background-color']))"));
        Assert.Equal("\"red\", \"red\"", page.Ask("(s.backgroundColor = 'red', all(s.backgroundColor, s['background-color']))"));
        Assert.Equal("\"left\", \"left\"", page.Ask("(s.float = 'left', all(s.float, s.cssFloat))"));
    }

    /// <summary>With the attribute goes what a script has set, however it is taken away.</summary>
    [Theory]
    [InlineData("e.removeAttribute('style')")]
    [InlineData("e.removeAttributeNode(e.getAttributeNode('style'))")]
    [InlineData("e.attributes.removeNamedItem('style')")]
    [InlineData("e.toggleAttribute('style')")]
    [InlineData("e.toggleAttribute('style', false)")]
    public void ItGoesWithTheAttribute(string remove)
    {
        using var page = Page();

        Assert.Equal("true, \"red\"", page.Ask("(s.color = 'red', all(coloured(), s.color))"));
        Assert.Equal("false, \"\", 0", page.Ask($"({remove}, all(coloured(), s.color, s.length))"));
        // And does not come back with the next one.
        Assert.Equal("false, \"\", 1", page.Ask("(s.width = '5px', all(coloured(), s.color, s.length))"));
    }

    /// <summary>It answers with a text, also for a number.</summary>
    [Fact]
    public void ItAnswersWithAText()
    {
        using var page = Page();

        Assert.Equal("\"5\", \"0.5\"", page.Ask("(s.zIndex = 5, s.opacity = 0.5, all(s.zIndex, s.opacity))"));
        Assert.Equal("\"6\", \"61\"", page.Ask("(s.zIndex++, all(s.zIndex, s.zIndex + 1))"));
        Assert.Equal("\"red\"", page.Ask("(s.color = { toString: function () { return 'red'; } }, all(s.color))"));
    }

    /// <summary>A priority is no part of a value.</summary>
    [Fact]
    public void APriorityIsNoPartOfAValue()
    {
        using var page = Page();

        Assert.Equal("\"right\", \"right\", \"important\"", page.Ask("(s.setProperty('float', 'right', 'important'), all(s.cssFloat, s.float, s.getPropertyPriority('float')))"));
        Assert.Equal("\"left\", \"\"", page.Ask("(s.cssFloat = 'left', all(s.cssFloat, s.getPropertyPriority('float')))"));
    }

    /// <summary>What can be no value changes nothing. A custom property takes it as a word.</summary>
    [Theory]
    [InlineData("undefined")]
    [InlineData("NaN")]
    [InlineData("true")]
    [InlineData("false")]
    public void WhatIsNoValueChangesNothing(string value)
    {
        using var page = Page();

        Assert.Equal("\"red\"", page.Ask($"(s.color = 'red', s.color = {value}, all(s.color))"));
        Assert.Equal("\"red\"", page.Ask($"(s.setProperty('color', {value}), all(s.color))"));
        Assert.Equal("\"left\"", page.Ask($"(s.cssFloat = 'left', s.cssFloat = {value}, all(s.cssFloat))"));
        Assert.Equal($"\"{value}\"", page.Ask($"(s.setProperty('--x', {value}), all(s.getPropertyValue('--x')))"));
        Assert.Equal("\"\", false", page.Ask($"(s.color = '', s.color = {value}, all(s.color, coloured()))"));
    }

    /// <summary>What is no property is the page's own, and stays what it is.</summary>
    [Fact]
    public void WhatIsNoPropertyIsThePagesOwn()
    {
        using var page = Page();

        Assert.Equal("5, true, null", page.Ask("(s.fooBar = 5, s.barFoo = s, s.fooBaz = null, all(s.fooBar, s.barFoo === s, s.fooBaz))"));
        Assert.Equal("6", page.Ask("(s.fooBar++, all(s.fooBar))"));
    }

    /// <summary>A loop finds what is declared, by a script or in the markup.</summary>
    [Theory]
    [InlineData("s.backgroundColor = 'red'")]
    [InlineData("s.setProperty('background-color', 'red')")]
    [InlineData("e.setAttribute('style', 'background-color: red')")]
    public void ALoopFindsWhatIsDeclared(string declare)
    {
        using var page = Page();

        Assert.Equal("\"backgroundColor\", true", page.Ask($"({declare}, all(namesOf('red'), Object.keys(s).indexOf('backgroundColor') >= 0))"));
        Assert.Equal("\"\"", page.Ask("(s.backgroundColor = '', all(namesOf('red')))"));
    }
}
