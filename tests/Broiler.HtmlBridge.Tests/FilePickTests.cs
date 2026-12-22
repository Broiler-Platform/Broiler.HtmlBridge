using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A click that comes to a file input asks the host for its picker (<c>InteractiveSession.TakePendingFilePick</c>):
/// the user's, on the input or its label, and a script's after the user has done something in the page. What the
/// user chose goes back to the input that asked.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only the control a host drew over a visible input opened its picker.</b> An upload button is mostly a label
/// or a button that clicks a hidden input, and nothing came of that click.
/// </para>
/// <para>
/// When there is a picker was measured in Chromium with a real mouse and real keys, by the choosers its DevTools
/// protocol intercepts and by the <c>cancel</c> of those a headless one closes at once. What the input then hears
/// was too, by answering them.
/// </para>
/// </remarks>
public class FilePickTests
{
    private const string Hidden = "style=\"display: none\"";

    private const string Input = "<input type=\"file\" id=\"f\" " + Hidden + ">";

    /// <summary>A label and a button, and the file input that they are for, which is hidden.</summary>
    private const string Upload = "<label id=\"l\" for=\"f\">Upload</label><button id=\"b\">x</button>" + Input;

    private const string Boxes = "l 0,0,100,20 b 0,30,100,20 v 0,60,100,20";

    private static ComponentPage Page(string script = "", string body = Upload) => new(body, Boxes, script);

    private static ComponentPage ClickLabel(ComponentPage page) => page.Click(10, 10);

    private static ComponentPage ClickButton(ComponentPage page) => page.Click(10, 40);

    /// <summary>The user clicks an input or its label, which may be hidden, a component's or a frame's: it asks once.</summary>
    [Theory]
    [InlineData(Upload, 0)]
    [InlineData("<label id=\"l\"><b>Upload</b>" + Input + "</label>", 0)]
    [InlineData("<input type=\"file\" id=\"l\">", 0)]
    [InlineData("<label><input type=\"file\" id=\"l\"></label>", 0)]
    [InlineData("<input type=\"file\"><label id=\"l\" for=\"f\">x</label><input type=\"file\" hidden><input type=\" FILE \" id=\"f\">", 2)]
    [InlineData("<input type=\"file\"><x-c id=\"h\"><template shadowrootmode=\"open\"><label id=\"l\" for=\"f\">x</label>" + Input + "</template></x-c>", 1)]
    [InlineData("<input type=\"file\"><iframe id=\"l\" srcdoc=\"<label id='l' for='f'>x</label><input type='file' id='f' style='display: none'>\"></iframe>", -1)]
    public void AClickOnAnInputOrItsLabelAsksForAPicker(string body, int index)
    {
        using var page = Page(body: body);

        Assert.Equal(new FilePickRequest(index, false, string.Empty), ClickLabel(page).TakePicker());
        Assert.Null(page.TakePicker());
    }

    /// <summary>
    /// A script's click on an input asks when the user has just pressed something: right then, or in a timer. A
    /// move of the pointer is no press, and a page alone asks for nothing.
    /// </summary>
    [Theory]
    [InlineData("$('b').addEventListener('click', function () { $('f').click(); });")]
    [InlineData("$('b').addEventListener('click', function () { setTimeout(function () { $('f').click(); }, 50); });")]
    [InlineData("$('b').addEventListener('click', function () { Promise.resolve().then(function () { $('f').click(); }); });")]
    [InlineData("$('b').addEventListener('click', function () { $('l').click(); });")]
    [InlineData("$('b').addEventListener('click', function () { $('f').dispatchEvent(new MouseEvent('click')); });")]
    [InlineData("$('b').addEventListener('mousedown', function () { $('f').click(); });")]
    [InlineData("$('b').addEventListener('mousemove', function () { $('f').click(); });", false)]
    [InlineData("$('b').addEventListener('click', function () { $('f').dispatchEvent(new Event('click')); });", false)]
    public void AScriptsClickAsksAfterTheUsersPress(string script, bool asks = true)
    {
        using var page = Page(script + "$('f').click();");
        Assert.Null(page.TakePicker());

        page.Move(10, 40).Do("$('f').click()");
        Assert.Null(page.TakePicker());

        Assert.Equal(asks ? new FilePickRequest(0, false, string.Empty) : null, ClickButton(page).TakePicker());
    }

    /// <summary>
    /// A picker uses the user's activation up, in every document of the page: a script that clicks two inputs, or
    /// the one its label clicks too, gets one picker, for the first. The next press gives the next.
    /// </summary>
    [Fact]
    public void OnePressAsksForOnePicker()
    {
        using var page = Page(
            "function active() { return navigator.userActivation.isActive + ' ' + navigator.userActivation.hasBeenActive; }" +
            "$('l').addEventListener('click', function () { note(active()); $('f').click(); note(active()); });" +
            "$('b').addEventListener('click', function () { $('g').click(); $('f').click(); });" +
            "$('f').addEventListener('click', function (e) { note('click ' + e.isTrusted); });",
            Upload + "<input type=\"file\" id=\"g\" multiple " + Hidden + ">");

        Assert.Equal("true true, click false, false true, click true", ClickLabel(page).Notes());
        Assert.Equal(0, page.TakePicker()?.FileInputIndex);
        Assert.Null(page.TakePicker());

        Assert.Equal(new FilePickRequest(1, true, string.Empty), ClickButton(page).TakePicker());
        Assert.Null(page.TakePicker());

        // One the host left alone gives way to the next.
        Assert.Equal(0, ClickLabel(ClickButton(page)).TakePicker()?.FileInputIndex);
        Assert.Null(page.TakePicker());

        // Nor may the page's script click its own input on the press a frame opened a picker with.
        using var framed = Page(
            "function ask() { $('f').click(); note(navigator.userActivation.isActive); }",
            Input + "<iframe id=\"l\" srcdoc=\"<label id='l' for='g'>x</label><input type='file' id='g' style='display: none'>\"></iframe>");
        Assert.Equal(-1, ClickLabel(framed).TakePicker()?.FileInputIndex);
        Assert.Equal("false", framed.Do("ask()").Notes());
        Assert.Null(framed.TakePicker());
    }

    /// <summary>No picker for a click that is cancelled, or on an input that is disabled or no file input once its listeners are done.</summary>
    [Theory]
    [InlineData("$('l').addEventListener('click', function (e) { e.preventDefault(); });")]
    [InlineData("$('f').addEventListener('click', function (e) { e.preventDefault(); });")]
    [InlineData("$('f').disabled = true;")]
    [InlineData("var set = document.createElement('fieldset'); set.disabled = true; $('f').before(set); set.append($('f'));")]
    [InlineData("$('f').addEventListener('click', function () { $('f').disabled = true; });")]
    [InlineData("$('f').addEventListener('click', function () { $('f').type = 'text'; });")]
    public void AClickThatDoesNothingAsksForNothing(string script)
    {
        using var page = Page(script + "$('b').addEventListener('click', function () { $('f').click(); });");
        var labelIsCancelled = script.StartsWith("$('l')", StringComparison.Ordinal);

        Assert.Null(ClickLabel(page).TakePicker());
        Assert.Equal(labelIsCancelled, ClickButton(page).TakePicker() is not null);
    }

    /// <summary>
    /// The request says what the input takes as its click ends, whether the page wrote it or a script set it. What
    /// a script does to it after the click comes too late.
    /// </summary>
    [Fact]
    public void ARequestSaysWhatItsInputTakes()
    {
        using (var page = Page(body: "<label id=\"l\" for=\"f\">x</label><input type=\"file\" id=\"f\" multiple accept=\"image/*,.pdf\" " + Hidden + ">"))
            Assert.Equal(new FilePickRequest(0, true, "image/*,.pdf"), ClickLabel(page).TakePicker());

        using (var page = Page(
            "$('f').addEventListener('click', function () { $('f').multiple = true; $('f').accept = '.txt'; });" +
            "$('b').addEventListener('click', function () { $('f').click(); $('f').multiple = false; $('f').accept = '.zip'; });"))
        {
            Assert.Equal(new FilePickRequest(0, true, ".txt"), ClickButton(page).TakePicker());
            Assert.Equal("false .zip null", page.Ask("$('f').multiple + ' ' + $('f').accept + ' ' + $('f').getAttribute('multiple')"));
        }
    }

    /// <summary><c>accept</c> and <c>multiple</c> are the attributes, for an input of any type and for nothing else.</summary>
    [Fact]
    public void AcceptAndMultipleReflectTheirAttributes()
    {
        using var page = Page("var i = document.createElement('input'); i.type = 'file';");

        Assert.Equal(" false", page.Ask("i.accept + ' ' + i.multiple"));
        Assert.Equal("image/* true", page.Do("i.accept = 'image/*'; i.multiple = 1").Ask("i.getAttribute('accept') + ' ' + i.hasAttribute('multiple')"));
        Assert.Equal("null false", page.Do("i.accept = null; i.multiple = 0").Ask("i.getAttribute('accept') + ' ' + i.hasAttribute('multiple')"));
        Assert.Equal("true", page.Do("i.setAttribute('multiple', 'false')").Ask("i.multiple"));
        Assert.Equal("false false false", page.Ask("['accept', 'multiple', 'showPicker'].map(function (n) { return n in document.body; }).join(' ')"));
    }

    /// <summary>
    /// <c>showPicker()</c> asks as a click does, without a click. It says why it does not: the input is disabled, or
    /// the user has done nothing, or it had its picker. An input that has none to show, a text field, does nothing.
    /// </summary>
    [Fact]
    public void ShowPickerAsksToo()
    {
        const string immutable = "InvalidStateError: Failed to execute 'showPicker' on 'HTMLInputElement': HTMLInputElement::showPicker() cannot be used on immutable controls.";
        const string inactive = "NotAllowedError: Failed to execute 'showPicker' on 'HTMLInputElement': HTMLInputElement::showPicker() requires user activation.";
        using var page = Page(
            "function show(id) { try { note(id + ' ' + $(id).showPicker()); } catch (e) { note(e.name + ': ' + e.message); } }" +
            "var ids = []; $('b').addEventListener('click', function () { ids.forEach(show); });" +
            "$('f').addEventListener('click', function () { note('click'); });",
            Upload + "<input type=\"file\" id=\"off\" disabled><input type=\"file\" id=\"ro\" readonly><input id=\"t\"><input id=\"tro\" readonly>");

        Assert.Equal("function 0 true", page.Ask("['showPicker'].map(function (n) { var m = HTMLInputElement.prototype[n]; return typeof m + ' ' + m.length + ' ' + (n in $('t')); }).join()"));
        Assert.Equal($"{inactive}, {immutable}", page.Do("show('f'); show('off')").Notes());

        ComponentPage Show(string ids) => ClickButton(page.Do($"ids = '{ids}'.split(' ')"));
        Assert.Equal($"{immutable}, f undefined, {inactive}, {inactive}", Show("off f f t").Notes());
        Assert.Equal(new FilePickRequest(0, false, string.Empty), page.TakePicker());

        // A readonly is nothing to a file input.
        Assert.Equal($"{immutable}, ro undefined", Show("tro ro").Notes());
        Assert.Equal(2, page.TakePicker()?.FileInputIndex);

        Assert.Equal($"t undefined, {inactive}", Show("t f").Notes());
        Assert.Null(page.TakePicker());

        Assert.Equal("TypeError", page.Ask("(function () { try { HTMLInputElement.prototype.showPicker.call(document.body); } catch (e) { return e.name; } })()"));
    }

    /// <summary>Enter clicks a focused file input as it goes down, and Space as it comes up. A key on a button whose click clicks the input asks as well.</summary>
    [Fact]
    public void AKeyAsksToo()
    {
        using var page = Page(
            "listen('keydown click keyup', 'v'); $('b').addEventListener('click', function () { $('f').click(); });",
            "<button id=\"b\">x</button><input type=\"file\" id=\"v\">" + Input);

        page.Do("$('v').focus()");
        Assert.Equal("keydown v:v, click v:v, keyup v:v", page.Key("Enter").Notes());
        Assert.Equal(0, page.TakePicker()?.FileInputIndex);
        Assert.Equal("keydown v:v, keyup v:v, click v:v", page.Key(" ").Notes());
        Assert.Equal(0, page.TakePicker()?.FileInputIndex);

        page.Key("Tab");
        Assert.Null(page.TakePicker());

        page.Do("$('b').focus()").Key("Enter");
        Assert.Equal(1, page.TakePicker()?.FileInputIndex);
    }

    /// <summary>
    /// The files go to the input that asked, whatever the page does to it or puts before it while the picker is
    /// open, and it hears <c>input</c> and <c>change</c>. So does one that a script made and never put anywhere.
    /// </summary>
    [Theory]
    [InlineData("$('f').click();", 0)]
    [InlineData("$('f').click(); setTimeout(function () { $('b').before(other); }, 0);", 1)]
    [InlineData("$('f').click(); $('f').remove(); $('b').before(other);", -1)]
    [InlineData("$('f').click(); $('f').disabled = true;", 0)]
    [InlineData("$('f').click(); $('f').addEventListener('input', function () { $('f').remove(); });", 0)]
    [InlineData("f = document.createElement('input'); f.type = 'file'; f.id = 'made'; hear(f); f.click();", -1)]
    public void TheFilesGoToTheInputThatAsked(string script, int index)
    {
        using var page = Page(
            "var f = $('f'), other = document.createElement('input'); other.type = 'file'; other.id = 'other'; hear(f); hear(other);" +
            "function files(i) { return Array.from(i.files).map(function (file) { return file.name; }).join('+'); }" +
            "function hear(i) { ['input', 'change', 'cancel'].forEach(function (type) { i.addEventListener(type, function (e) { note(type + ' ' + i.id + ' ' + e.isTrusted + ' ' + files(i)); }); }); }" +
            $"$('b').addEventListener('click', function () {{ {script} }});");
        var id = script.Contains("'made'", StringComparison.Ordinal) ? "made" : "f";

        Assert.Equal(index, ClickButton(page).TakePicker()?.FileInputIndex);

        // The page puts another before it with the picker open.
        page.Do("document.body.prepend(other)");
        Assert.Equal($"input {id} true a.txt, change {id} true a.txt, a.txt", page.AnswerPicker(index, "a.txt").Ask("files(f)"));
        Assert.Equal(string.Empty, page.Ask("files(other)"));
    }

    /// <summary>A picker closed without a choice is heard by the input that asked, too.</summary>
    [Fact]
    public void AClosedPickerIsHeardByTheInputThatAsked()
    {
        using var page = Page(
            "$('b').addEventListener('click', function () { var i = document.createElement('input'); i.type = 'file';" +
            " i.addEventListener('cancel', function (e) { note('cancel ' + e.isTrusted + ' ' + e.bubbles); }); i.click(); });");

        Assert.Equal(-1, ClickButton(page).TakePicker()?.FileInputIndex);
        Assert.Equal("cancel true true", page.AnswerPicker(-1).Notes());

        // It has its answer: there is nobody behind that number any more.
        Assert.Equal(string.Empty, page.AnswerPicker(-1).AnswerPicker(-1, "a.txt").Notes());
    }

    /// <summary>
    /// A host's own choice, for an input whose picker it did not take from here, goes by the count, and leaves the
    /// answer of the one it did take for the input that asked.
    /// </summary>
    [Fact]
    public void AnInputThatDidNotAskIsCounted()
    {
        using var page = Page("listen('change', 'f v');", Upload + "<input type=\"file\" id=\"v\">");

        Assert.Equal("change v:v", page.AnswerPicker(1, "a.txt").Notes());

        Assert.Equal(0, ClickLabel(page).TakePicker()?.FileInputIndex);
        page.Do("$('b').before(document.createElement('p'), $('v'))");
        Assert.Equal("change f:f", page.AnswerPicker(1, "b.txt").Notes());
        Assert.Equal("change f:f", page.AnswerPicker(0, "c.txt").Notes());
        Assert.Equal("change v:v", page.AnswerPicker(0, "d.txt").Notes());
    }

    /// <summary>An input the page has made a text field of, with the picker open, takes no files and hears nothing.</summary>
    [Fact]
    public void AnInputThatIsNoFileInputAnyMoreGetsNothing()
    {
        using var page = Page("listen('input change cancel', 'f');");

        Assert.Equal(0, ClickLabel(page).TakePicker()?.FileInputIndex);
        Assert.Equal(string.Empty, page.Do("$('f').type = 'text'").AnswerPicker(0, "a.txt").Notes());
    }

    /// <summary>The input a frame's label is for gets the files in the frame.</summary>
    [Fact]
    public void AnInputInAFrameGetsItsFiles()
    {
        using var page = Page(
            "function inner() { return $('l').contentDocument.getElementById('f'); }",
            "<iframe id=\"l\" srcdoc=\"<label id='l' for='f'>x</label><input type='file' id='f' style='display: none'>\"></iframe><input type=\"file\" id=\"v\">");

        Assert.Equal(-1, ClickLabel(page).TakePicker()?.FileInputIndex);
        Assert.Equal("a.txt 0", page.AnswerPicker(-1, "a.txt").Ask("inner().files[0].name + ' ' + $('v').files.length"));
    }
}
