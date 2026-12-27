using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The <c>autofocus</c> attribute on a page: the first element with one that can have the focus gets it once the
/// page has loaded, or when a script has put it into the page after that.
/// </summary>
/// <remarks>
/// <para>
/// <b>A page's did nothing.</b> Only a dialog, a popover and a component that delegates its focus looked for one,
/// so the user had to click the field of a search page before they could type.
/// </para>
/// <para>
/// <b>As Chromium has it, measured</b> (HTML "flush autofocus candidates"). It happens once for a page. The
/// elements with the attribute take their turns in the order they came into it, its own before those of its
/// frames, and the first that can have the focus gets it, and is scrolled to: after <c>load</c> and the timers
/// that are due by then, and before the first animation frame. None gets it when something has the focus
/// already, or when the page's URL names an element of the page. A frame of another origin takes no part, and
/// neither does an element that is given the attribute when it is in the page already.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The elements with an autofocus attribute that have come into the page and not had their turn yet, in that
    // order; whether a task to give them it is waiting; and whether the page's one autofocus has happened.
    private readonly List<DomElement> _autofocusCandidates = [];
    private bool _autofocusQueued;
    private bool _autofocusDone;

    /// <summary>The page has loaded: what has an <c>autofocus</c> attribute in it, and then in its frames, takes its turn.</summary>
    private void BeginAutofocus()
    {
        AddAutofocusCandidates(_document);
        foreach (var frameDocument in _browsingContexts.ContentDocuments.ToList())
            AddAutofocusCandidates(frameDocument);
    }

    /// <summary><paramref name="added"/> has come into the page. Before the page has loaded that is nothing to it yet: <see cref="BeginAutofocus"/> looks.</summary>
    private void AddAutofocusCandidates(DomNode added)
    {
        if (_autofocusDone || _realm is null || _documentReadyState != "complete" || _mutationDeliverySuppressionDepth > 0)
            return;

        IEnumerable<DomElement> elements = added switch
        {
            DomElement element => [element, .. FlatDescendantsOf(element)],
            DomDocument document when GetDocumentElement(document) is { } root => FlatDescendantsOf(root),
            _ => [],
        };
        var candidates = elements.Where(static element => HasAttr(element, "autofocus")).ToList();
        if (candidates.Count == 0 || !DocumentContextFor(added).Origin.IsSameOrigin(TopDocumentContext.Origin))
            return;

        _autofocusCandidates.RemoveAll(candidates.Contains);
        _autofocusCandidates.AddRange(candidates);
        if (_autofocusQueued)
            return;

        _autofocusQueued = true;
        _eventLoop.QueueTask(RunAutofocus);
    }

    private void RunAutofocus()
    {
        _autofocusQueued = false;
        if (_realm is null || _autofocusDone)
            return;

        var candidates = _autofocusCandidates.ToList();
        _autofocusCandidates.Clear();
        _autofocusDone = !ReferenceEquals(FocusedDocument, _document) || FocusedElementIn(_document) is not null || _targets.ContainsKey(_document);
        if (_autofocusDone || AutofocusDelegateIn(candidates.Where(IsInDocumentWithoutTarget)) is not { } control)
            return;

        _autofocusDone = true;
        MoveFocus(GetOwningDocument(control), control, FocusOrigin.Script);
    }

    /// <summary>Whether <paramref name="element"/> is in the page or in a frame of it, and no URL on the way there names an element, which the user is to see.</summary>
    private bool IsInDocumentWithoutTarget(DomElement element)
    {
        for (var document = GetOwningDocument(element); !_targets.ContainsKey(document);)
        {
            if (ReferenceEquals(document, _document))
                return true;
            if (GetFrameForContentDocument(document) is not { } frame)
                return false;
            document = GetOwningDocument(frame);
        }

        return false;
    }

    private void ResetAutofocus()
    {
        _autofocusCandidates.Clear();
        _autofocusQueued = false;
        _autofocusDone = false;
    }
}
