using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A script's fragment navigation scrolls the page as Chromium's does, and the page's viewport and the
/// host's view of it follow each other.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing scrolled</b>: <c>location.hash = '#far'</c> moved the URL and left the page where it was, and
/// the page never knew where the user had scrolled the host's view, nor the host where the page had
/// scrolled itself.
/// </para>
/// <para>
/// Measured in Chromium: the scroll happens at once, the element named at the top; the same fragment again,
/// a fragment naming nothing and <c>pushState</c> do not scroll; an empty fragment, or <c>top</c> naming
/// nothing, scrolls to the top. The layout is declared (<see cref="DeclaredBoxLayoutView"/>).
/// </para>
/// </remarks>
public class FragmentScrollTests
{
    private const string PageUrl = "https://example.test/scroll";

    private static InteractiveSession Start(string script)
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredBoxLayoutView(new Dictionary<string, System.Drawing.RectangleF>
            {
                ["root"] = new(0, 0, 1024, 5000),
                ["far"] = new(0, 3000, 100, 20),
                ["link"] = new(0, 0, 50, 20),
            }),
        }));

        var session = engine.ExecuteInteractive(
            ["var out = document.getElementById('out'), log = [];" +
             "function show() { out.textContent = log.join('|'); }" +
             "function at(label) { log.push(label + ' ' + Math.round(scrollY)); }" + script + ";show();"],
            [], "<html id=\"root\"><body><a id=\"link\" href=\"#far\">far</a><p id=\"far\">far</p><div id=\"out\"></div></body></html>", PageUrl);
        Assert.NotNull(session);
        return session!;
    }

    /// <summary>Chromium's rules for when a fragment navigation scrolls, and where to.</summary>
    [Fact]
    public void AFragmentNavigationScrollsAtOnce()
    {
        using var session = Start(
            "location.hash = '#far'; at('far');" +
            "scrollTo(0, 0); location.hash = '#far'; at('same again');" +
            "scrollTo(0, 500); location.hash = '#nope'; at('nothing named');" +
            "scrollTo(0, 500); location.hash = '#top'; at('top');" +
            "scrollTo(0, 500); location.hash = '#far'; scrollTo(0, 500); location.hash = ''; at('empty');" +
            "scrollTo(0, 500); history.pushState(null, '', '#far'); at('pushState');" +
            "scrollTo(0, 0); location.hash = '#x'; document.getElementById('link').click(); at('link')");

        Assert.Equal(
            "far 3000|same again 0|nothing named 500|top 0|empty 0|pushState 500|link 3000",
            PageProbe.OutOf(session.SettleLoadWindow(), decode: true));
    }

    /// <summary>
    /// Across, the element a fragment names comes into view: to the middle when it is out of it, by as little as shows
    /// the rest of it when a part is in it, and not at all when it is in view.
    /// </summary>
    [Theory]
    [InlineData(900, 0, "0,2000")]
    [InlineData(980, 0, "56,2000")]
    [InlineData(3000, 0, "2538,2000")]
    [InlineData(100, 2000, "0,2000")]
    [InlineData(1950, 2000, "1950,2000")]
    public void AFragmentScrollsAcross(int left, int from, string expected) =>
        Assert.Equal(expected, LaidOutPage.Run(
            $"<div id=\"w\" style=\"position: relative; width: 6000px; height: 5000px\"><button id=\"c\" style=\"position: absolute; left: {left}px; top: 2000px\">x</button></div>",
            $"root 0,0,1024,5000 body 0,0,1024,5000 w 0,0,6000,5000 c {left},2000,100,20",
            $"scrollTo({from}, 0); location.hash = '#c'; return page();"));

    /// <summary>
    /// The page hears its own scroll in the next frame, as Chromium fires it in its rendering update: one
    /// <c>scroll</c> and one <c>scrollend</c> for two <c>scrollTo</c> calls, after the script, its microtasks
    /// and a timer it queued -- not in the call that scrolled, which fired them synchronously before.
    /// </summary>
    [Fact]
    public void APagesOwnScrollIsHeardInTheNextFrame()
    {
        using var session = Start(
            "function mark(label) { at(label); show(); }" +
            "addEventListener('scroll', function () { mark('scroll'); });" +
            "addEventListener('scrollend', function () { mark('scrollend'); });" +
            "scrollTo(0, 700); scrollTo(0, 900); at('after');" +
            "Promise.resolve().then(function () { mark('microtask'); });" +
            "setTimeout(function () { mark('timeout'); }, 0);");

        Assert.Equal("after 900|microtask 900|timeout 900|scroll 900|scrollend 900", PageProbe.OutOf(session.SettleLoadWindow(), decode: true));
    }

    /// <summary>
    /// The host reads where the page scrolled itself, and the page follows the host's scroll and hears its
    /// <c>scroll</c> in the next frame; a link into the page the host followed is the host's to scroll.
    /// </summary>
    [Fact]
    public void ThePageAndTheHostFollowEachOthersScroll()
    {
        using var session = Start(
            "addEventListener('scroll', function () { log.push('scroll ' + Math.round(scrollY)); show(); });" +
            "scrollTo(0, 700);");
        session.SettleLoadWindow();
        Assert.Equal(700, session.ViewportScroll.Y);

        // The page's scroll event comes with the next frame: it has not fired when the call returns.
        session.ScrollViewportTo(0, 1200);
        Assert.Equal(1200, session.ViewportScroll.Y);
        Assert.DoesNotContain("scroll 1200", PageProbe.OutOf(session.CurrentHtml(), decode: true));
        Assert.EndsWith("scroll 1200", PageProbe.OutOf(session.SettleLoadWindow(), decode: true));

        Assert.True(session.NavigateToFragment(PageUrl + "#far"));
        Assert.Equal(1200, session.ViewportScroll.Y);
    }
}
