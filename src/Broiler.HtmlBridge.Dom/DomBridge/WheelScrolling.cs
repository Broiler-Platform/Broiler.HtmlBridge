using Broiler.Dom;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A user's turn of the mouse wheel: the <c>wheel</c> event, which the page's scripts can cancel, and then the scroll of
/// the box or the frame that the pointer is over, or of the page, which is the host's to scroll.
/// </summary>
/// <remarks>
/// <para>
/// <b>The wheel scrolled the page, whatever it was turned over.</b> That is all a host could do: only a script and the
/// focus scrolled a box or a frame, so the end of a list, or of a page in a frame, was out of the user's reach.
/// </para>
/// <para>
/// <b>As Chromium scrolls, measured</b> with Playwright's <c>page.mouse.wheel</c>. A turn is for the innermost box or frame
/// under the pointer that has some way left to go: as far as that goes, and what is left of the turn is for nothing. Once it
/// is at its end the next turn is for what is around it, which goes by containing blocks (<see cref="BoxesAround"/>), and
/// from a frame to the page that has it. A box with an <c>overscroll-behavior</c> keeps the turn to itself, also when it has
/// nothing to scroll. What is <c>overflow: hidden</c> on an axis is not the user's to scroll there. A turn that goes across
/// and down at once scrolls one box on both axes, or on the one that it has.
/// </para>
/// <para>
/// <b>A run of turns stays with what it began with</b>, as with a wheel that is turned by hand in Chromium, where the host
/// says that a turn goes on with the last (<see cref="WheelInput.Continues"/>): what scrolls, and what hears it, whatever is
/// under the pointer by then. Its turns add up before that is snapped to anything. Only the first of them can be cancelled,
/// unless it was. Then nothing scrolls for it, and each turn after it is looked at by itself and can be cancelled as well,
/// for a page that takes the wheel for something of its own.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>A run of turns: the element that hears them, and what scrolls for them.</summary>
    private sealed class WheelRun(DomElement target, DomElement scroller, bool isOfPage)
    {
        public DomElement Target { get; set; } = target;

        public DomElement Scroller { get; } = scroller;

        /// <summary>Whether it is the page that scrolls, which goes on when that gets another root element (measured).</summary>
        public bool IsOfPage { get; } = isOfPage;

        /// <summary>
        /// How far the turns have come on each axis, to a fraction of a pixel and without snapping, and where that left the
        /// scroller. When it is somewhere else by now, a script has scrolled it since.
        /// </summary>
        public (double Reached, double Offset)? Across { get; set; }

        /// <inheritdoc cref="Across"/>
        public (double Reached, double Offset)? Down { get; set; }

        /// <summary>
        /// Where a host draws what the scroller moves (<see cref="FindPartMovedBy"/>), with the <see cref="RenderVersion"/>
        /// of the page and the scroll of its viewport that this is of.
        /// </summary>
        public ((double Left, double Top, double Width, double Height)? Place, long Version, double ScrollX, double ScrollY)? Part { get; set; }
    }

    // The run of the last turn; null when that was cancelled or had nothing to scroll.
    private WheelRun? _wheelRun;

    // Whether a turn was cancelled since the wheel was at rest.
    private bool _wheelWasKept;

    /// <summary>
    /// Delivers a turn of the wheel to the page's scripts, and scrolls what it is for unless they cancelled it. Answers
    /// whether they did, and how far that leaves the host to scroll the page.
    /// </summary>
    /// <param name="input">The turn.</param>
    /// <param name="isHeard">Whether the page's scripts hear of it: of the turn itself, or of the scroll in the next frame.</param>
    internal WheelInputResult DispatchWheelInput(WheelInput input, out bool isHeard)
    {
        ThrowIfDisposed();
        isHeard = false;
        if (_realm is null || DocumentElement is null)
            return new WheelInputResult(false, false) { PageDeltaX = input.DeltaX, PageDeltaY = input.DeltaY };

        // By the keys that are held, whatever the event says: with Control a browser zooms, and with Shift it goes across.
        var (x, y) = input.CtrlKey ? (0d, 0d) : input is { ShiftKey: true, DeltaX: 0 } ? (input.DeltaY, 0d) : (input.DeltaX, input.DeltaY);
        var pointer = new PointerInput(PointerInputKind.Move, input.X, input.Y)
        {
            ScrollX = input.ScrollX,
            ScrollY = input.ScrollY,
            Buttons = input.Buttons,
            CtrlKey = input.CtrlKey,
            ShiftKey = input.ShiftKey,
            AltKey = input.AltKey,
            MetaKey = input.MetaKey,
        };

        var version = RenderVersion;
        var run = input.Continues ? _wheelRun : null;
        _wheelWasKept &= input.Continues;
        _wheelRun = null;

        // No script may run in a geometry pass, so there is one for the event and one for the scroll. They share a layout
        // when nothing has changed in between. A run is not looked for again, unless what heard it is gone.
        var levels = run is { Target.IsConnected: true } ? null : LevelsTurnedOver(pointer, ref isHeard);
        var target = levels is null ? run!.Target : levels[^1].Target;
        if (IsWheelHeard(target))
        {
            isHeard = true;
            levels ??= LevelsFor(target, pointer);
            var hit = levels[^1] with { Window = levels[^1].Frame is { } frame ? _subWindows.GetOrCreate(frame) : WindowHandle };

            // It says that it can be cancelled when a listener can: one here, or around the frame that it is in (measured).
            var cancelable = (run is null || _wheelWasKept) &&
                levels.Exists(level => IsWheelHeard(level.Target, canCancel: true));
            if (!FireWheelEvent(hit, pointer, input, cancelable))
            {
                _wheelWasKept = true;
                return new WheelInputResult(true, true);
            }
        }

        if (run is null)
        {
            // On the page as its listeners have left it, which can be without anything on it.
            var scroller = WithLayoutGeometryCache(() =>
                (target.IsConnected ? target : HitTestLevels(pointer).LastOrDefault().Target) is { } over ? ScrolledByTurn(over, x, y) : null);
            if (scroller is null)
                return new WheelInputResult(true, false);

            run = new WheelRun(target, scroller, IsRootOfPage(scroller));
        }

        run.Target = target;
        _wheelRun = run;
        if (run.IsOfPage)
        {
            return DocumentElement is not { } root
                ? new WheelInputResult(true, false)
                : new WheelInputResult(true, false)
                {
                    PageDeltaX = IsScrolledByUser(root, vertical: false) ? x : 0,
                    PageDeltaY = IsScrolledByUser(root, vertical: true) ? y : 0,
                };
        }

        // What is gone by now, or is not shown any more, scrolls no more, and nothing does in its place until the run ends
        // (measured).
        return run.Scroller.IsConnected && HasBoxToScroll(run.Scroller)
            ? new WheelInputResult(true, false) { Scrolled = ScrollFor(run, pointer, x, y, version, ref isHeard) }
            : new WheelInputResult(true, false);
    }

    /// <summary>
    /// Scrolls the box or the frame of <paramref name="run"/> by a turn. Answers what part of the page that has moved, when
    /// nothing else has changed since <paramref name="version"/>.
    /// </summary>
    private ScrolledPart? ScrollFor(WheelRun run, PointerInput pointer, double x, double y, long version, ref bool isHeard)
    {
        var scroller = run.Scroller;
        var isAllThatChanges = RenderVersion == version;
        if (isAllThatChanges && !(run.Part is { } known && known.Version == version && known.ScrollX == pointer.ScrollX && known.ScrollY == pointer.ScrollY))
            run.Part = (WithLayoutGeometryCache(() => FindPartMovedBy(scroller, pointer)), version, pointer.ScrollX, pointer.ScrollY);

        var (left, top, byX, byY) = WithLayoutGeometryCache(() =>
        {
            var (fromLeft, fromTop) = (GetElementScrollOffset(scroller, vertical: false), GetElementScrollOffset(scroller, vertical: true));
            var (toLeft, toTop) = (OffsetAfterTurn(run, vertical: false, x), OffsetAfterTurn(run, vertical: true, y));
            var zoom = ScrollZoomOf(scroller);
            return (toLeft, toTop, (fromLeft - toLeft) * zoom, (fromTop - toTop) * zoom);
        });

        isHeard |= ScrollByUserTo(scroller, left, top);
        if (!isAllThatChanges || run.Part is not { } part)
            return null;

        run.Part = part with { Version = RenderVersion };
        return part.Place is { } place && (byX != 0 || byY != 0)
            ? new ScrolledPart(place.Left, place.Top, place.Width, place.Height, byX, byY, IsDocumentElement(scroller))
            : null;
    }

    /// <summary>What is under <paramref name="pointer"/>, with the documents of the frames that it is over loaded.</summary>
    /// <param name="isHeard">Set when one was, whose scripts have run.</param>
    private List<InputHit> LevelsTurnedOver(PointerInput pointer, ref bool isHeard)
    {
        var levels = WithLayoutGeometryCache(() => HitTestLevels(pointer));
        for (var loaded = 0; loaded < MaxInputFrameDepth && LoadFrameTurnedOver(levels[^1].Target); loaded++)
        {
            isHeard = true;
            if (WithLayoutGeometryCache(() => HitTestLevels(pointer)) is not { Count: > 0 } now)
                break;
            levels = now;
        }

        return levels;
    }

    /// <summary>
    /// Loads the document of <paramref name="target"/> when that is a frame which is drawn without it, and answers whether it
    /// has: only the page's own frames load with the page, and a frame in a frame once something reaches it, as the turn does.
    /// </summary>
    private bool LoadFrameTurnedOver(DomElement target)
    {
        if (GetContentDocument(target) is not null || !HasAttr(target, "srcdoc") || !IsDrawnAsItIs(target))
            return false;

        FireSubDocumentOnload(target);
        return GetContentDocument(target) is not null;
    }

    private static readonly string[] WheelEventTypes = ["wheel", Dom.Features.EventDispatchBinding.LegacyWheelType];

    /// <summary>Whether a turn over <paramref name="target"/> is heard, by either name.</summary>
    /// <param name="canCancel">Whether only what can cancel it counts.</param>
    private bool IsWheelHeard(DomElement target, bool canCancel = false) =>
        WheelEventTypes.Any(type => _eventDispatch.IsHeard(target, type, bubbles: true, composed: true, canCancel));

    /// <summary>A trusted <c>wheel</c> at <paramref name="hit"/>'s target. Answers whether it was not cancelled.</summary>
    private bool FireWheelEvent(InputHit hit, PointerInput pointer, WheelInput input, bool cancelable)
    {
        var realm = Realm;
        var evt = NewTrustedEvent(realm, "wheel", bubbles: true, cancelable, composed: true, InterfacePrototype(realm, "WheelEvent"));
        DefineMouseMembers(realm, evt, hit, pointer, detail: 0, button: 0);

        // In the pixels of its document, of which there are fewer in a frame that is zoomed (measured).
        var zoom = hit.Frame is { } frame ? ZoomOfFrame(frame) : 1;
        Define(realm, evt, "deltaX", JsValue.Number(input.DeltaX / zoom));
        Define(realm, evt, "deltaY", JsValue.Number(input.DeltaY / zoom));
        Define(realm, evt, "deltaZ", JsValue.Number(0));
        Define(realm, evt, "deltaMode", JsValue.Number(0));

        // The older members, which count the other way.
        var (acrossUnits, downUnits) = (Units(input.DeltaX), Units(input.DeltaY));
        Define(realm, evt, "wheelDeltaX", JsValue.Number(acrossUnits));
        Define(realm, evt, "wheelDeltaY", JsValue.Number(downUnits));
        Define(realm, evt, "wheelDelta", JsValue.Number(downUnits != 0 ? downUnits : acrossUnits));
        return DispatchTrusted(hit, evt);

        double Units(double delta) => delta == 0 || input.PixelsPerNotch <= 0 ? 0 : Math.Round(-120 * delta / input.PixelsPerNotch);
    }

    /// <summary>
    /// What a turn over <paramref name="target"/> scrolls by <paramref name="x"/> and <paramref name="y"/>: a box, the root
    /// element of a frame's document or of the page for its viewport, or null when nothing is to scroll. How far the page
    /// has left to go its host knows.
    /// </summary>
    private DomElement? ScrolledByTurn(DomElement target, double x, double y)
    {
        if (x == 0 && y == 0)
            return null;

        foreach (var scroller in ScrollersOver(target))
        {
            if (IsRootOfPage(scroller) || HasWayToGo(scroller, vertical: false, x) || HasWayToGo(scroller, vertical: true, y))
                return scroller;
            if (KeepsTurnsToItself(scroller, vertical: false) && x != 0 || KeepsTurnsToItself(scroller, vertical: true) && y != 0)
                return null;
        }

        return null;
    }

    /// <summary>
    /// What scrolls where <paramref name="target"/> is, from the inside out: the scroll container that it is itself, those
    /// that it is laid out in, and its document's root, for the viewport; then what the frame around that is in. What is
    /// fixed in the window is over the page too, which is scrolled from there (measured).
    /// </summary>
    private IEnumerable<DomElement> ScrollersOver(DomElement target)
    {
        // An area of an image map is laid out nowhere.
        for (var element = IsAreaElement(target) && ImageOf(target) is { } image ? image : target; ;)
        {
            var frame = GetFrameForContentDocument(GetOwningDocument(element));
            if (frame is null || IsDrawnAsItIs(frame))
            {
                if (!IsDocumentElement(element) && IsScrollContainer(element, GetComputedProps(element)))
                    yield return element;

                foreach (var scroller in ScrollersInDocumentOf(element))
                {
                    if (!IsDocumentElement(scroller))
                        yield return scroller;
                }

                yield return GetOwningDocumentElement(element);
            }

            if (frame is null)
                yield break;

            element = frame;
        }
    }

    /// <summary>
    /// Whether <paramref name="frame"/> is drawn with what it shows by now, and so as far as it is scrolled: one of the page's
    /// own, or one in such a frame that has a <c>srcdoc</c>. Any other in a frame the renderer reads anew from its file, or
    /// not at all (<see cref="ProjectScriptedFrameDocuments"/>).
    /// </summary>
    private bool IsDrawnAsItIs(DomElement frame) =>
        GetFrameForContentDocument(GetOwningDocument(frame)) is not { } around || HasAttr(frame, "srcdoc") && IsDrawnAsItIs(around);

    /// <summary>
    /// Whether the user scrolls <paramref name="scroller"/> on an axis: a box that is <c>auto</c> or <c>scroll</c> there, or
    /// a viewport that is not <c>hidden</c>.
    /// </summary>
    /// <remarks>
    /// Not a list box. Its options are drawn where they are whatever it is scrolled to, so the turns over it would come to
    /// nothing that the user sees.
    /// </remarks>
    private bool IsScrolledByUser(DomElement scroller, bool vertical)
    {
        if (IsDocumentElement(scroller) || IsRootOfPage(scroller))
        {
            var (across, down) = OverflowOfViewport(scroller);
            return (vertical ? down : across) is not ("hidden" or "clip") &&
                   !(GetOuterFrameElement(scroller) is { } frame && GetAttr(frame, "scrolling")?.Trim().ToLowerInvariant() is "no" or "off" or "noscroll");
        }

        var (x, y) = UsedOverflowOf(scroller, GetComputedProps(scroller));
        return (vertical ? y : x) is "auto" or "scroll" && !IsSelectListBox(scroller);
    }

    /// <summary>The <c>overflow</c> of the viewport of <paramref name="root"/>'s document: that of the root, or of the body when the root has none of its own.</summary>
    private (string X, string Y) OverflowOfViewport(DomElement root) =>
        DomBridgeUtils.FindBodyElement(root) is { } body && IsOverflowOfViewport(body)
            ? UsedOverflowOf(body, GetComputedProps(body))
            : UsedOverflowOf(root, GetComputedProps(root));

    /// <summary>
    /// Whether the user can scroll <paramref name="scroller"/> further on an axis, the way that <paramref name="distance"/>
    /// goes. What is less than a pixel from its end is there.
    /// </summary>
    private bool HasWayToGo(DomElement scroller, bool vertical, double distance)
    {
        if (distance == 0 || !IsScrolledByUser(scroller, vertical))
            return false;

        var (min, max) = ScrollRangeOn(scroller, vertical);
        var offset = GetElementScrollOffset(scroller, vertical);
        return (distance > 0 ? max - offset : offset - min) >= 1;
    }

    private (double Min, double Max) ScrollRangeOn(DomElement scroller, bool vertical)
    {
        var (minLeft, maxLeft, minTop, maxTop) = GetScrollBounds(scroller);
        return vertical ? (minTop, maxTop) : (minLeft, maxLeft);
    }

    /// <summary>
    /// Whether what goes no further in <paramref name="scroller"/> on an axis goes no further at all, by its
    /// <c>overscroll-behavior</c>. That of a frame's root element is its viewport's, and that of its body is not (measured).
    /// </summary>
    private bool KeepsTurnsToItself(DomElement scroller, bool vertical) =>
        GetAxisValue(GetComputedProps(scroller), "overscroll-behavior", vertical)?.Trim().ToLowerInvariant() is "contain" or "none";

    /// <summary>
    /// Where what <paramref name="run"/> scrolls is scrolled to on an axis once a turn has scrolled it by
    /// <paramref name="distance"/> pixels of the window, as far as it goes.
    /// </summary>
    /// <remarks>
    /// A <c>zoom</c> makes its own pixels bigger, and a transform does not count (both measured). It comes to rest on a whole
    /// pixel of the page, and the turns after it go on from where this one really came to. Where it snaps, it goes on to the
    /// next place that it can rest at (<see cref="ResolveScrollSnapPosition"/>).
    /// </remarks>
    private double OffsetAfterTurn(WheelRun run, bool vertical, double distance)
    {
        var scroller = run.Scroller;
        var offset = GetElementScrollOffset(scroller, vertical);
        if (distance == 0 || !IsScrolledByUser(scroller, vertical))
            return offset;

        var (min, max) = ScrollRangeOn(scroller, vertical);
        var zoom = ScrollZoomOf(scroller);
        var from = (vertical ? run.Down : run.Across) is { } last && AreClose(last.Offset, offset) ? last.Reached : offset;
        var reached = Math.Clamp(from + distance / zoom, min, max);
        var whole = Math.Clamp(Math.Round(reached * zoom, MidpointRounding.AwayFromZero) / zoom, min, max);
        offset = ResolveScrollSnapPosition(scroller, vertical, whole, towards: Math.Sign(distance));
        if (vertical)
            run.Down = (reached, offset);
        else
            run.Across = (reached, offset);
        return offset;
    }

    /// <summary>
    /// The user has scrolled <paramref name="scroller"/>, a box or a frame, at once: its <c>scroll-behavior</c> is for
    /// scripts, and a scroll of theirs that is still under way ends. Answers whether a script hears of it in the next frame.
    /// </summary>
    private bool ScrollByUserTo(DomElement scroller, double left, double top)
    {
        CancelSmoothScroll(scroller);
        if (AreClose(left, GetElementScrollOffset(scroller, vertical: false)) && AreClose(top, GetElementScrollOffset(scroller, vertical: true)))
            return false;

        StoreScrollOffset(scroller, left, top);
        if (!ScrollIsHeard(scroller))
            return false;

        PendScrollEvent(_pendingScrollTargets, scroller);
        PendScrollEvent(_pendingScrollEndTargets, scroller);
        return true;
    }
}
