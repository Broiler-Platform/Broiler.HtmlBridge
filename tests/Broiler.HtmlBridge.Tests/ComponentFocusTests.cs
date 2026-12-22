using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The focus in a component: a press and a key take it there, the component hands it on when it says so, and the
/// page sees it at the component.
/// </summary>
/// <remarks>
/// <b>Nothing in a component could be reached.</b> A press hit the host, which rarely takes the focus, and Tab
/// went by. When a script did focus a field in one, <c>document.activeElement</c> told the page of the field.
/// </remarks>
public class ComponentFocusTests
{
    private const string Delegates = "shadowrootdelegatesfocus";

    /// <summary>
    /// A press on a field in a component focuses it. The page sees the host as the active element, and both match
    /// <c>:focus</c>; the ring is at the field alone. Focus moving from one part to another is not heard outside.
    /// </summary>
    [Fact]
    public void APressFocusesWhatIsInTheComponent()
    {
        using var page = new ComponentPage(
            $"<x-c id=\"h\">{Tree("<input id=\"a\"><button id=\"b\">x</button>")}</x-c><input id=\"o\">",
            "h 0,0,300,50 a 0,0,50,50 b 60,0,50,50 o 0,100,50,50",
            "listen('focus blur', 'a b h o'); listen('focusin focusout', 'document');" +
            "function states() { return ['h', 'a', 'b', 'o'].map(function (id) { var e = $(id); return id + ':' + ['focus', 'focus-visible', 'focus-within'].filter(function (s) { return e.matches(':' + s); }).join('+'); }).join(' '); }");

        Assert.Equal("focus a:a, focus h:h, focusin document:h, h>a", page.Click(10, 10).Ask("focused()"));
        Assert.Equal("h:focus+focus-within a:focus+focus-visible+focus-within b: o:", page.Ask("states()"));

        Assert.Equal("blur a:a<b, focus b:b<a, h>b", page.Click(70, 10).Ask("focused()"));
        Assert.Equal("h:focus+focus-within a: b:focus+focus-within o:", page.Ask("states()"));

        Assert.Equal("blur b:b<o, blur h:h<o, focusout document:h<o, focus o:o<h, focusin document:o<h, o", page.Click(10, 110).Ask("focused()"));
        Assert.Equal("nothing", page.Ask("nameOf($('h').shadowRoot.activeElement)"));
    }

    /// <summary>
    /// What is typed goes to the field, and the page hears of the keys at the component. Enter and the space bar
    /// click a button in one.
    /// </summary>
    [Fact]
    public void KeysGoToWhatIsInTheComponent()
    {
        using var page = new ComponentPage(
            $"<x-c id=\"h\">{Tree("<input id=\"a\"><button id=\"b\">x</button>")}</x-c>", "h 0,0,300,50 a 0,0,50,50 b 60,0,50,50",
            "listen('keydown input', 'a document'); listen('click', 'document');");

        Assert.Equal(
            "click document:h, keydown a:a, keydown document:h, input a:a, input document:h, keydown a:a, keydown document:h, input a:a, input document:h, hi",
            page.Click(10, 10).Key("h").Key("i").Ask("$('a').value"));
        Assert.Equal("click document:h, keydown document:h, click document:h, keydown document:h, click document:h", page.Click(70, 10).Key("Enter").Key(" ").Notes());
    }

    /// <summary>
    /// A component that delegates its focus gives it to its <c>autofocus</c> element, or its first one that can have it, whether a
    /// script focuses the host or a user presses something in it that takes no focus itself. What has it already keeps it.
    /// </summary>
    [Theory]
    [InlineData("<i id=\"i\">x</i><button id=\"x\" disabled>x</button><input id=\"a\"><input id=\"b\">", "h>a")]
    [InlineData("<i id=\"i\">x</i><input id=\"a\"><input id=\"b\" autofocus>", "h>b")]
    [InlineData("<i id=\"i\">x</i><x-d id=\"g\"><template shadowrootmode=\"open\"><input id=\"a\"></template></x-d><input id=\"b\">", "h>b")]
    [InlineData("<i id=\"i\">x</i><x-d id=\"g\"><template shadowrootmode=\"open\" shadowrootdelegatesfocus><input id=\"a\"></template></x-d><input id=\"b\">", "h>g>a")]
    [InlineData("<i id=\"i\">x</i><slot></slot><input id=\"b\">", "h>b")]
    public void ADelegatedFocusGoesToAPartOfTheComponent(string inner, string focused)
    {
        const string boxes = "h 0,0,300,50 i 0,0,50,50 o 0,100,50,50";
        using var page = new ComponentPage($"<x-c id=\"h\">{Tree(inner, Delegates)}<input id=\"light\"></x-c><input id=\"o\">", boxes);

        Assert.Equal(focused, page.Do("$('h').focus()").Ask("focused()"));
        Assert.Equal(focused, page.Click(10, 110).Click(10, 10).Ask("focused()"));

        // The last field in it, focused by a script, keeps the focus.
        page.Do("$('b') && $('b').focus()");
        Assert.Equal(page.Ask("focused()"), page.Click(10, 10).Ask("focused()"));
        Assert.Equal("body", page.Do("$('h').blur()").Ask("focused()"));
    }

    /// <summary>
    /// With nothing in it that can take the focus nothing gets it: not the component, with a <c>tabindex</c> or without one, and on a
    /// press not what it is in either. One that does not delegate takes the focus itself.
    /// </summary>
    [Fact]
    public void ADelegatedFocusCanGoNowhere()
    {
        const string boxes = "w 0,0,300,80 h 0,0,300,50 i 0,0,50,50 o 0,100,50,50";
        using (var page = new ComponentPage($"<div id=\"w\" tabindex=\"0\"><x-c id=\"h\" tabindex=\"0\">{Tree("<i id=\"i\">x</i>", Delegates)}</x-c></div><input id=\"o\">", boxes))
        {
            Assert.Equal("o", page.Click(10, 110).Do("$('h').focus()").Ask("focused()"));
            Assert.Equal("body", page.Click(10, 10).Ask("focused()"));
        }

        using (var page = new ComponentPage($"<div id=\"w\" tabindex=\"0\"><x-c id=\"h\" tabindex=\"0\">{Tree("<i id=\"i\">x</i>")}</x-c></div><input id=\"o\">", boxes))
        {
            Assert.Equal("h", page.Click(10, 10).Ask("focused()"));
            Assert.Equal("w", page.Click(10, 60).Ask("focused()"));
        }
    }

    /// <summary>
    /// Tab goes into a component where it is on the page and through it in its own order, positive
    /// <c>tabindex</c> values first, and Shift and Tab back the same way. A host is a stop when it has a
    /// <c>tabindex</c> and does not delegate its focus. One with a negative value is passed with all that is in it.
    /// </summary>
    [Fact]
    public void TabGoesThroughComponents()
    {
        const string script = "function walk(e) { note(focused()); }";
        using (var page = new ComponentPage(
            $"<input id=\"o\"><x-c id=\"h\">{Tree("<input id=\"a\" tabindex=\"2\"><button id=\"b\" tabindex=\"1\">x</button><input id=\"c\">")}</x-c>" +
            $"<x-c id=\"n\" tabindex=\"-1\">{Tree("<input id=\"d\">")}</x-c><x-c id=\"g\" tabindex=\"0\">{Tree("<input id=\"e\">")}</x-c>" +
            $"<x-c id=\"k\" tabindex=\"0\">{Tree("<input id=\"f\">", Delegates)}</x-c><input id=\"p\">", script: script))
        {
            page.Do("$('o').focus()");
            foreach (var stop in new[] { "h>b", "h>a", "h>c", "g", "g>e", "k>f", "p" })
                Assert.Equal(stop, page.Key("Tab").Ask("focused()"));
            foreach (var stop in new[] { "k>f", "g>e", "g", "h>c", "h>a", "h>b", "o" })
                Assert.Equal(stop, page.Key("Tab", shift: true).Ask("focused()"));
        }

        // What is in slots comes in the order of the slots, and not as it is written.
        using (var page = new ComponentPage(
            $"<input id=\"o\"><x-c id=\"h\">{Tree("<slot name=\"b\"></slot><button id=\"m\">x</button><slot></slot>")}<input id=\"a\"><input id=\"b\" slot=\"b\"></x-c><input id=\"p\">", script: script))
        {
            page.Do("$('o').focus()");
            foreach (var stop in new[] { "b", "h>m", "a", "p" })
                Assert.Equal(stop, page.Key("Tab").Ask("focused()"));
        }
    }

    /// <summary>What a component without a slot does not show cannot be focused, by a script or a key.</summary>
    [Fact]
    public void WhatAComponentDoesNotShowTakesNoFocus()
    {
        using var page = new ComponentPage($"<input id=\"o\"><x-c id=\"h\">{Tree("<input id=\"a\">")}<input id=\"light\"></x-c><input id=\"p\">");

        Assert.Equal("o", page.Do("$('o').focus(); $('light').focus()").Ask("focused()"));
        Assert.Equal("h>a", page.Key("Tab").Ask("focused()"));
        Assert.Equal("p", page.Key("Tab").Ask("focused()"));
    }

    /// <summary>
    /// What has the focus in a component loses it when it goes, or the component does, and when the component is
    /// hidden or made inert. It is told so, and so is who listens at the component, which is still there then.
    /// </summary>
    [Theory]
    [InlineData("$('a').remove()")]
    [InlineData("$('d').remove()")]
    [InlineData("$('h').shadowRoot.innerHTML = ''")]
    [InlineData("$('h').remove()")]
    [InlineData("$('w').innerHTML = ''")]
    [InlineData("document.body.append($('h'))")]
    [InlineData("$('h').style.display = 'none'")]
    [InlineData("$('h').inert = true")]
    public void AComponentThatGoesTakesTheFocusWithIt(string goes)
    {
        using var page = new ComponentPage("<div id=\"w\"><x-c id=\"h\"></x-c></div>", script:
            "$('h').attachShadow({ mode: 'open' }).innerHTML = '<div id=\"d\"><input id=\"a\"></div>';" +
            "$('a').focus(); listen('blur', 'a h'); listen('focusout', 'document');");

        Assert.Equal("h>a", page.Ask("focused()"));
        Assert.Equal("blur a:a, blur h:h, focusout document:h, body", page.Do(goes).Ask("focused()"));
    }

    /// <summary>
    /// A dialog that opens focuses the first thing in it that can be, in the order things are shown, in a component or
    /// in a slot: its <c>autofocus</c> one before the others. Its end gives the focus back.
    /// </summary>
    [Theory]
    [InlineData("<dialog id=\"d\"><x-c id=\"h\"><template shadowrootmode=\"open\"><input id=\"a\"></template></x-c><input id=\"b\"></dialog>", "h>a")]
    [InlineData("<dialog id=\"d\"><input id=\"b\"><x-c id=\"h\"><template shadowrootmode=\"open\"><input id=\"a\" autofocus></template></x-c></dialog>", "h>a")]
    [InlineData("<x-c id=\"h\"><template shadowrootmode=\"open\"><dialog id=\"d\"><slot name=\"b\"></slot><slot></slot></dialog></template><input id=\"a\"><input id=\"b\" slot=\"b\"></x-c>", "b")]
    [InlineData("<x-c id=\"h\"><template shadowrootmode=\"open\"><dialog id=\"d\"><button id=\"a\">x</button></dialog></template></x-c>", "h>a")]
    public void ADialogFocusesWhatIsShownInIt(string dialog, string focused)
    {
        using var page = new ComponentPage($"<button id=\"o\">x</button>{dialog}");

        Assert.Equal(focused, page.Do("$('o').focus(); $('d').showModal()").Ask("focused()"));
        Assert.Equal("o", page.Key("Escape").Ask("focused()"));
    }
}
