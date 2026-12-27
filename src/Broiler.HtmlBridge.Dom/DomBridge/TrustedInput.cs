using Broiler.Dom;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A user's pointer input, delivered to the page's scripts as a browser delivers it: hit-tested to the
/// element under the pointer -- inside a frame, the frame's element -- and dispatched as trusted
/// <c>pointerdown</c>/<c>mousedown</c>, <c>pointerup</c>/<c>mouseup</c>, <c>click</c> and
/// <c>dblclick</c> (or <c>auxclick</c>) events, with the click's activation behaviour; a move as
/// <c>pointermove</c>/<c>mousemove</c>, after the events of the boundaries it crossed.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing a user did reached a page's scripts.</b> The browser window handled a click itself --
/// text selection, links -- and every event a script ever saw was one script had made, with
/// <c>isTrusted</c> false. A checkbox drawn by script, a button with a click listener, a menu opened
/// on <c>mousedown</c>: none of them answered. reCAPTCHA's checkbox is a <c>span</c> in a frame,
/// listening for exactly these.
/// </para>
/// <para>
/// <b>Coordinates.</b> The point is in the page's layout coordinates, where the host draws the page. What is
/// fixed in the window is that much further on than the user has scrolled the page, and what is in a box or a
/// frame is where that is scrolled to (DomBridge/ScrolledPositions.cs). Each frame the point is in has
/// coordinates of its own, from the corner of its viewport as that is drawn. <c>clientX</c>/<c>clientY</c> are
/// relative to the viewport, the page's or the frame's, and <c>pageX</c>/<c>pageY</c> count what that is
/// scrolled by as well.
/// </para>
/// <para>
/// <b>Hover is a boundary per document.</b> Each document the pointer is in -- the page, and the frame
/// it is over, and the frame inside that -- has an element under the pointer. When that changes, the
/// element it left gets <c>pointerout</c> and its ancestors that no longer contain the pointer
/// <c>pointerleave</c>, innermost first; the element it reached gets <c>pointerover</c> and its newly
/// entered ancestors <c>pointerenter</c>, outermost first; then the same four as mouse events. That is
/// Chromium's order, measured. A document the pointer left is done first, from the inside out, and one
/// it entered last, from the outside in; across two documents no event names the other's element as
/// its <c>relatedTarget</c>. A press or a release where the pointer was not reported crosses the
/// boundaries first, as the move a browser would have seen.
/// </para>
/// <para>
/// <b>A component is no border for the pointer.</b> The element under it can be in a shadow tree. What a click
/// activates, what a press focuses and what is hovered is looked for from there outward as the page is drawn
/// (<see cref="DomBridgeUtils.FlatParentOf"/>): a click on an icon in a button is a click on the button, also
/// when the icon is a component, or the button is one and the icon is in its slot.
/// </para>
/// <para>
/// <b>A press focuses</b> what it lands on, or the nearest focusable element above it, unless its
/// <c>pointerdown</c> or <c>mousedown</c> was cancelled (<see cref="FocusForPress"/>).
/// </para>
/// <para>
/// <b>What is not modelled:</b> the activation of a link, which the host performs when the click was not
/// cancelled (<see cref="PointerInputResult.DefaultPrevented"/>) and nothing in the link had something to do for it
/// (<see cref="PointerInputResult.Handled"/>). It finds the link by its box. An area of an image map has none
/// (DomBridge/ImageMaps.cs), and over a field in a link the host can have a control of its own, so what a click on
/// one of those follows is followed here.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>How many frames deep a pointer is followed: <c>FrameCompositor.MaxDepth</c> in the window.</summary>
    private const int MaxInputFrameDepth = 4;

    // The press the next release completes: the element it landed on, and whether a cancelled
    // pointerdown suppressed the gesture's compatibility mouse events (Pointer Events §11).
    private DomElement? _pressTarget;
    private bool _pressSuppressesMouseEvents;

    // Where the pointer is: the element under it in each document it is in, outermost first, and its
    // last position in the viewport, which a move's movementX/movementY are measured from.
    private List<HoverLevel> _hoverLevels = [];
    private (double X, double Y)? _lastPointerPosition;

    /// <summary>
    /// Delivers <paramref name="input"/> to the page's scripts. Answers whether they were given it, and
    /// whether they cancelled what it does by default.
    /// </summary>
    internal PointerInputResult DispatchPointerInput(PointerInput input)
    {
        ThrowIfDisposed();
        if (_realm is null || DocumentElement is null)
            return default;

        if (input.Kind == PointerInputKind.Leave)
        {
            LeavePage(input);
            return new PointerInputResult(true, false);
        }

        // The hit test is one geometry pass, in which no script may run; the window of each frame it
        // passes through is resolved after it, since building a frame's window can run the frame's
        // scripts.
        var levels = WithLayoutGeometryCache(() => HitTestLevels(input));
        for (var i = 0; i < levels.Count; i++)
            levels[i] = levels[i] with { Window = levels[i].Frame is { } frame ? _subWindows.GetOrCreate(frame) : WindowHandle };

        if (input.Kind == PointerInputKind.Move)
        {
            // A captured pointer's events go to the element that captured it, wherever the pointer is
            // (DomBridge/PointerCapture.cs).
            ProcessPendingPointerCapture(input);
            return MovePointer(input, CapturedLevels(input) ?? levels);
        }

        if (input.Kind == PointerInputKind.ContentMoved)
        {
            // Not for a pointer that is not on the page, or that an element holds, or will from the next event on.
            if (_hoverLevels.Count > 0 && _pointerCaptureTarget is null && _pendingPointerCapture is null)
                UpdateHover(levels, input);
            return new PointerInputResult(true, false);
        }

        if (input.Kind == PointerInputKind.Up)
        {
            ProcessPendingPointerCapture(input);
            levels = CapturedLevels(input) ?? levels;
        }

        var hit = levels[^1];

        UpdateHover(levels, input);
        _lastPointerPosition = (input.X - input.ScrollX, input.Y - input.ScrollY);
        var allowed = true;

        if (input.Kind == PointerInputKind.Down)
        {
            // A button is down: a pointerdown listener can capture the pointer.
            _pointerButtonsDown = true;
            NotifyUserActivation(GetOwningDocument(hit.Target));
            _keyboardModality = false;
            if (input.Button == 0)
            {
                _activeTarget = hit.Target;
                NoteUserActionStateChange(hoverOrActive: true);
            }

            _pressTarget = hit.Target;
            _pressSuppressesMouseEvents = false;
            if (!FireInputEvent(hit, input, "pointerdown", detail: 0))
            {
                // A cancelled pointerdown keeps the gesture's mouse events from firing, though not its click.
                _pressSuppressesMouseEvents = true;
                allowed = false;
            }
            else if (!FireInputEvent(hit, input, "mousedown", input.ClickCount))
            {
                allowed = false;
            }

            // Focus moves with the press, as what its mousedown does by default: a cancelled
            // mousedown keeps it where it was, and so does a cancelled pointerdown, which leaves the
            // press without a mousedown at all (both measured in Chromium).
            if (allowed && hit.Target.IsConnected)
                FocusForPress(hit.Target);

            // Then the open auto popovers the press is not in close (light dismiss, DomBridge/Popovers.cs).
            if (hit.Target.IsConnected)
                LightDismissPopovers(hit.Target);

            return new PointerInputResult(true, !allowed);
        }

        if (input.Button == 0 && _activeTarget is not null)
        {
            _activeTarget = null;
            NoteUserActionStateChange(hoverOrActive: true);
        }

        FireInputEvent(hit, input, "pointerup", detail: 0);
        if (!_pressSuppressesMouseEvents)
            FireInputEvent(hit, input, "mouseup", input.ClickCount);

        // The button came up: the capture ends, with its lostpointercapture before the click.
        _pointerButtonsDown = input.Buttons != 0;
        if (!_pointerButtonsDown)
            ReleasePointerCaptureImplicitly(input);

        var press = _pressTarget;
        _pressTarget = null;
        _pressSuppressesMouseEvents = false;

        // A click goes to the nearest element both the press and the release were over; a press in one
        // document and a release in another click nothing.
        if (input.SuppressClick || press is null || CommonInclusiveAncestor(press, hit.Target) is not { } clickTarget)
            return new PointerInputResult(true, false);

        var clickHit = hit with { Target = clickTarget };
        if (input.Button != 0)
        {
            bool contextMenuPrevented = input.Button == 2 && !FireInputEvent(clickHit, input, "contextmenu", detail: 0);
            allowed = FireInputEvent(clickHit, input, "auxclick", input.ClickCount);
            return new PointerInputResult(true, !allowed) { ContextMenuPrevented = contextMenuPrevented };
        }

        // A disabled form control is not clicked (HTML §4.10.18.5), and then nor is a link around it (measured).
        if (IsDisabledFormControl(clickTarget))
            return new PointerInputResult(true, false) { Handled = true };

        (allowed, var keeper, var passedOn) = FireClick(clickHit, input, input.ClickCount);

        // A link of an image map, or one that the map is in. The host would find none, or the one around the image.
        var onArea = IsAreaElement(press) || IsAreaElement(hit.Target);
        var handled = allowed && onArea;
        if (keeper is not null && !IsHyperlink(keeper))
        {
            // What did something for the click keeps it from a link around it, which the host would follow. A submit or
            // reset button's activation is the page's: the form is validated, gets its submit event and is submitted,
            // or is reset (DomBridge/FormSubmission.cs). An image button submits where in it it was clicked.
            var (x, y) = clickHit.PointOf(input);
            ActivateFormButton(keeper, ReferenceEquals(keeper, clickTarget)
                ? ((int)(x - clickHit.TargetLeft), (int)(y - clickHit.TargetTop))
                : default);
            handled = true;
        }
        else if (keeper is not null && (onArea || passedOn))
        {
            FollowHyperlink(keeper);
            handled = true;
        }

        if (input.ClickCount == 2)
            FireInputEvent(clickHit, input, "dblclick", 2);

        return new PointerInputResult(true, !allowed) { Handled = handled };
    }

    /// <summary>The element under the pointer, and how the coordinates of its events are measured.</summary>
    /// <param name="Target">The element.</param>
    /// <param name="Frame">The frame container whose document the element is in, or <see langword="null"/> for the page.</param>
    /// <param name="IntoDocument">
    /// What takes a point of the page into the element's document: to the viewport of its frame, or nowhere else for an
    /// element of the page.
    /// </param>
    /// <param name="TargetLeft">Where the element's border box starts across that, for <c>offsetX</c>.</param>
    /// <param name="TargetTop">Where the element's border box starts down that, for <c>offsetY</c>.</param>
    /// <remarks>
    /// The element's box is measured once, in the hit test's own geometry pass: a listener that
    /// changes the page would otherwise have each later event of the gesture lay the page out again.
    /// </remarks>
    private readonly record struct InputHit(
        DomElement Target, DomElement? Frame, Affine IntoDocument, double TargetLeft, double TargetTop)
    {
        /// <summary>What the frame's viewport is scrolled to; (0, 0) for a pointer on the page, whose host says so (<see cref="PointerInput.ScrollX"/>).</summary>
        public (double X, double Y) FrameScroll { get; init; }

        /// <summary>The window the element's document is shown in; resolved after the hit test.</summary>
        public JsValue Window { get; init; }

        /// <summary>Whether the element is in a frame.</summary>
        public bool InFrame => Frame is not null;

        /// <summary>Where <paramref name="input"/> is in the element's document.</summary>
        public (double X, double Y) PointOf(PointerInput input) => IntoDocument.Map(input.X, input.Y);
    }

    /// <summary>
    /// The element that is drawn where <paramref name="input"/> is on the page, in each document that is in: the
    /// page's, then the frame's it is over, and so on inward. The last is where the pointer's events go.
    /// </summary>
    /// <remarks>
    /// The same walk <c>elementFromPoint</c> makes, without its viewport bounds: a point further down
    /// than the viewport is tall is on the page once the page is scrolled. A point on no element is on
    /// the document's root element. There is none, and so nothing here, once a listener has taken that out.
    /// </remarks>
    private List<InputHit> HitTestLevels(PointerInput input)
    {
        var levels = new List<InputHit>();
        if (DocumentElement is not { } root)
            return levels;

        var shifts = Shifts.AsDrawn(this, input.ScrollX, input.ScrollY);
        var target = TopmostElementAt(root, input.X, input.Y, shifts);
        DomElement? frame = null;
        var intoDocument = Affine.Identity;

        for (var depth = 0; ; depth++)
        {
            // A slot has no box. The text in it is drawn in the box of its host.
            var measured = IsSlot(target) && GetShadowHost(target) is { } host ? host : target;
            levels.Add(HitAt(target, measured, frame, intoDocument, shifts));

            if (depth >= MaxInputFrameDepth ||
                !IsFrameContainerElement(target) ||
                GetContentDocument(target) is not { } content ||
                ChildElements(content).FirstOrDefault(static child => !child.TagName.StartsWith('#')) is not { } frameRoot ||
                IntoFrame(target, frameRoot, shifts) is not { } intoFrame)
            {
                break;
            }

            var into = intoDocument.Then(intoFrame);
            var (x, y) = into.Map(input.X, input.Y);
            var viewport = ViewportOf(frameRoot);
            if (x < 0 || y < 0 || x >= viewport.Width || y >= viewport.Height)
                break;

            frame = target;
            intoDocument = into;
            target = TopmostElementAt(frameRoot, viewport.Left + x * viewport.Zoom, viewport.Top + y * viewport.Zoom, shifts);
        }

        return levels;
    }

    /// <summary>
    /// <paramref name="target"/> as what an input goes to, in the document that <paramref name="frame"/> shows or in the
    /// page, with the box of <paramref name="measured"/> for its own.
    /// </summary>
    private InputHit HitAt(DomElement target, DomElement measured, DomElement? frame, Affine intoDocument, Shifts shifts)
    {
        var scroll = frame is not null ? DocumentScrollOf(target) : (0d, 0d);
        var (left, top) = OffsetOriginOf(measured, scroll, shifts);
        return new InputHit(target, frame, intoDocument, left, top) { FrameScroll = scroll };
    }

    /// <summary>What the document of <paramref name="element"/> is scrolled to.</summary>
    private (double X, double Y) DocumentScrollOf(DomElement element) =>
        GetDocumentElement(GetOwningDocument(element)) is { } root
            ? (GetElementScrollOffset(root, vertical: false), GetElementScrollOffset(root, vertical: true))
            : (0, 0);

    /// <summary>
    /// Where the <c>offsetX</c> and <c>offsetY</c> of an event at <paramref name="target"/> are measured from: the
    /// corner of its border box. For an area of an image map, which has none, that is the corner of its document,
    /// which a frame is scrolled away from by <paramref name="scroll"/>, and not that of the image (measured).
    /// </summary>
    private (double Left, double Top) OffsetOriginOf(DomElement target, (double X, double Y) scroll, Shifts shifts)
    {
        if (IsAreaElement(target) && !TryGetSharedLayoutGeometry(target, out _))
            return (-scroll.X, -scroll.Y);

        var (left, top, _, _) = InViewport(target, DocumentRectOf(target), shifts);
        return (left, top);
    }

    /// <summary>
    /// Where the pointer is in one document: the element under it, its document, and the element's
    /// ancestors in that document, innermost first, kept for when the element is removed.
    /// </summary>
    private sealed record HoverLevel(InputHit Hit, DomDocument Document, DomElement[] Chain)
    {
        /// <summary>The element under the pointer, or the nearest of its ancestors still in the document when it was removed.</summary>
        public DomElement? Element =>
            Array.Find(Chain, element => element.IsConnected && ReferenceEquals(GetOwningDocument(element), Document));
    }

    private static HoverLevel ToHoverLevel(InputHit hit)
    {
        var chain = new List<DomElement>();
        for (var current = hit.Target; current is not null; current = FlatParentOf(current))
            chain.Add(current);

        return new HoverLevel(hit, GetOwningDocument(hit.Target), [.. chain]);
    }

    /// <summary>A move: the boundaries the pointer crossed, then <c>pointermove</c> and <c>mousemove</c> at the element it is over.</summary>
    private PointerInputResult MovePointer(PointerInput input, List<InputHit> levels)
    {
        UpdateHover(levels, input);

        var screenX = input.X - input.ScrollX;
        var screenY = input.Y - input.ScrollY;
        var (movementX, movementY) = _lastPointerPosition is { } last ? (screenX - last.X, screenY - last.Y) : (0d, 0d);
        _lastPointerPosition = (screenX, screenY);

        var hit = levels[^1];
        FireInputEvent(hit, input, "pointermove", detail: 0, movementX: movementX, movementY: movementY);

        // A cancelled pointerdown suppresses the mouse events of its gesture, mousemove among them.
        var allowed = _pressSuppressesMouseEvents ||
                      FireInputEvent(hit, input, "mousemove", detail: 0, movementX: movementX, movementY: movementY);
        return new PointerInputResult(true, !allowed);
    }

    /// <summary>The pointer left the page: every document it was in, from the inside out, sees it leave.</summary>
    private void LeavePage(PointerInput input)
    {
        var previous = _hoverLevels;
        _hoverLevels = [];
        _lastPointerPosition = null;
        for (var i = previous.Count - 1; i >= 0; i--)
            CrossBoundary(previous[i], null, input);
    }

    /// <summary>Moves the hover to <paramref name="levels"/>, firing the boundary events of every document it changed in.</summary>
    private void UpdateHover(List<InputHit> levels, PointerInput input)
    {
        var previous = _hoverLevels;
        var current = levels.ConvertAll(ToHoverLevel);
        _hoverLevels = current;

        var shared = 0;
        while (shared < previous.Count && shared < current.Count &&
               ReferenceEquals(previous[shared].Document, current[shared].Document))
        {
            shared++;
        }

        // The documents the pointer left, from the inside out; within the deepest one it is still in,
        // from one element to another; then the documents it entered, from the outside in.
        for (var i = previous.Count - 1; i >= shared; i--)
            CrossBoundary(previous[i], null, input);

        if (shared > 0)
            CrossBoundary(previous[shared - 1], current[shared - 1], input);

        for (var i = shared; i < current.Count; i++)
            CrossBoundary(null, current[i], input);
    }

    /// <summary>
    /// The boundary events of the pointer going from one element of a document to another: out of
    /// <paramref name="from"/>'s and into <paramref name="to"/>'s. Either is absent when the pointer
    /// came from, or went to, another document, or outside the page.
    /// </summary>
    private void CrossBoundary(HoverLevel? from, HoverLevel? to, PointerInput input)
    {
        var left = from?.Element;
        var entered = to?.Hit.Target;
        if (ReferenceEquals(left, entered))
            return;

        var common = left is not null && entered is not null ? CommonInclusiveAncestor(left, entered) : null;
        var leaving = left is null ? [] : AncestorsBelow(left, common);
        var entering = entered is null ? [] : AncestorsBelow(entered, common);

        // What the pointer left and what it entered are the elements whose hover state changed.
        NoteUserActionStateChange(hoverOrActive: true, hoverChanged: [.. leaving, .. entering]);
        entering.Reverse();

        foreach (var kind in (ReadOnlySpan<string>)["pointer", "mouse"])
        {
            if (left is not null)
            {
                var leftHit = from!.Hit with { Target = left };
                FireInputEvent(leftHit, input, kind + "out", detail: 0, related: entered);
                foreach (var element in leaving)
                    FireInputEvent(leftHit with { Target = element }, input, kind + "leave", detail: 0, related: entered, bubbles: false);
            }

            if (entered is not null)
            {
                var enteredHit = to!.Hit;
                FireInputEvent(enteredHit, input, kind + "over", detail: 0, related: left);
                foreach (var element in entering)
                    FireInputEvent(enteredHit with { Target = element }, input, kind + "enter", detail: 0, related: left, bubbles: false);
            }
        }
    }

    /// <summary><paramref name="element"/> and its ancestors below <paramref name="stop"/> -- all of them when it is absent -- innermost first.</summary>
    private static List<DomElement> AncestorsBelow(DomElement element, DomElement? stop)
    {
        var ancestors = new List<DomElement>();
        for (var current = element; current is not null && !ReferenceEquals(current, stop); current = FlatParentOf(current))
            ancestors.Add(current);

        return ancestors;
    }

    private DomElement TopmostElementAt(DomElement root, double x, double y, Shifts shifts)
    {
        foreach (var hit in HitTest(root, x, y, shifts))
        {
            // The root's own rectangle is its viewport, which inside a frame is not where the frame is.
            if (!ReferenceEquals(hit, root))
                return TargetAt(hit, x, y, shifts);
        }

        return root;
    }

    private static bool IsFrameContainerElement(DomElement element) =>
        element.TagName.Equals("iframe", StringComparison.OrdinalIgnoreCase) ||
        element.TagName.Equals("frame", StringComparison.OrdinalIgnoreCase);

    private static DomElement? CommonInclusiveAncestor(DomElement first, DomElement second)
    {
        var ancestors = new HashSet<DomElement>(ReferenceEqualityComparer.Instance);
        for (var current = first; current != null; current = FlatParentOf(current))
            ancestors.Add(current);
        for (var current = second; current != null; current = FlatParentOf(current))
        {
            if (ancestors.Contains(current))
                return current;
        }

        return null;
    }

    /// <summary>
    /// Fires a <c>click</c> at <paramref name="hit"/>'s target with the activation behaviour of the
    /// elements it is for, in turn, until one of them keeps it (<see cref="ActivationElementsOf"/>): a checkbox or a
    /// radio button changes before the click is dispatched and changes back if it is cancelled, and fires
    /// <c>input</c> and <c>change</c> when it is not; a label focuses its control and clicks it; a summary opens its
    /// details or closes it; a file input asks the host for its picker (DomBridge/FileInputs.cs); a button shows or
    /// hides its popover once the click is dispatched (measured: <c>beforetoggle</c> after the click), unless it is a
    /// form's submit button (DomBridge/Popovers.cs), and the click goes on.
    /// </summary>
    /// <param name="byLabel">Whether a label clicks this, which the user clicked.</param>
    /// <returns>
    /// Whether the click was not cancelled, and which element keeps it, or null: it is not for what is around that. A
    /// form's button and a link are left for the caller to activate. <c>PassedOn</c> says that the click came to the
    /// link by a control that had nothing to do for it, or that a label clicked, and the host may not find the link.
    /// </returns>
    private (bool Allowed, DomElement? Keeper, bool PassedOn) FireClick(InputHit hit, PointerInput input, int detail, bool byLabel = false)
    {
        var activations = ActivationElementsOf(hit.Target);

        // In a disabled button a user's click is at an end there, and is for nothing around that (measured).
        DomElement? disabled = null;
        if (activations.FindIndex(IsDisabledFormControl) is >= 0 and var end)
        {
            disabled = activations[end];
            activations.RemoveRange(end, activations.Count - end);
        }

        var undo = PreActivate(activations.FirstOrDefault(), out var changed);

        if (!FireInputEvent(hit, input, "click", detail))
        {
            undo?.Invoke();
            return (false, null, false);
        }

        var passedOn = false;
        foreach (var activation in activations)
        {
            if (IsLabel(activation))
            {
                // The control's click is the label's once more, at the same point and with the same count (measured).
                DomElement? keeper = null;
                if (!ActivateLabel(activation, hit.Target, FocusOrigin.Pointer, control => RunAsClickOf(control, () =>
                        keeper = FireClick(hit with { Target = control }, input, detail, byLabel: true).Keeper)))
                {
                    continue;
                }

                return (true, keeper ?? activation, true);
            }

            if (DetailsOf(activation) is { } details)
            {
                ToggleDetails(details);
                return (true, activation, false);
            }

            if (IsCheckable(activation, out _))
            {
                // Told also when a listener of the click disabled it, and not when one took it out of the page (measured).
                if (changed && activation.IsConnected)
                {
                    // The user changed the control: it is :user-valid or :user-invalid from now on (DomBridge/ElementStates.cs).
                    MarkUserInteracted(activation);
                    FireInputNotification(hit with { Target = activation }, "input", composed: true);
                    FireInputNotification(hit with { Target = activation }, "change", composed: false);
                }

                return (true, activation, false);
            }

            // A select that drops down is opened by a click on its label. On itself the press opens it, and not the click (measured).
            if (KeepsClick(activation) || byLabel && activation.TagName.Equals("select", StringComparison.OrdinalIgnoreCase) && !IsSelectListBox(activation))
            {
                if (IsFileInput(activation))
                    RequestFilePick(activation);
                return (true, activation, passedOn);
            }

            ActivatePopoverTarget(activation, hit.Target);
            passedOn |= !IsSummary(activation);
        }

        return (true, disabled, false);
    }

    private static bool IsLabel(DomElement element) => element.TagName.Equals("label", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The activation of <paramref name="label"/>, clicked at <paramref name="target"/>: the control it labels is
    /// focused, if it can be -- one that is not shown is clicked all the same -- and then <paramref name="click"/>
    /// clicks it, which does what its own click does. A disabled one is neither, nor is one that was clicked itself.
    /// Answers whether the click was the label's. It is not when that has nothing to click: when it labels nothing, or
    /// what was clicked is its control or in that. (All measured.)
    /// </summary>
    /// <remarks>
    /// A label whose activation is running does nothing more when it is clicked again, and that click is not the
    /// label's either (measured): by a listener of the control, or through the control, which can be in another label
    /// that is for something in this one.
    /// </remarks>
    private bool ActivateLabel(DomElement label, DomElement target, FocusOrigin origin, Action<DomElement> click)
    {
        // An image with a usemap, whatever that names, is clicked for itself (measured).
        if (target.TagName.Equals("img", StringComparison.OrdinalIgnoreCase) && HasAttr(target, "usemap"))
            return false;

        if (LabeledControlOf(label) is not { } control || IsInclusiveAncestor(control, target) || !_labelsActivating.Add(label))
            return false;

        try
        {
            if (IsFocusable(control))
                MoveFocus(GetOwningDocument(control), control, origin);
            // Looked at only now, for a listener of the focus can disable it.
            if (!IsDisabledFormControl(control))
                click(control);
            return true;
        }
        finally
        {
            _labelsActivating.Remove(label);
        }
    }

    private static bool IsCheckable(DomElement element, out bool isRadio)
    {
        isRadio = false;
        if (!element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase))
            return false;

        var type = TryGetAttribute(element, "type", out var declared) ? declared.Trim() : string.Empty;
        isRadio = type.Equals("radio", StringComparison.OrdinalIgnoreCase);
        return isRadio || type.Equals("checkbox", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The legacy-pre-activation behaviour of a checkbox or a radio button: it changes before the
    /// click is dispatched, so the click's listeners see it changed, and a checkbox is not indeterminate
    /// any more. Answers how to change it back if the click is cancelled, and whether it changed at all.
    /// </summary>
    private Action? PreActivate(DomElement? activation, out bool changed)
    {
        changed = false;
        if (activation is null || !IsCheckable(activation, out var isRadio) || IsDisabledFormControl(activation))
            return null;

        var wasChecked = IsChecked(activation);
        if (!isRadio)
        {
            var wasIndeterminate = IsIndeterminate(activation);
            _formState.SetDirtyChecked(activation, !wasChecked);
            SetIndeterminate(activation, false);
            changed = true;
            return () =>
            {
                _formState.SetDirtyChecked(activation, wasChecked);
                SetIndeterminate(activation, wasIndeterminate);
            };
        }

        if (wasChecked)
            return null;

        var previouslyChecked = RadioGroupOf(activation).FirstOrDefault(IsChecked);
        _formState.SetDirtyChecked(activation, true);
        changed = true;
        return () =>
        {
            if (previouslyChecked is not null)
                _formState.SetDirtyChecked(previouslyChecked, true);
            else
                _formState.SetDirtyChecked(activation, false);
        };
    }

    private bool IsChecked(DomElement element) =>
        _formState.TryGetDirtyChecked(element, out var isChecked) ? isChecked : HasAttr(element, "checked");

    /// <summary>The other radio buttons of <paramref name="radio"/>'s group: the same name, in the same form, in the same tree.</summary>
    private IEnumerable<DomElement> RadioGroupOf(DomElement radio)
    {
        if (!TryGetAttribute(radio, "name", out var name) || name.Length == 0)
            yield break;

        var form = NearestAncestor(radio, "form");
        foreach (var candidate in radio.GetRootNode().Descendants().OfType<DomElement>())
        {
            if (!ReferenceEquals(candidate, radio) &&
                IsCheckable(candidate, out var isRadio) && isRadio &&
                TryGetAttribute(candidate, "name", out var candidateName) && candidateName == name &&
                ReferenceEquals(NearestAncestor(candidate, "form"), form))
            {
                yield return candidate;
            }
        }
    }

    private static DomElement? NearestAncestor(DomElement element, string tagName)
    {
        for (var current = ParentEl(element); current != null; current = ParentEl(current))
        {
            if (current.TagName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
                return current;
        }

        return null;
    }

    /// <summary>
    /// The control a label labels: the element its <c>for</c> attribute names in its tree -- its document, or
    /// the shadow tree it is in -- when that is labelable, or else its first labelable descendant (HTML §4.10.4).
    /// </summary>
    private static DomElement? LabeledControlOf(DomElement label)
    {
        if (TryGetAttribute(label, "for", out var id))
        {
            var named = label.GetRootNode().Descendants().OfType<DomElement>()
                .FirstOrDefault(element => TryGetAttribute(element, "id", out var elementId) && elementId == id);
            return named is not null && IsLabelable(named) ? named : null;
        }

        return label.Descendants().OfType<DomElement>().FirstOrDefault(IsLabelable);
    }

    private static bool IsLabelable(DomElement element) =>
        element.TagName.ToLowerInvariant() switch
        {
            "button" or "meter" or "output" or "progress" or "select" or "textarea" => true,
            "input" => !(TryGetAttribute(element, "type", out var type) && type.Trim().Equals("hidden", StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };

    /// <summary>Whether <paramref name="node"/> is <paramref name="ancestor"/>, or in it as the page is drawn, shadow trees and slots included.</summary>
    private static bool IsInclusiveAncestor(DomElement ancestor, DomElement node)
    {
        for (var current = node; current != null; current = FlatParentOf(current))
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="element"/> is a disabled form control: by its own <c>disabled</c>, or by a
    /// disabled fieldset it is in -- unless it is in that fieldset's first legend (HTML §4.10.18.5).
    /// </summary>
    /// <remarks>
    /// Only the control's own attribute counted, so a button in a <c>&lt;fieldset disabled&gt;</c> was
    /// clicked, focused and submitted its form like any other, where Chromium does none of the three.
    /// </remarks>
    private static bool IsDisabledFormControl(DomElement element)
    {
        var tag = element.TagName.ToLowerInvariant();
        if (tag is not ("button" or "input" or "select" or "textarea" or "optgroup" or "option" or "fieldset"))
            return false;
        if (HasAttr(element, "disabled"))
            return true;
        if (tag is "optgroup" or "option")
            return false;

        for (DomElement? child = element, ancestor = ParentEl(element); ancestor != null; child = ancestor, ancestor = ParentEl(ancestor))
        {
            if (ancestor.TagName.Equals("fieldset", StringComparison.OrdinalIgnoreCase) && HasAttr(ancestor, "disabled") &&
                !ReferenceEquals(child, FirstLegendOf(ancestor)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The first <c>legend</c> child of <paramref name="fieldset"/>, whose controls its <c>disabled</c> leaves alone.</summary>
    private static DomElement? FirstLegendOf(DomElement fieldset)
    {
        foreach (var child in fieldset.ChildNodes)
        {
            if (child is DomElement element && element.TagName.Equals("legend", StringComparison.OrdinalIgnoreCase))
                return element;
        }

        return null;
    }

    /// <summary>
    /// Dispatches a trusted pointer or mouse event of <paramref name="type"/> at <paramref name="hit"/>'s
    /// target, as its window's script, and runs the microtask checkpoint after it. Answers whether it was
    /// not cancelled.
    /// </summary>
    /// <param name="related">The other element of a boundary event, in the same document; none otherwise.</param>
    /// <param name="bubbles">
    /// False for <c>pointerenter</c>/<c>pointerleave</c> and <c>mouseenter</c>/<c>mouseleave</c>, which
    /// are neither cancelable nor composed either.
    /// </param>
    /// <param name="movementX">How far the pointer moved across since the last move: a move's.</param>
    /// <param name="movementY">How far it moved down since the last move.</param>
    private bool FireInputEvent(InputHit hit, PointerInput input, string type, int detail,
        DomElement? related = null, bool bubbles = true, double movementX = 0, double movementY = 0)
    {
        var realm = Realm;
        var isPointerEvent = IsPointerEventType(type);

        // gotpointercapture and lostpointercapture bubble and are composed, but are not cancelable.
        var isCaptureEvent = type is "gotpointercapture" or "lostpointercapture";
        var evt = NewTrustedEvent(realm, type, bubbles, cancelable: bubbles && !isCaptureEvent, composed: bubbles,
            isPointerEvent ? PointerEventPrototype(realm) : MouseEventPrototype(realm));

        // The button that changed; a pointer event in which none did -- a move, a boundary -- says -1,
        // and its mouse event 0.
        var button = type switch
        {
            "pointerdown" or "pointerup" or "mousedown" or "mouseup" or "click" or "dblclick" or "auxclick" or "contextmenu" => input.Button,
            _ when isPointerEvent => -1,
            _ => 0,
        };
        DefineMouseMembers(realm, evt, hit, input, detail, button, related, movementX, movementY);

        if (isPointerEvent)
        {
            // The mouse is pointer 1, the primary pointer, one pixel across, half pressed while a button is
            // down -- a click too, which Chromium fires as a PointerEvent (measured).
            var pressed = type is "pointerdown" or "mousedown";
            Define(realm, evt, "pointerId", JsValue.Number(MousePointerId));
            Define(realm, evt, "pointerType", JsValue.String("mouse"));
            Define(realm, evt, "isPrimary", JsValue.True);
            Define(realm, evt, "width", JsValue.Number(1));
            Define(realm, evt, "height", JsValue.Number(1));
            Define(realm, evt, "pressure", JsValue.Number(pressed || input.Buttons != 0 ? 0.5 : 0));
            Define(realm, evt, "tangentialPressure", JsValue.Number(0));
            Define(realm, evt, "tiltX", JsValue.Number(0));
            Define(realm, evt, "tiltY", JsValue.Number(0));
            Define(realm, evt, "twist", JsValue.Number(0));
            Define(realm, evt, "altitudeAngle", JsValue.Number(Math.PI / 2));
            Define(realm, evt, "azimuthAngle", JsValue.Number(0));
        }

        return DispatchTrusted(hit, evt);
    }

    /// <summary>Gives <paramref name="evt"/>, at <paramref name="hit"/>'s target, what every <c>MouseEvent</c> says of <paramref name="input"/>.</summary>
    private void DefineMouseMembers(IJsRealm realm, JsValue evt, InputHit hit, PointerInput input, int detail, int button,
        DomElement? related = null, double movementX = 0, double movementY = 0)
    {
        var (x, y) = hit.PointOf(input);
        var clientX = hit.InFrame ? x : x - input.ScrollX;
        var clientY = hit.InFrame ? y : y - input.ScrollY;

        Define(realm, evt, "view", hit.Window.IsObject ? hit.Window : JsValue.Null);
        Define(realm, evt, "detail", JsValue.Number(detail));
        Define(realm, evt, "screenX", JsValue.Number(input.X - input.ScrollX));
        Define(realm, evt, "screenY", JsValue.Number(input.Y - input.ScrollY));
        Define(realm, evt, "clientX", JsValue.Number(clientX));
        Define(realm, evt, "clientY", JsValue.Number(clientY));
        Define(realm, evt, "x", JsValue.Number(clientX));
        Define(realm, evt, "y", JsValue.Number(clientY));
        Define(realm, evt, "pageX", JsValue.Number(x + hit.FrameScroll.X));
        Define(realm, evt, "pageY", JsValue.Number(y + hit.FrameScroll.Y));
        Define(realm, evt, "offsetX", JsValue.Number(x - hit.TargetLeft));
        Define(realm, evt, "offsetY", JsValue.Number(y - hit.TargetTop));
        Define(realm, evt, "movementX", JsValue.Number(movementX));
        Define(realm, evt, "movementY", JsValue.Number(movementY));
        Define(realm, evt, "button", JsValue.Number(button));
        Define(realm, evt, "buttons", JsValue.Number(input.Buttons));
        Define(realm, evt, "ctrlKey", JsValue.Boolean(input.CtrlKey));
        Define(realm, evt, "shiftKey", JsValue.Boolean(input.ShiftKey));
        Define(realm, evt, "altKey", JsValue.Boolean(input.AltKey));
        Define(realm, evt, "metaKey", JsValue.Boolean(input.MetaKey));
        Define(realm, evt, "relatedTarget", related is null ? JsValue.Null : WrapNode(related));
        realm.DefineMethod(evt, "getModifierState", 1, (in call) =>
        {
            var key = call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty;
            return JsValue.Boolean(key switch
            {
                "Control" => input.CtrlKey,
                "Shift" => input.ShiftKey,
                "Alt" => input.AltKey,
                "Meta" => input.MetaKey,
                _ => false,
            });
        });
    }

    /// <summary>A trusted <c>input</c> or <c>change</c> at a form control: not cancelable, and only <c>input</c> leaves a shadow tree.</summary>
    private void FireInputNotification(InputHit hit, string type, bool composed)
    {
        var realm = Realm;
        DispatchTrusted(hit, NewTrustedEvent(realm, type, bubbles: true, cancelable: false, composed, InterfacePrototype(realm, "Event")));
    }

    private bool DispatchTrusted(InputHit hit, JsValue evt)
    {
        var allowed = true;
        try
        {
            // As the target's document's script, so a frame's listeners see the frame's globals.
            allowed = DispatchAsScriptOfTarget(hit.Target, evt);
        }
        catch (Exception ex)
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.DispatchPointerInput",
                $"Dispatching a trusted event failed: {ex.Message}", ex);
        }

        if (EndsTaskWithCheckpoint)
            TaskCheckpointCallback?.Invoke();
        return allowed;
    }

    /// <summary>
    /// A new event object as the user agent makes one: <c>isTrusted</c> is true, and cannot be made
    /// otherwise -- a getter, not a property a script could write over.
    /// </summary>
    private static JsValue NewTrustedEvent(IJsRealm realm, string type, bool bubbles, bool cancelable, bool composed, JsValue prototype) =>
        NewEvent(realm, type, bubbles, cancelable, composed, prototype, trusted: true);

    /// <summary>
    /// A new event object as the user agent makes one, its <c>isTrusted</c> a getter answering
    /// <paramref name="trusted"/>: false for the click a script's <c>click()</c> fires, which the user
    /// agent makes but the user did not.
    /// </summary>
    private static JsValue NewEvent(IJsRealm realm, string type, bool bubbles, bool cancelable, bool composed, JsValue prototype, bool trusted)
    {
        var evt = realm.NewObject();
        if (prototype.IsObject)
            realm.SetPrototype(evt, prototype);

        Define(realm, evt, "type", JsValue.String(type));
        Define(realm, evt, "bubbles", JsValue.Boolean(bubbles));
        Define(realm, evt, "cancelable", JsValue.Boolean(cancelable));
        Define(realm, evt, "composed", JsValue.Boolean(composed));
        Define(realm, evt, "defaultPrevented", JsValue.False);
        Define(realm, evt, "target", JsValue.Null);
        Define(realm, evt, "currentTarget", JsValue.Null);
        Define(realm, evt, "srcElement", JsValue.Null);
        Define(realm, evt, "eventPhase", JsValue.Number(0));
        Define(realm, evt, "timeStamp", JsValue.Number(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        realm.DefineAccessor(evt, "isTrusted", trusted ? static (in _) => JsValue.True : static (in _) => JsValue.False, null, JsPropertyFlags.Enumerable);
        return evt;
    }

    private static void Define(IJsRealm realm, JsValue target, string name, JsValue value) =>
        realm.DefineValue(target, name, value);

    /// <summary><c>MouseEvent.prototype</c>, so a trusted event is a <c>MouseEvent</c> to <c>instanceof</c>; missing when there is none.</summary>
    private static JsValue MouseEventPrototype(IJsRealm realm)
    {
        var constructor = realm.GetProperty(realm.Global, "MouseEvent");
        if (!constructor.IsObject)
            return JsValue.Missing;

        var prototype = realm.GetProperty(constructor, "prototype");
        return prototype.IsObject ? prototype : JsValue.Missing;
    }
}
