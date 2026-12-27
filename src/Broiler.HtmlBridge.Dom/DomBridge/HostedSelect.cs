using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A user's choice in a <c>&lt;select&gt;</c> the host shows a control of its own for: the page's select
/// takes it, and hears it as a user's change.
/// </summary>
/// <remarks>
/// <para>
/// <b>The choice stayed the host's.</b> A host that draws its own list for a select records what the user
/// picks for its submissions, and the page's select kept its old value: no <c>input</c>, no <c>change</c>,
/// and a script reading <c>select.value</c> read the option the user had moved away from. A multiple
/// select took only the first option the user chose: the bridge held one selected index.
/// </para>
/// <para>
/// Measured in Chromium: a user's change fires <c>input</c> --
/// a trusted <c>Event</c>, not an <c>InputEvent</c>, bubbling, not cancelable, the value already the new
/// one -- then <c>change</c>, and the select matches <c>:user-valid</c> or <c>:user-invalid</c> from the
/// <c>change</c> on. In a multiple select's list a click selects one option, Ctrl adds or takes away one,
/// Shift a range, and each change that leaves the selection different fires the pair once.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// The user chose the option <paramref name="optionIndex"/> of the page's select
    /// <paramref name="selectIndex"/> (both counted in tree order) in the host's control for it. Answers whether
    /// the selection changed; the option already selected, a disabled select or one that is not there changes
    /// nothing and fires nothing.
    /// </summary>
    /// <remarks>
    /// The host counts the selects of the page it is handed to draw, in which what is drawn of a component is
    /// one with the rest. They were counted without those: with a select in a component on the page, a choice in
    /// one of those after it was made in another.
    /// </remarks>
    internal bool SelectOptionByUser(int selectIndex, int optionIndex) =>
        SelectOptionsByUser(selectIndex, [optionIndex]);

    /// <summary>
    /// The user chose exactly the options <paramref name="optionIndexes"/> of the page's select
    /// <paramref name="selectIndex"/> -- a multiple select's whole selection -- in the host's control for it.
    /// Answers whether the selection changed; a selection that is already the select's, a disabled select or
    /// one that is not there changes nothing and fires nothing.
    /// </summary>
    internal bool SelectOptionsByUser(int selectIndex, IReadOnlyCollection<int> optionIndexes)
    {
        if (_realm is null || selectIndex < 0)
            return false;

        var select = DrawnDescendantsOf(_document)
            .Where(static element => element.TagName.Equals("select", StringComparison.OrdinalIgnoreCase))
            .ElementAtOrDefault(selectIndex);
        if (select is null || IsDisabledFormControl(select) || !_select.ChooseByUser(select, optionIndexes))
            return false;

        NoteElementStateChange();
        FireChangeNotification(select, "input", composed: true);
        if (select.IsConnected)
        {
            MarkUserInteracted(select);
            FireChangeNotification(select, "change", composed: false);
        }

        return true;
    }
}
