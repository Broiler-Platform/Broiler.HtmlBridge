using System.Runtime.CompilerServices;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A <c>&lt;details&gt;</c>, which the user opens and closes at its <c>&lt;summary&gt;</c>, and what follows when its
/// <c>open</c> comes or goes: its <c>toggle</c>, and that of those with the same <c>name</c> one alone is open
/// (HTML §4.11.1 and §4.11.2).
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing opened one.</b> The renderer hides what is in a closed one and draws the triangle at its summary,
/// but a click there did nothing, nor did Enter or Space, and no page was ever told by a <c>toggle</c> that one
/// had been opened.
/// </para>
/// <para>
/// <b>As Chromium does it, measured.</b> The first <c>&lt;summary&gt;</c> among the children opens and closes it,
/// and another one does nothing. Every change tells a <c>toggle</c> in a task, a script's too, and a later change
/// takes the place of one that is still to be told: opened and closed again in one go is told once, from closed
/// to closed. One that comes open with the page, or with <c>innerHTML</c>, is told of as well. In a group, the
/// one opened last stays open, and one that comes into the page open, or into the group, closes itself when
/// another one is. What is in a closed one can have no focus, and Tab goes by it.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // Those whose open attribute has been told of, or was seen to change. What a parser made open has not.
    private readonly ConditionalWeakTable<DomElement, object> _toldDetails = [];

    /// <summary>
    /// The details that a click on <paramref name="element"/> opens or closes: the one it is the summary of, the
    /// first one among its children; or null.
    /// </summary>
    private static DomElement? DetailsOf(DomElement element) =>
        IsSummary(element) && ParentEl(element) is { } parent && IsDetails(parent) &&
        ReferenceEquals(ChildElements(parent).FirstOrDefault(IsSummary), element)
            ? parent
            : null;

    private static bool IsDetails(DomElement element) => element.LocalName.Equals("details", StringComparison.OrdinalIgnoreCase);

    private static bool IsSummary(DomElement element) => element.LocalName.Equals("summary", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="element"/> is what a closed details does not show: a child of one, but not its summary.</summary>
    private static bool IsHiddenByDetails(DomElement element) =>
        ParentEl(element) is { } parent && IsDetails(parent) && !HasAttr(parent, "open") && DetailsOf(element) is null;

    /// <summary>The user, or a script's click, opens <paramref name="details"/> or closes it.</summary>
    private void ToggleDetails(DomElement details) => SetDetailsOpen(details, !HasAttr(details, "open"));

    private void SetDetailsOpen(DomElement details, bool open)
    {
        if (open)
            SetAttr(details, "open", string.Empty);
        else
            RemoveAttr(details, "open");
        InvalidateStyleScope(details);
        // In a component that came with the page nothing else says that it is to be drawn again (docs/html-control.md).
        NoteElementStateChange();
    }

    /// <summary>
    /// <paramref name="details"/> got its <c>open</c> or lost it, or another <c>name</c> (HTML "attribute change
    /// steps"). An <c>open</c> given another value is no change.
    /// </summary>
    private void OnDetailsAttributeChanged(DomElement details, string name, string? oldValue)
    {
        var open = HasAttr(details, "open");
        if (name.Equals("name", StringComparison.OrdinalIgnoreCase))
        {
            if (open && OthersInDetailsGroup(details).Any())
                SetDetailsOpen(details, false);
            return;
        }

        if (!name.Equals("open", StringComparison.OrdinalIgnoreCase) || open == oldValue is not null)
            return;

        _toldDetails.AddOrUpdate(details, details);
        QueueToggleEvent(details, open ? "closed" : "open", open ? "open" : "closed");
        if (open)
        {
            foreach (var other in OthersInDetailsGroup(details))
                SetDetailsOpen(other, false);
        }
    }

    /// <summary>
    /// <paramref name="added"/> came into a tree: a details in it that a parser made open is told of, and one of a
    /// group that already has one open closes (HTML "insertion steps").
    /// </summary>
    private void OnDetailsAdded(DomNode added)
    {
        if (added is not DomElement)
            return;

        List<DomElement>? opened = null;
        var trees = new Stack<DomNode>([added]);
        while (trees.TryPop(out var tree))
        {
            foreach (var element in tree.InclusiveDescendants().OfType<DomElement>())
            {
                if (IsDetails(element) && HasAttr(element, "open"))
                    (opened ??= []).Add(element);
                if (element.InternalShadowRoot is { } shadowRoot)
                    trees.Push(shadowRoot);
            }
        }

        // Of those that came together the first one stays open, so each is held against the ones before it.
        for (var i = 0; i < opened?.Count; i++)
        {
            var details = opened[i];
            if (_toldDetails.TryAdd(details, details))
                QueueToggleEvent(details, "closed", "open");
            if (OthersInDetailsGroup(details).Any(other => opened.IndexOf(other) < i))
                SetDetailsOpen(details, false);
        }
    }

    /// <summary>The others in the tree of <paramref name="details"/> that are open and have the same <c>name</c>: none for one without.</summary>
    private static List<DomElement> OthersInDetailsGroup(DomElement details)
    {
        if (!TryGetAttribute(details, "name", out var name) || name.Length == 0)
            return [];

        return details.GetRootNode().InclusiveDescendants().OfType<DomElement>()
            .Where(other => !ReferenceEquals(other, details) && IsDetails(other) && HasAttr(other, "open") &&
                            TryGetAttribute(other, "name", out var otherName) && otherName == name)
            .ToList();
    }
}
