using System.Collections.Concurrent;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Which boxes and frames are scrolled: what a script or the focus has them scrolled to, and how long they stay there.
/// </summary>
/// <remarks>
/// <para>
/// <b>An offset was a number that a script read back.</b> Nothing else went by it, so it did not matter that a box
/// stayed scrolled to a place that was gone, or that one taken out of the page and put back was still scrolled. A host
/// draws the box by it now (DomBridge/Serialization.Scrolling.cs), and would show nothing at all.
/// </para>
/// <para>
/// <b>As Chromium has it, measured.</b> A box whose content goes is scrolled back as far as there is some left, as
/// soon as the page is laid out, with the events of any other scroll. One that is taken out of its document is at the
/// top when it comes back, and so is a clone.
/// </para>
/// <para>
/// <b>The page's own viewport is not one of these boxes.</b> The host scrolls it (<see cref="ViewportScroll"/>), and
/// draws it so without another markup.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // The boxes that are scrolled, and the root elements of the frames that are.
    private readonly ConcurrentDictionary<DomElement, byte> _scrolledBoxes = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Whether what is scrolled still has to be told to who draws the page. A page in which no box is scrolled pays for
    /// nothing here, and one that the capture path has marked says it already (<see cref="ApplyScrollSimulation"/>).
    /// </summary>
    private bool HasScrolledBoxes => !_scrolledBoxes.IsEmpty && !_anchorPassAppliedToLiveTree;

    // The layout that the scrolled boxes were last seen to be in range by; null once one is scrolled again.
    private object? _scrollsInRangeOf;

    // Whether something has changed since that can have left one of them further than its content goes. Markup that is
    // drawn takes a layout only then: it is asked for with every change to a page, a clock that ticks somewhere too.
    private bool _scrollsInDoubt;

    /// <summary>
    /// Has <paramref name="element"/> scrolled to an offset that is worked out already. For a box or a frame the host
    /// draws the page again; the page's own viewport it scrolls itself.
    /// </summary>
    private void StoreScrollOffset(DomElement element, double left, double top)
    {
        var state = ScrollStateFor(element);
        var moves = state.Left.Value != left || state.Top.Value != top;
        state.Left.Set(left);
        state.Top.Set(top);
        if (!moves || IsRootOfPage(element))
            return;

        if (left == 0 && top == 0)
            _scrolledBoxes.TryRemove(element, out _);
        else
            _scrolledBoxes[element] = 0;

        _scrollsInRangeOf = null;
        _scrollsInDoubt = true;
        NoteRenderStateChange(affectsLayout: false);
    }

    /// <summary>Whether <paramref name="element"/> is the root element of the page, whose offset is that of the page's own viewport.</summary>
    private bool IsRootOfPage(DomElement element) =>
        ReferenceEquals(element, DocumentElement) || ReferenceEquals(element.ParentNode, _document);

    /// <summary>
    /// A box that was taken out of its document, by itself or with what it is in, is at the top when it comes back. A
    /// move takes it out as well (measured).
    /// </summary>
    private void ForgetScrollsOfRemovedBoxes()
    {
        if (_scrolledBoxes.IsEmpty || _mutationDeliverySuppressionDepth > 0)
            return;

        foreach (var box in _scrolledBoxes.Keys)
        {
            if (!box.IsConnected)
                StoreScrollOffset(box, 0, 0);
        }
    }

    private void ForgetScrolledBoxes()
    {
        _scrolledBoxes.Clear();
        _scrollsInRangeOf = null;
    }

    /// <summary>
    /// The offset that <paramref name="element"/> answers for its scroll position, for which Chromium lays the page out:
    /// a box can be out of range by a change that nothing was laid out for yet. Without one it is as it was, and a list
    /// that asks with every scroll is answered at once.
    /// </summary>
    private double GetScrollOffsetAfterLayout(DomElement element, bool vertical) =>
        !_scrolledBoxes.ContainsKey(element) ? GetElementScrollOffset(element, vertical)
        : !HasBoxToScroll(element) ? 0
        : _scrollsInDoubt ? WithLayoutGeometryCache(() => GetElementScrollOffset(element, vertical))
        : GetElementScrollOffset(element, vertical);

    /// <summary>
    /// Whether <paramref name="element"/> has a box to scroll, or is the root of a document. One that is not displayed says
    /// that it is at the top, takes no other place, and is where it was once it is displayed again. In a closed
    /// <c>details</c> it has one all the same (measured).
    /// </summary>
    private bool HasBoxToScroll(DomElement element)
    {
        if (IsDocumentElement(element))
            return true;

        if (!HasAssociatedLayoutBox(element))
            return false;

        for (var around = DrawnParentOf(element); around is not null; around = DrawnParentOf(around))
        {
            if (DisplayOf(GetComputedProps(around)) == "none")
                return false;
        }

        return true;
    }

    /// <summary>
    /// Scrolls every box back that is further than its content goes by the layout of the geometry pass that starts --
    /// some of it went, or a frame was sent past its end -- with the <c>scroll</c> and <c>scrollend</c> of any other
    /// scroll. Chromium does so whenever it has laid the page out. A box that is not displayed keeps its offset for
    /// when it is (both measured).
    /// </summary>
    private void BringScrollsIntoRange()
    {
        if (!HasScrolledBoxes || ReferenceEquals(_scrollsInRangeOf, _sharedGeometrySnapshot))
            return;

        _scrollsInRangeOf = _sharedGeometrySnapshot;
        _scrollsInDoubt = false;
        foreach (var box in _scrolledBoxes.Keys)
        {
            // A frame that went on to another document, or is gone.
            if (!box.IsConnected || IsDocumentElement(box) && GetOuterFrameElement(box) is null)
            {
                _scrolledBoxes.TryRemove(box, out _);
                continue;
            }

            var shown = IsDocumentElement(box) ? GetOuterFrameElement(box)! : box;
            if (!TryGetSharedLayoutGeometry(shown, out _) || !IsDisplayed(shown))
                continue;

            var state = ScrollStateFor(box);
            var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(box);
            var (left, top) = (Math.Clamp(state.Left.Value, minLeft, maxLeft), Math.Clamp(state.Top.Value, minTop, maxTop));
            if (AreClose(left, state.Left.Value) && AreClose(top, state.Top.Value))
                continue;

            state.Left.Set(left);
            state.Top.Set(top);
            if (left == 0 && top == 0)
                _scrolledBoxes.TryRemove(box, out _);

            NoteRenderStateChange(affectsLayout: false);
            PendScrollEvent(_pendingScrollTargets, box);
            PendScrollEvent(_pendingScrollEndTargets, box);
        }
    }

    /// <summary>
    /// Whether a change to a document can have left a scrolled box further than its content goes: one in the box or
    /// around it, or to what a rule can go by that is next to something around it. What changes elsewhere can make the
    /// box itself another size at most, and what only comes in makes no content shorter, but for a rule that counts it:
    /// the next layout sees to these.
    /// </summary>
    private void DoubtScrollsBy(DomMutationRecord record)
    {
        if (_scrollsInDoubt || record is { Type: DomMutationType.ChildList, RemovedNodes: not { Count: > 0 } } || _scrolledBoxes.IsEmpty)
            return;

        var changed = record.Type == DomMutationType.Attributes && record.AttributeName?.Equals("style", StringComparison.OrdinalIgnoreCase) != true
            ? record.Target.ParentNode ?? record.Target
            : record.Target;
        foreach (var scrolled in _scrolledBoxes.Keys)
        {
            // Around a box in a frame is the frame, too.
            for (DomElement? box = scrolled; box is not null; box = GetFrameForContentDocument(box.OwnerDocument))
            {
                if (ReferenceEquals(box, changed) || box.IsDescendantOf(changed) || changed.IsDescendantOf(box) ||
                    changed.GetRootNode() is DomShadowRoot || box.GetRootNode() is DomShadowRoot)
                {
                    _scrollsInDoubt = true;
                    return;
                }
            }
        }
    }
}
