namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The <c>autofocus</c> attribute: when the page has loaded, the first element with one that can have the focus gets
/// it, and the page scrolls to it.
/// </summary>
/// <remarks>
/// <b>A page's did nothing.</b> Only a dialog, a popover and a component that delegates its focus looked for one, so
/// the user had to click the field of a search page before they could type. What these tests expect was measured in
/// Chromium, over the same pages.
/// </remarks>
public class AutofocusTests
{
    private const string Where = "focused() + ' ' + at()";
    private const string WhereInTheFrame = "$('f').contentDocument.activeElement.id + ' ' + at('f')";

    private static ComponentPage Page(string body, string boxes, string script = "") => new(body, boxes, script, size: "5000,5000");

    /// <summary>The first that can have the focus gets it: not one that is disabled, or not drawn. A component hands it on.</summary>
    [Theory]
    [InlineData("<input id=\"c\" autofocus>", "c 20,3000,100,20", "c 2626")]
    [InlineData("<input id=\"c\" autofocus>", "c 20,760,100,20", "c 12")]
    [InlineData("<input id=\"c\" autofocus>", "c 20,300,100,20", "c 0")]
    [InlineData("<div id=\"c\" autofocus tabindex=\"0\">x</div>", "c 20,3000,100,20", "c 2626")]
    [InlineData("<div id=\"c\" autofocus>x</div>", "c 20,3000,100,20", "body 0")]
    [InlineData("<input id=\"c\" autofocus><input id=\"d\" autofocus>", "c 20,3000,100,20 d 20,2000,100,20", "c 2626")]
    [InlineData("<input id=\"c\" autofocus disabled><input id=\"d\" autofocus>", "c 20,3000,100,20 d 20,2000,100,20", "d 1626")]
    [InlineData("<dialog><input id=\"c\" autofocus></dialog><input id=\"d\" autofocus>", "c 20,3000,100,20 d 20,2000,100,20", "d 1626")]
    [InlineData("<x-c id=\"h\"><template shadowrootmode=\"open\"><input id=\"c\" autofocus></template></x-c>", "h 20,3000,200,20 c 30,3000,100,20", "h>c 2626")]
    [InlineData("<x-c id=\"h\" autofocus><template shadowrootmode=\"open\" shadowrootdelegatesfocus><input id=\"c\"></template></x-c>", "h 20,3000,200,20 c 30,3000,100,20", "h>c 2626")]
    public void TheFirstThatCanHaveTheFocusGetsIt(string body, string boxes, string expected)
    {
        using var page = Page(body, boxes);

        Assert.Equal(expected, page.Ask(Where));
    }

    /// <summary>
    /// It does not take the focus from what has it, nor scroll away from what the page's URL names. That a script has
    /// scrolled does not matter.
    /// </summary>
    [Theory]
    [InlineData("$('d').focus()", "d 0")]
    [InlineData("location.hash = '#e'", "body 2000")]
    [InlineData("location.hash = '#nothing'", "c 2626")]
    [InlineData("scrollTo(0, 1000)", "c 2626")]
    public void NotWhenTheUserIsToSeeSomethingElse(string script, string expected)
    {
        using var page = Page("<input id=\"c\" autofocus><input id=\"d\"><p id=\"e\">x</p>", "c 20,3000,100,20 d 20,300,100,20 e 20,2000,100,20",
            $"addEventListener('DOMContentLoaded', function () {{ {script}; }});");

        Assert.Equal(expected, page.Ask(Where));
    }

    /// <summary>It happens after <c>load</c> and the timers that are due by then, and before the page is first drawn.</summary>
    [Fact]
    public void ItHappensWhenThePageHasLoaded()
    {
        using var page = Page("<input id=\"c\" autofocus>", "c 20,3000,100,20",
            "hear('focus', 'c'); hear('load', 'window'); requestAnimationFrame(function () { note('frame ' + at()); });" +
            "addEventListener('load', function () { setTimeout(function () { note('timer ' + at()); }, 0); });");

        Assert.Equal("load window 0, timer 0, focus c 2626, frame 2626", page.Notes());
    }

    /// <summary>
    /// An element that a script puts into the page later gets the focus as well, when nothing has it, but one alone does in the life of a
    /// page. The attribute does nothing for an element that is there already.
    /// </summary>
    [Fact]
    public void AnElementThatComesLaterGetsItOnce()
    {
        using var page = Page("<input id=\"a\"><input id=\"b\">", "a 20,40,100,20 b 20,80,100,20 c 20,3000,100,20 d 20,2000,100,20",
            "function add(id, top) { var e = document.createElement('input'); e.id = id; e.setAttribute('autofocus', '');" +
            " e.setAttribute('style', 'position: absolute; left: 20px; top: ' + top + 'px; width: 100px; height: 20px; margin: 0; padding: 0; border: 0'); document.body.appendChild(e); }");

        Assert.Equal("body 0", page.Do("$('b').setAttribute('autofocus', '')").Ask(Where));
        Assert.Equal("c 2626", page.Do("add('c', 3000)").Ask(Where));
        Assert.Equal("body 0", page.Do("$('c').blur(); scrollTo(0, 0); add('d', 2000)").Ask(Where));
    }

    /// <summary>What a script puts into the page while something has the focus does not get it, then or later.</summary>
    [Fact]
    public void AnElementThatComesLaterDoesNotTakeIt()
    {
        using var page = Page("<input id=\"a\">", "a 20,40,100,20 c 20,3000,100,20");

        page.Do("$('a').focus(); document.body.insertAdjacentHTML('beforeend', '<input id=\"c\" autofocus style=\"position: absolute; left: 20px; top: 3000px\">')");
        Assert.Equal("a 0", page.Ask(Where));
        Assert.Equal("body 0", page.Do("$('a').blur()").Ask(Where));
    }

    private const string Inner = "<html id='in'><body><input id='c' autofocus></body></html>";

    /// <summary>What is in a frame takes its turn after what is in the page itself, and scrolls both. A frame of another origin takes no part.</summary>
    [Theory]
    [InlineData($"<iframe id=\"f\" srcdoc=\"{Inner}\"></iframe>", "c 2716/910")]
    [InlineData($"<iframe id=\"f\" srcdoc=\"{Inner}\"></iframe><input id=\"d\" autofocus>", "d 1626")]
    [InlineData($"<iframe id=\"f\" sandbox srcdoc=\"{Inner}\"></iframe>", "body 0")]
    public void InAFrame(string body, string expected)
    {
        using var page = Page(body, "f 20,3000,300,200 in 20,3000,300,3000 c 30,4000,100,20 d 20,2000,100,20");

        Assert.Equal(expected, page.Ask($"focused() === 'f' ? {WhereInTheFrame} : {Where}"));
    }

    /// <summary>A frame that is loaded when the page has been can have it as well.</summary>
    [Fact]
    public void InAFrameThatLoadsLater()
    {
        using var page = Page("<iframe id=\"f\"></iframe>", "f 20,3000,300,200 in 20,3000,300,3000 c 30,4000,100,20");

        Assert.Equal("body 0", page.Ask(Where));
        Assert.Equal("c 2716/910", page.Do($"$('f').srcdoc = \"{Inner}\"").Ask(WhereInTheFrame));
    }
}
