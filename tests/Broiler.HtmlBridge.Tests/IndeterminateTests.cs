using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// An input's <c>indeterminate</c>, which a script sets on a checkbox that stands for some of what it checks,
/// and <c>:indeterminate</c>, which matches it.
/// </summary>
/// <remarks>
/// The property did not exist: setting it made one of the page's own, and the selector never matched. It is a
/// switch of its own, which no attribute reflects: only a script turns it on, and a click on the checkbox
/// turns it off, and on again if a listener cancels the click. <c>checked</c>, <c>type</c>, a reset and leaving
/// the document do not touch it, and a clone has it too. Every expectation is Chromium's.
/// </remarks>
public class IndeterminateTests
{
    private const string PageUrl = "https://example.test/indeterminate";

    private const string Style =
        "input:indeterminate { color: rgb(1, 1, 1) } input:indeterminate + label { color: rgb(2, 2, 2) } " +
        "input:checked { background-color: rgb(3, 3, 3) }";

    /// <summary><c>st</c>: whether it is checked and indeterminate, and matches <c>:indeterminate</c> and <c>:checked</c>.</summary>
    private const string Helpers = """
        function $(selector) { return document.querySelector(selector); }
        function st(input) {
          return [input.checked, input.indeterminate, input.matches(':indeterminate'), input.matches(':checked')]
            .map(function (answer) { return answer === true ? 'T' : answer === false ? 'f' : String(answer); }).join('');
        }
        """;

    [Theory]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "return st($('#c'))",
        "ffff")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; const a = st(c); c.indeterminate = false; return a + ' ' + st(c)",
        "fTTf ffff")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'), out = []; for (const v of ['x', '', 0, 1, null, undefined, {}]) { c.indeterminate = v; out.push(c.indeterminate); } return out.join(' ')",
        "true false false true false false true")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'), s = () => getComputedStyle(c).color.match(/\\d+/)[0] + getComputedStyle($('#l')).color.match(/\\d+/)[0]; const a = s(); c.indeterminate = true; const b = s(); c.indeterminate = false; return a + ' ' + b + ' ' + s()",
        "00 12 00")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.checked = true; c.indeterminate = true; const a = st(c) + getComputedStyle(c).backgroundColor.match(/\\d+/)[0]; c.checked = false; return a + ' ' + st(c)",
        "TTTf0 fTTf")]
    [InlineData(
        "<form id=f><input type=checkbox id=c><input type=checkbox id=d checked><button type=button>b</button></form>",
        "$('#d').indeterminate = true; return [...document.querySelectorAll(':indeterminate')].map(e => e.id).join(' ') + '|' + [...document.querySelectorAll('input:not(:indeterminate)')].map(e => e.id).join(' ')",
        "d|c")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; const seen = []; for (const t of ['click', 'input', 'change']) c.addEventListener(t, () => seen.push(t + ' ' + st(c))); c.click(); return seen.join(', ') + ' after ' + st(c)",
        "click TffT, input TffT, change TffT after TffT")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; const seen = []; c.addEventListener('click', e => { seen.push(st(c)); e.preventDefault(); }); c.click(); return seen.join() + ' after ' + st(c)",
        "TffT after fTTf")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.addEventListener('click', e => { c.indeterminate = true; e.preventDefault(); }); c.click(); return st(c)",
        "ffff")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; c.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true })); return st(c)",
        "TffT")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; $('#l').click(); return st(c)",
        "TffT")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.disabled = true; c.indeterminate = true; c.click(); return st(c)",
        "fTTf")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; c.checked = true; return st(c)",
        "TTTf")]
    [InlineData(
        "<form id=f><input type=checkbox id=c><input type=checkbox id=d checked><button type=button>b</button></form>",
        "const c = $('#c'), d = $('#d'); c.indeterminate = d.indeterminate = true; d.checked = false; $('#f').reset(); return st(c) + ' ' + st(d)",
        "fTTf TTTf")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.checked = true; c.indeterminate = true; const k = c.cloneNode(true); return st(k) + ' ' + st(document.importNode(c, true))",
        "TTTf TTTf")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'); c.indeterminate = true; c.type = 'text'; const a = st(c); c.type = 'checkbox'; return a + ' ' + st(c)",
        "fTff fTTf")]
    [InlineData(
        "<input id=c>",
        "const c = $('#c'); c.indeterminate = true; return st(c)",
        "fTff")]
    [InlineData(
        "<input type=radio id=c>",
        "const c = $('#c'); const a = st(c); c.indeterminate = true; const b = st(c); c.click(); return a + ' ' + b + ' ' + st(c)",
        "ffTf fTTf TTfT")]
    [InlineData(
        "<input type=radio name=g id=c><input type=radio name=g id=d checked>",
        "const c = $('#c'); c.indeterminate = true; c.click(); return st(c) + ' ' + c.indeterminate",
        "TTfT true")]
    [InlineData(
        "<form id=f><input type=checkbox name=c id=c checked><input type=checkbox name=d id=d></form>",
        "$('#c').indeterminate = $('#d').indeterminate = true; return [...new FormData($('#f'))].join(';')",
        "c,on")]
    [InlineData(
        "<input type=checkbox id=c><label for=c id=l>x</label>",
        "const c = $('#c'), p = c.parentNode; c.indeterminate = true; c.remove(); const a = st(c); p.append(c); return a + ' ' + st(c)",
        "fTTf fTTf")]
    [InlineData(
        "<p id=p><input type=checkbox id=c><label for=c id=l>x</label></p>",
        "const a = !!document.querySelector('p:has(:indeterminate)'); $('#c').indeterminate = true; return a + ' ' + !!document.querySelector('p:has(:indeterminate)') + ' ' + !!$('#c').closest(':indeterminate')",
        "false true true")]
    public void ItIsASwitchOfItsOwn(string body, string script, string expected) =>
        Assert.Equal(expected, PageProbe.RunGuarded(
            $"<html><head><style>{Style}</style></head><body>{body}<div id=\"out\"></div></body></html>",
            PageUrl, Helpers, $"(function () {{ {script} }})()"));

    /// <summary>Only an input has it.</summary>
    [Fact]
    public void NothingElseHasIt() =>
        Assert.Equal("true false false", PageProbe.RunAgainst(
            "<html><body><input><button></button><select></select><div id=\"out\"></div></body></html>", PageUrl,
            "['input', 'button', 'select'].map(function (name) { return 'indeterminate' in document.querySelector(name); }).join(' ')"));

    /// <summary>A user's click turns it off as a script's does.</summary>
    [Fact]
    public void AUsersClickTurnsItOff()
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredBoxLayoutView(new Dictionary<string, System.Drawing.RectangleF>
            {
                ["a"] = new(0, 0, 20, 20),
                ["b"] = new(0, 40, 20, 20),
            }),
        }));

        using var session = engine.ExecuteInteractive(
            [Helpers + "$('#a').indeterminate = $('#b').indeterminate = true;" +
             "$('#b').addEventListener('click', function (e) { e.preventDefault(); });"],
            [],
            "<html><body><input type=\"checkbox\" id=\"a\"><input type=\"checkbox\" id=\"b\"><div id=\"out\"></div></body></html>",
            PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        foreach (var y in new[] { 10, 50 })
        {
            session.DispatchPointer(new PointerInput(PointerInputKind.Down, 10, y) { Buttons = 1 });
            session.DispatchPointer(new PointerInput(PointerInputKind.Up, 10, y));
        }

        session.RunJavaScriptUrl("javascript:void($('#out').textContent = st($('#a')) + ' ' + st($('#b')))");
        Assert.Equal("TffT fTTf", PageProbe.OutOf(session.SettleLoadWindow()));
    }
}
