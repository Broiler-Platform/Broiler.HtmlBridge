using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A click on a label: it focuses the control the label is for, and then clicks it.
/// </summary>
/// <remarks>
/// <b>It clicked the control and left the focus where it was.</b> Who clicked the word beside a text field had
/// to click the field as well to type in it. The control's click said it was no click at all (<c>detail</c> 0),
/// and a label for a button did not open the button's popover.
/// </remarks>
public class LabelClickTests
{
    private const string Boxes = "l 0,0,100,50 x 50,0,40,40 c 150,0,50,50 o 0,100,50,50";

    private const string Listen = "listen('mousedown mouseup click focus blur input change', 'l c o');";

    /// <summary>The field has the focus before it is clicked, and what is typed goes into it.</summary>
    [Fact]
    public void TheFieldOfALabelCanBeTypedIn()
    {
        using var page = new ComponentPage("<label id=\"l\" for=\"c\">x</label><input id=\"c\"><button id=\"o\">x</button>", Boxes, Listen);

        Assert.Equal("mousedown l:l, mouseup l:l, click l:l, focus c:c, click c:c, c", page.Click(10, 45).Ask("focused()"));
        Assert.Equal("input c:c, input c:c, hi true", page.Key("h").Key("i").Ask("$('c').value + ' ' + $('c').matches(':focus-visible')"));

        // It was somewhere else, or there already: the press on the label takes it away, and the click brings it back.
        Assert.Equal("mousedown o:o, change c:c, blur c:c<o, focus o:o<c, mouseup o:o, click o:o", page.Click(10, 110).Notes());
        Assert.Equal("mousedown l:l, blur o:o, mouseup l:l, click l:l, focus c:c, click c:c", page.Click(10, 45).Notes());
        Assert.Equal("mousedown l:l, blur c:c, mouseup l:l, click l:l, focus c:c, click c:c", page.Click(10, 45).Notes());
    }

    /// <summary>
    /// Every control a label can be for is focused, and shows it only when it is one to type in. One in the label hears its
    /// click pass by the label as well.
    /// </summary>
    [Theory]
    [InlineData("<label id=\"l\" for=\"c\">x</label><input type=\"checkbox\" id=\"c\">", "click l:l, focus c:c, click c:c, input c:c, change c:c, c true false")]
    [InlineData("<label id=\"l\" for=\"c\">x</label><input type=\"radio\" id=\"c\">", "click l:l, focus c:c, click c:c, input c:c, change c:c, c true false")]
    [InlineData("<label id=\"l\" for=\"c\">x</label><input type=\"submit\" id=\"c\">", "click l:l, focus c:c, click c:c, c false false")]
    [InlineData("<label id=\"l\" for=\"c\">x</label><input id=\"c\" readonly>", "click l:l, focus c:c, click c:c, c false true")]
    [InlineData("<label id=\"l\" for=\"c\">x</label><input id=\"c\" tabindex=\"-1\">", "click l:l, focus c:c, click c:c, c false true")]
    [InlineData("<label id=\"l\">x<input id=\"c\"></label>", "click l:l, focus c:c, click c:c, click l:c, c false true")]
    [InlineData("<label id=\"l\">x<input type=\"checkbox\" id=\"c\"></label>", "click l:l, focus c:c, click c:c, click l:c, input c:c, input l:c, change c:c, change l:c, c true false")]
    [InlineData("<label id=\"l\" for=\"c\"><b id=\"x\">x</b></label><input id=\"c\">", "click l:l, focus c:c, click c:c, c false true")]
    public void EveryKindOfControlIsFocusedAndClicked(string body, string expected)
    {
        using var page = new ComponentPage(body, Boxes, "listen('click focus blur input change', 'l c');");

        Assert.Equal(expected, page.Click(10, 45).Ask("focused() + ' ' + $('c').checked + ' ' + $('c').matches(':focus-visible')"));
    }

    /// <summary>
    /// What a click in the label does something to itself, or takes text, keeps it: the label is left out, and its
    /// control too. Anything else in the label is a part of it, also when it can have the focus.
    /// </summary>
    [Theory]
    [InlineData("<a id=\"x\" href=\"#a\">x</a>", "x false")]
    [InlineData("<button type=\"button\" id=\"x\">x</button>", "x false")]
    [InlineData("<input id=\"x\">", "x false")]
    [InlineData("<select id=\"x\"><option>1</select>", "x false")]
    [InlineData("<textarea id=\"x\"></textarea>", "x false")]
    [InlineData("<details open><summary id=\"x\">x</summary></details>", "x false")]
    [InlineData("<b id=\"x\">x</b>", "c true")]
    [InlineData("<b id=\"x\" tabindex=\"0\">x</b>", "c true")]
    [InlineData("<a id=\"x\">x</a>", "c true")]
    [InlineData("<meter id=\"x\"></meter>", "c true")]
    public void WhatIsInALabelCanKeepItsClick(string inner, string expected)
    {
        using var page = new ComponentPage($"<label id=\"l\" for=\"c\">x{inner}</label><input type=\"checkbox\" id=\"c\">", Boxes);

        Assert.Equal(expected, page.Click(60, 10).Ask("focused() + ' ' + $('c').checked"));
    }

    /// <summary>One that cannot be focused is clicked all the same, unless it is disabled, and what is no control is not.</summary>
    [Theory]
    [InlineData("<input type=\"checkbox\" id=\"c\" style=\"display: none\">", "click c:c, body true")]
    [InlineData("<div inert><input type=\"checkbox\" id=\"c\"></div>", "click c:c, body true")]
    [InlineData("<input type=\"checkbox\" id=\"c\" disabled>", "body false")]
    [InlineData("<fieldset disabled><input type=\"checkbox\" id=\"c\"></fieldset>", "body false")]
    [InlineData("<input type=\"hidden\" id=\"c\">", "body false")]
    public void AControlThatCannotBeFocusedIsClicked(string control, string expected)
    {
        using var page = new ComponentPage($"<label id=\"l\" for=\"c\">x</label>{control}", "l 0,0,100,50", "listen('click focus', 'c');");

        Assert.Equal(expected, page.Click(10, 45).Ask("focused() + ' ' + $('c').checked"));
    }

    /// <summary>
    /// A cancelled click on the label does nothing to the control, while a cancelled press alone changes nothing. What
    /// the control does by default is up to its own click.
    /// </summary>
    [Fact]
    public void ACancelledClickDoesNothing()
    {
        using var page = new ComponentPage(
            "<form id=\"f\"><label id=\"l\" for=\"c\">x</label><button id=\"c\">x</button></form>", Boxes,
            "var cancelled = ''; listen('click focus', 'c'); document.addEventListener('submit', function (e) { e.preventDefault(); note('submit'); });" +
            "['mousedown', 'click'].forEach(function (type) { document.addEventListener(type, function (e) { if (type + ' ' + nameOf(e.target) === cancelled) e.preventDefault(); }); });");

        Assert.Equal("focus c:c, click c:c, submit", page.Click(10, 45).Notes());
        Assert.Equal(string.Empty, page.Do("cancelled = 'click l'").Click(10, 45).Notes());
        Assert.Equal("focus c:c, click c:c, submit", page.Do("cancelled = 'mousedown l'").Click(10, 45).Notes());
        Assert.Equal("focus c:c, click c:c", page.Do("cancelled = 'click c'").Click(10, 45).Notes());
    }

    /// <summary>What a listener does comes first: it can take the control away, or disable it as it gets the focus.</summary>
    [Theory]
    [InlineData("$('l').addEventListener('click', function () { $('c').remove(); });", "body")]
    [InlineData("$('l').addEventListener('click', function () { $('l').htmlFor = 'o'; });", "o")]
    [InlineData("$('l').addEventListener('click', function () { $('o').focus(); });", "focus c, click c, c")]
    [InlineData("$('c').addEventListener('focus', function () { $('c').disabled = true; });", "focus c, body")]
    public void AListenerComesFirst(string script, string expected)
    {
        using var page = new ComponentPage("<label id=\"l\" for=\"c\">x</label><input id=\"c\"><button id=\"o\">x</button>", Boxes,
            "['focus', 'click'].forEach(function (type) { $('c').addEventListener(type, function () { note(type + ' c'); }); });" + script);

        Assert.Equal(expected, page.Click(10, 45).Ask("focused()"));
    }

    /// <summary>The control's click counts as the label's does, and is where that was.</summary>
    [Fact]
    public void TheControlIsClickedAsTheLabelWas()
    {
        using var page = new ComponentPage("<label id=\"l\" for=\"c\">x</label><input type=\"checkbox\" id=\"c\">", Boxes,
            "$('c').addEventListener('click', function (e) { note([e.detail, e.clientX, e.clientY, e.isTrusted, e.pointerType, e.ctrlKey, e.button].join(' ')); });");

        Assert.Equal("1 10 45 true mouse false 0", page.Press(10, 45).Release(10, 45).Notes());
        Assert.Equal("2 10 45 true mouse false 0", page.Press(10, 45, clicks: 2).Release(10, 45, clicks: 2).Notes());
        Assert.Equal("0 0 0 false  false 0", page.Do("$('l').click()").Notes());
        Assert.Equal("0 7 9 false  true 0", page.Do("$('l').dispatchEvent(new MouseEvent('click', { bubbles: true, detail: 3, clientX: 7, clientY: 9, ctrlKey: true, button: 1 }))").Notes());
    }

    /// <summary>A script's click on a label does the same, and an event that only has the name of one does nothing.</summary>
    [Fact]
    public void AScriptsClickDoesTheSame()
    {
        using var page = new ComponentPage("<label id=\"l\" for=\"c\"><b id=\"x\">x</b></label><input id=\"c\"><button id=\"o\">x</button>", Boxes, "listen('click focus', 'c');");

        Assert.Equal("focus c:c, click c:c, c", page.Do("$('l').click()").Ask("focused()"));
        page.Do("$('o').focus()").Notes();
        Assert.Equal("focus c:c<o, click c:c, c", page.Do("$('x').dispatchEvent(new MouseEvent('click', { bubbles: true }))").Ask("focused()"));
        page.Do("$('o').focus()").Notes();
        Assert.Equal("o", page.Do("$('l').dispatchEvent(new Event('click', { bubbles: true })); $('x').dispatchEvent(new MouseEvent('click'))").Ask("focused()"));
    }

    /// <summary>When what was clicked in the label is its control, or in that, the control is not clicked once more.</summary>
    [Theory]
    [InlineData("<meter id=\"x\"></meter>")]
    [InlineData("<output><b id=\"x\">x</b></output>")]
    public void AControlThatWasClickedIsNotClickedAgain(string control)
    {
        using var page = new ComponentPage($"<label id=\"l\">x{control}</label>", Boxes, "listen('click', 'l x');");

        Assert.Equal("click x:x, click l:x", page.Click(60, 10).Notes());
        Assert.Equal("click x:x, click l:x", page.Do("$('x').click()").Notes());
    }

    /// <summary>
    /// Two labels, each for what is in the other one: the control's click comes back to the label it came from, and
    /// ends there. It went on until the stack was full.
    /// </summary>
    [Fact]
    public void LabelsForWhatIsInEachOtherAreClickedOnce()
    {
        using var page = new ComponentPage(
            "<label id=\"l\" for=\"n\">x<meter id=\"c\"></meter></label><label id=\"k\" for=\"c\">x<meter id=\"n\"></meter></label>",
            "l 0,0,100,50", "listen('click', 'l k n c');");

        const string clicked = "click l:l, click n:n, click k:n, click c:c, click l:c";
        Assert.Equal(clicked, page.Click(10, 45).Notes());
        Assert.Equal(clicked, page.Do("$('l').click()").Notes());
    }

    /// <summary>
    /// A listener that clicks the label again while it clicks its control has the label hear it and nothing else, so
    /// the box changes once. The same goes for another label of that control.
    /// </summary>
    [Theory]
    [InlineData("l", "focus", "click l:l, focus c:c, click l:l, click c:c, input c:c, change c:c")]
    [InlineData("l", "click", "click l:l, focus c:c, click c:c, click l:l, input c:c, change c:c")]
    [InlineData("l", "input", "click l:l, focus c:c, click c:c, input c:c, click l:l, change c:c")]
    [InlineData("l", "change", "click l:l, focus c:c, click c:c, input c:c, change c:c, click l:l")]
    [InlineData("k", "click", "click l:l, focus c:c, click c:c, click k:k, input c:c, change c:c")]
    public void ALabelIsNotClickedAgainMeanwhile(string label, string type, string expected)
    {
        using var page = new ComponentPage(
            "<label id=\"l\" for=\"c\">x</label><label id=\"k\" for=\"c\">x</label><input type=\"checkbox\" id=\"c\">", Boxes,
            $"listen('click focus input change', 'l k c'); $('c').addEventListener('{type}', function () {{ $('{label}').click(); }});");

        Assert.Equal(expected + ", true", page.Click(10, 45).Ask("$('c').checked"));
        page.Do("$('c').blur()").Notes();
        Assert.Equal(expected + ", false", page.Do("$('l').dispatchEvent(new MouseEvent('click', { bubbles: true }))").Ask("$('c').checked"));
    }

    /// <summary>A label for a button does what the button does, by a user's click and by a script's.</summary>
    [Theory]
    [InlineData("<form><button id=\"c\">x</button></form>", "submit")]
    [InlineData("<form><button type=\"reset\" id=\"c\">x</button></form>", "reset")]
    [InlineData("<button id=\"c\" popovertarget=\"p\">x</button><div popover id=\"p\">x</div>", "toggle")]
    public void ALabelForAButtonActsAsTheButton(string button, string acted)
    {
        using var page = new ComponentPage($"<label id=\"l\" for=\"c\">x</label>{button}", Boxes,
            "['submit', 'reset', 'toggle'].forEach(function (type) { document.addEventListener(type, function (e) { if (type === 'submit') e.preventDefault(); note(type); }, true); });");

        Assert.Equal(acted, page.Click(10, 45).Notes());
        Assert.Equal(acted, page.Do("$('l').click()").Notes());
    }

    /// <summary>In a component the label finds its control there, and the page sees the component focused.</summary>
    [Fact]
    public void ALabelInAComponentFocusesWhatIsThere()
    {
        using var page = new ComponentPage($"<input id=\"c\"><x-c id=\"h\">{Tree("<label id=\"l\" for=\"n\">x</label><input id=\"n\">")}</x-c>",
            "h 0,0,300,60 l 0,0,100,50 n 150,0,50,50", "listen('focus click', 'n document');");

        Assert.Equal("click document:h, focus n:n, click n:n, click document:h, h>n", page.Click(10, 45).Ask("focused()"));
    }
}
