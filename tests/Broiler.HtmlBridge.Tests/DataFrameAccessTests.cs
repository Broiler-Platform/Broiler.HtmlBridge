using System.Drawing;
using System.Net;

using Broiler.HtmlBridge;

using static Broiler.HtmlBridge.Tests.FrameScene;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a <c>data:</c> frame that is not sandboxed and the page that has it can reach of each other. A
/// <c>data:</c> document has an opaque origin, and a browser refuses each the other. This bridge lets a page reach
/// into its <c>data:</c> frames, whose markup it wrote itself, and a <c>data:</c> frame nothing of the page.
/// </summary>
/// <remarks>
/// <para>
/// <b>What let the page in let the frame out.</b> Both were judged by the page's origin, whichever of them asked. So
/// markup from anywhere that a page put in a <c>data:</c> URL read the page, its storage and its other frames, ran
/// <c>javascript:</c> URLs in it, sent it elsewhere, and read any page of its site that the frame embedded.
/// </para>
/// <para>What the frame gets was measured in Chromium 159, as HTML and as XHTML.</para>
/// </remarks>
public class DataFrameAccessTests
{
    /// <summary>Says what came of each of the calls named: its answer, or the error it threw.</summary>
    private const string Tries =
        "function tries(calls) { for (var name in calls) say(name + ': ' + attempt(calls[name])); }";

    private const string Refused = "threw SecurityError";

    private static string DocumentOf(string kind, string script, string head = "", string body = "") =>
        kind is DataXhtml or SandboxedDataXhtml ? Xhtml(Tries + script, head, body) : Document(Tries + script, head, body);

    private static FrameScene Scene(
        string kind, string script, string head = "", string body = "", string pageScript = ";", Dictionary<string, RectangleF>? boxes = null) =>
        new(kind, DocumentOf(kind, script, head, body), "<title>the page</title>",
            // The frame's sibling, a document of the page's.
            "<iframe id=\"sibling\" name=\"sibling\" srcdoc=\"&lt;title&gt;the sibling&lt;/title&gt;\"></iframe>",
            "var ofThePage = 'the page\\'s'; document.getElementById('sibling').contentWindow;" + Tries + pageScript, boxes);

    // ---------------------------------------------------------------- the frame's script

    /// <summary>
    /// A <c>data:</c> frame has the page's window as a frame of any other origin has it: to post to, to count the frames
    /// of and to compare, and nothing to read or to set.
    /// </summary>
    [Theory]
    [InlineData(Data)]
    [InlineData(DataXhtml)]
    [InlineData(SandboxedData)] // which never had more
    [InlineData(SandboxedDataXhtml)]
    public void ADataFrameIsRefusedThePage(string kind)
    {
        using var scene = Scene(kind,
            // As the page has it once its own script has run.
            "setTimeout(function () { tries({" +
            " 'parent.document': function () { return parent.document.title; }," +
            " 'top.document': function () { return top.document.title; }," +
            " 'parent.location.href': function () { return parent.location.href; }," +
            " 'parent.localStorage': function () { return parent.localStorage.length; }," +
            " 'parent.ofThePage': function () { return parent.ofThePage; }," +
            " 'parent.name': function () { return parent.name; }," +
            " 'parent.name = ': function () { return parent.name = 'x'; }," +
            " 'parent.onload = ': function () { return parent.onload = function () { }; }," +
            " 'parent.length': function () { return parent.length; }," +
            " 'parent === top': function () { return parent === top; }," +
            " 'typeof parent.postMessage': function () { return typeof parent.postMessage; }" +
            "}); }, 0);");

        Assert.Equal(
            $"parent.document: {Refused}\ntop.document: {Refused}\nparent.location.href: {Refused}\nparent.localStorage: {Refused}\n" +
            $"parent.ofThePage: {Refused}\nparent.name: {Refused}\nparent.name = : {Refused}\nparent.onload = : {Refused}\n" +
            "parent.length: 2\nparent === top: true\ntypeof parent.postMessage: function",
            scene.Said);
    }

    /// <summary>
    /// Nor does it reach what is of the page's origin another way: the page's other frames, and a page of its site that
    /// the frame itself embeds, which comes with the user's cookies.
    /// </summary>
    [Theory]
    [InlineData(Data)]
    [InlineData(DataXhtml)]
    public void ADataFrameIsRefusedWhatIsOfThePagesOrigin(string kind)
    {
        using var scene = Scene(kind,
            "setTimeout(function () { var own = document.getElementsByTagName('iframe')[0]; tries({" +
            " 'the sibling': function () { return parent.frames[0].document.title; }," +
            " 'the sibling by name': function () { return parent.frames.sibling.location.href; }," +
            " 'contentDocument': function () { return own.contentDocument; }," +
            " 'contentWindow.document': function () { return own.contentWindow.document.title; }," +
            " 'frames[0].location.href': function () { return window.frames[0].location.href; }" +
            "}); }, 0);",
            body: "<iframe src=\"https://bank.test/statement.html\"></iframe>");

        Assert.Equal(
            $"the sibling: {Refused}\nthe sibling by name: {Refused}\ncontentDocument: null\ncontentWindow.document: {Refused}\n" +
            $"frames[0].location.href: {Refused}",
            scene.Said);
        Assert.Equal(["https://bank.test/statement.html"], scene.Asked);
    }

    /// <summary>
    /// It runs nothing in the page or in the page's frames, and does not send the page elsewhere on its own. The user's
    /// click in it lets it navigate the page, as it does any frame, and still not run a <c>javascript:</c> URL there.
    /// </summary>
    [Fact]
    public void ADataFrameRunsNothingInThePage()
    {
        const string attack =
            "function attack() { tries({" +
            " 'the sibling': function () { parent.frames[0].location = 'javascript:void say(\"ran in \" + document.title)'; }," +
            " 'the page': function () { top.location = 'javascript:void say(\"ran in \" + document.title)'; }" +
            "}); }";
        using var scene = Scene(Data,
            attack + "attack(); top.location = 'https://evil.test/early';" +
            "document.getElementById('press').addEventListener('click', function () { attack(); top.location = 'https://evil.test/clicked'; });",
            body: "<div id=\"press\">press</div>",
            boxes: new() { ["sibling"] = new(0, 0, 10, 10), ["frame"] = new(0, 40, 300, 150), ["press"] = new(0, 40, 300, 100) });

        // The page's, without the user, is a navigation that is not made; no error says so here.
        Assert.Equal($"the sibling: {Refused}\nthe page: undefined", scene.Said);
        Assert.Null(scene.Session.TakePendingNavigation());

        scene.Session.DispatchPointer(new PointerInput(PointerInputKind.Down, 20, 60) { Buttons = 1 });
        scene.Session.DispatchPointer(new PointerInput(PointerInputKind.Up, 20, 60));

        Assert.Equal($"the sibling: {Refused}\nthe page: undefined\nthe sibling: {Refused}\nthe page: {Refused}", scene.Said);
        Assert.Equal("https://evil.test/clicked", scene.Session.TakePendingNavigation()?.Url);
    }

    /// <summary>
    /// The frames that have its origin are its own to reach: a <c>srcdoc</c> and an <c>about:blank</c> one in it. Such a
    /// frame reaches it back, and the page no more than it does.
    /// </summary>
    [Fact]
    public void ADataFrameReachesTheFramesOfItsOrigin()
    {
        var inner = Document(Tries + "tries({" +
            " 'parent from the srcdoc frame': function () { return parent.document.title; }," +
            " 'top from the srcdoc frame': function () { return top.document.title; } });", "<title>inner</title>");
        using var scene = Scene(Data,
            "tries({" +
            " 'the srcdoc frame': function () { return document.querySelector('iframe').contentDocument.title; }," +
            " 'an about:blank frame': function () { var f = document.body.appendChild(document.createElement('iframe')); f.contentDocument.body.textContent = 'written'; return f.contentWindow.document.body.textContent; }" +
            "});",
            "<title>outer</title>",
            $"<iframe srcdoc=\"{WebUtility.HtmlEncode(inner)}\"></iframe>");

        Assert.Equal(
            $"parent from the srcdoc frame: outer\ntop from the srcdoc frame: {Refused}\nthe srcdoc frame: inner\nan about:blank frame: written",
            scene.Said);
    }

    /// <summary>A <c>data:</c> frame in another frame, a <c>data:</c> one or one of the page's origin, is refused that as it is the page.</summary>
    [Theory]
    [InlineData(Data)]
    [InlineData(Srcdoc)]
    public void ADataFrameIsRefusedTheFrameAroundIt(string outer)
    {
        var inner = Document(Tries + "tries({ 'parent': function () { return parent.document.title; }, 'top': function () { return top.document.title; } });");
        using var scene = Scene(outer, "document.querySelector('iframe').contentWindow;", "<title>outer</title>", $"<iframe {Attributes(Data, inner)}></iframe>");

        Assert.Equal($"parent: {Refused}\ntop: {Refused}", scene.Said);
    }

    // ---------------------------------------------------------------- the page's

    /// <summary>
    /// The page, and a frame of its origin, still reach its <c>data:</c> frames -- their documents, what their scripts
    /// declare, a <c>data:</c> frame in one -- and run <c>javascript:</c> URLs there, where a browser refuses it.
    /// </summary>
    [Fact]
    public void APageReachesItsDataFrames()
    {
        var inner = Document(";", "<title>inner</title>");
        using var scene = Scene(Data,
            "window.ofTheFrame = 'the frame\\'s'; document.querySelector('iframe').contentWindow;", "<title>outer</title>", $"<iframe {Attributes(Data, inner)}></iframe>",
            "tries({" +
            " 'contentDocument': function () { return document.getElementById('frame').contentDocument.title; }," +
            " 'contentWindow.ofTheFrame': function () { return document.getElementById('frame').contentWindow.ofTheFrame; }," +
            " 'the frame in it': function () { return frames[1].frames[0].document.title; }," +
            " 'from a frame of the page': function () { return document.getElementById('sibling').contentWindow.setTimeout ? 'has a window' : 'has none'; }" +
            "});" +
            "var reads = document.createElement('iframe'); reads.srcdoc = " +
            "'<script>top.postMessage(\"a frame of the page: \" + parent.frames[1].document.title, \"*\")</' + 'script>'; document.body.appendChild(reads); reads.contentWindow;" +
            "frames[1].location = 'javascript:void top.postMessage(\"ran in \" + document.title, \"*\")';");

        Assert.Equal(
            "contentDocument: outer\ncontentWindow.ofTheFrame: the frame's\nthe frame in it: inner\nfrom a frame of the page: has a window\n" +
            "a frame of the page: outer\nran in outer",
            scene.Said);
    }

    /// <summary>
    /// A frame of another origin does not reach the page's <c>data:</c> frames: they are open to who may read the page
    /// that wrote them, and to no one else.
    /// </summary>
    [Fact]
    public void AFrameOfAnotherOriginIsRefusedThePagesDataFrames()
    {
        using var scene = Scene(OtherOrigin,
            "setTimeout(function () { tries({ 'the data: frame': function () { return parent.frames[2].document.title; } }); }, 0);",
            pageScript: "var data = make('iframe', 'src', 'data:text/html,<title>x</title>'); document.body.appendChild(data); data.contentWindow;");

        Assert.Equal($"the data: frame: {Refused}", scene.Said);
    }

    /// <summary>
    /// A message's <c>source</c> is what its reader may have of the sender: the page has the frame's window, and the
    /// frame the page's as it has <c>parent</c>. Its <c>origin</c> is opaque to the page.
    /// </summary>
    [Fact]
    public void AMessagesSourceIsWhatItsReaderMayHave()
    {
        using var scene = Scene(Data,
            "addEventListener('message', function (e) { tries({" +
            " 'the frame hears from': function () { return e.origin + (e.source === parent ? ', its parent' : ''); }," +
            " 'and reads': function () { return e.source.document.title; } }); });" +
            "top.postMessage({ hello: 1 }, '*');",
            "<title>the frame</title>",
            pageScript:
            "addEventListener('message', function (e) { if (!e.data.hello) return; tries({" +
            " 'the page hears from': function () { return e.origin + (e.source === frames[1] ? ', its frame' : ''); }," +
            " 'and reads': function () { return e.source.document.title; } }); e.source.postMessage('hello', '*'); });");

        Assert.Equal(
            $"[object Object]\nthe page hears from: null, its frame\nand reads: the frame\nthe frame hears from: https://bank.test, its parent\nand reads: {Refused}",
            scene.Said);
    }
}
