namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The object <c>getComputedStyle()</c> answers, whatever a script does with it: which names it has, and that a copy
/// of it has them too.
/// </summary>
/// <remarks>
/// <para>
/// <b>It looks a property up when a script reads it, and installs all of them when it does anything else.</b> So most
/// tests ask twice, an object that has only been read and one that has been listed before, and the two have to agree.
/// That it answers with the style of the moment either way is the subject of <see cref="LiveComputedStyleTests"/>.
/// </para>
/// <para>
/// Every expectation but those of <see cref="AChangeOfTheObject"/> was measured in Chromium 159 over the same page.
/// </para>
/// </remarks>
public class ComputedStyleObjectTests
{
    internal const string PageUrl = "https://example.test/computed";

    // length and item are no CSS properties, but the style engine keeps them, and the object has members of these names.
    internal const string PageHtml = """
        <!DOCTYPE html><html><head><style>
        #e { color: rgb(1, 2, 3); margin-top: 3px !important; --main-color: teal; length: 3; item: 4 }
        #f { margin-top: 5px }
        </style></head><body><div id="e">x</div><div id="f">x</div><div id="out"></div></body></html>
        """;

    internal const string Helpers = """
        var e = document.getElementById('e'), f = document.getElementById('f');
        function ask(question) {
          var read = getComputedStyle(e), listed = getComputedStyle(e);
          Object.keys(listed);
          var one = String(question(read)), two = String(question(listed));
          return one === two ? one : one + ' and ' + two;
        }
        """;

    private static string Run(string script, string before = "") =>
        PageProbe.RunGuarded(PageHtml, PageUrl, before + Helpers, script, decode: true);

    private static string Ask(string expression, string before = "") =>
        Run($"ask(function (s) {{ return {expression}; }})", before);

    /// <summary>A property has its CSS name and its attribute, and both are the object's own.</summary>
    [Theory]
    [InlineData("color", "rgb(1, 2, 3)")]
    [InlineData("margin-top", "3px")]
    [InlineData("marginTop", "3px")]
    public void ThePropertyOfAName(string name, string expected) =>
        Assert.Equal($"{expected} true true", Ask($"[s['{name}'], '{name}' in s, s.hasOwnProperty('{name}')].join(' ')"));

    /// <summary>
    /// Any other spelling names no property. <c>getPropertyValue</c> ignores the case of a CSS name, and a custom property
    /// has no attribute.
    /// </summary>
    [Theory]
    [InlineData("COLOR")]
    [InlineData("Color")]
    [InlineData("MarginTop")]
    [InlineData("margin-Top")]
    [InlineData("border-rightColor")]
    [InlineData("margin_top")]
    [InlineData("MainColor")]
    [InlineData("nothing")]
    public void NoPropertyOfAName(string name) =>
        Assert.Equal("undefined false false", Ask($"[typeof s['{name}'], '{name}' in s, s.hasOwnProperty('{name}')].join(' ')"));

    [Fact]
    public void GetPropertyValueIgnoresCase() =>
        Assert.Equal("rgb(1, 2, 3) 3px teal", Ask(
            "['COLOR', 'Margin-Top', '--main-color'].map(function (n) { return s.getPropertyValue(n); }).join(' ')"));

    /// <summary>What copies an object copies a computed style with its properties, each in its own way.</summary>
    [Theory]
    [InlineData("({...s})")]
    [InlineData("Object.assign({}, s)")]
    [InlineData("JSON.parse(JSON.stringify(s))")]
    [InlineData("Object.fromEntries(Object.entries(s))")]
    [InlineData("(function ({ display, ...rest }) { return rest; })(s)")]
    [InlineData("(function () { var c = {}; for (var n in s) c[n] = s[n]; return c; })()")]
    [InlineData("Object.getOwnPropertyNames(s).reduce(function (c, n) { c[n] = s[n]; return c; }, {})")]
    [InlineData("Object.defineProperties({}, Object.getOwnPropertyDescriptors(s))")]
    public void ACopy(string copy) =>
        Assert.Equal("rgb(1, 2, 3) 3px", Ask($"(function (c) {{ return c.color + ' ' + c.marginTop; }})({copy})"));

    /// <summary>Reads that reach the object through another one.</summary>
    [Theory]
    [InlineData("Object.create(s).marginTop")]
    [InlineData("new Proxy(s, {}).marginTop")]
    [InlineData("Reflect.get(s, 'marginTop')")]
    [InlineData("(function ({ marginTop }) { return marginTop; })(s)")]
    [InlineData("new Function('s', 'with (s) { return marginTop; }')(s)")]
    public void AReadThroughSomethingElse(string read) => Assert.Equal("3px", Ask(read));

    /// <summary>An object that has only been read answers every name that a listed one has, with the same value.</summary>
    [Fact]
    public void AllItLists() =>
        Assert.Equal("true true", Run("""
            (function () {
              var read = getComputedStyle(e), listed = getComputedStyle(e), names = Object.keys(listed);
              return [names.length > 80, names.every(function (n) {
                return n in read && (typeof listed[n] === 'function' ? typeof read[n] === 'function' : read[n] === listed[n]);
              })].join(' ');
            })()
            """));

    /// <summary>The page declares a <c>length</c> and an <c>item</c>, which are not taken for the object's own.</summary>
    [Fact]
    public void ItsMembers() =>
        Assert.Equal("number function true function function true", Ask(
            "[typeof s.length, typeof s.item, s.item(0) in s, typeof s.getPropertyValue, typeof s.toString, s.parentRule === null].join(' ')"));

    [Fact]
    public void AMethodStaysTheSame() =>
        Assert.Equal("true true", Run("""
            (function () {
              var s = getComputedStyle(e), item = s.item, get = s.getPropertyValue;
              Object.keys(s);
              return [s.item === item, s.getPropertyValue === get].join(' ');
            })()
            """));

    /// <summary>Two styles at a time, of which one is listed.</summary>
    [Fact]
    public void AnotherElement() =>
        Assert.Equal("3px 5px 5px 3px", Run("""
            (function () {
              var s = getComputedStyle(e), t = getComputedStyle(f), said = [s.marginTop, t.marginTop];
              return said.concat({...t}.marginTop, s.marginTop).join(' ');
            })()
            """));

    /// <summary>
    /// A browser lets a script do none of these. This object takes them, as an ordinary one does, and is otherwise the
    /// same afterwards.
    /// </summary>
    [Theory]
    [InlineData("s.color = 'x'", "x true false")]
    [InlineData("Object.defineProperty(Object.prototype, 'color', { set: function () { }, configurable: true }); s.color = 'x'", "x true false")]
    [InlineData("delete s.color", "undefined false false")]
    [InlineData("Object.defineProperty(s, 'color', { value: 'x' })", "x true false")]
    [InlineData("Object.freeze(s); s.color = 'x'", "rgb(1, 2, 3) true true")]
    [InlineData("Object.preventExtensions(s); s.color = 'x'; s.other = 1", "x true false")]
    public void AChangeOfTheObject(string change, string expected) =>
        Assert.Equal($"{expected} undefined 3px 3px", Ask($$"""
            (function () {
              {{change}};
              return [String(s.color), 'color' in s, Object.isFrozen(s), typeof s.other, s.marginTop, s.getPropertyValue('margin-top')].join(' ');
            })()
            """));

    /// <summary>What is changed is only that object, in a browser or here.</summary>
    [Fact]
    public void AChangeReachesNoElement() =>
        Assert.Equal("rgb(1, 2, 3) 3px false", Run("""
            (function () {
              var s = getComputedStyle(e);
              try { s.color = 'blue'; } catch (refused) { }
              try { delete s.marginTop; } catch (refused) { }
              s = getComputedStyle(e);
              return [s.color, s.marginTop, e.hasAttribute('style')].join(' ');
            })()
            """));

    /// <summary>
    /// A page may have a function called <c>Proxy</c> or <c>Reflect</c>, or take the built-in one away, or add to every object
    /// something with the name of a trap.
    /// </summary>
    [Theory]
    [InlineData("function Proxy() { }")]
    [InlineData("function Reflect(vector, normal) { return vector; }")]
    [InlineData("var Proxy = undefined, Reflect = undefined;")]
    [InlineData("Reflect.get = Reflect.ownKeys = undefined;")]
    [InlineData("Object.prototype.has = function () { return false; }; Object.prototype.ownKeys = function () { return []; };")]
    public void InAPageWithItsOwn(string before) =>
        Assert.Equal("3px true 3px function", Ask("[s.marginTop, 'marginTop' in s, {...s}.marginTop, typeof s.toString].join(' ')", before));
}

/// <summary>
/// What a call of <c>getComputedStyle()</c> allocates. An engine may run a page on a thread of its own, so it is the process's
/// memory that is counted, and no other test may run beside this one.
/// </summary>
[Collection(nameof(RetainedLayoutCollection))]
public class ComputedStyleAllocationTests
{
    /// <summary>
    /// Reading one property does not install the others. The page declares two thousand custom ones. A call may copy their
    /// names and values, but there is no room to define each on the object, which took more than 3 MB.
    /// </summary>
    [Fact]
    public void ACallDoesNotInstallThem()
    {
        var css = string.Concat(Enumerable.Range(0, 2000).Select(static i => $"--property-{i}: {i};"));
        long Allocated(int calls)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            Assert.Equal("block", PageProbe.RunGuarded(
                ComputedStyleObjectTests.PageHtml.Replace("</style>", $"#e {{ {css} }}</style>"), ComputedStyleObjectTests.PageUrl, ComputedStyleObjectTests.Helpers,
                $"(function () {{ for (var i = 0; i < {calls}; i++) var said = getComputedStyle(e).display; return said; }})()"));
            return GC.GetTotalAllocatedBytes(precise: true) - before;
        }

        Allocated(1);
        Assert.InRange((Allocated(21) - Allocated(1)) / 20, 1, 1_000_000);
    }
}
