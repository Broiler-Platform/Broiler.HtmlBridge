namespace Broiler.HtmlBridge;

/// <summary>
/// A page asks the host to show its file picker for an <c>&lt;input type="file"&gt;</c>, which a click of the
/// user's or a script's has reached, or whose <c>showPicker()</c> a script called
/// (<c>InteractiveSession.TakePendingFilePick</c>). The host answers with <c>SetFilesByUser</c>, or with
/// <c>CancelFilePickByUser</c> when the user closes the picker without choosing.
/// </summary>
/// <param name="FileInputIndex">
/// Which of the page's file inputs asks, counted in tree order in the page the host is handed to draw, whether
/// it is displayed or not; or -1 for one that is not in it: a script made it and only clicked it, has taken it
/// out since, or it is in a frame. The answer names the input by the same number, and reaches the one that
/// asked wherever the page has put it by then.
/// </param>
/// <param name="Multiple">Whether the input takes more than one file.</param>
/// <param name="Accept">
/// The input's <c>accept</c> as the page wrote it, empty for none: extensions (<c>.pdf</c>), media types
/// (<c>image/png</c>) and <c>image/*</c>, <c>audio/*</c> or <c>video/*</c>, separated by commas. It says what to
/// offer first, not what to refuse.
/// </param>
public sealed record FilePickRequest(int FileInputIndex, bool Multiple, string Accept)
{
    /// <summary>
    /// The files the input holds now. The answer is everything it is to hold, so a host whose picker gives one
    /// file at a time adds it to these for an input that takes several. A host's own record of what the user
    /// chose does not know what a script has emptied since.
    /// </summary>
    public IReadOnlyList<ChosenFile> Files { get; init; } = [];
}
