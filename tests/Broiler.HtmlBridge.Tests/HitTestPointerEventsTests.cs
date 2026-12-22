using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>What is in an element with <c>pointer-events: none</c> lets the pointer through as well, unless it says otherwise.</summary>
/// <remarks>
/// <b>Only the element's own value counted.</b> An overlay with <c>pointer-events: none</c> let the pointer through where
/// it was empty, and what was in it took the press.
/// </remarks>
public class HitTestPointerEventsTests
{
    private const string Script =
        "function at(x, y) { return document.elementsFromPoint(x, y).map(nameOf).join('<'); }" +
        "document.addEventListener('click', function (e) { note('click ' + nameOf(e.target)); });";

    /// <summary>The nearest value around an element is its own, when it has none or inherits it.</summary>
    [Theory]
    [InlineData("", "", "e<o<p<html")]
    [InlineData("pointer-events: none", "", "p<html")]
    [InlineData("pointer-events: none", "pointer-events: inherit", "p<html")]
    [InlineData("pointer-events: none", "pointer-events: unset", "p<html")]
    [InlineData("pointer-events: none", "pointer-events: auto", "e<p<html")]
    [InlineData("pointer-events: none", "pointer-events: initial", "e<p<html")]
    [InlineData("pointer-events: auto", "pointer-events: none", "o<p<html")]
    public void WhatIsInAnOverlayIsAsTheOverlay(string overlay, string element, string hit)
    {
        using var page = new ComponentPage(
            $"<p id=\"p\">x</p><div id=\"o\" style=\"{overlay}\"><b><i id=\"e\" style=\"{element}\">x</i></b></div>",
            "p 0,0,100,100 o 0,0,100,100 e 0,0,50,50", Script);

        Assert.Equal(hit, page.Ask("at(10, 10)"));
        Assert.Equal("click " + hit.Split('<')[0], page.Click(10, 10).Notes());
    }

    /// <summary>The values of a sheet's rules count as those of a <c>style</c> attribute do.</summary>
    [Fact]
    public void ARuleSaysSoToo()
    {
        using var page = new ComponentPage(
            "<p id=\"p\">x</p><div id=\"o\"><i id=\"e\">x</i><i id=\"f\">x</i><i id=\"g\">x</i></div>",
            "p 0,0,200,50 o 0,0,200,50 e 0,0,50,50 f 50,0,50,50 g 100,0,50,50", Script,
            "<style>#o { pointer-events: none } #f { pointer-events: auto } #g { pointer-events: initial }</style>");

        Assert.Equal("p<html, f<p<html, g<p<html", page.Ask("[10, 60, 110].map(function (x) { return at(x, 10); }).join(', ')"));
    }

    /// <summary>The value comes down into a component and to what is in its slots, from what is around them where they are drawn.</summary>
    [Fact]
    public void AComponentIsAsWhatItIsIn()
    {
        using (var page = new ComponentPage(
            $"<p id=\"p\">x</p><div style=\"pointer-events: none\"><x-c id=\"h\">{Tree("<i id=\"e\">x</i><i id=\"f\" style=\"pointer-events: auto\">x</i>")}</x-c></div>",
            "p 0,0,200,50 h 0,0,200,50 e 0,0,50,50 f 50,0,50,50", Script))
        {
            Assert.Equal("p<html, h<p<html", page.Ask("at(10, 10) + ', ' + at(60, 10)"));
        }

        using (var page = new ComponentPage(
            $"<p id=\"p\">x</p><x-c id=\"h\">{Tree("<div style=\"pointer-events: none\"><slot></slot></div>")}<i id=\"e\">x</i></x-c>",
            "p 0,0,200,50 h 0,0,100,50 e 0,0,50,50", Script))
        {
            Assert.Equal("h<p<html", page.Ask("at(10, 10)"));
        }
    }
}
