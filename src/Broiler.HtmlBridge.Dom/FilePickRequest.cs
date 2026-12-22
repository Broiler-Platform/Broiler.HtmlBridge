namespace Broiler.HtmlBridge;

/// <summary>
/// The file picker a page asks its host for, as a click on one of its file inputs does, a label's or a
/// script's click included, and <c>input.showPicker()</c> (<c>InteractiveSession.TakePendingFilePick</c>).
/// </summary>
/// <param name="FileInputIndex">
/// Which file input asks: its place among the file inputs of the page as the host is handed it, hidden ones
/// included, counted in tree order. -1 for one that page does not have -- one a script made and put nowhere,
/// or one in a frame. The host names the input by the same number when it answers.
/// </param>
/// <param name="Multiple">Whether the input takes more than one file: its <c>multiple</c>.</param>
/// <param name="Accept">What the input wants to be offered, as its <c>accept</c> says it -- <c>image/*,.pdf</c>; empty for any file.</param>
public sealed record FilePickRequest(int FileInputIndex, bool Multiple, string Accept);
