using System.Drawing;
using System.Text;

using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A click that reaches a file input -- by its label, by a script's <c>click()</c>, by a key -- and
/// <c>showPicker()</c> ask the host for its file picker (<see cref="InteractiveSession.TakePendingFilePick"/>),
/// once for each press of the user's and never without one, and the host's answer reaches the input that asked.
/// </summary>
/// <remarks>
/// <para>
/// <b>The page could not ask.</b> A host showed its picker for a click on the control it draws over a file input.
/// The upload button most pages have, a label or a button of their own beside an input that is not displayed, did
/// nothing.
/// </para>
/// <para>
/// What opens a picker, what becomes of the activation and what an answer does was measured in Chromium 159, with a
/// real mouse and real keys over the same markup and the browser's own report of the file chooser it opens. How the
/// request numbers an input, and that a later one replaces it, is between the bridge and its host.
/// </para>
/// </remarks>
public class FilePickRequestTests
{
    private const string PageUrl = "https://example.test/upload";

    private static readonly Dictionary<string, RectangleF> Boxes = new()
    {
        ["label"] = new(10, 10, 100, 30),
        ["button"] = new(10, 50, 100, 30),
        ["shown"] = new(10, 90, 150, 30),
        ["host"] = new(10, 130, 200, 30),
        ["inhost"] = new(10, 130, 100, 30),
        ["frame"] = new(10, 200, 300, 200),
        ["inframe"] = new(20, 210, 100, 30),
    };

    /// <summary>The page notes in <c>#out</c> what it is told to, and what a file input hears of the user's choice.</summary>
    private const string Helpers =
        "var notes = [], out = document.getElementById('out');" +
        "function $(id) { return document.getElementById(id); }" +
        "function note(text) { notes.push(text); out.textContent = notes.join('|'); }" +
        "function active() { return navigator.userActivation.isActive + '/' + navigator.userActivation.hasBeenActive; }" +
        "function listen(input, name) { ['input', 'change', 'cancel'].forEach(function (type) { input.addEventListener(type, function (e) {" +
        " note(name + ' ' + type + ' ' + e.isTrusted + ' ' + Array.from(input.files || []).map(function (f) { return f.name; }).join('+')); }); }); }" +
        "function attempt(call) { try { return 'returned ' + call(); } catch (e) { return e.name + ': ' + e.message; } }";

    private static InteractiveSession Start(string body, string script = "")
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = static () => new DeclaredFrameLayoutView(Boxes),
        }));
        var session = engine.ExecuteInteractive(
            [Helpers, script.Length > 0 ? script : ";"], [],
            $"<!DOCTYPE html><html><body style=\"margin:0\">{body}<div id=\"out\"></div></body></html>", PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }

    /// <summary>Presses and releases the main button in the middle of the box declared for <paramref name="id"/>.</summary>
    private static PointerInputResult Click(InteractiveSession session, string id)
    {
        var box = Boxes[id];
        double x = box.X + (box.Width / 2), y = box.Y + (box.Height / 2);
        session.DispatchPointer(new PointerInput(PointerInputKind.Down, x, y) { Buttons = 1 });
        return session.DispatchPointer(new PointerInput(PointerInputKind.Up, x, y));
    }

    /// <summary>Presses and releases a key, which types itself when it is a character.</summary>
    private static void Press(InteractiveSession session, string key, string code, int keyCode)
    {
        session.DispatchKey(new KeyboardInput(KeyboardInputKind.Down, key, code) { KeyCode = keyCode });
        if (key.Length == 1)
            session.DispatchText(new TextInput(key));
        session.DispatchKey(new KeyboardInput(KeyboardInputKind.Up, key, code) { KeyCode = keyCode });
    }

    /// <summary>Runs <paramref name="script"/> in the page, with no press of the user's.</summary>
    private static void Run(InteractiveSession session, string script)
    {
        session.RunJavaScriptUrl("javascript:void((function () { " + Uri.EscapeDataString(script) + " })())");
        session.SettleLoadWindow();
    }

    private static string Notes(InteractiveSession session) => PageProbe.OutOf(session.SettleLoadWindow(), decode: true);

    private static ChosenFile File(string name) =>
        new(name, "text/plain", DateTimeOffset.FromUnixTimeMilliseconds(1700000000000), Encoding.UTF8.GetBytes(name));

    private const string Hidden = "style=\"display:none\"";

    /// <summary>
    /// A click on the label of an input that is not displayed asks for its picker: the input counted among the
    /// page's file inputs, displayed or not, whether it takes several files, and what it accepts. The request is
    /// taken once. The file the user chooses is the input's, with <c>input</c> and <c>change</c>.
    /// </summary>
    [Theory]
    [InlineData("<label id=\"label\" for=\"up\">Upload</label><input type=\"file\" id=\"up\" multiple accept=\"image/*,.pdf\" " + Hidden + ">")]
    [InlineData("<label id=\"label\">Upload<input type=\"file\" id=\"up\" multiple accept=\"image/*,.pdf\" " + Hidden + "></label>")]
    public void ALabelsClickAsksForThePickerOfItsInput(string upload)
    {
        using var session = Start(
            $"<input type=\"file\"><input type=\"text\"><div {Hidden}><input type=\"FILE\"></div>{upload}<input type=\"file\">",
            "listen($('up'), 'up');");

        Assert.Null(session.TakePendingFilePick());
        Assert.False(Click(session, "label").DefaultPrevented);

        var request = session.TakePendingFilePick();
        Assert.NotNull(request);
        Assert.Equal((2, true, "image/*,.pdf"), (request.FileInputIndex, request.Multiple, request.Accept));
        Assert.Empty(request.Files);
        Assert.Null(session.TakePendingFilePick());

        Assert.True(session.SetFilesByUser(request.FileInputIndex, [File("a.txt"), File("b.txt")]));
        Assert.Equal("up input true a.txt+b.txt|up change true a.txt+b.txt", Notes(session));
    }

    /// <summary>
    /// A label focuses its file input, if that is displayed, clicks it, and then the picker is asked for: once, for
    /// a script's click on the label as for the user's. An input that a listener of the focus disables is not
    /// clicked. A label in a summary keeps the click from the details.
    /// </summary>
    [Theory]
    [InlineData("label", "", "", true, "focus true|click true 1|up false")]
    [InlineData("label", Hidden, "", true, "click true 1|body false")]
    [InlineData("label", "", "$('up').addEventListener('focus', function () { $('up').disabled = true; });", false, "focus true|body false")]
    [InlineData("button", "", "$('button').addEventListener('click', function () { $('label').click(); });", true, "focus true|click false 0|up false")]
    public void ALabelFocusesItsInputBeforeItAsks(string pressed, string attributes, string script, bool asks, string heard)
    {
        using var session = Start(
            "<details id=\"details\"><summary><label id=\"label\" for=\"up\">Upload</label></summary>more</details>" +
            $"<button id=\"button\">Upload</button><input type=\"file\" id=\"up\" {attributes}>",
            "$('up').addEventListener('focus', function (e) { note('focus ' + e.isTrusted); });" +
            "$('up').addEventListener('click', function (e) { note('click ' + e.isTrusted + ' ' + e.detail); });" + script);

        Click(session, pressed);

        Assert.Equal(asks ? 0 : null, session.TakePendingFilePick()?.FileInputIndex);
        Assert.Null(session.TakePendingFilePick());
        session.SettleLoadWindow();
        Run(session, "note((document.activeElement.id || 'body') + ' ' + $('details').open);");
        Assert.Equal(heard, Notes(session));
    }

    /// <summary>
    /// A script's click -- on the input or its label, there and then, from a timer or after a promise -- asks for
    /// the picker in answer to the user's click. With no press of the user's it does nothing: not as the page
    /// loads, nor afterwards.
    /// </summary>
    [Theory]
    [InlineData("$('up').click();")]
    [InlineData("$('up').dispatchEvent(new MouseEvent('click'));")]
    [InlineData("$('for').click();")]
    [InlineData("setTimeout(function () { $('up').click(); }, 1000);")]
    [InlineData("Promise.resolve().then(function () { $('up').click(); });")]
    public void AScriptsClickAsksOnlyAfterTheUsers(string script)
    {
        using var session = Start(
            $"<button id=\"button\">Upload</button><label id=\"for\" for=\"up\"></label><input type=\"file\" id=\"up\" {Hidden}>",
            $"function ask() {{ {script} }} ask(); $('button').addEventListener('click', ask);");
        Assert.Null(session.TakePendingFilePick());
        Run(session, "ask();");
        Assert.Null(session.TakePendingFilePick());

        Click(session, "button");
        session.SettleLoadWindow();

        var request = session.TakePendingFilePick();
        Assert.Equal((0, false, ""), (request?.FileInputIndex, request?.Multiple, request?.Accept));
    }

    /// <summary>
    /// The picker uses the user's activation up, so one press asks once: for the first of two inputs a listener
    /// clicks, for one it clicks twice, and for the input of a label whose listener clicks it as well.
    /// </summary>
    [Theory]
    [InlineData("button", "$('button').addEventListener('click', function () { $('up').click(); note(active()); $('other').click(); });")]
    [InlineData("button", "$('button').addEventListener('click', function () { $('up').click(); note(active()); $('up').click(); });")]
    [InlineData("label", "$('label').addEventListener('click', function () { $('up').click(); note(active()); });")]
    public void OnePressAsksOnce(string pressed, string script)
    {
        using var session = Start(
            $"<label id=\"label\" for=\"up\">Upload</label><button id=\"button\">Upload</button><input type=\"file\" id=\"other\" {Hidden}><input type=\"file\" id=\"up\" {Hidden}>",
            script);

        Click(session, pressed);

        Assert.Equal(1, session.TakePendingFilePick()?.FileInputIndex);
        Assert.Null(session.TakePendingFilePick());
        Assert.Equal("false/true", Notes(session));

        Run(session, "$('up').click();");
        Assert.Null(session.TakePendingFilePick());

        // The next press activates the page again.
        Click(session, pressed);
        Assert.Equal(1, session.TakePendingFilePick()?.FileInputIndex);
    }

    /// <summary>
    /// No picker for a click that was cancelled, on the label or the input; for a disabled input, by its own
    /// <c>disabled</c> or a fieldset's; for one a listener disabled, made another type or took out of its label;
    /// or for an <c>Event</c> that is no click. None of them uses the activation up.
    /// </summary>
    [Theory]
    [InlineData("label", "", "$('label').addEventListener('click', function (e) { e.preventDefault(); });")]
    [InlineData("label", "", "$('up').addEventListener('click', function (e) { e.preventDefault(); });")]
    [InlineData("label", "", "document.addEventListener('click', function (e) { if (e.target === $('up')) e.preventDefault(); });")]
    [InlineData("label", "disabled", "")]
    [InlineData("label", "", "$('set').disabled = true;")]
    [InlineData("label", "", "$('up').addEventListener('click', function () { $('up').disabled = true; });")]
    [InlineData("label", "", "$('up').addEventListener('click', function () { $('up').type = 'text'; });")]
    [InlineData("label", "", "$('label').addEventListener('click', function () { $('up').remove(); });")]
    [InlineData("button", "disabled", "$('button').addEventListener('click', function () { $('up').click(); });")]
    [InlineData("button", "disabled", "$('button').addEventListener('click', function () { $('up').dispatchEvent(new MouseEvent('click')); });")]
    [InlineData("button", "", "$('button').addEventListener('click', function () { $('up').dispatchEvent(new Event('click')); });")]
    [InlineData("shown", "", "$('shown').addEventListener('click', function (e) { e.preventDefault(); });")]
    public void WhatAsksForNothing(string pressed, string attributes, string script)
    {
        using var session = Start(
            $"<label id=\"label\" for=\"up\">Upload</label><button id=\"button\">Upload</button><input type=\"file\" id=\"shown\">" +
            $"<fieldset id=\"set\"><input type=\"file\" id=\"up\" {attributes} {Hidden}></fieldset>",
            script);

        Click(session, pressed);

        Assert.Null(session.TakePendingFilePick());
        Run(session, "note(active());");
        Assert.Equal("true/true", Notes(session));
    }

    /// <summary>What the input is once its click's listeners have run is what counts: its type, and how many files it takes.</summary>
    [Fact]
    public void AnInputIsJudgedAfterItsClicksListeners()
    {
        using var session = Start(
            "<input type=\"text\" id=\"shown\">",
            "$('shown').addEventListener('click', function (e) { e.target.type = 'file'; e.target.multiple = true; e.target.accept = '.csv'; });");

        Click(session, "shown");

        var request = session.TakePendingFilePick();
        Assert.Equal((0, true, ".csv"), (request?.FileInputIndex, request?.Multiple, request?.Accept));
    }

    /// <summary>What a script changes on the input once its click has asked is not in the request any more.</summary>
    [Fact]
    public void ARequestIsWhatTheInputWasWhenItAsked()
    {
        using var session = Start(
            $"<button id=\"button\">Upload</button><input type=\"file\" id=\"up\" accept=\".csv\" multiple {Hidden}>",
            "$('button').addEventListener('click', function () { $('up').click(); $('up').accept = '.txt'; $('up').multiple = false; });");

        Click(session, "button");

        var request = session.TakePendingFilePick();
        Assert.Equal((0, true, ".csv"), (request?.FileInputIndex, request?.Multiple, request?.Accept));
    }

    /// <summary>
    /// The user's click on the input itself asks, and so do Enter and Space on it while it is focused, with the
    /// click between their events that a button has. Enter with its <c>keypress</c> cancelled does not.
    /// </summary>
    [Fact]
    public void AClickOrAKeyOnTheInputAsks()
    {
        using var session = Start(
            "<input type=\"file\" id=\"shown\">",
            "['keydown', 'keypress', 'click', 'keyup'].forEach(function (type) { $('shown').addEventListener(type, function (e) {" +
            " note(type + (type === 'click' ? ' ' + e.isTrusted + ' ' + e.detail : '')); if (window.refuse === type) e.preventDefault(); }); });");

        Click(session, "shown");
        Assert.Equal(0, session.TakePendingFilePick()?.FileInputIndex);

        Press(session, "Enter", "Enter", 13);
        Assert.Equal(0, session.TakePendingFilePick()?.FileInputIndex);
        Press(session, " ", "Space", 32);
        Assert.Equal(0, session.TakePendingFilePick()?.FileInputIndex);
        Assert.Equal("click true 1|keydown|keypress|click true 0|keyup|keydown|keypress|keyup|click true 0", Notes(session));

        Run(session, "window.refuse = 'keypress';");
        Press(session, "Enter", "Enter", 13);
        Assert.Null(session.TakePendingFilePick());
    }

    /// <summary>A key the user presses activates the page for a script's click, unless it is Escape.</summary>
    [Fact]
    public void AScriptsClickAsksAfterAKeyThatActivates()
    {
        using var session = Start(
            $"<input type=\"file\" id=\"up\" {Hidden}>",
            "document.addEventListener('keydown', function () { $('up').click(); });");

        Press(session, "Escape", "Escape", 27);
        Assert.Null(session.TakePendingFilePick());

        Press(session, "u", "KeyU", 85);
        Assert.NotNull(session.TakePendingFilePick());
    }

    /// <summary>
    /// <c>showPicker()</c> asks with no click and throws what Chromium does: an <c>InvalidStateError</c> for a
    /// disabled input, before anything else, and a <c>NotAllowedError</c> without the user's activation, which it
    /// uses up on an input of any type. It is a method of <c>HTMLInputElement.prototype</c>.
    /// </summary>
    [Fact]
    public void ShowPickerAsksWithNoClick()
    {
        const string failure = "Failed to execute 'showPicker' on 'HTMLInputElement': HTMLInputElement::showPicker() ";
        using var session = Start(
            $"<button id=\"button\">Upload</button><input type=\"file\" id=\"up\" accept=\".txt\" {Hidden}><input type=\"file\" id=\"off\" disabled><input id=\"text\">",
            "$('up').addEventListener('click', function () { note('clicked'); });" +
            "var tried = ['off', 'up'];" +
            "$('button').addEventListener('click', function () { tried.forEach(function (id) { note(attempt(function () { return $(id).showPicker(); }) + ' ' + active()); }); });" +
            "tried.forEach(function (id) { note(attempt(function () { return $(id).showPicker(); })); });");
        Assert.Null(session.TakePendingFilePick());

        Click(session, "button");
        var request = session.TakePendingFilePick();
        Assert.Equal((0, false, ".txt"), (request?.FileInputIndex, request?.Multiple, request?.Accept));

        Run(session, "tried = ['text', 'up'];");
        Click(session, "button");
        Assert.Null(session.TakePendingFilePick());

        Run(session,
            "note([typeof HTMLInputElement.prototype.showPicker, HTMLInputElement.prototype.showPicker.length, $('up').hasOwnProperty('showPicker')].join());" +
            "note(attempt(function () { return HTMLInputElement.prototype.showPicker.call($('button')); }));");
        Assert.Equal(
            string.Join('|',
                $"InvalidStateError: {failure}cannot be used on immutable controls.",
                $"NotAllowedError: {failure}requires user activation.",
                $"InvalidStateError: {failure}cannot be used on immutable controls. true/true",
                "returned undefined false/true",
                "returned undefined false/true",
                $"NotAllowedError: {failure}requires user activation. false/true",
                "function,0,false",
                "TypeError: Illegal invocation"),
            Notes(session));
    }

    /// <summary>
    /// <c>multiple</c> and <c>accept</c> reflect their attributes on an input of any type, as they are written
    /// there, from <c>HTMLInputElement.prototype</c>.
    /// </summary>
    [Fact]
    public void MultipleAndAcceptReflectTheirAttributes()
    {
        using var session = Start(
            "<input type=\"file\" id=\"up\" accept=\" .PDF , image/* \" multiple=\"x\"><input id=\"text\">",
            "note(JSON.stringify([$('up').accept, $('up').multiple, $('text').accept, $('text').multiple]));" +
            "$('text').accept = null; $('text').multiple = 'yes'; note([$('text').getAttribute('accept'), $('text').getAttribute('multiple') === ''].join());" +
            "$('up').accept = ''; $('up').multiple = 0; note([$('up').getAttribute('accept') === '', $('up').hasAttribute('multiple')].join());" +
            "note(attempt(function () { return HTMLInputElement.prototype.accept; }));" +
            "note(['accept', 'multiple'].map(function (name) { return $('up').hasOwnProperty(name); }).join());");

        Assert.Equal(
            "[\" .PDF , image/* \",true,\"\",false]|null,true|true,false|TypeError: Illegal invocation|false,false",
            Notes(session));
    }

    /// <summary>
    /// An input that is not in the page asks as well: one a script made and only clicked, and one it took out
    /// again right after, as pages do. It has no place to be counted at, and the answer reaches it all the same,
    /// its <c>change</c> included.
    /// </summary>
    [Theory]
    [InlineData("made.click();")]
    [InlineData("document.body.prepend(made); made.click(); made.remove();")]
    public void AnInputThatIsNotInThePageAsks(string click)
    {
        using var session = Start(
            "<button id=\"button\">Upload</button><input type=\"file\" id=\"up\">",
            "listen($('up'), 'up');" +
            "$('button').addEventListener('click', function () { var made = document.createElement('input'); made.type = 'file';" +
            " made.multiple = true; made.accept = 'image/*'; listen(made, 'made'); " + click + " });");

        Click(session, "button");
        var request = session.TakePendingFilePick();
        Assert.Equal((-1, true, "image/*"), (request?.FileInputIndex, request?.Multiple, request?.Accept));
        Assert.True(session.SetFilesByUser(-1, [File("a.txt")]));
        Assert.Equal("made input true a.txt|made change true a.txt", Notes(session));

        // Answered: there is nobody left at that number.
        Assert.False(session.SetFilesByUser(-1, [File("b.txt")]));
        Assert.False(session.CancelFilePickByUser(-1));

        Click(session, "button");
        Assert.Equal(-1, session.TakePendingFilePick()?.FileInputIndex);
        Assert.True(session.CancelFilePickByUser(-1));
        Assert.Equal("made input true a.txt|made change true a.txt|made cancel true ", Notes(session));
    }

    /// <summary>
    /// The answer is for the input that asked, whatever the page did while the user chose: with another put before
    /// it, which has its number now, or disabled. It is nobody's once the input is no file input any more.
    /// </summary>
    [Theory]
    [InlineData("var other = document.createElement('input'); other.type = 'file'; listen(other, 'other'); document.body.prepend(other);", true)]
    [InlineData("$('up').disabled = true;", true)]
    [InlineData("$('up').remove();", true)]
    [InlineData("$('up').type = 'text';", false)]
    public void TheAnswerIsForTheInputThatAsked(string meanwhile, bool answered)
    {
        using var session = Start(
            $"<label id=\"label\" for=\"up\">Upload</label><input type=\"file\" id=\"up\" {Hidden}>",
            "var up = $('up'); listen(up, 'up');");

        Click(session, "label");
        Assert.Equal(0, session.TakePendingFilePick()?.FileInputIndex);
        Run(session, meanwhile);

        Assert.Equal(answered, session.SetFilesByUser(0, [File("a.txt")]));
        Assert.Equal(answered ? "up input true a.txt|up change true a.txt" : "", Notes(session));
    }

    /// <summary>A number the host took no request for is a place in the page, as it always was: here of the input that has it now.</summary>
    [Fact]
    public void AnAnswerToNoRequestGoesByThePage()
    {
        using var session = Start(
            $"<label id=\"label\" for=\"up\">Upload</label><input type=\"file\" id=\"up\" {Hidden}><input type=\"file\" id=\"other\">",
            "listen($('up'), 'up'); listen($('other'), 'other');");
        Click(session, "label");
        Assert.Equal(0, session.TakePendingFilePick()?.FileInputIndex);

        Assert.True(session.SetFilesByUser(1, [File("b.txt")]));
        Assert.True(session.CancelFilePickByUser(0));
        Assert.True(session.SetFilesByUser(0, [File("a.txt")]));

        Assert.Equal(
            "other input true b.txt|other change true b.txt|up cancel true |up input true a.txt|up change true a.txt",
            Notes(session));
    }

    /// <summary>
    /// The request carries the files the input holds, for a host that adds one at a time to them. A page that
    /// empties its input once it has read a choice, as upload widgets do, has none there the next time.
    /// </summary>
    [Fact]
    public void TheRequestCarriesTheFilesTheInputHolds()
    {
        using var session = Start($"<label id=\"label\" for=\"up\">Upload</label><input type=\"file\" id=\"up\" multiple {Hidden}>");

        Click(session, "label");
        session.TakePendingFilePick();
        session.SetFilesByUser(0, [File("a.txt"), File("b.txt")]);

        Click(session, "label");
        Assert.Equal(["a.txt", "b.txt"], session.TakePendingFilePick()!.Files.Select(static file => file.Name));
        Assert.True(session.CancelFilePickByUser(0));

        Run(session, "$('up').value = '';");
        Click(session, "label");
        Assert.Empty(session.TakePendingFilePick()!.Files);
    }

    /// <summary>A request the host has not taken when the user makes the next is replaced by it.</summary>
    [Fact]
    public void ALaterRequestReplacesOneNotTaken()
    {
        using var session = Start(
            $"<label id=\"label\" for=\"up\">Upload</label><input type=\"file\" id=\"up\" {Hidden}><input type=\"file\" id=\"shown\">");

        Click(session, "label");
        Click(session, "shown");

        Assert.Equal(1, session.TakePendingFilePick()?.FileInputIndex);
        Assert.Null(session.TakePendingFilePick());
    }

    /// <summary>
    /// An input in a component is counted where the page is drawn with it, as the host counts, and its label in
    /// the component asks for it.
    /// </summary>
    [Fact]
    public void AnInputInAComponentIsCountedAsThePageIsDrawn()
    {
        using var session = Start(
            "<input type=\"file\"><div id=\"host\"><template shadowrootmode=\"open\"><label id=\"inhost\" for=\"up\">Upload</label>" +
            $"<input type=\"file\" {Hidden}><input type=\"file\" id=\"up\" {Hidden}></template></div><input type=\"file\" id=\"shown\">");

        Click(session, "inhost");
        Assert.Equal(2, session.TakePendingFilePick()?.FileInputIndex);

        Click(session, "shown");
        Assert.Equal(3, session.TakePendingFilePick()?.FileInputIndex);
    }

    private const string FrameWithUpload =
        "<iframe id=\"frame\" srcdoc=\"<body><label id=inframe for=up>Upload</label><input type=file id=up hidden><script>" +
        "document.getElementById('up').addEventListener('change', function (e) { note('frame ' + (window !== parent) + ' ' + e.target.files[0].name); });" +
        "</script></body>\"></iframe>";

    /// <summary>
    /// An input in a frame asks too, and is not among the page's. The answer reaches it as the frame's own script,
    /// and its picker has used the page's activation up with the frame's.
    /// </summary>
    [Fact]
    public void AnInputInAFrameAsks()
    {
        using var session = Start($"<input type=\"file\">{FrameWithUpload}", "$('frame').contentWindow;");

        Click(session, "inframe");
        Assert.Equal(-1, session.TakePendingFilePick()?.FileInputIndex);
        Run(session, "note('page ' + active());");

        Assert.True(session.SetFilesByUser(-1, [File("a.txt")]));
        Assert.Equal("page false/true|frame true a.txt", Notes(session));
    }

    /// <summary>
    /// A frame of another origin gets the files for an input of its own, as its own script. One of the page's, which
    /// its script can only have from a global the page keeps it in, asks for nothing: the frame's listener would hear
    /// the answer as the page's script.
    /// </summary>
    [Theory]
    [InlineData(FrameScene.SandboxedSrcdoc, "document.createElement('input')", true)]
    [InlineData(FrameScene.SandboxedSrcdoc, "document.createRange().createContextualFragment('<input>').firstChild", true)]
    [InlineData(FrameScene.SandboxedSrcdoc, "thePages", false)]
    [InlineData(FrameScene.Data, "document.createElement('input')", true)]
    [InlineData(FrameScene.Data, "thePages", false)] // the page may read the frame, and not the frame the page
    public void AFrameOfAnotherOriginAsksForItsOwnInputsOnly(string kind, string made, bool asks)
    {
        var frame =
            "<body><button id=inframe>Upload</button><script>" +
            $"document.getElementById('inframe').addEventListener('click', function () {{ var made = {made}; made.type = 'file';" +
            " made.addEventListener('change', function () { note(window === window.parent ? 'as the page' : 'as the frame'); }); note('clicking'); made.click(); });" +
            "</script></body>";
        using var session = Start(
            $"<iframe id=\"frame\" {FrameScene.Attributes(kind, frame)}></iframe>",
            "var thePages = document.createElement('input'); $('frame').contentWindow;");

        Click(session, "inframe");

        Assert.Equal(asks ? -1 : null, session.TakePendingFilePick()?.FileInputIndex);
        Assert.Equal(asks, session.SetFilesByUser(-1, [File("a.txt")]));
        Assert.Equal(asks ? "clicking|as the frame" : "clicking", Notes(session));
    }

    /// <summary>
    /// A frame that has loaded another document by the time the user has chosen gets no answer, and one that has by
    /// the time the host asks made no request: the listeners of its old document would run as the page's script.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFrameThatHasMovedOnGetsNoAnswer(bool taken)
    {
        using var session = Start(FrameWithUpload, "$('frame').contentWindow;");

        Click(session, "inframe");
        if (taken)
            Assert.NotNull(session.TakePendingFilePick());
        Run(session, "$('frame').srcdoc = '<p>Thanks</p>'; $('frame').contentWindow;");

        if (!taken)
            Assert.Null(session.TakePendingFilePick());
        Assert.False(session.SetFilesByUser(-1, [File("a.txt")]));
        Assert.DoesNotContain("a.txt", Notes(session), StringComparison.Ordinal);
    }
}
