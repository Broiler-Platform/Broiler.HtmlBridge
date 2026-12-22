using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The files a user chose for a page's file input in the host's picker: what <c>input.files</c> lists,
/// what <c>input.value</c> reads, what a <c>FormData</c> and a submission carry -- and the <c>input</c> and
/// <c>change</c> the choice fires, or the <c>cancel</c> of a picker closed without one. And the page's request
/// for that picker, which a click on the input or its <c>showPicker()</c> makes.
/// </summary>
/// <remarks>
/// <para>
/// <b>The files stayed the host's.</b> A host that shows its own picker kept what the user chose for its
/// own submissions, read from the disk as it sent them, and the page knew nothing: <c>files</c> stayed an
/// empty list, <c>value</c> empty, no <c>change</c> fired, a <c>formdata</c> listener saw an empty file and
/// a script could not read or upload the file.
/// </para>
/// <para>
/// <b>As HTML and Chromium have it</b> (a picker cannot be driven from a
/// script, so its events are HTML's "update the file selection" and Chromium's
/// <c>FileInputType::SetFilesAndDispatchEvents</c>): the choice fires <c>input</c> -- bubbling, composed --
/// then <c>change</c>, and a closed picker <c>cancel</c>. <c>files</c> is one <c>FileList</c> per input,
/// <c>value</c> is <c>C:\fakepath\</c> and the first file's name, setting it to the empty string clears
/// the choice and setting it to anything else throws.
/// </para>
/// <para>
/// <b>A page could not ask for the picker.</b> A host showed it for a click on the control it draws over an
/// input. A click on the label of an input that is not displayed, or a script's <c>click()</c> on one, which is
/// how most pages draw their own upload button, came to nothing.
/// </para>
/// <para>
/// <b>When Chromium shows it, measured.</b> For the click of a user or a script that reaches the input -- by its
/// label, by Enter or Space -- and that no listener cancelled, and for <c>showPicker()</c>, with no click. Only
/// while the user's activation of the input's document lasts, which the picker consumes: a listener that clicks
/// two inputs, or the input its label clicks anyway, opens one picker, and a script the user did nothing for
/// opens none. The input is judged after the click's listeners ran, which may have disabled it or changed its
/// type. The answer is for the input that asked, also when the page has moved it or taken it out meanwhile.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The files the user chose for each file input, each with the page's File object for it, which every
    // read of input.files and every FormData built from the form hands out.
    private readonly ConditionalWeakTable<DomElement, List<(ChosenFile File, JsValue Object)>> _chosenFiles = new();

    // The picker the page asked for, until the host takes the request; and the input it was for with the number the
    // host was given for it, until the host answers.
    private (DomElement Input, bool Multiple, string Accept)? _pendingFilePick;
    private (DomElement Input, int Index)? _takenFilePick;

    /// <summary>The files the user chose for <paramref name="input"/>, with the page's object for each; none for an input nobody chose for.</summary>
    internal IReadOnlyList<(ChosenFile File, JsValue Object)> ChosenFilesOf(DomElement input) =>
        _chosenFiles.TryGetValue(input, out var files) ? files : [];

    /// <summary>A file input's <c>value</c>: <c>C:\fakepath\</c> and its first file's name, or the empty string (measured).</summary>
    internal string FileInputValue(DomElement input) =>
        ChosenFilesOf(input) is [var first, ..] ? @"C:\fakepath\" + first.File.Name : string.Empty;

    /// <summary>
    /// <c>value = value</c> on a file input: the empty string clears what the user chose, with no events;
    /// anything else is Chromium's <c>InvalidStateError</c> (measured).
    /// </summary>
    internal void SetFileInputValue(DomElement input, string value, IJsRealm realm)
    {
        if (value.Length > 0)
        {
            throw realm.DomError("InvalidStateError",
                "Failed to set the 'value' property on 'HTMLInputElement': This input element accepts a filename, which may only be programmatically set to the empty string.");
        }

        if (_chosenFiles.Remove(input))
            NoteElementStateChange();
    }

    /// <summary>
    /// The page asks the host for the picker of <paramref name="input"/>, a file input a click reached or a
    /// script called <c>showPicker()</c> on. A disabled one asks for nothing, nor does one in a document the user
    /// has not just activated. The request uses the activation up, and replaces one the host has not taken yet.
    /// </summary>
    private void RequestFilePick(DomElement input)
    {
        if (IsDisabledFormControl(input))
            return;

        // No script holds an input of another origin's document, but the one a frame's range parses
        // (createContextualFragment) belongs to the page here, and the answer would run the frame's listeners as
        // the page's script.
        if (CurrentScriptFrame() is { } frame && AreCrossOriginForAccess(FrameDocumentContext(frame), DocumentContextFor(input)))
            return;

        if (!HasTransientActivation(GetOwningDocument(input)))
        {
            RenderLogger.LogDebug(LogCategory.JavaScript, "DomBridge.click",
                "A click on a file input opens no picker without the user's activation");
            return;
        }

        ConsumeUserActivation();
        _pendingFilePick = (input, HasAttr(input, "multiple"), GetAttr(input, "accept") ?? string.Empty);
    }

    /// <summary>
    /// Installs what an input has for its picker on <c>HTMLInputElement.prototype</c>, as Chromium does:
    /// <c>accept</c> and <c>multiple</c>, which reflect their attributes whatever the input's type, and
    /// <c>showPicker()</c>, which a page looks for there. A no-op when the realm does not carry the interface.
    /// </summary>
    /// <remarks>
    /// A script that makes an input to click it sets the two as properties. They stayed on the object, and the
    /// request the click made knew of neither.
    /// </remarks>
    private void RegisterFileInputInterface()
    {
        var prototype = PrototypeHandleOfInterface("HTMLInputElement");
        if (!prototype.IsObject)
            return;

        DefinePrototypeAccessor(prototype, "accept",
            (in call) => JsValue.String(GetAttr(RequireInputReceiver(in call), "accept") ?? string.Empty),
            (in call) => Dom.Features.ElementReflectionBinding.SetReflectedAttribute("accept", RequireInputReceiver(in call), in call));
        DefinePrototypeAccessor(prototype, "multiple",
            (in call) => JsValue.Boolean(HasAttr(RequireInputReceiver(in call), "multiple")),
            (in call) => Dom.Features.ElementReflectionBinding.SetReflectedBoolean("multiple", RequireInputReceiver(in call), in call));
        Realm.DefineMethod(prototype, "showPicker", 0, (in call) =>
        {
            ShowPicker(RequireInputReceiver(in call), call.Realm);
            return JsValue.Undefined;
        });
    }

    /// <summary>The input the receiver is, or the <c>TypeError</c> Chromium throws for anything else.</summary>
    private DomElement RequireInputReceiver(in JsCall call) =>
        call.This.IsObject && _jsObjects.TryGetNode(call.This, out var node) &&
        node is DomElement element && element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase)
            ? element
            : throw call.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");

    /// <summary>
    /// <c>input.showPicker()</c>: the host's picker for a file input, with no click. It throws what Chromium does,
    /// measured, for a disabled input and without the user's activation, and uses the activation up for an input
    /// of any type; the other types have no picker here to show.
    /// </summary>
    private void ShowPicker(DomElement input, IJsRealm realm)
    {
        const string failure = "Failed to execute 'showPicker' on 'HTMLInputElement': HTMLInputElement::showPicker() ";
        if (IsDisabledFormControl(input))
            throw realm.DomError("InvalidStateError", failure + "cannot be used on immutable controls.");
        if (!HasTransientActivation(GetOwningDocument(input)))
            throw realm.DomError("NotAllowedError", failure + "requires user activation.");

        if (IsFileInput(input))
            RequestFilePick(input);
        else
            ConsumeUserActivation();
    }

    /// <summary>
    /// Takes the picker the page asked for, clearing the request, or null when it asked for none since. The
    /// input's place in the page is where it is now, after the listeners of the click that asked.
    /// </summary>
    internal FilePickRequest? TakePendingFilePick()
    {
        if (_pendingFilePick is not { } asked)
            return null;

        _pendingFilePick = null;
        if (!IsShown(GetOwningDocument(asked.Input)))
            return null;

        var index = FileInputIndexOf(asked.Input);
        _takenFilePick = (asked.Input, index);
        return new FilePickRequest(index, asked.Multiple, asked.Accept)
        {
            Files = [.. ChosenFilesOf(asked.Input).Select(static file => file.File)],
        };
    }

    /// <summary>
    /// The user chose <paramref name="files"/> for the page's file input <paramref name="fileInputIndex"/>,
    /// counted in tree order among the page's file inputs, or for the one the host took a request for under that
    /// number: they replace what it held, and it hears <c>input</c> and <c>change</c>. Answers whether the choice
    /// changed anything; the files it holds already, a disabled input or one that is not there change nothing and
    /// fire nothing.
    /// </summary>
    internal bool SetFilesByUser(int fileInputIndex, IReadOnlyList<ChosenFile> files)
    {
        if (_realm is null || AnsweredFileInput(fileInputIndex) is not { } input)
            return false;

        var held = ChosenFilesOf(input);
        if (held.Count == files.Count && held.Select(static entry => entry.File).SequenceEqual(files, ChosenFileComparer.Instance))
            return false;

        var realm = Realm;
        _chosenFiles.AddOrUpdate(input, files.Select(file =>
            (file, _blobs.CreateFile(realm, file.Content, file.Name, file.Type, file.LastModified.ToUnixTimeMilliseconds()))).ToList());

        NoteElementStateChange();
        FireChangeNotification(input, "input", composed: true);
        if (input.IsConnected)
            MarkUserInteracted(input);

        // In no document too, unlike a checkbox's (measured): a script that made an input only to click it hears
        // of the files by this.
        FireChangeNotification(input, "change", composed: false);
        return true;
    }

    /// <summary>
    /// The user closed the host's picker for the page's file input <paramref name="fileInputIndex"/>, or for the
    /// one the host took a request for under that number, without choosing: it hears <c>cancel</c>, which bubbles.
    /// </summary>
    internal bool CancelFilePickByUser(int fileInputIndex)
    {
        if (_realm is null || AnsweredFileInput(fileInputIndex) is not { } input)
            return false;

        var realm = Realm;
        DispatchKeyboardEvent(input, NewTrustedEvent(realm, "cancel", bubbles: true, cancelable: false, composed: false, InterfacePrototype(realm, "Event")));
        return true;
    }

    /// <summary>
    /// The input the host's answer for <paramref name="index"/> is for: the one it took a request for under that
    /// number and has not answered yet, or else the page's file input <paramref name="index"/>, when that is not
    /// disabled. Null when there is none.
    /// </summary>
    /// <remarks>
    /// The page runs on while the user chooses: another input can come to that place, and the one that asked be
    /// disabled, which does not keep the files from it (measured). One in a frame that has loaded another document
    /// gets no answer: its document has no window left, and its listeners would run as the page's script.
    /// </remarks>
    private DomElement? AnsweredFileInput(int index)
    {
        if (_takenFilePick is not { } taken || taken.Index != index)
            return FileInputAt(index) is { } counted && !IsDisabledFormControl(counted) ? counted : null;

        _takenFilePick = null;
        return IsFileInput(taken.Input) && IsShown(GetOwningDocument(taken.Input)) ? taken.Input : null;
    }

    /// <summary>The page's file input <paramref name="index"/>, counted in the tree order of the page the host is handed, or null.</summary>
    private DomElement? FileInputAt(int index) =>
        index < 0 ? null : DrawnDescendantsOf(_document).Where(IsFileInput).ElementAtOrDefault(index);

    /// <summary>The place of <paramref name="input"/> among the page's file inputs, as <see cref="FileInputAt"/> counts them, or -1.</summary>
    private int FileInputIndexOf(DomElement input)
    {
        var index = 0;
        foreach (var candidate in DrawnDescendantsOf(_document).Where(IsFileInput))
        {
            if (ReferenceEquals(candidate, input))
                return index;
            index++;
        }

        return -1;
    }

    private static bool IsFileInput(DomElement element) =>
        element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase) && InputTypeOf(element) == "file";

    /// <summary>Whether <paramref name="document"/> is the page's, or the one a frame shows.</summary>
    private bool IsShown(DomDocument document) =>
        ReferenceEquals(document, _document) || GetFrameForContentDocument(document) is not null;

    private void ResetFilePicks()
    {
        _pendingFilePick = null;
        _takenFilePick = null;
    }

    /// <summary>Two choices are the same when each file has the same name, type, time and bytes.</summary>
    private sealed class ChosenFileComparer : IEqualityComparer<ChosenFile>
    {
        public static readonly ChosenFileComparer Instance = new();

        public bool Equals(ChosenFile? x, ChosenFile? y) =>
            ReferenceEquals(x, y) ||
            x is not null && y is not null && x.Name == y.Name && x.Type == y.Type && x.LastModified == y.LastModified &&
            x.Content.AsSpan().SequenceEqual(y.Content);

        public int GetHashCode(ChosenFile obj) => HashCode.Combine(obj.Name, obj.Content.Length);
    }
}
