namespace Broiler.HtmlBridge.Tests;

/// <summary><c>FormData</c> as an interface: its members are on its prototype, and it says what it is.</summary>
/// <remarks>
/// <para>
/// <b>Each object had the members for itself</b>, where they looked like something it holds, and none was on the prototype. So a
/// library that goes by the names of its properties sent those, one that goes by <c>Object.prototype.toString</c> sent <c>{}</c>, and a
/// polyfill took the interface's place.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same pages.
/// </para>
/// </remarks>
public class FormDataInterfaceTests
{
    private const string Script =
        "var x, p;" +
        "function error(make) { try { make(); return 'none'; } catch (e) { return e.name; } }" +
        "function data() { var d = new FormData(); for (var i = 0; i < arguments.length; i += 2) d.append(arguments[i], arguments[i + 1]); return d; }";

    private static ComponentPage Page(string script = "") =>
        new("<div id=\"box\"></div><form id=\"f\"><input name=\"r\" value=\"2\"></form>", script: Script + script);

    [Fact]
    public void ItsMembersAreOnThePrototype()
    {
        using var page = Page("x = data('a', '1');");

        Assert.Equal("function,true,true,true", page.Ask(
            "[typeof FormData.prototype.append, FormData.prototype.entries === FormData.prototype[Symbol.iterator], x.append === FormData.prototype.append, Object.getPrototypeOf(x) === FormData.prototype].join()"));
        Assert.Equal("[object FormData] [object FormData] 0 {} [object FormData Iterator]", page.Ask(
            "[Object.prototype.toString.call(x), String(x), Object.keys(x).length, JSON.stringify(x), Object.prototype.toString.call(x.keys())].join(' ')"));
        Assert.Equal("append,delete,entries,forEach,get,getAll,has,keys,set,values", page.Ask(
            "(p = [], function () { for (var k in x) p.push(k); return p.sort().join(); }())"));
    }

    [Fact]
    public void ItHoldsWhatIsPutIntoIt()
    {
        using var page = Page("x = data('a', '1', 'b', '2', 'a', '3');");

        Assert.Equal("1,true,1+3,true,false", page.Ask("[x.get('a'), x.get('z') === null, x.getAll('a').join('+'), x.has('b'), x.has('z')].join()"));
        Assert.Equal("a,4|b,2|c,5", page.Ask("(x.set('a', '4'), x.set('c', '5'), [...x].join('|'))"));
        Assert.Equal("b,2|c,5", page.Ask("(x.delete('a'), [...x].join('|'))"));
        Assert.Equal("b,c 2,5 b,2|c,5 2", page.Ask("[[...x.keys()].join(), [...x.values()].join(), [...x.entries()].join('|'), Object.fromEntries(x).b].join(' ')"));
    }

    /// <summary>Half of an emoji is replaced, in a name, in a text and in what a field has.</summary>
    [Fact]
    public void ATextThatIsBrokenIsMended()
    {
        using var page = Page();

        Assert.Equal("63/fffd,fffd/62,1f600/1f600", page.Ask(
            "(x = data('c', '\\ud83d', '\\ude00', 'b', '\\ud83d\\ude00', '\\ud83d\\ude00'), [...x].map(function (e) { return e.map(function (t) { return t.codePointAt(0).toString(16); }).join('/'); }).join())"));
        Assert.Equal("true,fffd", page.Ask("($('f').r.value = '\\ud83d', x.append('\\ud83d', 1), [x.has('\\ufffd'), new FormData($('f')).get('r').charCodeAt(0).toString(16)].join())"));
    }

    /// <summary>A loop goes through the entries as they are when it gets to them, and may change them.</summary>
    [Fact]
    public void ALoopSeesWhatChanges()
    {
        using var page = Page("x = data('a', '1', 'b', '2', 'c', '3');");

        Assert.Equal("a1!true,b2!true,c3!true", page.Ask("(p = [], x.forEach(function (v, k, d) { p.push(k + v + this.z + (d === x)); }, { z: '!' }), p.join())"));
        Assert.Equal("b,2", page.Ask("(x.forEach(function (v, k) { x.delete(k); }), [...x].join('|'))"));
        Assert.Equal("a,b", page.Ask("(x = data('a', '1'), p = x.keys(), x.append('b', '2'), [...p].join())"));
    }

    [Fact]
    public void ItCanBeMadeOfNothing()
    {
        using var page = Page();

        Assert.Equal("0,0,r=2", page.Ask(
            "[[...new FormData()].length, [...new FormData(undefined)].length, new URLSearchParams(new FormData($('f'), null))].join()"));
    }

    /// <summary>A class can extend it, and a page can add to what every one of them does.</summary>
    [Fact]
    public void ItCanBeExtended()
    {
        using var page = Page();

        Assert.Equal("1+2,2", page.Ask(
            "(x = new (class extends FormData { both() { return this.getAll('a').join('+'); } })($('f')), x.append('a', 1), x.append('a', 2), [x.both(), x.get('r')].join())"));
        Assert.Equal("r", page.Ask("(FormData.prototype.first = function () { return [...this][0][0]; }, new FormData($('f')).first())"));
    }

    /// <summary>The window of a frame has it as well. A script there asks for <c>window.FormData</c> before it sends a form.</summary>
    [Fact]
    public void AFrameHasItToo()
    {
        using var page = Page(
            "var told = []; document.body.appendChild(document.createElement('iframe')).srcdoc =" +
            " '<form><input name=\"q\" value=\"a b\"></form><script>parent.told.push(typeof window.FormData, String(new URLSearchParams(new window.FormData(document.forms[0]))));<\\/script>';");

        Assert.Equal("function,q=a+b", page.Ask("told.join()"));
        Assert.Equal("a=1", page.Ask("(x = new (document.querySelector('iframe').contentWindow.FormData)(), x.append('a', 1), String(new URLSearchParams(x)))"));
    }

    [Theory]
    [InlineData("FormData()")]
    [InlineData("new FormData(null)")]
    [InlineData("new FormData({ a: 1 })")]
    [InlineData("new FormData('a=1')")]
    [InlineData("new FormData($('box'))")]
    [InlineData("data().append('a')")]
    [InlineData("data().get()")]
    [InlineData("data().forEach(5)")]
    [InlineData("FormData.prototype.get.call({}, 'a')")]
    public void WhatItCannotBeMadeOfThrows(string expression)
    {
        using var page = Page();

        Assert.Equal("TypeError", page.Ask($"error(function () {{ {expression}; }})"));
    }
}
