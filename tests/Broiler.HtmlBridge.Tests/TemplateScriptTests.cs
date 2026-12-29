using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A script in a <c>&lt;template&gt;</c> of the page runs when a script inserts it into the document, or a copy of it, and not
/// before (HTML §4.12.3).
/// </summary>
/// <remarks>
/// It ran with the scripts of the page, and in no copy. The scan for the scripts of a page leaves the templates out since
/// Broiler.Dom.Html 0.1.0-preview.21. What is expected here was measured in Chromium.
/// </remarks>
public class TemplateScriptTests
{
    private const string PageUrl = "https://example.test/";

    // Notes that it ran, and by which element.
    private const string Script = "<script id=\"s\">ran.push(document.currentScript.id);</script>";

    /// <summary>Loads a page with <paramref name="body"/>, runs <paramref name="act"/> in it, and answers what has run in which order.</summary>
    private static string Run(string body, string act, string head = "")
    {
        var page =
            $"<!DOCTYPE html><html><head>{head}<script nonce=\"x\">var ran = [];</script></head>" +
            $"<body><div id=\"out\"></div>{body}</body></html>";
        var scripts = ScriptExtractionService.ExtractAll(page, PageUrl).Scripts;
        return PageProbe.OutOf(PageProbe.Render(
            [.. scripts, $"var t = document.getElementById('t'); {act}", PageProbe.Probe("ran.join(' ')")], page, PageUrl));
    }

    [Theory]
    [InlineData(";", "")]
    [InlineData("document.body.append(t.content.cloneNode(true));", "s")]
    [InlineData("document.body.append(t.content.cloneNode(true)); document.body.append(t.content.cloneNode(true));", "s s")]
    [InlineData("document.body.append(document.importNode(t.content, true));", "s")]
    [InlineData("document.body.append(t.content);", "s")]
    [InlineData("document.body.append(t.content.firstChild);", "s")]
    [InlineData("document.body.append(t.content.cloneNode(true).cloneNode(true));", "s")]
    [InlineData("document.body.append(t.cloneNode(true).content.cloneNode(true));", "s")]
    public void AScriptInATemplateRunsWhenItIsInserted(string act, string expected) =>
        Assert.Equal(expected, Run($"<template id=\"t\">{Script}<p>x</p></template>", act));

    [Theory]
    [InlineData("document.body.append(t.content.firstChild.content.cloneNode(true));")]
    [InlineData("document.body.append(t.content.cloneNode(true).firstChild.content.cloneNode(true));")]
    public void SoDoesOneInATemplateInATemplate(string act) =>
        Assert.Equal("s", Run($"<template id=\"t\"><template>{Script}</template></template>", act));

    /// <summary>Each runs once. The copy of a script that has run does not run either.</summary>
    [Fact]
    public void AScriptThatHasRunDoesNotRunAgain() =>
        Assert.Equal("s then", Run($"<template id=\"t\">{Script}</template>",
            "var copy = t.content.cloneNode(true).firstChild; document.body.append(copy); ran.push('then');" +
            "document.body.append(copy.cloneNode(true)); copy.remove(); document.body.append(copy);"));

    /// <summary>
    /// A script finds what is before it in the template, and has run when the insertion returns. In a browser it finds what is
    /// behind it as well, but here the children of a fragment go in one after the other, with any script.
    /// </summary>
    [Fact]
    public void AScriptFindsWhatIsBeforeIt() =>
        Assert.Equal("2 after", Run(
            "<template id=\"t\"><p>x</p><p>y</p><script>ran.push(document.querySelectorAll('p').length);</script></template>",
            "document.body.append(t.content.cloneNode(true)); ran.push('after');"));

    /// <summary>The rule is that of every script that has not started, so a copy of one that a script has made runs too.</summary>
    [Theory]
    [InlineData("document.body.append(made.cloneNode(true));", "made")]
    [InlineData("document.body.append(made); document.body.append(made.cloneNode(true));", "made")]
    [InlineData("var u = document.createElement('template'); u.content.append(made); document.body.append(u.content.cloneNode(true));", "made")]
    public void ACopyOfAScriptThatAScriptHasMadeRuns(string act, string expected) =>
        Assert.Equal(expected, Run("", $"var made = document.createElement('script'); made.textContent = \"ran.push('made');\"; {act}"));

    /// <summary>A script never runs that is set as markup, in a template either, nor does a copy of one of the page or data.</summary>
    [Theory]
    [InlineData("<template id=\"t\"></template>", "t.innerHTML = SCRIPT; document.body.append(t.content.cloneNode(true));", "")]
    [InlineData("", "var d = document.createElement('div'); d.innerHTML = '<template>' + SCRIPT + '</template>'; document.body.append(d.firstChild.content.cloneNode(true));", "")]
    [InlineData("<template id=\"t\"><script type=\"text/plain\">ran.push('data');</script></template>", "document.body.append(t.content.cloneNode(true));", "")]
    [InlineData(Script, "document.body.append(document.getElementById('s').cloneNode(true));", "s")]
    public void WhatNeverRunsDoesNotRunInACopy(string body, string act, string expected) =>
        Assert.Equal(expected, Run(body, act.Replace("SCRIPT", $"'{Script.Replace("/", "\\/", StringComparison.Ordinal)}'", StringComparison.Ordinal)));

    /// <summary>The policy of the page holds for it as for every other.</summary>
    [Fact]
    public void AScriptThatThePolicyForbidsDoesNotRun() =>
        Assert.Equal("", Run($"<template id=\"t\">{Script}</template>", "document.body.append(t.content.cloneNode(true));",
            CspFixture.Meta("script-src 'nonce-x'")));
}
