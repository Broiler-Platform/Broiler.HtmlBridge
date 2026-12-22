using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A page's file inputs: the picker a click on one asks the host for (<see cref="FilePickRequest"/>), and the
/// files the user chose in it -- what <c>input.files</c> lists, what <c>input.value</c> reads, what a
/// <c>FormData</c> and a submission carry -- with the <c>input</c> and <c>change</c> the choice fires, or the
/// <c>cancel</c> of a picker closed without one.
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
/// <b>Only the control a host draws opened its picker.</b> An upload button is mostly something else: a label
/// or a button that clicks a hidden input, or one its script makes for the moment. That click came to the
/// input and nothing happened.
/// </para>
/// <para>
/// <b>When Chromium opens one, measured.</b> After a click on the input that nobody cancelled, if the input is not
/// disabled by then, whoever clicked and wherever the input is: hidden, in a component, in a frame, in no
/// document. The user has to have activated the input's document in the last five seconds, with the press of that
/// very click or before a script's, and opening the picker uses that up. So one press opens one picker, though a
/// script clicks two inputs, or clicks the one its label is about to click too. The files go to the input that
/// asked, whatever became of it while the picker was open.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The files the user chose for each file input, each with the page's File object for it, which every
    // read of input.files and every FormData built from the form hands out.
    private readonly ConditionalWeakTable<DomElement, List<(ChosenFile File, JsValue Object)>> _chosenFiles = new();

    // The picker the page asked for and the host has not taken yet, and the one it took last and has not
    // answered yet: the input that asked, with the index the host was given for it.
    private (DomElement Input, bool Multiple, string Accept)? _pendingFilePick;
    private (DomElement Input, int Index)? _takenFilePick;

    /// <summary>
    /// What a click on the file input <paramref name="input"/> does when nobody cancelled it: it asks the host for
    /// its picker, unless it is disabled or the user has not activated its document.
    /// </summary>
    private void ActivateFileInput(DomElement input)
    {
        if (IsDisabledFormControl(input))
            return;

        if (ConsumeUserActivation(GetOwningDocument(input)))
            RequestFilePick(input);
        else
            RenderLogger.LogDebug(LogCategory.JavaScript, "DomBridge.click",
                "A click on a file input opens no picker without the user's activation");
    }

    private void RequestFilePick(DomElement input) =>
        _pendingFilePick = (input, HasAttr(input, "multiple"), GetAttr(input, "accept") ?? string.Empty);

    /// <summary>Takes the picker the page asked for, clearing it, or null when it asked for none since the host last did.</summary>
    internal FilePickRequest? TakePendingFilePick()
    {
        if (_pendingFilePick is not { } pick)
            return null;

        var index = DrawnFileInputs().ToList().IndexOf(pick.Input);
        _pendingFilePick = null;
        _takenFilePick = (pick.Input, index);
        return new FilePickRequest(index, pick.Multiple, pick.Accept);
    }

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
    /// The user chose <paramref name="files"/> for the page's file input <paramref name="fileInputIndex"/>
    /// (<see cref="AnsweredFileInput"/>): they replace what it held, and it hears <c>input</c> and
    /// <c>change</c>. Answers whether the choice changed anything; the files it holds already, a disabled input
    /// or one that is not there change nothing and fire nothing.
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

        // An input in no document hears change too, unlike a checkbox (measured): a script's upload button
        // often puts the input it makes nowhere, or takes it out again right after the click.
        MarkUserInteracted(input);
        FireChangeNotification(input, "change", composed: false);
        return true;
    }

    /// <summary>The user closed the host's picker for the page's file input <paramref name="fileInputIndex"/> without choosing: it hears <c>cancel</c>, which bubbles.</summary>
    internal bool CancelFilePickByUser(int fileInputIndex)
    {
        if (_realm is null || AnsweredFileInput(fileInputIndex) is not { } input)
            return false;

        var realm = Realm;
        DispatchKeyboardEvent(input, NewTrustedEvent(realm, "cancel", bubbles: true, cancelable: false, composed: false, InterfacePrototype(realm, "Event")));
        return true;
    }

    /// <summary>
    /// The file input an answer of the host's names by <paramref name="index"/>: the one whose picker it took last
    /// under that index, wherever that input is by now, or else the one counted there, unless it is disabled.
    /// </summary>
    private DomElement? AnsweredFileInput(int index)
    {
        if (_takenFilePick is { } taken && taken.Index == index)
        {
            _takenFilePick = null;
            return IsFileInput(taken.Input) ? taken.Input : null;
        }

        return FileInputAt(index) is { } input && !IsDisabledFormControl(input) ? input : null;
    }

    /// <summary>The page's file input <paramref name="index"/>, counted in the tree order of the page the host is handed, or null.</summary>
    private DomElement? FileInputAt(int index) =>
        index < 0 ? null : DrawnFileInputs().ElementAtOrDefault(index);

    /// <summary>The file inputs of the page the host is handed, in its tree order.</summary>
    private IEnumerable<DomElement> DrawnFileInputs() => DrawnDescendantsOf(_document).Where(IsFileInput);

    private static bool IsFileInput(DomElement element) =>
        element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase) && InputTypeOf(element) == "file";

    private void ResetFilePicks()
    {
        _pendingFilePick = null;
        _takenFilePick = null;
    }

    /// <summary>
    /// Installs <c>showPicker()</c>, <c>accept</c> and <c>multiple</c> on <c>HTMLInputElement.prototype</c>, where
    /// a page looks for the first before it calls it. A script's <c>accept</c> and <c>multiple</c> were properties
    /// of its own that no attribute, and so no picker, knew of.
    /// </summary>
    internal void RegisterInputElementInterface()
    {
        var proto = PrototypeHandleOfInterface("HTMLInputElement");
        if (!proto.IsObject)
            return;

        Realm.DefineMethod(proto, "showPicker", 0,
            (in call) => ShowPicker(RequireInputReceiver(in call, "showPicker"), call.Realm));
        DefinePrototypeAccessor(proto, "accept",
            (in call) => ReflectedAttribute(RequireInputReceiver(in call, "accept"), "accept"),
            (in call) => Dom.Features.ElementReflectionBinding.SetReflectedAttribute("accept", RequireInputReceiver(in call, "accept"), in call));
        DefinePrototypeAccessor(proto, "multiple",
            (in call) => JsValue.Boolean(HasAttr(RequireInputReceiver(in call, "multiple"), "multiple")),
            (in call) => Dom.Features.ElementReflectionBinding.SetReflectedBoolean("multiple", RequireInputReceiver(in call, "multiple"), in call));
    }

    /// <summary>
    /// <c>input.showPicker()</c>: a file input's picker without a click, on the same conditions, except that it
    /// says why there is none. It uses the user's activation up for an input of any type (measured), though this
    /// host has a picker for files only.
    /// </summary>
    private JsValue ShowPicker(DomElement input, IJsRealm realm)
    {
        const string failed = "Failed to execute 'showPicker' on 'HTMLInputElement': HTMLInputElement::showPicker() ";

        // A readonly is for the types whose fields block implicit submission, and means nothing on a file input.
        if (IsDisabledFormControl(input) || HasAttr(input, "readonly") && BlocksImplicitSubmission(input))
            throw realm.DomError("InvalidStateError", failed + "cannot be used on immutable controls.");
        if (!ConsumeUserActivation(GetOwningDocument(input)))
            throw realm.DomError("NotAllowedError", failed + "requires user activation.");

        if (IsFileInput(input))
            RequestFilePick(input);
        return JsValue.Undefined;
    }

    /// <summary>The input the receiver names, or a <c>TypeError</c> when it is not one.</summary>
    private DomElement RequireInputReceiver(in JsCall call, string member)
    {
        var element = RequireElementReceiver(in call, member);
        return element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase)
            ? element
            : throw call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{member}' on 'HTMLInputElement': Illegal invocation");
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
