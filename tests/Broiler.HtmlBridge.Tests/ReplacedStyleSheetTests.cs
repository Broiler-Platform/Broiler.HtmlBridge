using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An element that gets another style sheet, such as a link with another <c>href</c>: <c>getComputedStyle</c> and
/// <c>document.styleSheets</c> go by the new one, and what a script did to the one before is not done to it.
/// </summary>
/// <remarks>
/// <para>
/// A linked sheet that had been read once stayed what it was, whatever address its link got. The renderer loads a sheet from its
/// address itself, so the page looked right, and a script that asked for a colour after switching the theme was told the old one.
/// </para>
/// <para>
/// The sheet <c>a</c> makes a flex box of the element <c>a</c>, and so on, so an expectation is the list of the sheets that apply.
/// Chromium gives the same once the new sheet has been loaded. The bridge loads it when it is asked for.
/// </para>
/// </remarks>
public class ReplacedStyleSheetTests
{
    private const string Link = "<link id=\"l\" rel=\"stylesheet\" href=\"/a.css\">", Style = "<style id=\"s\">#a{display:flex}</style>";

    /// <summary>
    /// <c>on()</c> lists the sheets that apply, and <c>rules()</c> the selectors in <c>document.styleSheets</c>. <c>edit</c> puts
    /// another rule into the sheet of an element, for <c>c</c>.
    /// </summary>
    private const string Helpers =
        "var l = document.getElementById('l'), s = document.getElementById('s'), head = document.head;" +
        "function on() { return ['a', 'b', 'c'].filter(function (id) { return getComputedStyle(document.getElementById(id)).display === 'flex'; }).join(''); }" +
        "function sheetOf(owner) { return [].filter.call(document.styleSheets, function (sheet) { return sheet.ownerNode === owner; })[0]; }" +
        "function selectors(sheet) { try { return [].map.call(sheet.cssRules, function (rule) { return rule.selectorText; }).join(' '); } catch (e) { return e.name; } }" +
        "function rules() { return [].map.call(document.styleSheets, selectors).join('|'); }" +
        "function edit(owner) { sheetOf(owner).insertRule('#c{display:flex}', 0); if (on().indexOf('c') < 0) throw new Error('The rule does not apply.'); }" +
        "function box(html) { var e = document.createElement('div'); e.innerHTML = html; document.body.append(e); on(); return e; }";

    /// <summary>What a page has in its head, what its script does, and the sheets that apply then, with the rules in them.</summary>
    public static TheoryData<string, string, string, string> Pages => new()
    {
        // Another address, however the link gets it.
        { Link, "l.href = '/b.css';", "b", "#b" },
        { Link, "l.setAttribute('href', '/b.css');", "b", "#b" },
        { Link, "l.getAttributeNode('href').value = '/b.css';", "b", "#b" },
        { Link, "l.removeAttribute('href'); on(); l.href = '/b.css';", "b", "#b" },
        { Link, "l.href = '/b.css'; on(); l.href = '/a.css';", "a", "#a" },
        { Link + "<link id=\"m\" rel=\"stylesheet\" href=\"/b.css\">", "l.href = '/c.css'; document.getElementById('m').href = '/a.css';", "ac", "#c|#a" },
        { "", "var d = box('<link rel=\"stylesheet\" href=\"/a.css\">'); d.firstChild.href = '/b.css';", "b", "#b" },

        // And none, or one with nothing behind it.
        { Link, "l.removeAttribute('href');", "", "" },
        { Link, "l.href = '/missing.css';", "", "" },

        // While the link has no sheet.
        { Link, "l.remove(); l.href = '/b.css'; head.append(l);", "b", "#b" },
        { Link, "l.disabled = true; l.href = '/b.css'; l.disabled = false;", "b", "#b" },
        { Link, "l.rel = 'other'; l.href = '/b.css'; l.rel = 'stylesheet';", "b", "#b" },
        { Link, "var c = l.cloneNode(); c.href = '/b.css'; head.append(c);", "ab", "#a|#b" },

        // What a script has put into a sheet goes with it, also if the next one is from the same address.
        { Link, "edit(l); l.href = '/b.css';", "b", "#b" },
        { Link, "edit(l); l.disabled = true; l.disabled = false;", "a", "#a" },
        { Link, "edit(l); l.rel = 'other'; l.rel = 'stylesheet';", "a", "#a" },
        { Link, "edit(l); l.remove(); head.append(l);", "a", "#a" },
        { Link, "edit(l); l.replaceWith(l.cloneNode());", "a", "#a" },
        { Link, "edit(l); head.appendChild(l.cloneNode()); l.remove();", "a", "#a" },
        { Link, "sheetOf(l).disabled = true; l.rel = 'other'; l.rel = 'stylesheet';", "a", "#a" },
        { Style, "edit(s); s.textContent = '#b{display:flex}';", "b", "#b" },
        { Style, "edit(s); s.append('#b{display:flex}');", "ab", "#a #b" },
        { Style, "edit(s); s.replaceChildren(s.textContent);", "a", "#a" },
        { Style, "edit(s); s.remove(); head.append(s);", "a", "#a" },
        { Style, "edit(s); document.body.append(s);", "a", "#a" },
        { Style, "edit(s); s.replaceWith(s.cloneNode(true));", "a", "#a" },
        { Style, "sheetOf(s).deleteRule(0); on(); s.remove(); head.append(s);", "a", "#a" },
        { Style, "s.disabled = true; s.remove(); if (s.disabled) head.append(s);", "", "" },
        { "", "var d = box('<p><style>#b{display:flex}</style></p>'); edit(d.querySelector('style')); document.body.prepend(d);", "b", "#b" },
        { Style, "edit(s); document.body.moveBefore(s, null);", "a", "#a" },
        { "", "var h = document.getElementById('a'), r = h.attachShadow({ mode: 'open' }); r.innerHTML = '<style>:host{display:flex}</style>'; r.firstChild.disabled = true; on(); document.body.append(h);", "a", "" },

        // It stays if nothing gives the element another sheet.
        { Link, "edit(l); l.href = '/a.css'; l.rel = 'stylesheet';", "ac", "#c #a" },
        { Link, "edit(l); l.media = 'all'; l.title = 'x'; l.setAttribute('data-x', '');", "ac", "#c #a" },
        { Link, "edit(l); var b = document.createElement('base'); b.href = '/other/'; head.prepend(b); l.setAttribute('href', '/a.css');", "ac", "#c #a" },
        { Link, "edit(l); document.body.moveBefore(l, null);", "ac", "#c #a" },
        { $"<x-m id=\"m\">{Link}</x-m>", "edit(l); var x = box(''); document.body.append(x); customElements.define('x-m', class extends HTMLElement { disconnectedCallback() { document.body.moveBefore(x, null); } }); head.moveBefore(document.getElementById('m'), null);", "ac", "#c #a" },
        { Style, "edit(s); s.media = 'all'; s.id = 'x';", "ac", "#c #a" },
        { Style, "edit(s); head.prepend(document.createElement('style')); head.append('text');", "ac", "|#c #a" },
        { "<style id=\"s\"></style>", "edit(s); s.textContent = ''; s.innerHTML = '';", "c", "#c" },
    };

    [Theory]
    [MemberData(nameof(Pages))]
    public void ThePageGoesByTheNewSheet(string head, string script, string on, string rules)
    {
        using var server = Server();
        // The styles are resolved before, too: that is when the old sheet is read.
        using var session = Start(server, head, $"on(); {script} setTimeout(function () {{ tell(on() + ' ' + rules()); }}, 0);");

        Assert.Equal($"{on} {rules}", PageProbe.OutOf(session.CurrentHtml(), decode: true));

        // The renderer is told what a script has put into a <style>, and must not be told any longer.
        if (head.Contains("<style", StringComparison.Ordinal))
            Assert.Equal(on.Contains('c'), session.CurrentHtml().Contains("#c", StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether a page may read the rules of a sheet goes with the sheet. Otherwise a link could be pointed at another site's after
    /// one of the page's own.
    /// </summary>
    [Fact]
    public void ThePageCanReadTheRulesIfTheNewSheetIsItsOwn()
    {
        using var server = Server();
        using var other = Server();
        using var session = Start(server, Link,
            "function look() { return on() + ' ' + selectors(sheetOf(l)); }" +
            $"tell([look()].concat(['{other.Origin}/b.css', '/missing.css', '/c.css'].map(function (href) {{ l.href = href; return look(); }})).join(', '));");

        Assert.Equal("a #a, b SecurityError,  , c #c", PageProbe.OutOf(session.CurrentHtml(), decode: true));
    }

    /// <summary>A sheet has its own object in <c>document.styleSheets</c>, by which a script can tell that it is another one.</summary>
    [Fact]
    public void TheNewSheetIsAnotherObject()
    {
        using var server = Server();
        using var session = Start(server, Link,
            "var first = sheetOf(l); l.href = '/a.css'; var same = sheetOf(l) === first; l.href = '/b.css'; var second = sheetOf(l);" +
            "tell(same + ' ' + (second === first) + ' ' + (sheetOf(l) === second));");

        Assert.Equal("true false true", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>The text of a sheet stays known by its address, so switching to and fro does not ask for it again.</summary>
    [Fact]
    public void EachSheetIsAskedForOnce()
    {
        using var server = Server();
        using var session = Start(server, Link,
            "for (var i = 0; i < 3; i++) { l.href = '/b.css'; on(); l.href = '/a.css'; on(); l.remove(); head.append(l); on(); } tell(on());");

        Assert.Equal("a", PageProbe.OutOf(session.CurrentHtml()));
        Assert.Equal((1, 1), (server.RequestCount("/a.css"), server.RequestCount("/b.css")));
    }

    /// <summary>The same in a frame, whether its own script gives the link another address or the page's.</summary>
    [Fact]
    public void AFrameGoesByTheNewSheet()
    {
        const string frame =
            "<link id='l' rel='stylesheet' href='/a.css'><p id='a'></p><p id='b'></p><p id='c'></p><script>" +
            "function on() { return ['a', 'b', 'c'].filter(function (id) { return getComputedStyle(document.getElementById(id)).display === 'flex'; }).join(''); }" +
            "var was = on(); document.getElementById('l').setAttribute('href', '/b.css'); parent.said = was + ' ' + on();</script>";
        using var server = Server();
        using var session = Start(server, "",
            "addEventListener('load', function () { var w = document.getElementById('f').contentWindow, d = w.document; d.getElementById('l').href = '/c.css';" +
            "tell(said + ' ' + ['a', 'b', 'c'].filter(function (id) { return w.getComputedStyle(d.getElementById(id)).display === 'flex'; }).join('')); });",
            $"<iframe id=\"f\" srcdoc=\"{frame}\"></iframe>");

        Assert.Equal("a b c", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>How an element gives up a sheet with the rule <c>#a</c>, and the sheets that apply then.</summary>
    public static TheoryData<string, string, string> Replacements => new()
    {
        { Link, "l.href = '/b.css';", "b" },
        { Link, "l.disabled = true;", "" },
        { Link, "l.disabled = true; l.disabled = false;", "a" },
        { Link, "l.rel = 'other';", "" },
        { Link, "l.remove();", "" },
        { Link, "document.body.append(l);", "a" },
        { Style, "s.textContent = '#b{display:flex}';", "b" },
        { Style, "s.firstChild.data = '#b{display:flex}';", "b" },
        { Style, "s.append('#b{display:flex}');", "ab" },
        { Style, "s.remove();", "" },
        { Style, "document.body.append(s);", "a" },
        { $"<x-box>{Style}</x-box>", "document.body.append(document.querySelector('x-box'));", "a" },
    };

    /// <summary>
    /// A script that still has the old sheet has one of its own then. It has no owner, keeps its rules and its address, and nothing
    /// that is done to it is done to the page. It used to stand for the new one.
    /// </summary>
    [Theory]
    [MemberData(nameof(Replacements))]
    public void WhatIsDoneToTheOldSheetIsNotDoneToThePage(string head, string replace, string on)
    {
        using var server = Server();
        using var session = Start(server, head,
            $"var old = document.styleSheets[0], href = old.href, list = old.cssRules, rule = list[0]; on(); {replace} setTimeout(function () {{" +
            "var was = on() + rules(); old.insertRule('#c{display:flex}', 1); rule.style.display = 'grid'; old.disabled = true;" +
            "tell([on(), was === on() + rules(), old.ownerNode, old.href === href, list === old.cssRules, selectors(old), list[0].style.display, old.disabled].join('|')); }, 0);");

        Assert.Equal($"{on}|true||true|true|#a #c|grid|true", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>What was done to it before stays with it, and is not done to the next one.</summary>
    [Theory]
    [MemberData(nameof(Replacements))]
    public void TheOldSheetKeepsWhatWasDoneToIt(string head, string replace, string on)
    {
        using var server = Server();
        using var session = Start(server, head,
            $"var old = document.styleSheets[0]; old.insertRule('#c{{display:flex}}', 1); old.disabled = true; on(); {replace} setTimeout(function () {{" +
            "tell([on(), selectors(old), old.disabled, [].map.call(document.styleSheets, function (sheet) { return sheet.disabled; })].join('|')); }, 0);");

        Assert.Equal($"{on}|#a #c|true|{(on.Length == 0 ? "" : "false")}", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>It has its rules also if nobody has asked for them before, and the new one is another object then, too.</summary>
    [Theory]
    [MemberData(nameof(Replacements))]
    public void TheRulesOfTheOldSheetCanStillBeRead(string head, string replace, string on)
    {
        using var server = Server();
        using var session = Start(server, head,
            $"var old = document.styleSheets[0]; {replace} setTimeout(function () {{ tell([document.styleSheets[0] === old, selectors(old), on()].join('|')); }}, 0);");

        Assert.Equal($"false|#a|{on}", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>Nor does the next sheet of a link change whether the page may read the rules of the one before.</summary>
    [Fact]
    public void TheOldSheetStaysReadableOrNot()
    {
        using var server = Server();
        using var other = Server();
        using var session = Start(server, Link,
            $"var sheets = [sheetOf(l)]; ['{other.Origin}/b.css', '/c.css'].forEach(function (href) {{ l.href = href; sheets.push(sheetOf(l)); }});" +
            "tell(sheets.map(selectors).join(', '));");

        Assert.Equal("#a, SecurityError, #c", PageProbe.OutOf(session.CurrentHtml()));
    }

    /// <summary>The <c>href</c> of a sheet is where it came from, whatever the address in the link would mean by now.</summary>
    [Fact]
    public void ASheetKeepsItsAddress()
    {
        using var server = Server();
        using var session = Start(server, "<link id=\"l\" rel=\"stylesheet\" href=\"a.css\">",
            "var sheet = sheetOf(l); history.pushState(null, '', '/x/y'); var b = document.createElement('base'); b.href = '/other/'; head.append(b); tell(sheet.href);");

        Assert.Equal(server.Origin + "/a.css", PageProbe.OutOf(session.CurrentHtml()));
    }

    private static LoopbackStyleServer Server() => new(new Dictionary<string, string>
    {
        ["/a.css"] = "#a{display:flex}",
        ["/b.css"] = "#b{display:flex}",
        ["/c.css"] = "#c{display:flex}",
        ["/other/a.css"] = "#b{display:flex}",
    });

    private static InteractiveSession Start(LoopbackStyleServer server, string head, string script, string body = "")
    {
        var session = new ScriptEngine().ExecuteInteractive(
            [$"{Helpers} function tell(text) {{ document.getElementById('out').textContent = text; }} try {{ {script} }} catch (e) {{ tell('threw ' + e); }}"], [],
            $"<!DOCTYPE html><html><head>{head}</head><body><p id=\"a\"></p><p id=\"b\"></p><p id=\"c\"></p>{body}<div id=\"out\"></div></body></html>",
            server.PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }
}
