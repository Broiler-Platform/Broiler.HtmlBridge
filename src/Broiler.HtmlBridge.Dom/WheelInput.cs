namespace Broiler.HtmlBridge;

/// <summary>
/// A turn of the user's wheel over a page, or a move of two fingers on a touchpad, as the page's host delivers it to
/// the page (<c>InteractiveSession.DispatchWheel</c>).
/// </summary>
/// <param name="X">Where the pointer is, across the page's layout, as <see cref="PointerInput.X"/>.</param>
/// <param name="Y">As <paramref name="X"/>, down the page's layout.</param>
/// <param name="DeltaX">How far the turn scrolls across, in CSS pixels (<c>WheelEvent.deltaX</c>): to the right above 0.</param>
/// <param name="DeltaY">
/// As <paramref name="DeltaX"/>, down: above 0 when the wheel is turned towards the user. With <see cref="ShiftKey"/> a
/// turn that goes down alone scrolls across, though its event still says down; so a host passes it as it is.
/// </param>
public readonly record struct WheelInput(double X, double Y, double DeltaX, double DeltaY)
{
    /// <summary>How far the viewport is scrolled across, in CSS pixels, as <see cref="PointerInput.ScrollX"/>.</summary>
    public double ScrollX { get; init; }

    /// <summary>As <see cref="ScrollX"/>, down the page.</summary>
    public double ScrollY { get; init; }

    /// <summary>
    /// Whether the turn goes on with the last one, as one run of the wheel. A run scrolls what its first turn did, or
    /// the page: a list that comes to its end does not take the page along, and a page that is on its way is not held up
    /// by a list that comes under the pointer.
    /// </summary>
    /// <remarks>
    /// The host knows the time, and on some platforms is told. Chromium has a run end with a pause of half a second, with
    /// a move of the pointer by 10 pixels from where the run began, and with a change of the modifier keys (measured). A
    /// turn that moved nothing begins none: when the page was to scroll and is at its end, the next turn does not go on
    /// with that one.
    /// </remarks>
    public bool Continues { get; init; }

    /// <summary>
    /// How many CSS pixels the host scrolls for one notch of the wheel. A script that asks for the old
    /// <c>wheelDelta</c> is told 120 for each.
    /// </summary>
    public double PixelsPerNotch { get; init; } = 100;

    /// <summary>The buttons held, as <see cref="PointerInput.Buttons"/>.</summary>
    public int Buttons { get; init; }

    /// <summary>Whether Control was held.</summary>
    public bool CtrlKey { get; init; }

    /// <summary>Whether Shift was held.</summary>
    public bool ShiftKey { get; init; }

    /// <summary>Whether Alt was held.</summary>
    public bool AltKey { get; init; }

    /// <summary>Whether the platform's meta key (Windows, Command) was held.</summary>
    public bool MetaKey { get; init; }

    /// <summary>The pointer of the turn, where it is, for what looks for the element under it.</summary>
    internal PointerInput Pointer => new(PointerInputKind.Move, X, Y)
    {
        ScrollX = ScrollX,
        ScrollY = ScrollY,
        Buttons = Buttons,
        CtrlKey = CtrlKey,
        ShiftKey = ShiftKey,
        AltKey = AltKey,
        MetaKey = MetaKey,
    };

    /// <summary>How far the turn scrolls on each axis: across for one that goes down alone while Shift is held (measured).</summary>
    internal (double Across, double Down) Distance => ShiftKey && DeltaX == 0 ? (DeltaY, 0) : (DeltaX, DeltaY);
}

/// <summary>
/// A part of the page whose content moved: what a box shows inside of its border, or a frame inside of its own.
/// </summary>
/// <param name="X">Where the part starts across the page's layout, in CSS pixels, as the host draws it (<see cref="WheelInput.X"/>).</param>
/// <param name="Y">As <paramref name="X"/>, down the page's layout.</param>
/// <param name="Width">How wide it is.</param>
/// <param name="Height">How high it is.</param>
/// <param name="ByX">How far what is in it moved across: to the left, below 0, when it was scrolled to the right.</param>
/// <param name="ByY">As <paramref name="ByX"/>, down.</param>
/// <param name="IsFrame">Whether it is the document of a frame that moved.</param>
public readonly record struct ScrolledPart(double X, double Y, double Width, double Height, double ByX, double ByY, bool IsFrame);

/// <summary>
/// What a <see cref="WheelInput"/> did on the page. A box or a frame that took it has scrolled already: the host sees it by
/// <c>InteractiveSession.RenderVersion</c>, and draws the page again.
/// </summary>
/// <param name="Delivered">Whether the page was given the turn at all.</param>
/// <param name="DefaultPrevented">Whether a script of the page cancelled it, so that nothing scrolls.</param>
public readonly record struct WheelInputResult(bool Delivered, bool DefaultPrevented)
{
    /// <summary>
    /// How far the host is to scroll the page across, in CSS pixels. 0 when a box or a frame took the turn or keeps it
    /// from the page, when a script cancelled it, and when the page does not let the user scroll it that way.
    /// </summary>
    public double PageDeltaX { get; init; }

    /// <summary>As <see cref="PageDeltaX"/>, down the page.</summary>
    public double PageDeltaY { get; init; }

    /// <summary>
    /// What a box or a frame moved on the page for the turn, when that is all that changed and all of it moved alike: a
    /// host that takes long to draw a page again shifts it on the screen at once, and draws the page again when something
    /// else asks for that. Null when nothing scrolled, and when it is not that simple: something in the box sticks or is
    /// a frame, something is placed by an anchor in it, a transform is around it, or a script changed the page.
    /// </summary>
    public ScrolledPart? Scrolled { get; init; }

    /// <summary>For a page that has no scripts, or none that run: the host scrolls it.</summary>
    internal static WheelInputResult NotDelivered(WheelInput input) =>
        new(false, false) { PageDeltaX = input.Distance.Across, PageDeltaY = input.Distance.Down };
}
