using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>style.sheet</c> and <c>link.sheet</c>: the object that <c>document.styleSheets</c> has for the element, or <c>null</c> if it
/// has no sheet.
/// </summary>
/// <remarks>
/// <para>
/// Both were undefined. Libraries that keep styles in scripts insert their rules through them: the pages of JSS, Aphrodite and
/// Stitches threw, and those of Fluent UI, Fela and Griffel had no styles.
/// </para>
/// <para>
/// What is expected was measured in Chromium. There a linked sheet is <c>null</c> until it has been loaded, and is not in the list
/// either. The bridge loads it when it is asked for.
/// </para>
/// </remarks>
public class SheetOfElementTests
{
    private const string Style = "<style id=\"s\">#a{display:flex}</style>", Link = "<link id=\"s\" rel=\"stylesheet\" href=\"/a.css\">";

    /// <summary>
    /// <c>where(e)</c> is the place of the sheet of <c>e</c> in <c>document.styleSheets</c>, and -1 if it is not in there.
    /// </summary>
    private const string Helpers =
        "var s = document.getElementById('s'), head = document.head;" +
        "function where(e) { return e.sheet && typeof e.sheet === 'object' ? [].indexOf.call(document.styleSheets, e.sheet) : String(e.sheet); }" +
        "function applies() { return getComputedStyle(document.getElementById('a')).display === 'flex'; }" +
        "function box(html) { var e = document.createElement('div'); e.innerHTML = html; document.body.append(e); return e; }";

    /// <summary>What a page has in its head, a function of its script, and what that returns.</summary>
    public static TheoryData<string, string, string> Pages => new()
    {
        // The same object each time, whose owner is the element.
        { Style, "return [where(s), s.sheet === s.sheet, s.sheet.ownerNode === s, s.sheet.cssRules.length, s.sheet.href === null];", "0,true,true,1,true" },
        { Link, "return [where(s), s.sheet === s.sheet, s.sheet.ownerNode === s, s.sheet.cssRules.length, s.sheet.href === s.href];", "0,true,true,1,true" },
        { "<style></style>" + Link + "<style></style>", "return [].map.call(head.children, where);", "0,1,2" },
        { Style, "var was = s.sheet; s.sheet = 5; return s.sheet === was;", "true" },
        { Style, "var c = s.cloneNode(true), was = where(c); head.append(c); return [was, where(c), where(s)];", "null,1,0" },
        { "", "return ['style', 'link', 'div', 'script'].map(function (tag) { return 'sheet' in document.createElement(tag); });", "true,true,false,false" },

        // From when the element comes into a document until it leaves it.
        { "", "var e = document.createElement('style'), was = where(e); head.append(e); return [was, where(e), e.sheet.cssRules.length];", "null,0,0" },
        { "", "var e = box('<p><style>#a{display:flex}</style></p>').querySelector('style'); return [where(e), applies()];", "0,true" },
        { Style, "s.remove(); return where(s);", "null" },
        { Link, "s.remove(); return where(s);", "null" },
        { "", "var b = box('<p>' + '<style></style>' + '</p>'), e = b.querySelector('style'); b.remove(); return where(e);", "null" },
        { "", "var f = document.createDocumentFragment(); f.append(document.createElement('style')); return where(f.firstChild);", "null" },
        { "<template><style></style></template>", "return where(document.querySelector('template').content.firstChild);", "null" },
        { "", "var d = document.implementation.createHTMLDocument(''); d.head.innerHTML = '<style></style>'; return d.head.firstChild.sheet === d.styleSheets[0];", "true" },
        { "", "var e = box('<svg><style>#a{display:flex}</style></svg>').querySelector('style'); return [where(e), applies()];", "0,true" },

        // One in a component is in no list.
        { "", "var t = document.getElementById('a').attachShadow({ mode: 'open' }); t.innerHTML = '<style>:host{display:flex}</style>'; var e = t.firstChild, was = applies(); e.sheet.deleteRule(0); return [where(e), e.sheet.ownerNode === e, was, applies()];", "-1,true,true,false" },

        // It is there as well when it does not apply.
        { Style, "s.sheet.disabled = true; return [where(s), s.disabled, applies()];", "0,true,false" },
        { "<style id=\"s\" media=\"print\">#a{display:flex}</style>", "return [where(s), applies()];", "0,false" },
        { "<style title=\"A\"></style><style id=\"s\" title=\"B\">#a{display:flex}</style>", "return [where(s), applies()];", "1,false" },
        { "<link id=\"s\" rel=\"stylesheet\" href=\"/missing.css\">", "return [where(s), s.sheet.cssRules.length];", "0,0" },

        // A link that has none.
        { Link, "s.disabled = true; return where(s);", "null" },
        { "<link id=\"s\" rel=\"stylesheet\" href=\"/a.css\" disabled>", "return [where(s), document.styleSheets.length];", "null,0" },
        { "<link id=\"s\" rel=\"icon\" href=\"/a.css\">", "return where(s);", "null" },
        { "<link id=\"s\" rel=\"stylesheet\">", "return where(s);", "null" },
        { "<link id=\"s\" rel=\"stylesheet\" href=\"\">", "return [where(s), document.styleSheets.length];", "null,0" },
        { "<link id=\"s\" rel=\"stylesheet\" href=\" \">", "return [where(s), document.styleSheets.length];", "null,0" },
    };

    [Theory]
    [MemberData(nameof(Pages))]
    public void ItIsTheOneInTheList(string head, string script, string expected)
    {
        using var server = Server();
        using var session = Start(server, head, $"tell(String((function () {{ {script} }})()));");

        Assert.Equal(expected, PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>The way that libraries take. The renderer gets the rule, too.</summary>
    [Fact]
    public void ARuleThatIsInsertedThroughItApplies()
    {
        using var server = Server();
        using var session = Start(server, "",
            "var e = document.createElement('style'); e.id = 'made'; e.append(''); head.append(e); e.sheet.insertRule('#a{display:flex}', e.sheet.cssRules.length); tell(applies());");

        Assert.Equal("true", PageProbe.OutOf(session.CurrentHtml()));
        Assert.Matches(@"^#a \{\s*display: flex;\s*\}$", PageProbe.StyleTextOf(session.CurrentHtml(), "made"));
    }

    /// <summary>In a frame it is the one in the frame's list, for the frame's own script as for the page's.</summary>
    [Fact]
    public void AFrameHasItsOwn()
    {
        const string frame =
            "<style id='s'></style><p id='a'></p><script>var e = document.getElementById('s'); e.sheet.insertRule('#a{display:flex}', 0);" +
            "parent.said = [e.sheet === document.styleSheets[0], getComputedStyle(document.getElementById('a')).display];</script>";
        using var server = Server();
        using var session = Start(server, "",
            "addEventListener('load', function () { var d = document.getElementById('f').contentDocument, e = d.getElementById('s');" +
            "tell(said.concat(e.sheet === d.styleSheets[0], e.sheet.cssRules.length, where(e))); });",
            $"<iframe id=\"f\" srcdoc=\"{frame}\"></iframe>");

        Assert.Equal("true,flex,true,1,-1", PageProbe.OutOf(session.CurrentHtml()));
    }

    private static LoopbackStyleServer Server() => new(new Dictionary<string, string> { ["/a.css"] = "#a{display:flex}" });

    private static InteractiveSession Start(LoopbackStyleServer server, string head, string script, string body = "")
    {
        var session = new ScriptEngine().ExecuteInteractive(
            [$"{Helpers} function tell(text) {{ document.getElementById('out').textContent = text; }} try {{ {script} }} catch (e) {{ tell('threw ' + e); }}"], [],
            $"<!DOCTYPE html><html><head>{head}</head><body><p id=\"a\"></p>{body}<div id=\"out\"></div></body></html>",
            server.PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }
}
