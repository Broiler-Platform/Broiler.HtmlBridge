using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A click on a control in a link: one that does something for it keeps it, and from any other the link is followed.
/// </summary>
/// <remarks>
/// <b>It was neither.</b> The page did not tell its host that a label or a summary in the link had the click, so that the
/// host followed the link as well. And a click ended at a control that does nothing for it: Enter at the button in
/// <c>&lt;a href&gt;&lt;button&gt;</c> did nothing, and a script's <c>click()</c> of it neither.
/// </remarks>
public class ControlInLinkTests
{
    private const string Boxes = "a 0,0,300,100 b 0,0,100,50 h 0,0,100,50 x 10,10,20,20 c 0,200,20,20 d 30,200,20,20 k 60,200,20,20 y 90,200,20,20";

    // What the controls can be for.
    private const string Others =
        "<input type=\"checkbox\" id=\"c\"><input type=\"checkbox\" id=\"d\" disabled><form id=\"f\"><button id=\"k\">x</button></form><div popover id=\"p\">x</div>";

    // What a click did, and where it went.
    private const string Acts =
        "['submit', 'reset', 'toggle', 'change'].forEach(function (type) { document.addEventListener(type, function (e) { if (type === 'submit') e.preventDefault(); note(type); }, true); });" +
        "function went() { var hash = location.hash; history.replaceState(null, '', location.pathname); return hash || 'stays'; }";

    private static ComponentPage Page(string inLink, string script = "") =>
        new($"<a id=\"a\" href=\"#there\">{inLink}</a>{Others}", Boxes, Acts + script);

    /// <summary>
    /// What does something for the click keeps it, also when that comes to nothing: a radio button that is set already, or a
    /// label for a box that is disabled. The host is told, as it would follow the link.
    /// </summary>
    [Theory]
    [InlineData("<input type=\"checkbox\" id=\"x\">", "change, stays")]
    [InlineData("<input type=\"radio\" id=\"x\" checked>", "stays")]
    [InlineData("<input type=\"color\" id=\"x\">", "stays")]
    [InlineData("<input type=\"file\" id=\"x\">", "stays")]
    [InlineData("<details><summary id=\"x\">x</summary></details>", "toggle, stays")]
    [InlineData("<label id=\"x\" for=\"c\">x</label>", "change, stays")]
    [InlineData("<label id=\"x\" for=\"d\">x</label>", "stays")]
    [InlineData("<label id=\"x\" for=\"k\">x</label>", "submit, stays")]
    [InlineData("<button id=\"x\" form=\"f\">x</button>", "submit, stays")]
    [InlineData("<button id=\"x\" form=\"f\" type=\"reset\">x</button>", "reset, stays")]
    public void WhatDoesSomethingForAClickKeepsItFromTheLink(string control, string done)
    {
        using var page = Page(control);

        Assert.Equal(done, page.Click(20, 20).Ask("went()"));
        Assert.Equal(new PointerInputResult(true, false) { Handled = true }, page.Result);

        // So it is when a script clicks it. A radio button and a color stay as they are.
        Assert.Equal(done, page.Do("$('x').click()").Ask("went()"));
    }

    /// <summary>
    /// From any other control the click goes on to the link, and from a button that shows a popover too. The page follows the link
    /// itself: the host can have a control of its own there, and would find no link.
    /// </summary>
    [Theory]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "#there")]
    [InlineData("<button id=\"x\">x</button>", "#there")]
    [InlineData("<button type=\"button\" id=\"b\"><label id=\"x\">x</label></button>", "#there")]
    [InlineData("<button type=\"button\" id=\"x\" popovertarget=\"p\">x</button>", "toggle, #there")]
    [InlineData("<input type=\"submit\" id=\"x\">", "#there")]
    [InlineData("<input id=\"x\">", "#there")]
    [InlineData("<input type=\"range\" id=\"x\">", "#there")]
    [InlineData("<textarea id=\"x\"></textarea>", "#there")]
    [InlineData("<select id=\"x\"><option>x</select>", "#there")]
    public void WhatDoesNothingForAClickPassesItToTheLink(string control, string done)
    {
        using var page = Page(control);

        Assert.Equal(done, page.Click(20, 20).Ask("went()"));
        Assert.Equal(new PointerInputResult(true, false) { Handled = true }, page.Result);
        Assert.Equal(done, page.Do("$('x').click()").Ask("went()"));
    }

    /// <summary>
    /// From its text a link is the host's to follow when the user clicks, as it finds that. So it is with what is no control, and
    /// with a second summary, which opens nothing. For a script the page follows it.
    /// </summary>
    [Theory]
    [InlineData("<b id=\"x\">x</b>")]
    [InlineData("<b id=\"x\" tabindex=\"0\">x</b>")]
    [InlineData("<output id=\"x\">x</output>")]
    [InlineData("<details open><summary></summary><summary id=\"x\">x</summary></details>")]
    public void TheHostFollowsALinkFromItsText(string text)
    {
        using var page = Page(text);

        Assert.Equal(new PointerInputResult(true, false), page.Click(20, 20).Result);
        page.Notes();
        Assert.Equal("#there", page.Do("$('x').click()").Ask("went()"));
    }

    /// <summary>Enter and Space click a button, and go on to the link in the same way.</summary>
    [Theory]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "Enter", "#there")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", " ", "#there")]
    [InlineData("<input type=\"button\" id=\"x\">", "Enter", "#there")]
    [InlineData("<button type=\"button\" id=\"x\" popovertarget=\"p\">x</button>", "Enter", "toggle, #there")]
    [InlineData("<button id=\"x\" form=\"f\">x</button>", "Enter", "submit, stays")]
    [InlineData("<button id=\"x\" form=\"f\" type=\"reset\">x</button>", " ", "reset, stays")]
    [InlineData("<details><summary id=\"x\">x</summary></details>", "Enter", "toggle, stays")]
    [InlineData("<input type=\"checkbox\" id=\"x\">", " ", "change, stays")]
    [InlineData("<input id=\"x\">", "Enter", "stays")]
    public void AKeyAtAControlFollowsTheLink(string control, string key, string done)
    {
        using var page = Page(control);

        Assert.Equal(done, page.Do("$('x').focus()").Key(key).Ask("went()"));
    }

    /// <summary>
    /// A user's click is at an end in a disabled control: nothing around that is for it. What is in one still is, so a label
    /// there clicks its box. A script's click goes on to the link.
    /// </summary>
    [Theory]
    [InlineData("<button id=\"x\" disabled>x</button>", "stays", "stays")]
    [InlineData("<input type=\"checkbox\" id=\"x\" disabled>", "stays", "stays")]
    [InlineData("<input id=\"x\" disabled>", "stays", "stays")]
    [InlineData("<button id=\"b\" disabled><i id=\"x\">x</i></button>", "stays", "#there")]
    [InlineData("<button id=\"b\" form=\"f\" disabled><i id=\"x\">x</i></button>", "stays", "#there")]
    [InlineData("<fieldset disabled><button id=\"b\"><i id=\"x\">x</i></button></fieldset>", "stays", "#there")]
    [InlineData("<button id=\"b\" disabled><label id=\"x\" for=\"c\">x</label></button>", "change, stays", "change, stays")]
    public void AClickEndsInADisabledControl(string control, string byUser, string byScript)
    {
        using var page = Page(control);

        Assert.Equal(byUser, page.Click(20, 20).Ask("went()"));
        Assert.Equal(new PointerInputResult(true, false) { Handled = true }, page.Result);
        Assert.Equal(byScript, page.Do("$('x').click()").Ask("went()"));
    }

    /// <summary>
    /// What a click is for is what is around it before its listeners run, and what each of that does is up to them: one can take
    /// the button out, and the link too, or disable it, and the link is followed all the same.
    /// </summary>
    [Theory]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "$('x').remove()", "#there")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "$('a').remove()", "#there")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "$('x').disabled = true", "#there")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "$('x').type = 'submit'; $('x').setAttribute('form', 'f')", "submit, stays")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "e.stopPropagation()", "#there")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "e.preventDefault()", "stays")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "$('a').removeAttribute('href')", "stays")]
    [InlineData("<button id=\"x\" form=\"f\">x</button>", "$('x').disabled = true", "#there")]
    [InlineData("<input type=\"checkbox\" id=\"x\">", "$('x').disabled = true", "change, stays")]
    [InlineData("<input type=\"checkbox\" id=\"x\">", "$('x').remove()", "stays")]
    [InlineData("<input type=\"checkbox\" id=\"x\">", "$('x').type = 'text'", "#there")]
    public void ListenersDecideWhatIsDone(string control, string listener, string done)
    {
        foreach (var byScript in new[] { false, true })
        {
            using var page = Page(control, $"$('x').addEventListener('click', function (e) {{ {listener}; }});");

            Assert.Equal(done, (byScript ? page.Do("$('x').click()") : page.Click(20, 20)).Ask("went()"));
        }
    }

    /// <summary>A link that takes itself out of the page is followed, from the keyboard too.</summary>
    [Fact]
    public void ALinkThatIsTakenOutIsFollowed()
    {
        using var page = Page("x", "$('a').addEventListener('click', function () { $('a').remove(); });");

        Assert.Equal("#there", page.Do("$('a').focus()").Key("Enter").Ask("went()"));
    }

    /// <summary>
    /// A label clicks what it is for, and that can be in a link when the label is not. The host looks for a link at the label,
    /// so the page follows that one. A select that drops down is opened by a user's click on its label, and keeps that.
    /// </summary>
    [Theory]
    [InlineData("<output id=\"y\">x</output>", "#there", "#there")]
    [InlineData("<input id=\"y\">", "#there", "#there")]
    [InlineData("<input type=\"checkbox\" id=\"y\">", "change, stays", "change, stays")]
    [InlineData("<select id=\"y\"><option>x</select>", "stays", "#there")]
    [InlineData("<select id=\"y\" size=\"2\"><option>x</select>", "#there", "#there")]
    public void ALabelClicksAControlInALink(string control, string byUser, string byScript)
    {
        using var page = new ComponentPage($"<label id=\"x\" for=\"y\">x</label><a id=\"a\" href=\"#there\">{control}</a>", "x 10,10,20,20 a 0,150,300,100 y 90,200,20,20", Acts);

        Assert.Equal(byUser, page.Click(20, 20).Ask("went()"));
        Assert.Equal(new PointerInputResult(true, false) { Handled = true }, page.Result);
        Assert.Equal(byScript, page.Do("$('x').click()").Ask("went()"));
    }

    /// <summary>What does nothing for a click passes it to the button of a form in the same way.</summary>
    [Theory]
    [InlineData("<input id=\"x\">")]
    [InlineData("<select id=\"x\"><option>x</select>")]
    [InlineData("<input type=\"button\" id=\"x\">")]
    [InlineData("<label id=\"l\"><i id=\"x\">x</i><input></label>")]
    public void AButtonIsPressedAtAControlInIt(string control)
    {
        using var page = new ComponentPage($"<form><button id=\"b\">{control}</button></form>", Boxes, Acts);

        Assert.Equal("submit, stays", page.Click(20, 20).Ask("went()"));
        Assert.True(page.Result.Handled);
        Assert.Equal("submit, stays", page.Do("$('x').click()").Ask("went()"));
    }

    /// <summary>A component is no border: the button can be in one in the link, and the link in one around the button.</summary>
    [Fact]
    public void AComponentIsNoBorder()
    {
        const string button = "<button type=\"button\" id=\"x\">x</button>";
        const string dispatch = "$('x').dispatchEvent(new MouseEvent('click', { bubbles: true, composed: COMPOSED }))";

        using (var page = Page($"<x-c id=\"h\">{Tree(button)}</x-c>"))
        {
            Assert.Equal("#there", page.Click(20, 20).Ask("went()"));
            Assert.Equal("#there", page.Do("$('x').focus()").Key("Enter").Ask("went()"));
            Assert.Equal("#there", page.Do(dispatch.Replace("COMPOSED", "true", StringComparison.Ordinal)).Ask("went()"));

            // One that does not leave the component does not come to the link.
            Assert.Equal("stays", page.Do(dispatch.Replace("COMPOSED", "false", StringComparison.Ordinal)).Ask("went()"));
        }

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree("<a href=\"#there\"><slot></slot></a>")}{button}</x-c>", Boxes, Acts))
        {
            Assert.Equal("#there", page.Click(20, 20).Ask("went()"));
            Assert.Equal("#there", page.Do("$('x').focus()").Key(" ").Ask("went()"));
        }
    }
}
