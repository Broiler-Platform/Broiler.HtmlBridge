using System.Collections.Concurrent;
using Broiler.Dom;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Which boxes and frames are scrolled: what a script, the focus or the user's wheel has them scrolled to, and how long
/// they stay there.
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
/// draws it so without another markup. It is scrolled back from here only when a change has made the page shorter
/// (<see cref="BringPageIntoRange"/>).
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
    private bool IsRootOfPage(DomElement element) => ReferenceEquals(element.ParentNode, _document);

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
        _pageScroll.Left.Remove();
        _pageScroll.Top.Remove();
        _pageInDoubt = false;
        _pageEnd = null;
    }

    /// <summary>
    /// The offset that <paramref name="element"/> answers for its scroll position, for which Chromium lays the page out:
    /// a box can be out of range by a change that nothing was laid out for yet. Without one it is as it was, and a list
    /// that asks with every scroll is answered at once.
    /// </summary>
    private double GetScrollOffsetAfterLayout(DomElement element, bool vertical) =>
        IsRootOfPage(element) ? GetPageScrollAfterLayout(vertical)
        : !_scrolledBoxes.ContainsKey(element) ? GetElementScrollOffset(element, vertical)
        : !HasBoxToScroll(element) ? 0
        : _scrollsInDoubt ? WithLayoutGeometryCache(() => GetElementScrollOffset(element, vertical))
        : GetElementScrollOffset(element, vertical);

    /// <summary>
    /// Whether <paramref name="element"/> has a box to scroll, or is the root of a document. One that is not displayed says
    /// that it is at the top, takes no other place, and is where it was once it is displayed again (measured).
    /// </summary>
    private bool HasBoxToScroll(DomElement element) => IsDocumentElement(element) || HasBox(element);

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

    // Whether a script has given the page another root element, or taken it out, since the page was last brought into range.
    private bool _pageInDoubt;

    /// <summary>
    /// What is in the document itself has changed: the page has got another root element, or has lost the one it had. The
    /// window stays as far down as it is, unless the page ends before that now. Chromium finds that out when a script asks
    /// where the window is, or with the next frame (measured).
    /// </summary>
    private void OnRootOfPageChanged()
    {
        if (_pageInDoubt || _mutationDeliverySuppressionDepth > 0 || _pageScroll is { Left.Value: 0, Top.Value: 0 })
            return;

        _pageInDoubt = true;
        QueueFrameAction(() => GetPageScrollAfterLayout(vertical: true));
    }

    /// <summary>
    /// Where the page is scrolled to, for a script that asks. As for a box (<see cref="GetScrollOffsetAfterLayout"/>) the page
    /// is laid out for it only when that can make a difference: when it has got another root element.
    /// </summary>
    private double GetPageScrollAfterLayout(bool vertical)
    {
        if (_pageInDoubt && DocumentElement is null)
            BringPageIntoRange();
        else if (_pageInDoubt)
            WithLayoutGeometryCache(static () => 0);

        return PageScrollOffset(vertical);
    }

    // Where the page ended by the layout that was looked at last.
    private PageEnd? _pageEnd;

    /// <summary>Where a page ends by one layout: its root element, and the last of all that is on it, seen or not.</summary>
    private sealed record PageEnd(object Layout, double RootRight, double RootBottom, double Right, double Bottom);

    /// <summary>
    /// Scrolls the page back when a change has left it shorter than it is scrolled to, as Chromium does as soon as it
    /// has laid it out, with <c>scroll</c> and <c>scrollend</c> (measured).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Its host does so as well, but only when it draws the page again. A script that takes most of a page out and then
    /// measures what is left would have that as far above the window as the page had been scrolled.
    /// </para>
    /// <para>
    /// <b>Only what the change took is taken back.</b> How far the page goes the host knows best
    /// (<see cref="ScrollViewportTo"/>): it has the images, and may have it longer than the layout here does. One that
    /// is past the end by this layout alone is left there, or the user would not get to the end of it. So it has to have
    /// got shorter since the layout before: by its root element, or by all that is on it, for a page whose root is as
    /// high as the window, whatever comes out of it.
    /// </para>
    /// </remarks>
    private void BringPageIntoRange()
    {
        _pageInDoubt = false;
        if (DocumentElement is not { } root)
        {
            // There is nothing on it to scroll to.
            _pageEnd = null;
            ScrollPageBackTo(0, 0);
            return;
        }

        if (_anchorPassAppliedToLiveTree ||
            _sharedGeometrySnapshot is not { } layout || ReferenceEquals(_pageEnd?.Layout, layout))
        {
            return;
        }

        double right = 0, bottom = 0;
        foreach (var (element, geometry) in layout)
        {
            if (ReferenceEquals(element.OwnerDocument, _document))
                (right, bottom) = (Math.Max(right, geometry.BorderBox.Right), Math.Max(bottom, geometry.BorderBox.Bottom));
        }

        var before = _pageEnd;
        var now = _pageEnd = layout.TryGetValue(root, out var page)
            ? new PageEnd(layout, page.BorderBox.Right, page.BorderBox.Bottom, right, bottom)
            : null;
        if (before is null || now is null)
            return;

        var state = ScrollStateFor(root);
        var (left, top, zoom) = (state.Left.Value, state.Top.Value, ScrollZoomOf(root));
        var (pastRight, pastBottom) = (
            PastTheEnd(left, _viewportWidth, before.RootRight, now.RootRight, before.Right, now.Right),
            PastTheEnd(top, _viewportHeight, before.RootBottom, now.RootBottom, before.Bottom, now.Bottom));
        if (pastRight is null && pastBottom is null)
            return;

        var (_, maxLeft, _, maxTop) = GetScrollBounds(root);
        var back = (Left: Math.Min(left, (maxLeft + pastRight) ?? left), Top: Math.Min(top, (maxTop + pastBottom) ?? top));
        if (AreClose(back.Left, left) && AreClose(back.Top, top))
            return;

        ScrollPageBackTo(back.Left, back.Top);

        // How far past the end of the page the host had the window before a change that has made the page end before it;
        // null when none has.
        double? PastTheEnd(double scrolled, double size, double rootBefore, double rootNow, double allBefore, double allNow)
        {
            var end = (scrolled + size) * zoom;
            return scrolled <= 0 ? null
                : end > rootNow + 1 && end <= rootBefore + 1 ? 0
                : end > allNow + 1 && allNow < allBefore ? Math.Max(0, end - allBefore) / zoom
                : null;
        }
    }

    private void ScrollPageBackTo(double left, double top)
    {
        if (_pageScroll.Left.Value == left && _pageScroll.Top.Value == top)
            return;

        _pageScroll.Left.Set(left);
        _pageScroll.Top.Set(top);
        if (!ScrollIsHeard(_document))
            return;

        PendScrollEvent(_pendingScrollTargets, _document);
        PendScrollEvent(_pendingScrollEndTargets, _document);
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
