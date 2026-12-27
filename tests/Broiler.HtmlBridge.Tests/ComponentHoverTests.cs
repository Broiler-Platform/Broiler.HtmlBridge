using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The pointer moving in and out of components: which boundaries it crosses, who hears of it, what matches
/// <c>:hover</c> and <c>:active</c>, and when the page has to be drawn again for that.
/// </summary>
/// <remarks>
/// <b>It never came into one.</b> What it was over was the host, so no menu in a component opened under the
/// pointer, and none of its buttons looked hovered or pressed.
/// </remarks>
public class ComponentHoverTests
{
    private const string Moves = "mouseover mouseout mouseenter mouseleave";

    /// <summary>
    /// Into a component the pointer enters the host and then what it goes through in there, and it leaves in reverse. The
    /// page is told of the host. A move between two parts is not heard outside, as is one between two parts of a page.
    /// </summary>
    [Fact]
    public void ThePointerGoesIntoAComponent()
    {
        using var page = new ComponentPage(
            $"<p id=\"o\">x</p><x-c id=\"h\">{Tree("<div id=\"d\"><b id=\"a\">x</b><b id=\"b\">x</b></div>")}</x-c>",
            "o 0,100,50,50 h 0,0,300,50 d 0,0,200,50 a 0,0,50,50 b 60,0,50,50",
            $"listen('{Moves}', 'o a b d h'); listen('mouseover mouseout mousemove', 'document');");

        page.Move(10, 110).Notes();
        Assert.Equal(
            "mouseout o:o<h, mouseout document:o<h, mouseleave o:o<h, " +
            "mouseover a:a<o, mouseover d:a<o, mouseover h:h<o, mouseover document:h<o, mouseenter h:h<o, mouseenter d:d<o, mouseenter a:a<o, mousemove document:h",
            page.Move(10, 10).Notes());
        Assert.Equal("mouseout a:a<b, mouseout d:a<b, mouseleave a:a<b, mouseover b:b<a, mouseover d:b<a, mouseenter b:b<a, mousemove document:h", page.Move(70, 10).Notes());
        Assert.Equal(
            "mouseout b:b<o, mouseout d:b<o, mouseout h:h<o, mouseout document:h<o, mouseleave b:b<o, mouseleave d:d<o, mouseleave h:h<o, " +
            "mouseover o:o<h, mouseover document:o<h, mouseenter o:o<h, mousemove document:o",
            page.Move(10, 110).Notes());
    }

    /// <summary>When what is hovered in a component goes, what it was in still is, and is left when the pointer leaves.</summary>
    [Fact]
    public void WhatIsHoveredCanGo()
    {
        using var page = new ComponentPage("<p id=\"o\">x</p><div id=\"w\"><x-c id=\"h\"></x-c></div>", "o 0,100,50,50 h 0,0,300,50 d 0,0,200,50 a 0,0,50,50",
            "$('h').attachShadow({ mode: 'open' }).innerHTML = '<div id=\"d\"><b id=\"a\">x</b></div>'; listen('mouseleave', 'a d h w'); listen('mouseover', 'o');" +
            "function hovered() { return ['w', 'h', 'd', 'a'].filter(function (id) { return $(id) && $(id).matches(':hover'); }).join(' '); }");

        Assert.Equal("w h d a", page.Move(10, 10).Ask("hovered()"));
        Assert.Equal("w h", page.Do("$('d').remove()").Ask("hovered()"));
        Assert.Equal("mouseleave h:h<o, mouseleave w:w<o, mouseover o:o<h", page.Move(10, 110).Notes());
    }

    /// <summary>Hover and a press are what is under the pointer and all it is in as it is drawn: a slot, what is around that, and the host.</summary>
    [Fact]
    public void HoverFollowsThePageAsItIsDrawn()
    {
        const string states =
            "function states(state) { return ['h', 'd', 's', 'i', 'b', 'o'].filter(function (id) { return $(id) && $(id).matches(state); }).join(' '); }";

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree("<div id=\"d\"><slot id=\"s\"></slot></div><slot id=\"o\" name=\"other\"></slot>")}<i id=\"i\">x</i></x-c>",
            "h 0,0,300,50 i 0,0,50,50", states))
        {
            Assert.Equal("h d s i", page.Move(10, 10).Ask("states(':hover')"));
            Assert.Equal("h", page.Move(200, 10).Ask("states(':hover')"));
            Assert.Equal("h d s i", page.Press(10, 10).Ask("states(':active')"));
            Assert.Equal(string.Empty, page.Release(10, 10).Ask("states(':active')"));
        }

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree("<div id=\"d\"><b id=\"b\">x</b></div>")}</x-c>", "h 0,0,300,50 d 0,0,100,50 b 0,0,50,50", states))
        {
            Assert.Equal("h d b", page.Move(10, 10).Ask("states(':hover')"));
            Assert.Equal("h d", page.Move(70, 10).Ask("states(':hover')"));
            Assert.Equal("h d b", page.Press(10, 10).Ask("states(':active')"));
        }
    }

    /// <summary>
    /// A rule in a component's own sheet that mentions <c>:hover</c> or <c>:active</c> has the page drawn again as the pointer
    /// comes and goes, and the renderer is told what it is over. Without one, nothing is drawn again for a move.
    /// </summary>
    /// <remarks>
    /// Only the page's own sheets were asked. Once something in a component could be hovered, a button in one would have
    /// kept the look it had when the page was last drawn.
    /// </remarks>
    [Theory]
    [InlineData("#b:hover { color: red }", true)]
    [InlineData(":host(:hover) { color: red }", true)]
    [InlineData("#b { color: red }", false)]
    public void AComponentsHoverRulesDrawThePageAgain(string css, bool changes)
    {
        using var page = new ComponentPage($"<p id=\"o\">x</p><x-c id=\"h\">{Tree($"<style>{css}</style><button id=\"b\">x</button>")}</x-c>", "o 0,100,50,50 h 0,0,300,50 b 0,0,50,50");

        page.Move(10, 110);
        var outside = page.RenderVersion;
        page.Move(10, 10);
        var inside = page.RenderVersion;
        Assert.Equal(changes, inside != outside);
        Assert.Matches("<button id=\"b\"[^>]* data-broiler-user-action=\"hover\"", page.Rendered);

        inside = page.RenderVersion;
        page.Move(10, 110);
        Assert.Equal(changes, page.RenderVersion != inside);
        Assert.DoesNotMatch("<button id=\"b\"[^>]* data-broiler-user-action", page.Rendered);
    }
}
