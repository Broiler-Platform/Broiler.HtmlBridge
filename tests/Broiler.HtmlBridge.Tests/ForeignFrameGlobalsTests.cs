using System.Net;

using static Broiler.HtmlBridge.Tests.NestedFramePage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a page and a frame of another origin declare under the same name: each goes on with its own, though all documents
/// share one global object here. The page went on with the frame's, and called a function of that as its own script.
/// </summary>
/// <remarks>What is expected here is what Chromium 159 says on the same page.</remarks>
public class ForeignFrameGlobalsTests
{
    /// <summary>Declares a function, a value, and a count that begins alike in every document.</summary>
    private static string Declare(string name) =>
        $"function who() {{ return '{name}'; }} var mine = '{name}', count = 0; function up() {{ return ++count; }}";

    /// <summary>Tells the page what is under these names after <paramref name="at"/> milliseconds, and the count once more later.</summary>
    private static string Tell(string name, int at) =>
        $"setTimeout(function () {{ top.postMessage('{name} ' + who() + ' ' + mine + ' ' + up(), '*'); }}, {at});" +
        $"setTimeout(function () {{ top.postMessage('{name} ' + up(), '*'); }}, {at + 600});";

    private static string Document(string name, int at, string more = "") => $"<script>{Declare(name)}{Tell(name, at)}</script>{more}";

    /// <summary>A page keeps its functions and its state whatever a frame of another origin calls its own, and so does the frame.</summary>
    [Theory]
    [InlineData("of another origin")]
    [InlineData("sandboxed")]
    [InlineData("data:")]
    public void APageKeepsWhatAForeignFrameDeclaresToo(string kind)
    {
        var frame = kind switch
        {
            "of another origin" => "<iframe src=\"http://other.test/frame\"></iframe>",
            "sandboxed" => $"<iframe sandbox=\"allow-scripts\" srcdoc=\"{WebUtility.HtmlEncode(Document("frame", 100))}\"></iframe>",
            _ => $"<iframe src=\"data:text/html,{Uri.EscapeDataString(Document("frame", 100))}\"></iframe>",
        };

        Assert.Equal("page load|frame frame frame 1|page page page 1|frame 2|page 2",
            Run(frame, Declare("page") + Tell("page", 300), ("other.test/frame", Document("frame", 100))).Said);
    }

    /// <summary>So do a page, a frame in it and one in that, as a shop, its payment service and a bank are.</summary>
    [Fact]
    public void AFrameInAForeignFrameTakesNothingFromEither() =>
        Assert.Equal("page load|inner inner inner 1|outer outer outer 1|page page page 1|inner 2|outer 2|page 2",
            Run("<iframe src=\"http://other.test/outer\"></iframe>", Declare("page") + Tell("page", 500),
                ("other.test/outer", Document("outer", 300, "<iframe src=\"http://third.test/inner\"></iframe>")),
                ("third.test/inner", Document("inner", 100))).Said);

    /// <summary>Whatever runs a script of the frame, that finds what the frame declared: a message, a reaction, a handler in an attribute, a frame of an animation.</summary>
    [Fact]
    public void EveryScriptOfAForeignFrameFindsItsOwn() =>
        Assert.Equal("page load|page|message frame|then frame|click frame|animation frame|page",
            Run("<iframe id=\"f\" src=\"http://other.test/frame\"></iframe>",
                Declare("page") + Later("document.getElementById('f').contentWindow.postMessage('go', '*'); say(who());", 200) + Later("say(who());", 500),
                ("other.test/frame", $"<p id=\"p\" onclick=\"top.postMessage('click ' + who(), '*')\"></p><script>{Declare("frame")}" +
                    "function tell(what) { top.postMessage(what + ' ' + who(), '*'); }" +
                    "onmessage = function () { tell('message'); Promise.resolve().then(function () {" +
                    " tell('then'); document.getElementById('p').click(); requestAnimationFrame(function () { tell('animation'); }); }); };</script>")).Said);

    /// <summary>The next document of the frame has its own again, and the page still has what it had.</summary>
    [Fact]
    public void TheNextDocumentOfAForeignFrameHasItsOwn() =>
        Assert.Equal("page load|one one one 1|page|two two two 1|page|two 2",
            Run("<iframe id=\"f\" src=\"http://other.test/one\"></iframe>",
                Declare("page") + Later("say(who()); document.getElementById('f').src = 'http://third.test/two';", 300) + Later("say(who());", 700),
                ("other.test/one", Document("one", 100)), ("third.test/two", Document("two", 100))).Said);

    /// <summary>
    /// Frames of the page's own origin work together with it: what they count by a function of the page, or hand to that,
    /// is the page's.
    /// </summary>
    [Fact]
    public void FramesOfThePagesOriginStillChangeWhatIsThePages() =>
        Assert.Equal("page load|3 of the frame",
            Run("<iframe src=\"/frame\"></iframe><iframe src=\"/frame\"></iframe><iframe src=\"/frame\"></iframe>",
                "var loaded = 0, ready = function () { return 'nothing'; }; function frameLoaded(tell) { loaded++; ready = tell; }" +
                Later("say(loaded + ' ' + ready());", 200),
                ("/frame", "<script>parent.frameLoaded(function () { return 'of the frame'; })</script>")).Said);
}
