namespace Broiler.HtmlBridge;

/// <summary>
/// A user's turn of the mouse wheel over a page, as the page's host delivers it
/// (<c>InteractiveSession.DispatchWheel</c>).
/// </summary>
/// <param name="X">
/// Where the pointer is, across the page's layout, in CSS pixels, as for a <see cref="PointerInput"/>: the point in the
/// viewport plus the viewport's scroll.
/// </param>
/// <param name="Y">As <paramref name="X"/>, down the page's layout.</param>
/// <param name="DeltaX">
/// How far the turn scrolls to the right, in CSS pixels, or to the left when it is less than 0
/// (<c>WheelEvent.deltaX</c>).
/// </param>
/// <param name="DeltaY">How far it scrolls down, or up when it is less than 0 (<c>WheelEvent.deltaY</c>).</param>
public readonly record struct WheelInput(double X, double Y, double DeltaX, double DeltaY)
{
    /// <summary>How far the viewport is scrolled across, in CSS pixels, as for a <see cref="PointerInput"/>.</summary>
    public double ScrollX { get; init; }

    /// <summary>As <see cref="ScrollX"/>, down the page.</summary>
    public double ScrollY { get; init; }

    /// <summary>
    /// How far one notch of the wheel scrolls, in CSS pixels, which is the host's to say. <c>wheelDelta</c> counts 120 for
    /// each notch.
    /// </summary>
    public double PixelsPerNotch { get; init; } = 100;

    /// <summary>
    /// Whether the turn goes on with the last one, as one run of the wheel. A run scrolls what its first turn did: a list
    /// that comes to its end does not take the page along, and a page that is on its way is not held up by a list that comes
    /// under the pointer.
    /// </summary>
    /// <remarks>
    /// That is for the host to say, which knows the time. In Chromium a run ends with a pause of half a second, with a move
    /// of the pointer by 10 pixels from where it began, and with a change of the modifier keys (measured with a wheel turned
    /// by hand). A turn that moved nothing begins none, which the host knows of the page alone: when that was to scroll and
    /// is at its end, the next turn does not go on with that one.
    /// </remarks>
    public bool Continues { get; init; }

    /// <summary>The buttons held, as <c>MouseEvent.buttons</c>' bit mask: 1 main, 2 secondary, 4 middle.</summary>
    public int Buttons { get; init; }

    /// <summary>
    /// Whether Control was held. The turn scrolls nothing then: a browser zooms the page by it, which would be the host's
    /// to do.
    /// </summary>
    public bool CtrlKey { get; init; }

    /// <summary>Whether Shift was held. A turn down or up scrolls across then.</summary>
    public bool ShiftKey { get; init; }

    /// <summary>Whether Alt was held.</summary>
    public bool AltKey { get; init; }

    /// <summary>Whether the platform's meta key (Windows, Command) was held.</summary>
    public bool MetaKey { get; init; }
}

/// <summary>What a <see cref="WheelInput"/> did on the page, and what it leaves to the host.</summary>
/// <param name="Delivered">Whether the page was given the turn at all.</param>
/// <param name="DefaultPrevented">Whether the page's scripts cancelled it, so that nothing scrolls.</param>
public readonly record struct WheelInputResult(bool Delivered, bool DefaultPrevented)
{
    /// <summary>
    /// How far the host is to scroll the page to the right, in CSS pixels, or to the left when it is less than 0. It is 0
    /// when the page is not to scroll: a box or a frame did in its place, or keeps the turn to itself, a script cancelled
    /// it, or the page does not let the user scroll it that way.
    /// </summary>
    public double PageDeltaX { get; init; }

    /// <summary>As <see cref="PageDeltaX"/>, down the page, or up when it is less than 0.</summary>
    public double PageDeltaY { get; init; }

    /// <summary>
    /// What part of the page the turn has moved, when that is all that it changed and all of it moved alike. A host can move
    /// that on the screen, and need not lay the page out again until something else changes. Null when nothing scrolled, and
    /// when it is not that simple: something in the box sticks to its edge or is a frame, something else is placed by an
    /// anchor in it, a transform is around it, or a script has changed the page.
    /// </summary>
    public ScrolledPart? Scrolled { get; init; }
}

/// <summary>
/// A part of the page whose content has moved: what a box shows inside of its border, or a frame inside of its own.
/// </summary>
/// <param name="X">Where the part starts across the page's layout, in CSS pixels, as the host draws it (<see cref="WheelInput.X"/>).</param>
/// <param name="Y">As <paramref name="X"/>, down the page's layout.</param>
/// <param name="Width">How wide it is.</param>
/// <param name="Height">How high it is.</param>
/// <param name="ByX">How far what is in it has moved to the right, or to the left when it is less than 0, as when it was scrolled to the right.</param>
/// <param name="ByY">As <paramref name="ByX"/>, down, or up when it is less than 0.</param>
/// <param name="IsFrame">Whether it is the document of a frame that has moved.</param>
public readonly record struct ScrolledPart(double X, double Y, double Width, double Height, double ByX, double ByY, bool IsFrame);
