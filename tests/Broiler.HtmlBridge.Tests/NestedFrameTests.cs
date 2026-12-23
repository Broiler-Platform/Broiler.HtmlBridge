using System.Net;

using static Broiler.HtmlBridge.Tests.NestedFramePage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The frames in a frame's document load as the page's own do, without a script that reaches for them: their scripts
/// run, and they, and the documents around them, get their <c>load</c> in Chromium's order.
/// </summary>
/// <remarks>
/// <para>
/// <b>They did not load.</b> The page loaded its frames and went on into the children of each <c>iframe</c> element, never
/// into the document it had just loaded. A frame there ran no script and got no <c>load</c> until something read its
/// <c>contentDocument</c> or <c>contentWindow</c>.
/// </para>
/// <para>
/// What is expected here is what Chromium 159 says on the same page. It loads frames side by side, so where one has more in
/// it than the next, that may be done first; here one is loaded after the other.
/// </para>
/// </remarks>
public class NestedFrameTests
{
    /// <summary>The script of a frame in a frame runs as the page loads. It ran once a script had read the frame's <c>contentDocument</c>.</summary>
    [Fact]
    public void TheScriptOfAFrameInAFrameRuns()
    {
        var inner = WebUtility.HtmlEncode("<script>top.say('inner')</script>");
        var outer = WebUtility.HtmlEncode($"<iframe id=\"g\" srcdoc=\"{inner}\"></iframe>");

        Assert.Equal("inner|page load", Run($"<iframe id=\"f\" srcdoc=\"{outer}\"></iframe>").Said);
    }

    /// <summary>
    /// A document waits for the frames in it: after its <c>DOMContentLoaded</c> they load, with all their events, and only
    /// then does it go <c>complete</c> and get its own <c>load</c>. The page's had their documents before the page had its
    /// <c>DOMContentLoaded</c>, and each its element's <c>load</c> after the documents of all of them.
    /// </summary>
    [Theory]
    [InlineData("srcdoc")]
    [InlineData("src")]
    public void AFrameLoadsAfterTheFramesInIt(string kind)
    {
        static string All(string name) => Script(
            $"say('{name} ' + document.readyState);" +
            $"document.addEventListener('readystatechange', function () {{ say('{name} ' + document.readyState); }});" +
            $"document.addEventListener('DOMContentLoaded', function () {{ say('{name} DOMContentLoaded'); }});" +
            $"addEventListener('load', function () {{ say('{name} load'); }});" +
            $"addEventListener('pageshow', function () {{ say('{name} pageshow'); }});");

        const string page = "document.addEventListener('DOMContentLoaded', function () { say('page DOMContentLoaded'); });";
        var said = kind == "src"
            ? Run(Src("f", "/outer"), page, ("/outer", All("outer") + Src("g", "/inner")), ("/inner", All("inner"))).Said
            : Run(Srcdoc("f", All("outer") + Srcdoc("g", All("inner"))), page).Said;

        Assert.Equal(
            "page DOMContentLoaded|outer loading|outer interactive|outer DOMContentLoaded" +
            "|inner loading|inner interactive|inner DOMContentLoaded|inner complete|inner load|<g>|inner pageshow" +
            "|outer complete|outer load|<f>|outer pageshow" +
            "|page load",
            said);
    }

    /// <summary>However deep a frame is, those around it wait; and a frame that is through is told so before the next one begins.</summary>
    [Fact]
    public void EachFrameWaitsForTheFramesInIt()
    {
        Assert.Equal(
            "one|two|three|three load|<h>|two load|<g>|one load|<f>|page load",
            Run(Srcdoc("f", Tell("one") + Srcdoc("g", Tell("two") + Srcdoc("h", Tell("three"))))).Said);
        Assert.Equal(
            "a|a load|<g>|b|b load|<h>|<f>|c|c load|<i>|<e>|page load",
            Run(Srcdoc("f", Srcdoc("g", Tell("a")) + Srcdoc("h", Tell("b"))) + Srcdoc("e", Srcdoc("i", Tell("c")))).Said);
    }

    /// <summary>Every kind of frame loads, in every kind of document that can have one.</summary>
    [Theory]
    [InlineData("an object in a frame")]
    [InlineData("a frame in an object")]
    [InlineData("the frame of a frameset")]
    [InlineData("a frame in an XHTML document")]
    [InlineData("a frame that is not displayed")]
    public void EveryKindOfFrameLoads(string kind)
    {
        (string, string)[] site =
        [
            ("/inner", Tell("inner")),
            ("/outer", Tell("outer") + Src("g", "/inner")),
            ("/frameset", $"<html><head>{Tell("outer")}</head><frameset cols=\"*\"><frame id=\"g\" src=\"/inner\" {Loads("g")}></frameset></html>"),
            ("/outer.xhtml", "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body>" + Tell("outer").Replace("<script>", "<script><![CDATA[").Replace("</script>", "]]></script>") +
                             $"<iframe id=\"g\" {Loads("g")} src=\"/inner\"></iframe></body></html>"),
        ];
        var body = kind switch
        {
            "an object in a frame" => Srcdoc("f", Tell("outer") + $"<object id=\"g\" type=\"text/html\" data=\"/inner\" {Loads("g")}></object>"),
            "a frame in an object" => $"<object id=\"f\" type=\"text/html\" data=\"/outer\" {Loads("f")}></object>",
            "the frame of a frameset" => Src("f", "/frameset"),
            "a frame in an XHTML document" => Src("f", "/outer.xhtml"),
            _ => Srcdoc("f", Tell("outer") + Srcdoc("g", Tell("inner"), "style=\"display: none\"")),
        };

        Assert.Equal("outer|inner|inner load|<g>|outer load|<f>|page load", Run(body, "", site).Said);
    }

    /// <summary>
    /// A document without a script has the frames in it loaded too. Their scripts find it there, parsed and not loaded yet,
    /// and hear its <c>load</c>.
    /// </summary>
    [Fact]
    public void AFrameLoadsInADocumentWithoutAScript() =>
        Assert.Equal(
            "inner sees text interactive|<g>|outer load|<f>|page load",
            Run(Src("f", "/outer"), "",
                ("/outer", "<p>text</p>" + Src("g", "/inner")),
                ("/inner", Script(
                    "say('inner sees ' + parent.document.querySelector('p').textContent + ' ' + parent.document.readyState);" +
                    "parent.addEventListener('load', function () { say('outer load'); });"))).Said);

    /// <summary>
    /// Frames of other origins load as well, and each document waits as any other. The page hears of it by messages: when
    /// they come, next to its own <c>load</c>, is another matter.
    /// </summary>
    [Theory]
    [InlineData("of another origin")]
    [InlineData("sandboxed")]
    [InlineData("data:")]
    public void AFrameOfAnotherOriginLoadsAfterTheFramesInIt(string kind)
    {
        var document = Tell("outer") + Srcdoc("g", Tell("inner"));
        var frame = kind switch
        {
            "of another origin" => Src("f", "http://other.test/outer"),
            "sandboxed" => Srcdoc("f", document, "sandbox=\"allow-scripts\""),
            _ => Src("f", "data:text/html," + Uri.EscapeDataString(document)),
        };
        var said = Run(frame, "", ("other.test/outer", document)).Said.Split('|');

        Assert.Equal("outer|inner|inner load|<g>|outer load", string.Join('|', said.Where(static word => word is not ("<f>" or "page load"))));
    }

    /// <summary>
    /// The frames in a shadow tree load too: those of a component that writes its own there, which did not in the page either.
    /// </summary>
    [Fact]
    public void AFrameInAShadowTreeLoads() =>
        Assert.Equal(
            "written|inner|inner load|<g>|<f>|page load",
            Run("<p id=\"host\"></p>",
                $"document.getElementById('host').attachShadow({{ mode: 'open' }}).innerHTML = {Literal(Srcdoc("f", Srcdoc("g", Tell("inner"))))}; say('written');").Said);

    /// <summary>
    /// What the scripts of a frame in a frame declare is on its window, and what the outer one declares stays its own. The
    /// inner one's function of the same name takes its place in the global object that they share here, and not on the window
    /// where the page finds the outer one's.
    /// </summary>
    [Fact]
    public void EachFrameHasTheFunctionsItsScriptsDeclare() =>
        Assert.Equal(
            "<g>|<f>|page load|outer|inner",
            Run(Srcdoc("f", "<script>function who() { return 'outer'; }</script>" +
                            Srcdoc("g", "<script>function who() { return 'inner'; } function inside() { return 'inner'; }</script>")),
                "addEventListener('load', function () { var outer = document.getElementById('f').contentWindow; say(outer.who()); say(outer.frames[0].inside()); });").Said);

    /// <summary>
    /// No script runs in a frame sandboxed without <c>allow-scripts</c>, nor in the frames in that, whatever they allow, and
    /// neither does a handler in an attribute there. In the page's own they ran, and in those of its frames they would have
    /// from when these load.
    /// </summary>
    [Theory]
    [InlineData("sandbox", "", "<f>|page load")]
    [InlineData("sandbox=\"allow-same-origin allow-forms\"", "", "<f>|page load")]
    [InlineData("", "sandbox=\"\"", "outer|<g>|outer load|<f>|page load")]
    [InlineData("sandbox=\"allow-same-origin  ALLOW-SCRIPTS\"", "", "outer|inner|innermost|innermost load|<h>|inner load|<g>|outer load|<f>|page load")]
    public void ASandboxWithoutAllowScriptsRunsNone(string outer, string inner, string expected) =>
        Assert.Equal(expected,
            Run(Srcdoc("f", Tell("outer") + Srcdoc("g", Tell("inner") +
                Srcdoc("h", Tell("innermost"), "sandbox=\"allow-scripts allow-same-origin\""), inner), outer)).Said);

    /// <summary>Nor does a <c>javascript:</c> URL's script, where the page may read the document. The page's own listeners there hear what happens.</summary>
    [Fact]
    public void AJavaScriptUrlRunsNothingInASandboxWithoutAllowScripts() =>
        Assert.Equal(
            "<f>|page load|clicked",
            Run(Srcdoc("f", "<p>text</p>", "sandbox=\"allow-same-origin\""),
                Later("var f = document.getElementById('f'), p = f.contentDocument.querySelector('p');" +
                      "f.contentWindow.location.href = 'javascript:top.say(1)'; p.onclick = function () { say('clicked'); }; p.click();")).Said);
}
