using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Which of a document's style sheets are on. Those with the same title are a set, and of the sets only the preferred one applies
/// (CSSOM, CSS Style Sheet Collections). A script can turn on a sheet of another set, and turn off any. Whether the media of a
/// sheet match is not asked here. The style engine and the renderer see to that.
/// </summary>
/// <remarks>
/// <para>
/// <b>The renderer goes by the markup, and that does not tell all of this.</b> A script turns on an alternate sheet by taking its
/// <c>disabled</c> attribute off, which leaves the link as if nobody had touched it. <c>sheet.disabled = true</c> leaves nothing in
/// the markup, nor does a preferred sheet that a script has taken out. So a page that is handed over says it in words that need no
/// knowledge of sets: a sheet that is on has no title and is no alternate, and one that is off is <c>disabled</c>.
/// </para>
/// <para>
/// All of it is as in Chromium, which differs from CSSOM in two points: an alternate without a title is never on (nor does it have
/// a sheet in WPT's <c>LinkStyle.html</c>), and <c>sheet.disabled = false</c> turns on only what <c>sheet.disabled = true</c> has
/// turned off.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The node that moveBefore() is moving, which the DOM reports as if it was taken out and put back.
    private DomNode? _movedNode;

    // The preferred set of each document that has one. It keeps it when the sheet that has named it goes.
    private readonly ConditionalWeakTable<DomDocument, string> _preferredSheetSets = [];

    /// <summary>Whether the sheet of <paramref name="owner"/>, a <c>&lt;style&gt;</c> or a <c>&lt;link&gt;</c>, is on.</summary>
    /// <remarks>
    /// It goes by the title that the element has now. In Chromium, one that a script has changed counts only once any of the sheets
    /// change.
    /// </remarks>
    private bool IsStyleSheetOn(DomElement owner)
    {
        // The element in a projection has not all of the state that the page's has.
        owner = ResolveRenderSource(owner);
        if (IsStyleSheetDisabled(owner))
            return false;

        // A title in a component names no set (HTML).
        var document = GetTreeRoot(owner) as DomDocument;
        var title = document is null ? null : GetAttr(owner, "title");
        if (document is null || string.IsNullOrEmpty(title))
            return !LinkRelIsAlternate(owner);

        return StyleSheetStateFor(owner).IsEnabledByScript ||
               (_preferredSheetSets.TryGetValue(document, out var preferred) && title.Equals(preferred, StringComparison.Ordinal));
    }

    /// <summary>
    /// Sheets have come into a document or left it, or one has another text (<see cref="OnStyleSheetSourceMutation"/>).
    /// </summary>
    private void OnStyleSheetsChanged(DomMutationRecord record)
    {
        if ((record.Type == DomMutationType.CharacterData ? record.Target.ParentNode : record.Target) is DomElement target)
            ForgetStyleSheet(target);
        // One that is put elsewhere leaves the document and comes back, but for a link that moveBefore() moves (Chromium, measured).
        // A clone comes with a copy of what is known of the original's.
        foreach (var node in (IEnumerable<DomNode>)[.. record.RemovedNodes ?? [], .. record.AddedNodes ?? []])
        {
            foreach (var element in ShadowIncludingElementsOf(node))
            {
                if (!ReferenceEquals(node, _movedNode) || !IsLink(element))
                    ForgetStyleSheet(element);
            }
        }

        NamePreferredSheetSet(record.AddedNodes ?? []);
    }

    /// <summary>
    /// <paramref name="owner"/> gives up its sheet. If it has another one afterwards, that is as it was written or loaded, and it
    /// may come from another address. What a script has done to the one before is not done to it, and neither is what a script that
    /// still has that one does later (<see cref="BuildStyleSheet"/>).
    /// </summary>
    /// <remarks>
    /// The text of a linked sheet stays known by its address (<see cref="FetchExternalStylesheet"/>), so the same one again is not
    /// asked for again.
    /// </remarks>
    private void ForgetStyleSheet(DomElement owner)
    {
        if (!_styleSheetRuntimeStates.TryGetValue(owner, out var state))
            return;

        _styleSheetRuntimeStates.AddOrUpdate(owner, state.ForNextSheet());
        _styleSheetCache.Remove(owner);
        // As the writes to what is in the state do: a render projection copies it.
        BridgeRuntimeStateEpoch.Bump();
    }

    /// <summary>
    /// Lets the first sheet with a title that comes into a document name its preferred set, unless it is an alternate or
    /// <c>disabled</c>. A <c>&lt;meta http-equiv="default-style"&gt;</c> that comes before does so, too.
    /// </summary>
    /// <remarks>
    /// The first to come, not the first in the tree: a script may put another one in front of it. By HTML, a <c>&lt;meta&gt;</c> that
    /// comes later counts as well. In Chromium it does not.
    /// </remarks>
    private void NamePreferredSheetSet(IEnumerable<DomNode> added)
    {
        foreach (var node in added)
        {
            if (GetTreeRoot(node) is not DomDocument document || _preferredSheetSets.TryGetValue(document, out _))
                continue;

            if (node.InclusiveDescendants().OfType<DomElement>().Select(SheetSetNamedBy).FirstOrDefault(static name => !string.IsNullOrEmpty(name)) is { } preferred)
                _preferredSheetSets.Add(document, preferred);
        }

        static string? SheetSetNamedBy(DomElement element)
        {
            if (IsDefaultStyle(element))
                return GetAttr(element, "content");

            return IsStyleSheetOwner(element) && !LinkRelIsAlternate(element) && !(IsLink(element) && (HasAttr(element, "disabled") || string.IsNullOrEmpty(GetAttr(element, "href"))))
                ? GetAttr(element, "title")
                : null;
        }
    }

    private static bool IsDefaultStyle(DomElement element) =>
        element.TagName.Equals("meta", StringComparison.OrdinalIgnoreCase) &&
        "default-style".Equals(GetAttr(element, "http-equiv"), StringComparison.OrdinalIgnoreCase);

    private static bool IsLink(DomElement element) => element.TagName.Equals("link", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A change to an attribute that decides which sheet an element has, or whether it is on. Whenever <c>disabled</c> is taken off
    /// a link, by whatever means and wherever the link is, that enables it for good (HTML, "explicitly enabled").
    /// </summary>
    /// <remarks>
    /// A link has another sheet with another address, and also with the same one after it has been disabled or its <c>rel</c> has
    /// changed. To write the value that an attribute has already is no change.
    /// </remarks>
    private void OnStyleSheetAttributeMutation(DomElement element, string name)
    {
        if (IsLink(element))
        {
            var isDisabled = name.Equals("disabled", StringComparison.OrdinalIgnoreCase);
            if (isDisabled || name.Equals("href", StringComparison.OrdinalIgnoreCase) || name.Equals("rel", StringComparison.OrdinalIgnoreCase))
                ForgetStyleSheet(element);
            if (isDisabled && !HasAttr(element, "disabled"))
                StyleSheetStateFor(element).IsEnabledByScript = true;
            QueueLinkLoad(element);
        }

        // Any link, as one that has another rel now may have had a sheet.
        if (IsLink(element) || IsStyleSheetOwner(element) || IsDefaultStyle(element))
        {
            NamePreferredSheetSet([element]);
            ClearComputedPropsCache();
        }
    }

    /// <summary>Writes into the markup for the renderer whether the sheet of <paramref name="source"/> is on.</summary>
    private void ProjectStyleSheet(DomElement source, DomElement projected)
    {
        if (!IsStyleSheetOwner(source))
            return;

        if (!IsStyleSheetOn(source))
        {
            SetAttr(projected, "disabled", string.Empty);
            return;
        }

        RemoveAttr(projected, "disabled");
        RemoveAttr(projected, "title");
        if (LinkRelIsAlternate(projected))
            SetAttr(projected, "rel", "stylesheet");
    }
}
