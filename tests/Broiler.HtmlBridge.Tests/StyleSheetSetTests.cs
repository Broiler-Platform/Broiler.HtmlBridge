using Broiler.Dom;
using Broiler.Dom.Html;
using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Which style sheets of a page are on when some have a title, some are alternates, or a script has turned some on or off:
/// for <c>getComputedStyle</c>, and in the markup that the renderer gets.
/// </summary>
/// <remarks>
/// <para>
/// Each sheet makes a flex box of the element that it is named after, <c>a</c>, <c>b</c> or <c>c</c>, so an expectation is the list
/// of the sheets that are on. Chromium gives the same for each of these pages.
/// </para>
/// <para>
/// The renderer has the markup alone to go by, and no script runs there. So the markup has to say it in a way that depends on
/// nothing else: a sheet that is off is <c>disabled</c>, and one that is on has no title and is no alternate
/// (<see cref="OnInMarkup"/>).
/// </para>
/// </remarks>
public class StyleSheetSetTests
{
    private const string Boxes = "<div id=\"a\"></div><div id=\"b\"></div><div id=\"c\"></div>";

    /// <summary>
    /// <c>on()</c> lists the sheets that are on, <c>sheetOf</c> finds the sheet of an element as a page does without
    /// <c>link.sheet</c>, and <c>link</c> and <c>style</c> make an element that is not in the page yet.
    /// </summary>
    private const string Helpers =
        "var links = document.querySelectorAll('link'), styles = document.querySelectorAll('style'), head = document.head;" +
        "function on() { return ['a', 'b', 'c'].filter(function (id) { return getComputedStyle(document.getElementById(id)).display === 'flex'; }).join(''); }" +
        "function sheetOf(owner) { for (var i = 0; i < document.styleSheets.length; i++) if (document.styleSheets[i].ownerNode === owner) return document.styleSheets[i]; }" +
        "function css(name) { return '#' + name + '{display:flex}'; }" +
        "function url(name) { return 'data:text/css,' + encodeURIComponent(css(name)); }" +
        "function make(tag, attributes) { var e = document.createElement(tag); for (var name in attributes) e.setAttribute(name, attributes[name]); return e; }" +
        "function link(name, title, rel) { return make('link', { rel: rel || 'stylesheet', title: title, href: url(name) }); }" +
        "function style(name, title) { var e = make('style', title ? { title: title } : {}); e.textContent = css(name); return e; }";

    private const string Default = "Default", Blue = "Blue", Green = "Green", Alternate = "alternate stylesheet";

    // A set that is on, and two that a reader can switch to.
    private static readonly string Three = Link("a", Default) + Link("b", Blue, Alternate) + Link("c", Green, Alternate);

    /// <summary>What a page has in its head, what its script does, and the sheets that are on then.</summary>
    public static TheoryData<string, string, string> Pages => new()
    {
        // No script does anything.
        { Three, "", "a" },
        { Link("a") + Link("b", Default) + Style("c", Default), "", "abc" },
        { Style("a", Default) + Style("b", Blue) + Style("c", "default"), "", "a" },
        { Link("a", "") + Link("b", null, Alternate), "", "a" },
        { Link("a", Blue, Alternate) + Link("b", Green, more: "disabled") + Link("c", Default), "", "c" },
        { "<link rel=\"stylesheet\" title=\"Blue\" href=\"\">" + Style("a", Default), "", "a" },
        { DefaultStyle(Blue) + Three, "", "b" },
        { DefaultStyle("") + Three, "", "a" },
        { Three + DefaultStyle(Blue), "", "a" },

        // A script switches to another set, the usual way.
        { Three, Switch(Blue), "b" },
        { Three, Switch(Blue) + Switch(Default), "a" },
        { Three, Switch(""), "" },
        { Three, "links[1].disabled = true; links[1].disabled = false;", "ab" },
        { Style("a", Default) + Style("b", Blue), Switch(Blue), "" },

        // Taking the attribute off a link turns its sheet on, however that is done, and for good.
        { Link("a", Blue, Alternate, "disabled"), "links[0].disabled = false;", "a" },
        { Link("a", Blue, Alternate, "disabled"), "links[0].removeAttribute('disabled');", "a" },
        { Link("a", Blue, Alternate, "disabled"), "links[0].toggleAttribute('disabled');", "a" },
        { Link("a", Blue, Alternate, "disabled"), "links[0].disabled = false; links[0].remove(); head.append(links[0]);", "a" },
        { Link("a", Blue, Alternate, "disabled"), "links[0].disabled = false; links[0].href += '%20';", "a" },
        { "", "var l = link('a', 'Blue', 'alternate stylesheet'); l.disabled = true; l.disabled = false; head.append(l);", "a" },
        { Link("a", Blue, "other", "disabled"), "links[0].disabled = false; links[0].rel = 'alternate stylesheet';", "a" },

        // But not if there was none, nor for a clone, nor without a title.
        { Link("a", Blue, Alternate), "links[0].disabled = false; links[0].removeAttribute('disabled');", "" },
        { Link("a", Blue, Alternate, "disabled"), "links[0].disabled = false; links[0].disabled = true;", "" },
        { Link("a", Blue, Alternate, "disabled"), "links[0].disabled = false; links[0].replaceWith(links[0].cloneNode());", "" },
        { Link("a", null, Alternate, "disabled"), "links[0].disabled = false;", "" },

        // The first set that comes is the preferred one, wherever it is put, and stays it.
        { "", "head.prepend(style('a', 'A')); head.prepend(style('b', 'B'));", "a" },
        { "", "head.prepend(link('a', 'A')); head.prepend(link('b', 'B')); head.append(link('c', 'A'));", "ac" },
        { "", "var d = document.createElement('div'); d.append(link('b', 'B', 'alternate stylesheet'), style('a', 'A')); head.append(d);", "a" },
        { Link("a", Default) + Link("b", Blue), "links[0].remove();", "" },
        { Link("a", Default) + Link("b", Blue), "links[0].disabled = true;", "" },
        { Link("a", Default, more: "disabled") + Link("b", Default), "links[0].disabled = false;", "ab" },
        { Link("a", "A", "other") + Link("b", "B", "other"), "links[1].rel = 'stylesheet'; links[0].rel = 'stylesheet';", "b" },
        { Link("a"), "links[0].title = 'A'; head.append(link('b', 'B'));", "a" },
        { "", "head.append(make('meta', { 'http-equiv': 'Default-Style', content: 'B' })); head.append(style('a', 'A'), style('b', 'B'));", "b" },
        { "", "var m = make('meta', { 'http-equiv': 'default-style' }); head.append(m); m.setAttribute('content', 'B'); head.append(style('a', 'A'), style('b', 'B'));", "b" },
        { "", "var d = make('div', {}); document.body.append(d); d.attachShadow({ mode: 'open' }).innerHTML = '<style title=\"A\"></style>'; head.append(style('b', 'B'));", "b" },

        // A sheet itself can be turned off, but not on if it is in another set.
        { Link("a") + Link("b"), "sheetOf(links[0]).disabled = true;", "b" },
        { Link("a") + Link("b"), "sheetOf(links[0]).disabled = true; sheetOf(links[0]).disabled = false;", "ab" },
        { Style("a") + Style("b"), "styles[0].disabled = true;", "b" },
        { Style("a") + Style("b"), "styles[0].disabled = true; styles[0].disabled = false;", "ab" },
        { Three, "sheetOf(links[1]).disabled = true; sheetOf(links[1]).disabled = false;", "a" },

        // That goes with the sheet. The next one that the element has is on.
        { Link("a"), "sheetOf(links[0]).disabled = true; links[0].href += '%20';", "a" },
        { Link("a"), "sheetOf(links[0]).disabled = true; links[0].disabled = true; links[0].disabled = false;", "a" },
        { Link("a"), "sheetOf(links[0]).disabled = true; links[0].remove(); head.append(links[0]);", "a" },
        { Link("a"), "sheetOf(links[0]).disabled = true; links[0].media = 'all';", "" },
        { Link("a"), "var sheet = sheetOf(links[0]); links[0].disabled = true; sheet.disabled = false;", "" },
        { Style("a"), "styles[0].disabled = true; styles[0].textContent = css('b');", "b" },
        { Style("a"), "styles[0].disabled = true; styles[0].firstChild.data = css('b');", "b" },
        { "", "var d = make('div', {}); d.append(style('a')); head.append(d); d.firstChild.disabled = true; d.remove(); head.append(d);", "a" },
        { "", "var s = style('a'); s.disabled = true; head.appendChild(s);", "a" },

        // An attribute of that name means nothing on a style.
        { Style("a", more: "disabled"), "", "a" },
        { Style("a"), "styles[0].setAttribute('disabled', '');", "a" },

        // A sheet that is not to hold up the page is an alternate until it has been loaded.
        { Link("a", Blue, Alternate, "onload=\"this.title = ''; this.rel = 'stylesheet'\""), "", "a" },
    };

    /// <summary>
    /// Some of these for a frame. Its own script does them, and most leave nothing in the document that would tell. That it has run
    /// does not show either: it tells the page the outcome, and writes nothing.
    /// </summary>
    private static readonly (string Head, string Script, string On)[] Frames =
    [
        (Three, "links[1].disabled = true; links[1].disabled = false;", "ab"),
        (Three, Switch(Green), "c"),
        (Three, Switch(Default), "a"),
        (Link("a", Default) + Link("b", Blue), "links[0].remove();", ""),
        (Link("a") + Link("b"), "sheetOf(links[0]).disabled = true;", "b"),
        (Style("a") + Style("b") + Style("c", more: "disabled"), "styles[1].disabled = true;", "ac"),
    ];

    [Theory]
    [MemberData(nameof(Pages))]
    public void TheSameSheetsAreOnAsInABrowser(string head, string script, string on)
    {
        // The styles are resolved before, too, so that none of them can be left from then.
        using var page = new ComponentPage(Boxes, head: head, script: Helpers + "on();" + script);

        Assert.Equal(on, page.Ask("on()"));
        Assert.Equal(on, OnInMarkup(page.Rendered));
    }

    /// <summary>The page with the frame has a set of its own, of another title.</summary>
    [Theory]
    [InlineData("srcdoc", "srcdoc")]
    [InlineData("src", "data-broiler-frame-document")]
    public void TheSameSheetsAreOnInAFrame(string attribute, string rendered)
    {
        foreach (var (head, script, on) in Frames)
        {
            using var page = new ComponentPage(
                Frame(attribute, $"<head>{head}</head><body>{Boxes}<script>{Helpers}on();{script}parent.postMessage(on(), '*');</script></body>"),
                head: Link("a", Blue), script: "addEventListener('message', function (e) { note(e.data); });");

            Assert.Equal(on, page.Notes());
            Assert.Equal(on, OnInMarkup(FrameIn(page.Rendered).GetAttribute(rendered)));
        }
    }

    /// <summary>
    /// The renderer loads a frame that no script has changed from its address. A title is no reason to give it the document instead.
    /// </summary>
    [Fact]
    public void AFrameWithSetsThatNobodyTouchedIsLeftToTheRenderer()
    {
        using var page = new ComponentPage(Frame("src", $"<head>{Three}{Style("a", Blue)}</head><body>{Boxes}</body>"));

        Assert.Null(FrameIn(page.Rendered).GetAttribute("data-broiler-frame-document"));
    }

    /// <summary>A sheet in a component is in no set, whatever title it has.</summary>
    [Fact]
    public void ATitleInAComponentMeansNothing()
    {
        const string sheets = "<style title=\"One\">:host { display: flex }</style><style title=\"Two\">:host { color: rgb(1, 2, 3) }</style>";
        using var page = new ComponentPage($"<div id=\"d\">{ComponentPage.Tree(sheets)}</div>", head: Style("a", Default));

        Assert.Equal("flex rgb(1, 2, 3)", page.Ask("getComputedStyle($('d')).display + ' ' + getComputedStyle($('d')).color"));
        Assert.DoesNotContain("title=", page.Rendered);
        Assert.DoesNotContain("disabled", page.Rendered);
    }

    /// <summary>What the renderer is told is not for the page's scripts to see.</summary>
    [Fact]
    public void ThePageKeepsItsOwnMarkup()
    {
        using var page = new ComponentPage(Boxes, head: Three + Style("c", Blue), script: Helpers);
        var authored = page.Ask("head.innerHTML");

        Assert.Equal("a", OnInMarkup(page.Rendered));
        Assert.Equal(authored, page.Ask("head.innerHTML"));
        Assert.Equal("false false", page.Ask("links[1].disabled + ' ' + styles[0].disabled"));
        Assert.Equal("true false", page.Do("styles[0].disabled = true;").Ask("styles[0].disabled + ' ' + styles[0].hasAttribute('disabled')"));
    }

    /// <summary>A sheet that a script has turned off stays in the list, where the script finds it to turn it on again.</summary>
    [Fact]
    public void ASheetThatIsTurnedOffStaysInTheList()
    {
        using var page = new ComponentPage(Boxes, head: Link("a") + Style("b"), script: Helpers);

        Assert.Equal("2", page.Do("sheetOf(links[0]).disabled = styles[0].disabled = true;").Ask("document.styleSheets.length"));
        Assert.Equal("1", page.Do("links[0].disabled = true;").Ask("document.styleSheets.length"));
    }

    /// <summary>Turning a sheet on or off leaves nothing in the document, and still the window has to be drawn again.</summary>
    [Fact]
    public void AHostIsToldToDrawThePageAgain()
    {
        using var page = new ComponentPage(Boxes, head: Link("a") + Style("b"), script: Helpers);

        foreach (var change in new[] { "sheetOf(links[0]).disabled = true;", "styles[0].disabled = true;", "styles[0].disabled = false;" })
        {
            var drawn = page.RenderVersion;
            Assert.NotEqual(drawn, page.Do(change).RenderVersion);
        }
    }

    /// <summary>The rules for a view transition are looked for in the sheets directly, and only in those that are on.</summary>
    [Theory]
    [InlineData(Default, "", true)]
    [InlineData(Blue, "", false)]
    [InlineData(null, "styles[1].disabled = true;", false)]
    public void ASheetThatIsOffHasNoSayInAViewTransition(string? title, string script, bool applies)
    {
        var sheets = Style("a", Default) + $"<style{Title(title)}>html:active-view-transition #b {{ color: rgb(1, 2, 3) }}</style>";
        using var page = new ComponentPage(Boxes, head: sheets, script: Helpers + script + "document.startViewTransition(function () {});");

        Assert.Equal(applies, page.Rendered.Contains("<div id=\"b\" style=\"color: rgb(1, 2, 3)", StringComparison.Ordinal));
    }

    /// <summary>A bridge that is given another page has nothing left of the sets of the one before.</summary>
    [Fact]
    public void AnotherPageHasItsOwnPreferredSet()
    {
        var engine = new ScriptEngine(new OneBridge());
        using var first = engine.ExecuteInteractive([";"], [], $"<html><head>{Style("a", "A")}</head><body>{Boxes}</body></html>", "https://example.test/a")!;
        Assert.Equal("a", OnInMarkup(first.CurrentHtml()));

        using var second = engine.ExecuteInteractive([";"], [], $"<html><head>{Style("b", "B")}{Style("c", "C")}</head><body>{Boxes}</body></html>", "https://example.test/b")!;
        Assert.Equal("b", OnInMarkup(second.CurrentHtml()));
    }

    private sealed class OneBridge : Dom.IDomBridgeRuntimeFactory
    {
        private readonly DomBridge _bridge = new();

        public Dom.IDomBridgeRuntime Create() => _bridge;
    }

    private static string Link(string name, string? title = null, string rel = "stylesheet", string more = "") =>
        $"<link rel=\"{rel}\"{Title(title)} href=\"data:text/css,{Uri.EscapeDataString(Css(name))}\" {more}>";

    private static string Style(string name, string? title = null, string more = "") => $"<style{Title(title)} {more}>{Css(name)}</style>";

    private static string Title(string? title) => title is null ? "" : $" title=\"{title}\"";

    private static string Css(string name) => $"#{name}{{display:flex}}";

    private static string DefaultStyle(string set) => $"<meta http-equiv=\"default-style\" content=\"{set}\">";

    /// <summary>What a style switcher does: it turns off all sheets that have a title, and then on again those of one set.</summary>
    private static string Switch(string set) =>
        $"document.querySelectorAll('link, style').forEach(function (e) {{ if (e.title) {{ e.disabled = true; if (e.title === '{set}') e.disabled = false; }} }});";

    private static string Frame(string attribute, string document) => attribute == "srcdoc"
        ? $"<iframe id=\"f\" srcdoc=\"{System.Net.WebUtility.HtmlEncode("<!DOCTYPE html>" + document)}\"></iframe>"
        : $"<iframe id=\"f\" src=\"data:text/html,{Uri.EscapeDataString("<!DOCTYPE html>" + document)}\"></iframe>";

    private static DomElement FrameIn(string html) => HtmlDocumentParser.ParseDocument(html).Document.GetElementById("f")!;

    /// <summary>
    /// The sheets that are on to a reader of <paramref name="html"/> who does not know what a title or an alternate means. It fails if
    /// one that does would have to think about it.
    /// </summary>
    private static string OnInMarkup(string? html)
    {
        Assert.NotNull(html);
        var on = new SortedSet<char>();
        foreach (var sheet in HtmlDocumentParser.ParseDocument(html!).Document.Descendants().OfType<DomElement>().Where(static e => e.LocalName is "link" or "style"))
        {
            var rel = sheet.LocalName == "link" ? sheet.GetAttribute("rel") ?? "" : "stylesheet";
            if (!rel.Contains("stylesheet", StringComparison.Ordinal) || sheet.GetAttribute("disabled") is not null)
                continue;

            Assert.Equal("stylesheet", rel);
            Assert.True(string.IsNullOrEmpty(sheet.GetAttribute("title")), sheet.GetAttribute("title"));
            var css = sheet.LocalName == "link" ? Uri.UnescapeDataString(sheet.GetAttribute("href")!) : sheet.TextContent;
            foreach (var name in "abc".Where(name => css.Contains(Css(name.ToString()), StringComparison.Ordinal)))
                on.Add(name);
        }

        return string.Concat(on);
    }
}
