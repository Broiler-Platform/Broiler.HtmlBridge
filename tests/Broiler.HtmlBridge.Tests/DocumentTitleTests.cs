using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// <c>document.title</c> is the text of the first <c>&lt;title&gt;</c> of the page, and what is assigned to it is written there.
/// </summary>
/// <remarks>
/// <para>
/// <b>It was a copy</b> of what the page had been parsed with. It did not follow a script that changed the element or gave the
/// page another root, and what a script assigned to it did not get into the page.
/// </para>
/// <para>Every expected answer is Chromium's, measured on the same page.</para>
/// </remarks>
public class DocumentTitleTests
{
    private const string PageUrl = "https://example.test/title";
    private const string Page = "<!DOCTYPE html><html><head><title>old</title></head><body><div id=\"out\"></div></body></html>";

    // after(what) is the title once what(element, document.head) is done, and what is in the head then.
    private const string Helpers =
        "function after(what) { what(document.querySelector('title'), document.head); return '[' + document.title + '] ' + (document.head ? document.head.innerHTML : 'no head'); }" +
        "function inBody(html) { document.body.insertAdjacentHTML('afterbegin', html); }";

    private static string Run(string expression) => PageProbe.RunGuarded(Page, PageUrl, Helpers, expression, decode: true);

    [Theory]
    [InlineData("after(function (t) { t.textContent = 'new'; })", "[new] <title>new</title>")]
    [InlineData("after(function (t) { t.firstChild.data = 'new'; })", "[new] <title>new</title>")]
    [InlineData("after(function (t) { t.remove(); })", "[] ")]
    [InlineData("after(function (t, head) { head.insertAdjacentHTML('afterbegin', '<title>first</title>'); })", "[first] <title>first</title><title>old</title>")]
    [InlineData("after(function (t) { t.remove(); inBody('<p><title>there</title></p>'); })", "[there] ")]
    [InlineData("after(function (t) { t.remove(); inBody('<svg><title>of an image</title></svg>'); })", "[] ")]
    [InlineData("after(function (t) { t.textContent = 'a'; t.appendChild(document.createElement('b')).textContent = 'no'; t.append('c'); })", "[ac] <title>a<b>no</b>c</title>")]
    public void ItIsTheTextOfTheElement(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>The white space around it goes, and any in it is one space. One that does not break is no such.</summary>
    [Theory]
    [InlineData("(document.title = '  a \\n\\t b\\f c\\r', '[' + document.title + ']')", "[a b c]")]
    [InlineData("(document.title = '\\u00a0a\\u00a0\\u00a0b ', document.title.length)", "5")]
    public void ItHasNoMoreWhiteSpaceThanItNeeds(string expression, string expected) => Assert.Equal(expected, Run(expression));

    [Theory]
    [InlineData("after(function () { document.title = 'new'; })", "[new] <title>new</title>")]
    [InlineData("after(function () { document.title = ' a  b '; })", "[a b] <title> a  b </title>")]
    [InlineData("after(function () { document.title = ''; })", "[] <title></title>")]
    [InlineData("after(function () { document.title = null; })", "[null] <title>null</title>")]
    [InlineData("after(function () { document.title = { toString: function () { return 'made'; } }; })", "[made] <title>made</title>")]
    [InlineData("after(function (t) { t.remove(); document.title = 'new'; })", "[new] <title>new</title>")]
    [InlineData("after(function (t) { t.remove(); inBody('<title>there</title>'); document.title = 'new'; })", "[new] ")]
    [InlineData("after(function (t, head) { head.remove(); document.title = 'new'; })", "[] no head")]
    public void WhatIsAssignedIsWrittenIntoThePage(string expression, string expected) => Assert.Equal(expected, Run(expression));

    /// <summary>A host asks for the same title.</summary>
    [Fact]
    public void AHostHasThePagesTitle()
    {
        DomBridge? bridge = null;
        using var session = new ScriptEngine(new Factory(made => bridge = made)).ExecuteInteractive(
            ["document.querySelector('title').textContent = ' new ';"], [], Page, PageUrl);
        Assert.NotNull(session);
        Assert.Equal("new", bridge!.Title);
    }

    private sealed class Factory(Action<DomBridge> made) : Dom.IDomBridgeRuntimeFactory
    {
        public Dom.IDomBridgeRuntime Create()
        {
            var bridge = new DomBridge();
            made(bridge);
            return bridge;
        }
    }
}
