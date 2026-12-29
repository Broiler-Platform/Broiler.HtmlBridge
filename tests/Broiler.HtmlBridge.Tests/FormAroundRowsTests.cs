namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A form that is written between a table and its rows, as old pages have it, acts with the controls in the cells.
/// </summary>
/// <remarks>
/// Such a form is empty, and the parser gives it the controls all the same (HTML §13.2.6.1). It had the rows in it up to
/// Broiler.Dom.Html 0.1.0-preview.17, and the bridge looked for the form around a control. With the later ones a click on the
/// button then did nothing. What is expected here was measured in Chromium.
/// </remarks>
public class FormAroundRowsTests
{
    private const string Form =
        "<table><form id=\"f\" action=\"/go\"><tr><td><input id=\"q\" name=\"q\" value=\"a\">" +
        "<input id=\"b\" type=\"submit\" value=\"Go\"><input id=\"r\" type=\"reset\"></td></tr></form></table>";

    // Two of them, with a radio button of the same name in each.
    private const string Radios =
        "<table><form><tr><td><input type=\"radio\" name=\"x\" id=\"r1\"></td></tr></form></table>" +
        "<table><form><tr><td><input type=\"radio\" name=\"x\" id=\"r2\"></td></tr></form></table>";

    private static ComponentPage Page() => new(Form, "q 10,10,100,20 b 10,40,50,20 r 70,40,50,20", "listen('submit reset', 'document');");

    private static ComponentPage RadioPage() => new(Radios, "r1 10,10,20,20 r2 10,50,20,20");

    [Fact]
    public void TheControlsAreTheForms()
    {
        using var page = Page();

        Assert.Equal("f, 3, , a", page.Ask("[$('q').form.id, $('f').elements.length, $('f').innerHTML, new FormData($('f')).get('q')].join(', ')"));
    }

    /// <summary>A click on its button submits the form, and so does Enter in its field.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("q")]
    [InlineData("b")]
    public void TheFormIsSubmitted(string enterIn)
    {
        using var page = Page();
        if (enterIn.Length == 0)
            page.Click(20, 50);
        else
            page.Do($"$('{enterIn}').focus();").Key("Enter");

        Assert.Equal("submit document:f", page.Notes());
        Assert.Equal("https://example.test/go", page.Navigation());
    }

    [Fact]
    public void TheFormIsReset()
    {
        using var page = Page();
        page.Do("$('q').value = 'changed';").Click(80, 50);

        Assert.Equal("reset document:f", page.Notes());
        Assert.Equal("a", page.Ask("$('q').value"));
    }

    /// <summary>
    /// The radio buttons of two forms are two groups. Each keeps its button, also when a click on the other is refused, and Tab
    /// reaches both.
    /// </summary>
    [Fact]
    public void TheRadioButtonsOfTwoFormsAreTwoGroups()
    {
        using var page = RadioPage();
        Assert.Equal("true true", page.Click(15, 15).Click(15, 55).Ask("$('r1').checked + ' ' + $('r2').checked"));

        using var refused = RadioPage();
        Assert.Equal("true false", refused.Do("$('r2').onclick = function () { return false; };")
            .Click(15, 15).Click(15, 55).Ask("$('r1').checked + ' ' + $('r2').checked"));

        using var tabbed = RadioPage();
        Assert.Equal("r1", tabbed.Key("Tab").Ask("focused()"));
        Assert.Equal("r2", tabbed.Key("Tab").Ask("focused()"));
    }
}
