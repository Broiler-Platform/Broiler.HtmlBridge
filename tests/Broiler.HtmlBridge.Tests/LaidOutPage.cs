using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page that is laid out as it is written, and what its script answers. Where the layout engine puts its boxes is
/// declared by the ids of the elements (<see cref="DeclaredFrameLayoutView"/>), <c>root</c> and <c>body</c> among them.
/// </summary>
/// <remarks>
/// The boxes are those Broiler.Layout gives the page, which are not always Chromium's: it lays out what is too wide
/// for a box that runs from right to left on the other side of it. What the tests with these pages expect was
/// measured in Chromium, over the same page in a window of 1024 by 768 pixels.
/// </remarks>
internal static class LaidOutPage
{
    private const string PageUrl = "https://example.test/laid-out";

    // $('b') is the element with that id, at($('b')) where it is scrolled to, page() where the window is, and sizes(…)
    // its scrollWidth,clientWidth/scrollHeight,clientHeight. rect(…) is where it is, as left,top,width,height, and
    // hit(x, y) the id of what is found there. each(answer, …) does one thing after the other, each on a page where
    // nothing is scrolled or focused, and has what answer() says then between bars.
    private const string Helpers =
        "function $(id) { return document.getElementById(id); }" +
        "function pair(x, y) { return Math.round(x) + ',' + Math.round(y); }" +
        "function at(e) { return pair(e.scrollLeft, e.scrollTop); }" +
        "function page() { return pair(scrollX, scrollY); }" +
        "function sizes(e) { return pair(e.scrollWidth, e.clientWidth) + '/' + pair(e.scrollHeight, e.clientHeight); }" +
        "function rect(e) { var r = e.getBoundingClientRect(); return pair(r.left, r.top) + ',' + pair(r.width, r.height); }" +
        "function hit(x, y) { var e = document.elementFromPoint(x, y); return e ? e.id || e.nodeName.toLowerCase() : 'nothing'; }" +
        "function each(answer) { return [].slice.call(arguments, 1).map(function (step) {" +
        " document.activeElement.blur(); scrollTo(0, 0);" +
        " document.querySelectorAll('body, body *').forEach(function (e) { e.scrollTo(0, 0); });" +
        " step(); return answer(); }).join(' | '); }";

    /// <summary>What <paramref name="script"/>, the body of a function, answers on the page.</summary>
    /// <param name="body">What is in the page's body.</param>
    /// <param name="boxes">Where the layout puts it: <c>id left,top,width,height</c>, separated by spaces.</param>
    /// <param name="script">The function's body.</param>
    /// <param name="css">The page's style sheet, after one that takes the margins and borders from what is on it.</param>
    /// <param name="html">The attributes of its root element.</param>
    /// <param name="during">What the page's host does before the answer is read: the user's input.</param>
    internal static string Run(string body, string boxes, string script, string css = "", string html = "", Action<InteractiveSession>? during = null)
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredFrameLayoutView(ComponentPage.Boxes(boxes)),
        }));
        using var session = engine.ExecuteInteractive(
            [Helpers, $"$('out').textContent = (function () {{ {script} }})();"], [], Markup(body, css, html), PageUrl);
        Assert.NotNull(session);
        var settled = session!.SettleLoadWindow();
        if (during is null)
            return PageProbe.OutOf(settled, decode: true);

        during(session);
        return PageProbe.OutOf(session.CurrentHtml(), decode: true);
    }

    internal static string Markup(string body, string css, string html) =>
        $"<!DOCTYPE html><html id=\"root\" {html}><head><style>body, button, p {{ margin: 0 }} #out {{ display: none }} button {{ display: block; box-sizing: border-box; width: 100px; height: 20px; padding: 0; border: 0 }} {css}</style></head>" +
        $"<body id=\"body\">{body}<div id=\"out\"></div></body></html>";
}
