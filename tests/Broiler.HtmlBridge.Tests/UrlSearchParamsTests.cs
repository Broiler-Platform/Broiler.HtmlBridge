using System.Text.Json;

namespace Broiler.HtmlBridge.Tests;

/// <summary><c>URLSearchParams</c>: what it makes of its argument, above all of a form, and what its members do.</summary>
/// <remarks>
/// <para>
/// <b><c>new URLSearchParams(new FormData(form))</c> had the source of the FormData's methods for parameters</b>, and not the fields of
/// the form. Only what had a <c>length</c> was a list of pairs, and of any other object it took the properties. So a map was
/// empty, and an object with a field called <c>length</c> threw.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages.
/// </para>
/// </remarks>
public class UrlSearchParamsTests
{
    private const string Form =
        "<form id=\"f\"><input name=\"q\" value=\"a b&amp;c=d+e%\"><input name=\"q\" value=\"&uuml;&euro;\"><input name=\"none\" value=\"\">" +
        "<input type=\"checkbox\" name=\"c\" checked><input type=\"radio\" name=\"r\" value=\"1\"><input type=\"radio\" name=\"r\" value=\"2\" checked>" +
        "<textarea name=\"t\">one\ntwo</textarea><select name=\"s\"><option value=\"x\" selected>X</select><input name=\"off\" value=\"x\" disabled>" +
        "<button name=\"b\" value=\"go\" id=\"b\">go</button></form>";

    private const string Fields = "q=a+b%26c%3Dd%2Be%25&q=%C3%BC%E2%82%AC&none=&c=on&r=2&t=one%0Atwo&s=x";

    private const string Script =
        "var f = $('f'), p, x;" +
        "function text(v) { return String(new URLSearchParams(v)); }" +
        "function error(make) { try { make(); return 'none'; } catch (e) { return e.name; } }" +
        "function* pairs() { yield ['a', '1']; yield new Set(['b', '2 3']); }" +
        "function data() { var d = new FormData(); for (var i = 0; i < arguments.length; i += 2) d.append(arguments[i], arguments[i + 1]); return d; }";

    private static ComponentPage Page(string script = "") => new(Form, script: Script + script);

    // ── What it is made of ───────────────────────────────────────────────────

    /// <summary>The fields of a form, in their order, with the button that submits it if there is one.</summary>
    [Fact]
    public void AFormGivesItsFields()
    {
        using var page = Page();

        Assert.Equal(Fields, page.Ask("text(new FormData(f))"));
        Assert.Equal(Fields + "&b=go", page.Ask("text(new FormData(f, $('b')))"));
        Assert.Equal("a%20b&c=d+e%".Replace("%20", " "), page.Ask("new URLSearchParams(new FormData(f)).get('q')"));
    }

    /// <summary>What can be iterated over is a list of pairs.</summary>
    [Theory]
    [InlineData("data('a', '1', 'a', 'b c')", "a=1&a=b+c")]
    [InlineData("data()", "")]
    [InlineData("data('f', new File([], 'x'))", "f=%5Bobject+File%5D")]
    [InlineData("new Map([['a', 1], ['b', 'c d']])", "a=1&b=c+d")]
    [InlineData("new Set([['a', '1'], ['b', '2']])", "a=1&b=2")]
    [InlineData("pairs()", "a=1&b=2+3")]
    [InlineData("[['a', '1'], ['a', '2']]", "a=1&a=2")]
    [InlineData("new URLSearchParams('a=1&b=2')", "a=1&b=2")]
    [InlineData("Object.assign(new URLSearchParams('z=1'), { [Symbol.iterator]: pairs })", "a=1&b=2+3")]
    [InlineData("[]", "")]
    public void AListOfPairsGivesThem(string argument, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"text({argument})"));
    }

    [Fact]
    public void ACopyIsOnItsOwn()
    {
        using var page = Page("x = new URLSearchParams('a=1&b=2'); p = new URLSearchParams(x);");

        Assert.Equal("a=5&b=2&c=3 a=1&b=2", page.Ask("(p.set('a', '5'), p.append('c', '3'), [p, x].join(' '))"));
        Assert.Equal("a=5&b=2&c=3 b=2", page.Ask("(x.delete('a'), [p, x].join(' '))"));
    }

    /// <summary>Any other object gives its properties, also one that is called <c>length</c>, and the rest is a text.</summary>
    [Theory]
    [InlineData("{ a: 1, b: null, c: [1, 2] }", "a=1&b=null&c=1%2C2")]
    [InlineData("{ length: 3, q: 'x' }", "length=3&q=x")]
    [InlineData("{ 0: ['a', 'b'], length: 1 }", "0=a%2Cb&length=1")]
    [InlineData("null", "null=")]
    [InlineData("undefined", "")]
    [InlineData("5", "5=")]
    [InlineData("'?a=1&b'", "a=1&b=")]
    [InlineData("'a+b=c%20d&e=%2B'", "a+b=c+d&e=%2B")]
    public void TheRestIsARecordOrAText(string argument, string expected)
    {
        using var page = Page();

        Assert.Equal(expected, page.Ask($"text({argument})"));
    }

    /// <summary>A list of anything but pairs throws. A text is no pair, although it can be iterated over.</summary>
    [Theory]
    [InlineData("[['a']]")]
    [InlineData("[['a', 'b', 'c']]")]
    [InlineData("['ab']")]
    [InlineData("[1]")]
    [InlineData("[null]")]
    [InlineData("[{ length: 2, 0: 'a', 1: 'b' }]")]
    [InlineData("{ [Symbol.iterator]: 5 }")]
    [InlineData("[[Symbol('a'), 'b']]")]
    public void WhatIsNoPairThrows(string argument)
    {
        using var page = Page();

        Assert.Equal("TypeError", page.Ask($"error(function () {{ text({argument}); }})"));
    }

    /// <summary>
    /// Half of an emoji, which is what a field's <c>maxlength</c> can leave, does not stop a form. Escapes that are none stay as
    /// they are, next to others.
    /// </summary>
    [Fact]
    public void ATextThatIsBrokenIsMended()
    {
        using var page = Page();

        Assert.Equal("a=%EF%BF%BD&b=%F0%9F%98%80", page.Ask("text({ a: '\\ud83d', b: '\\ud83d\\ude00' })"));
        Assert.Equal("%25zz=+%25&%EF%BF%BD=%C3%BC", page.Ask("text('%zz=%20%&%FF=%C3%BC')"));
        Assert.Equal("a=*-._+%21%27%28%29%7E", page.Ask("text({ a: '*-._ !\\'()~' })"));
    }

    // ── Its members ──────────────────────────────────────────────────────────

    /// <summary><c>has()</c> and <c>delete()</c> go by the value as well, if there is one.</summary>
    [Fact]
    public void HasAndDeleteGoByTheValueToo()
    {
        using var page = Page("p = new URLSearchParams('a=1&b=2&a=3');");

        Assert.Equal("true,true,false,true,false", page.Ask("[p.has('a'), p.has('a', '3'), p.has('a', '9'), p.has('a', undefined), p.has('z')].join()"));
        Assert.Equal("a=1&b=2", page.Ask("(p.delete('a', '9'), p.delete('a', '3'), String(p))"));
        Assert.Equal("b=2", page.Ask("(p.append('a', 4), p.delete('a'), String(p))"));
    }

    /// <summary>A loop goes through the parameters as they are when it gets to them.</summary>
    [Fact]
    public void ALoopSeesWhatChanges()
    {
        using var page = Page();

        Assert.Equal("b=2", page.Ask("(p = new URLSearchParams('a=1&b=2&c=3'), function () { for (var k of p.keys()) p.delete(k); return String(p); }())"));
        Assert.Equal("b=2", page.Ask("(p = new URLSearchParams('a=1&b=2&c=3'), p.forEach(function (v, k) { p.delete(k); }), String(p))"));
        Assert.Equal("a,1;b,2", page.Ask("(p = new URLSearchParams('a=1'), x = p.entries(), p.append('b', '2'), [...x].join(';'))"));
    }

    /// <summary>It says what it is, which is how libraries such as axios know it, and shows nothing else.</summary>
    [Fact]
    public void ItSaysWhatItIs()
    {
        using var page = Page("p = new URLSearchParams('a=1');");

        Assert.Equal("[object URLSearchParams] 0 {} [object URLSearchParams Iterator]",
            page.Ask("[Object.prototype.toString.call(p), Object.keys(p).length, JSON.stringify(p), Object.prototype.toString.call(p.entries())].join(' ')"));
        Assert.Equal("append,delete,entries,forEach,get,getAll,has,keys,set,size,sort,toString,values",
            page.Ask("(x = [], function () { for (var k in p) x.push(k); return x.sort().join(); }())"));
    }

    /// <summary>
    /// The page can have functions and variables by any name. One by the name of a helper that this is made with, urlFormEncode say,
    /// was used in its place.
    /// </summary>
    [Fact]
    public void ItUsesNothingOfThePages()
    {
        using var page = Page(
            "function urlFormEncode() { return 1; } function urlMatcher() {} function urlPairOf() {} var urlText = 5, urlParse = 6, urlSerialize = 7;");

        Assert.Equal("a=b+c a=1 true https://a.test/?a=b+c", page.Ask(
            "[text({ a: 'b c' }), text([['a', 1]]), new URLSearchParams('a=1').has('a'), (x = new URL('https://a.test'), x.searchParams.append('a', 'b c'), x.href)].join(' ')"));
        Assert.Equal("urlFormEncode,urlMatcher,urlPairOf,urlParse,urlSerialize,urlText", page.Ask(
            "Object.keys(window).filter(function (name) { return /^url/i.test(name); }).sort().join()"));
    }

    [Fact]
    public void ItIsAnInterfaceLikeTheOthers()
    {
        using var page = Page();

        Assert.Equal("URL1truefalsetrue,URLSearchParams0truefalsetrue", page.Ask(
            "['URL', 'URLSearchParams'].map(function (name) { x = Object.getOwnPropertyDescriptor(window, name); return x.value.name + x.value.length + x.writable + x.enumerable + x.configurable; }).join()"));
        Assert.Equal("TypeError,TypeError", page.Ask("[error(function () { URLSearchParams('a=1'); }), error(function () { URL('https://a.test'); })].join()"));
        Assert.Equal("1,2", page.Ask(
            "[new (class extends URLSearchParams { a() { return this.get('a'); } })('a=1').a(), Reflect.construct(URLSearchParams, ['a=2']).get('a')].join()"));
    }

    /// <summary>A worker has the same one. A text with half of an emoji stopped it.</summary>
    [Fact]
    public void AWorkerHasItToo()
    {
        const string worker =
            "var p = new URLSearchParams(new Map([['a', 'b c'], ['b', '\\ud83d']]));" +
            "postMessage([String(p), p.has('a', 'b'), Object.prototype.toString.call(p), typeof urlParse].join(' '));";

        Assert.Equal("a=b+c&b=%EF%BF%BD false [object URLSearchParams] undefined",
            WorkerProbe.Answer($"new Worker('data:text/javascript,' + encodeURIComponent({JsonSerializer.Serialize(worker)}))"));
    }

    /// <summary>The parameters of an address are still written back to it.</summary>
    [Fact]
    public void AnAddressFollowsItsParameters()
    {
        using var page = Page("var u = new URL('https://a.test/b?c=1&c=2#d');");

        Assert.Equal("https://a.test/b?c=2#d", page.Ask("(u.searchParams.delete('c', '1'), u.href)"));
        Assert.Equal("https://a.test/b?c=2&e=f+g#d", page.Ask("(u.searchParams.append('e', 'f g'), u.href)"));
        Assert.Equal("https://a.test/b?c=2&e=h&b=1#d", page.Ask("(u.searchParams.set('e', 'h'), u.searchParams.set('b', 1), u.href)"));
        Assert.Equal("https://a.test/b?b=1&c=2&e=h#d", page.Ask("(u.searchParams.sort(), u.href)"));
        Assert.Equal($"https://a.test/b?{Fields}#d", page.Ask("(u.search = new URLSearchParams(new FormData(f)), u.href)"));
        Assert.Equal("2 x", page.Ask("[u.searchParams.get('r'), u.searchParams.get('s')].join(' ')"));
    }
}
