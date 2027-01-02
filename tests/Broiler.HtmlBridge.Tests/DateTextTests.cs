namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The text a page gets for a date has plain spaces, as in every browser. CLDR writes U+202F before AM and PM and U+2009
/// around the dash of a range, and pages that split such a text at its spaces, or match it with an expression, broke on both.
/// </summary>
public class DateTextTests
{
    private const string PageUrl = "https://example.test/date";
    private const string PageHtml = "<html><body><div id=\"out\"></div></body></html>";

    [Theory]
    [InlineData("new Date(0).toLocaleTimeString('en-US', { timeZone: 'UTC' })", "12:00:00 AM")]
    [InlineData("new Date(0).toLocaleString('en-US', { timeZone: 'UTC' })", "1/1/1970, 12:00:00 AM")]
    [InlineData("new Intl.DateTimeFormat('en-US', { dateStyle: 'medium', timeZone: 'UTC' }).formatRange(0, 864e5 * 3)", "Jan 1 \u2013 4, 1970")]
    [InlineData("new Intl.DateTimeFormat('en-US', { timeStyle: 'short', timeZone: 'UTC' }).formatToParts(0).map(function (p) { return p.value; }).join('')", "12:00 AM")]
    public void TheSpacesOfADateArePlain(string expression, string expected) =>
        Assert.Equal(expected, PageProbe.RunAgainst(PageHtml, PageUrl, expression, decode: true));
}
