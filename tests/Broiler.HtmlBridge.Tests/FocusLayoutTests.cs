namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A change of focus lays the page out again only when the page's sheets can move a box for it: the page scrolls to
/// what gets the focus by the layout it has.
/// </summary>
/// <remarks>
/// Every change of focus let go of the layout. Nothing needed it then, but the scroll does: on a page of 2,000 links
/// each Tab took 2.7 seconds and not 0.14. The layouts are counted, so these run apart from every other test
/// (<see cref="RetainedLayoutCollection"/>).
/// </remarks>
[Collection(nameof(RetainedLayoutCollection))]
public class FocusLayoutTests
{
    private const string Links = "<p id=\"p\" style=\"margin: 0\"><a id=\"a\" href=\"#1\">x</a><a id=\"c\" href=\"#2\">x</a></p>";

    private static ComponentPage Page(string sheet, string script = "") =>
        new(Links, "a 20,2000,100,20 c 20,3000,100,20", script, $"<style>{sheet}</style>", size: "5000,5000");

    /// <summary>
    /// A ring, a colour and a rule for something else move nothing. What can move a box is a rule that names the focus in its
    /// own selector, wherever the rule is, or in that of the scope it is in.
    /// </summary>
    [Theory]
    [InlineData("", 0)]
    [InlineData("a:focus { color: red; outline: 2px solid red }", 0)]
    [InlineData("a:hover { padding: 20px }", 0)]
    [InlineData("a:focus { padding: 20px }", 2)]
    [InlineData("a:not(:focus) { padding: 20px }", 2)]
    [InlineData("a { color: red; &:focus-visible { margin: 9px } }", 2)]
    [InlineData("p:focus-within { height: 90px }", 2)]
    [InlineData("p:has(:focus) { height: 90px }", 2)]
    [InlineData("@media all { @layer x { a:focus { --w: 3px } } }", 2)]
    [InlineData("@scope (p:focus-within) { a { padding: 20px } }", 2)]
    [InlineData("@supports selector(:focus-visible) { a { padding: 20px } }", 0)]
    [InlineData("@supports selector(:focus-visible) { a:focus-visible { padding: 20px } }", 2)]
    public void ARuleThatCanMoveABoxLaysThePageOutAgain(string sheet, int layouts)
    {
        using var page = Page(sheet);

        Assert.Equal(layouts, LayoutsOfTwoTabs(page));
    }

    /// <summary>The sheets a script constructs and the page adopts count too.</summary>
    [Theory]
    [InlineData("a:focus { color: red }", 0)]
    [InlineData("a:focus { padding: 20px }", 2)]
    public void SoDoesARuleOfAConstructedSheet(string sheet, int layouts)
    {
        using var page = Page("", $"var sheet = new CSSStyleSheet(); sheet.replaceSync('{sheet}'); document.adoptedStyleSheets = [sheet];");

        Assert.Equal(layouts, LayoutsOfTwoTabs(page));
    }

    /// <summary>Nothing is laid out for a focus that scrolls nothing, whatever the sheets say.</summary>
    [Theory]
    [InlineData("absolute", "{ preventScroll: true }")]
    [InlineData("fixed", "")]
    public void AFocusThatScrollsNothingLaysNothingOut(string position, string options)
    {
        using var page = Page("a:focus { padding: 20px }");

        var before = page.Do($"$('c').style.position = '{position}'").Layouts;
        Assert.Equal(before, page.Do($"$('c').focus({options})").Layouts);
        Assert.Equal("c 0", page.Ask("focused() + ' ' + at()"));
    }

    // From the first link to the second and back, the page having been laid out for the first.
    private static int LayoutsOfTwoTabs(ComponentPage page)
    {
        var before = page.Key("Tab").Layouts;
        var layouts = page.Key("Tab").Key("Tab", shift: true).Layouts - before;

        Assert.Equal("a 1626", page.Ask("focused() + ' ' + at()"));
        return layouts;
    }
}
