namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The object that <c>getComputedStyle()</c> answers is live (CSSOM §7.2): a script that keeps it reads the style of the
/// moment each time. It used to be a picture of the moment in which it was asked for.
/// </summary>
/// <remarks>
/// Every expectation was measured in Chromium 159 over the same page, but for those of <see cref="WhatAScriptWritesIsItsOwn"/>
/// and <see cref="AFrozenOneStaysAsItIs"/>.
/// </remarks>
public class LiveComputedStyleTests
{
    internal const string PageUrl = "https://example.test/live";

    internal const string PageHtml = """
        <!DOCTYPE html><html><head><style id="sheet">
        .a { color: rgb(1, 2, 3) }
        [data-a] { color: rgb(1, 2, 3) }
        #e::before { content: 'x'; color: rgb(7, 8, 9) }
        .a::before { color: rgb(1, 2, 3) }
        </style></head><body><div id="around"><p id="e">x</p></div><p id="other">x</p><dialog id="d"></dialog>
        <iframe id="f" style="width: 300px; height: 100px"></iframe><div id="out"></div></body></html>
        """;

    // The elements are looked up before they are removed.
    internal const string Helpers = """
        function $(id) { return document.getElementById(id); }
        var e = $('e'), around = $('around'), other = $('other'), d = $('d'), f = $('f'), sheet = $('sheet');
        function names(s) { var all = []; for (var i = 0; i < s.length; i++) all.push(s[i]); return all; }
        """;

    private static string Run(string script) =>
        PageProbe.RunGuarded(PageHtml, PageUrl, Helpers, $"(function () {{ {script} }})()", decode: true);

    [Fact]
    public void AnInlineStyleThatIsWrittenLater() =>
        Assert.Equal("rgb(0, 0, 0), then rgb(1, 2, 3)", Run("""
            var c = getComputedStyle(e), before = c.color;
            e.style.color = 'rgb(1, 2, 3)';
            return before + ', then ' + c.color;
            """));

    [Fact]
    public void ASheetThatGrowsLater() =>
        Assert.Equal("7px", Run("""
            var s = document.createElement('style');
            s.append('p{color:rgb(1,2,3)}', 'p{top:5px;position:relative}');
            document.head.append(s);
            var c = getComputedStyle(e);
            s.append('p{left:7px}');
            return c.left;
            """));

    /// <summary>Whatever changes a style, the kept object has it, as a new one does.</summary>
    [Theory]
    [InlineData("e.className = 'a'")]
    [InlineData("e.setAttribute('data-a', '')")]
    [InlineData("e.setAttribute('style', 'color: rgb(1, 2, 3)')")]
    [InlineData("around.style.color = 'rgb(1, 2, 3)'")]
    [InlineData("sheet.sheet.insertRule('p { color: rgb(1, 2, 3) }', 0)")]
    [InlineData("sheet.textContent = 'p { color: rgb(1, 2, 3) }'")]
    [InlineData("document.body.className = 'a'; around.append(e)")]
    public void ChangesOfEveryKind(string change) =>
        Assert.Equal("rgb(0, 0, 0) rgb(1, 2, 3) rgb(1, 2, 3)", Run($$"""
            var c = getComputedStyle(e), said = [c.color];
            {{change}};
            return said.concat(c.color, getComputedStyle(e).color).join(' ');
            """));

    [Fact]
    public void ASheetThatIsTurnedOffAndOn() =>
        Assert.Equal("rgb(1, 2, 3) rgb(0, 0, 0) rgb(1, 2, 3)", Run("""
            e.className = 'a';
            var c = getComputedStyle(e), said = [c.color];
            sheet.sheet.disabled = true;
            said.push(c.color);
            sheet.sheet.disabled = false;
            return said.concat(c.color).join(' ');
            """));

    /// <summary>What the bridge knows beside the cascade: the browser's own sheet, <c>dir</c> and an open dialog.</summary>
    [Fact]
    public void WhatNoRuleOfThePageSays() =>
        Assert.Equal("none block none | visible auto visible | none auto none | ltr rtl", Run("""
            var c = getComputedStyle(d), t = getComputedStyle(e);
            var display = [c.display], overflow = [c.overflowX], overlay = [c.overlay], direction = [t.direction];
            d.showModal();
            display.push(c.display); overflow.push(c.overflowX); overlay.push(c.overlay);
            d.close();
            display.push(c.display); overflow.push(c.overflowX); overlay.push(c.overlay);
            around.dir = 'rtl';
            direction.push(t.direction);
            return [display, overflow, overlay, direction].map(function (all) { return all.join(' '); }).join(' | ');
            """));

    /// <summary>Each way to read something of the object, also through what was taken from it before the change.</summary>
    [Theory]
    [InlineData("c.marginLeft", "0px 7px")]
    [InlineData("c['margin-left']", "0px 7px")]
    [InlineData("c.getPropertyValue('margin-left')", "0px 7px")]
    [InlineData("get.call(c, 'margin-left')", "0px 7px")]
    [InlineData("Reflect.get(c, 'marginLeft')", "0px 7px")]
    [InlineData("Object.create(c).marginLeft", "0px 7px")]
    [InlineData("Object.getOwnPropertyDescriptor(c, 'marginLeft').value", "0px 7px")]
    [InlineData("({...c}).marginLeft", "0px 7px")]
    [InlineData("JSON.parse(JSON.stringify(c)).marginLeft", "0px 7px")]
    [InlineData("c.length - length", "0 1")]
    [InlineData("names(c).includes('--own')", "false true")]
    [InlineData("c.item(names(c).indexOf('--own'))", " --own")]
    [InlineData("c.getPropertyValue('--own')", " teal")]
    [InlineData("names(c).every(function (name, i) { return c.item(i) === name; })", "true true")]
    [InlineData("typeof c[c.length] + (c.length in c) + (c.length - 1 in c)", "undefinedfalsetrue undefinedfalsetrue")]
    [InlineData("'[' + c.cssText + ']'", "[] []")]
    public void EveryRead(string read, string expected)
    {
        var script = $$"""
            var c = getComputedStyle(e), length = c.length, get = c.getPropertyValue;
            function read() { return {{read}}; }
            var before = read();
            e.style.cssText = 'margin-left: 7px; --own: teal';
            return before + ' ' + read();
            """;
        Assert.Equal(expected, Run(script));
        // A script that has listed the object reads the style of the moment afterwards as well.
        Assert.Equal(expected, Run(script.Replace("function read()", "Object.keys(c); function read()", StringComparison.Ordinal)));
    }

    /// <summary>A copy is as the style was, and the object goes on.</summary>
    [Fact]
    public void ACopyStaysAsItIs() =>
        Assert.Equal("0px 7px 7px", Run("""
            var c = getComputedStyle(e), copy = {...c};
            e.style.marginLeft = '7px';
            return [copy.marginLeft, c.marginLeft, {...c}.marginLeft].join(' ');
            """));

    /// <summary>What a script has listed is gone again with the declaration that it came from.</summary>
    [Fact]
    public void WhatIsNoLongerDeclared() =>
        Assert.Equal("true true teal | false false ", Run("""
            e.style.setProperty('--own', 'teal');
            var c = getComputedStyle(e), last = String(c.length - 1);
            function read() { return [names(c).includes('--own'), Object.keys(c).includes(last), c.getPropertyValue('--own')].join(' '); }
            var before = read();
            e.style.cssText = '';
            return before + ' | ' + read();
            """));

    [Fact]
    public void OfAPseudoElement() =>
        Assert.Equal("rgb(7, 8, 9) rgb(4, 5, 6) 0", Run("""
            var c = getComputedStyle(e, '::before'), said = [c.color];
            sheet.sheet.insertRule('p#e::before { color: rgb(4, 5, 6) }', 4);
            said.push(c.color);
            e.remove();
            return said.concat(c.color + c.length).join(' ');
            """));

    /// <summary>In a frame, whose own window and size count, asked by its window or by the page's.</summary>
    [Theory]
    [InlineData("f.contentWindow.")]
    [InlineData("")]
    public void InAFrame(string window) =>
        Assert.Equal("rgb(0, 0, 0) rgb(1, 2, 3) rgb(4, 5, 6)", Run($$"""
            f.contentDocument.body.innerHTML =
              '<style>.a { color: rgb(1, 2, 3) } @media (min-width: 500px) { p { color: rgb(4, 5, 6) !important } }</style><p>x</p>';
            var p = f.contentDocument.querySelector('p'), c = {{window}}getComputedStyle(p), said = [c.color];
            p.className = 'a';
            said.push(c.color);
            f.style.width = '600px';
            return said.concat(c.color).join(' ');
            """));

    /// <summary>An element that moves into the document of a frame has the style that it has there.</summary>
    [Fact]
    public void AnElementThatMovesIntoAFrame() =>
        Assert.Equal("rgb(0, 0, 0) rgb(4, 5, 6)", Run("""
            f.contentDocument.head.innerHTML = '<style>p { color: rgb(4, 5, 6) }</style>';
            var c = getComputedStyle(e), before = c.color;
            f.contentDocument.body.append(e);
            return before + ' ' + c.color;
            """));

    /// <summary>
    /// Once its element is no longer in the page, the object has no style: every property is the empty string, whatever the
    /// element declares, and none has an index. It still has the properties themselves, and no others.
    /// </summary>
    [Theory]
    [InlineData("e.remove()")]
    [InlineData("around.remove()")]
    [InlineData("document.createDocumentFragment().append(e)")]
    [InlineData("document.implementation.createHTMLDocument('').body.append(e)")]
    [InlineData("var host = document.createElement('div'); host.attachShadow({ mode: 'open' }).append(e)")]
    public void OfAnElementThatWasRemoved(string removal) =>
        Assert.Equal(
            """{"color":"","marginLeft":"","margin-left":"","border":"","display":"","get":"","own":"","length":0,"index":"undefined","item":"","cssText":"","has":true,"hasOwn":true,"listed":true,"copied":"","unknown":"undefined","hasIndex":false,"parentRule":null}""",
            Run($$"""
                e.style.cssText = 'color: rgb(1, 2, 3); border: 1px solid; --own: teal';
                var c = getComputedStyle(e);
                if (c.color !== 'rgb(1, 2, 3)' || c.length === 0) return 'no style before';
                {{removal}};
                // The second time it has been listed.
                function said() { return JSON.stringify({
                  color: c.color, marginLeft: c.marginLeft, 'margin-left': c['margin-left'], border: c.border, display: c.display,
                  get: c.getPropertyValue('color'), own: c.getPropertyValue('--own'),
                  length: c.length, index: typeof c[0], item: c.item(0), cssText: c.cssText,
                  has: 'color' in c, hasOwn: c.hasOwnProperty('color'), listed: Object.keys(c).includes('color'), copied: {...c}.color,
                  unknown: typeof c.nothing, hasIndex: '0' in c, parentRule: c.parentRule }); }
                var first = said(), second = said();
                return first === second ? first : first + ' and ' + second;
                """));

    /// <summary>It is the same for an object that is asked for while the element is not in the page, and it is live, too.</summary>
    [Theory]
    [InlineData("var p = document.createElement('p')", "")]
    [InlineData("var p = e; p.remove()", "")]
    [InlineData("var p = e", "p.remove();")]
    public void OfAnElementThatComesIntoThePage(string make, string remove) =>
        Assert.Equal("[] 0 rgb(1, 2, 3) true", Run($$"""
            {{make}};
            p.style.color = 'rgb(1, 2, 3)';
            var c = getComputedStyle(p);
            {{remove}}
            var said = ['[' + c.color + ']', c.length];
            document.body.append(p);
            return said.concat(c.color, c.length > 0).join(' ');
            """));

    /// <summary>What is in a frame is gone with it, though it is still in its document.</summary>
    [Fact]
    public void OfAnElementWhoseFrameWasRemoved() =>
        Assert.Equal("block [] 0 true", Run("""
            f.contentDocument.body.innerHTML = '<p>x</p>';
            var p = f.contentDocument.querySelector('p'), c = f.contentWindow.getComputedStyle(p), before = c.display;
            f.remove();
            return [before, '[' + c.display + ']', c.length, p.isConnected].join(' ');
            """));

    /// <summary>
    /// A browser refuses a write to the object. This one takes it, and has the value under that name from then on. Under any
    /// other name it stays live.
    /// </summary>
    [Theory]
    [InlineData("c.color = 'x'", "x x 7px rgb(1, 2, 3)")]
    [InlineData("Object.defineProperty(c, 'color', { value: 'x' })", "x x 7px rgb(1, 2, 3)")]
    [InlineData("delete c.color", "undefined undefined 7px rgb(1, 2, 3)")]
    [InlineData("Object.create(c).color = 'x'", "rgb(1, 2, 3) rgb(1, 2, 3) 7px rgb(1, 2, 3)")]
    [InlineData("c.nothing = 'x'", "rgb(1, 2, 3) rgb(1, 2, 3) 7px rgb(1, 2, 3)")]
    public void WhatAScriptWritesIsItsOwn(string write, string expected) =>
        Assert.Equal(expected, Run($$"""
            var c = getComputedStyle(e);
            {{write}};
            e.style.cssText = 'color: rgb(1, 2, 3); margin-left: 7px';
            return [String(c.color), String({...c}.color), c.marginLeft, c.getPropertyValue('color')].join(' ');
            """));

    /// <summary>A frozen object has to answer what it had, and a browser refuses to freeze this one.</summary>
    [Fact]
    public void AFrozenOneStaysAsItIs() =>
        Assert.Equal("true rgb(0, 0, 0) 0px", Run("""
            var c = Object.freeze(getComputedStyle(e));
            e.style.cssText = 'color: rgb(1, 2, 3); margin-left: 7px';
            return [Object.isFrozen(c), c.color, c.marginLeft].join(' ');
            """));
}

/// <summary>
/// What a read of a kept computed style allocates. An engine may run a page on a thread of its own, so it is the process's
/// memory that is counted, and no other test may run beside this one.
/// </summary>
[Collection(nameof(RetainedLayoutCollection))]
public class LiveComputedStyleAllocationTests
{
    /// <summary>
    /// A read works nothing out while nothing has changed, and neither does one after a change of something else. To copy the
    /// hundreds of values of a style takes 16 KB, and to read the text of this page's sheet again 400 KB.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("other.style.marginLeft = i + 'px';")]
    public void AReadAloneIsCheap(string change)
    {
        long Allocated(int reads, string read)
        {
            var before = GC.GetTotalAllocatedBytes(precise: true);
            Assert.Equal("rgb(0, 0, 0)", PageProbe.RunGuarded(
                LiveComputedStyleTests.PageHtml.Replace("</style>", new string(' ', 100_000) + "</style>", StringComparison.Ordinal),
                LiveComputedStyleTests.PageUrl, LiveComputedStyleTests.Helpers,
                $"(function () {{ var c = getComputedStyle(e), said = c.color; for (var i = 0; i < {reads}; i++) {{ {change} said = {read}; }} return said; }})()"));
            return GC.GetTotalAllocatedBytes(precise: true) - before;
        }

        Allocated(1, "c.color");
        var withRead = Allocated(501, "c.color") - Allocated(1, "c.color");
        var without = Allocated(501, "'rgb(0, 0, 0)'") - Allocated(1, "'rgb(0, 0, 0)'");
        var aRead = (withRead - without) / 500;
        Assert.True(aRead < 10_000, $"A read allocates {aRead} bytes.");
    }
}
