namespace Broiler.HtmlBridge.Tests;

/// <summary>To read <c>element.style</c> changes nothing, so the page is not laid out again for the next measurement.</summary>
/// <remarks>
/// Whoever asked for the declarations was taken for one who changes them. A loop that reads a style that is not set, and then
/// the size of an element, laid the page out in every round. The layouts are counted, so this runs apart from every other
/// test (<see cref="RetainedLayoutCollection"/>).
/// </remarks>
[Collection(nameof(RetainedLayoutCollection))]
public class InlineStyleLayoutTests
{
    [Theory]
    [InlineData("s.left")]
    [InlineData("s.top")]
    [InlineData("s.cssText")]
    [InlineData("s.cssFloat")]
    [InlineData("s.length + s.item(0)")]
    [InlineData("s.getPropertyValue('top') + s.getPropertyPriority('left')")]
    [InlineData("Object.keys(s)")]
    public void ToReadAStyleLaysNothingOut(string read)
    {
        using var page = new ComponentPage("<p id=\"e\">x</p>", "e 0,0,50,20", "var e = $('e'), s = e.style;");
        var before = page.Do("s.left = '1px'; e.offsetWidth;").Layouts;

        Assert.Equal(before, page.Do($"for (var i = 0; i < 5; i++) {{ {read}; e.offsetWidth; }}").Layouts);
        Assert.Equal(before + 1, page.Do("s.left = '2px'; e.offsetWidth;").Layouts);
    }
}
