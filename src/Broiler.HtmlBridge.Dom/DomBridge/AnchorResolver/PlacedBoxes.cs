using System.Drawing;
using System.Globalization;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.Layout;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The layout that scripts measure and presses go by, with those anchored boxes in it where they are drawn that the
/// layout engine does not place.
/// </summary>
/// <remarks>
/// <para>
/// <b>A menu with a gap to its button could be seen, and not pressed.</b> The engine places most anchored boxes, in what
/// a host draws and in this layout alike. The bridge places the others, <c>top: calc(anchor(bottom) + 8px)</c> among
/// them, by the numbers of this layout, and it did so only in what is drawn. In here they stayed where they are without
/// an anchor: a script was told that, and a press on the menu went to what is behind it.
/// </para>
/// <para>
/// <b>It takes one layout to place them, and one to have them placed.</b> The first is made when a box asks where its
/// anchor is, so a page on which none of these is open is laid out once, as ever. While one is, the layout of the page
/// before it changed does for the first, as long as what the box is placed by has stayed where it was. The new one tells.
/// When it has not, the boxes are placed once more by that: a menu that opens out of an item of another one does.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>The boxes that the bridge places in one layout, and what of the one before they are placed by.</summary>
    private sealed class PlacedBoxes
    {
        /// <summary>What others are placed by, as the layout before had it: their anchors, and what contains them.</summary>
        public Dictionary<DomElement, BoxGeometry?> By { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>How much room there was in the page, or in a box that scrolls, for those that it contains.</summary>
        public Dictionary<DomElement, SizeF> Rooms { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>How large the boxes are that are placed, as far as it matters, before that.</summary>
        public Dictionary<DomElement, SizeF> Sizes { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Those that get another size where they are placed: how large they are by themselves shows only without that.</summary>
        public HashSet<DomElement> Resized { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>Where each has been placed: its insets.</summary>
        public Dictionary<DomElement, Insets> At { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>How far each is from where the layout before had it.</summary>
        public Dictionary<DomElement, Shift> Moved { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The boxes that the bridge had placed in the layout before.</summary>
        public PlacedBoxes? Before { get; init; }

        /// <summary>Whether the layout before had a box, with a size, for all that it was asked for.</summary>
        public bool AllKnown => By.Values.All(static box => box is not null) && Sizes.Values.All(static size => !size.IsEmpty);

        /// <summary>Whether what the boxes are placed by is where it was in <paramref name="layout"/>, the one with them in place.</summary>
        /// <param name="layout">That layout.</param>
        /// <param name="roomIn">How much room there is in something in that.</param>
        public bool HasNotMovedIn(
            IReadOnlyDictionary<DomElement, BoxGeometry> layout, Func<DomElement, IReadOnlyDictionary<DomElement, BoxGeometry>, SizeF?> roomIn) =>
            By.All(by => layout.TryGetValue(by.Key, out var now)
                ? by.Value is { } was && IsClose(was.BorderBox, now.BorderBox) && IsClose(was.PaddingBox, now.PaddingBox)
                : by.Value is null) &&
            Rooms.All(room => roomIn(room.Key, layout) is { } now && IsClose(new RectangleF(default, room.Value), new RectangleF(default, now)));

        /// <summary>Whether they are as large in <paramref name="layout"/> as they were.</summary>
        public bool AreAsLargeIn(IReadOnlyDictionary<DomElement, BoxGeometry> layout) =>
            Sizes.All(size => Resized.Contains(size.Key) || !layout.TryGetValue(size.Key, out var now) ||
                IsClose(new RectangleF(default, size.Value), new RectangleF(default, now.BorderBox.Size)));

        // The layout has its numbers from sums of others.
        private static bool IsClose(RectangleF one, RectangleF other) =>
            Math.Abs(one.Left - other.Left) < 0.1 && Math.Abs(one.Top - other.Top) < 0.1 &&
            Math.Abs(one.Width - other.Width) < 0.1 && Math.Abs(one.Height - other.Height) < 0.1;
    }

    /// <summary>What a box has been given as its insets, in pixels, or null for one that is <c>auto</c> or not known.</summary>
    private readonly record struct Insets(double? Left, double? Top, double? Right, double? Bottom);

    // Those of the layout that is being made, or null.
    private PlacedBoxes? _placing;

    // How often they are placed at most. Mostly once will do, as a box takes along what is in it, and with that its menu.
    private const int MaxPlacements = 4;

    /// <summary>Lays the page out for scripts and presses.</summary>
    private (IReadOnlyDictionary<DomElement, BoxGeometry> Geometry, PlacedBoxes? Placed) LayOutPage()
    {
        // One that is asked for while the boxes are placed is the first, without them.
        if (_placing is { } waiting)
        {
            _placing = null;
            try
            {
                return (LayOut(CreateRenderProjection(drawn: false)), null);
            }
            finally
            {
                _placing = waiting;
            }
        }

        // The page as it was. How large a box is by itself it does not tell of one that has got another size there.
        var (known, placing) = _retainedGeometry is { Placed: null or { Resized.Count: 0 } } retained ? (retained.Snapshot, retained.Placed) : (null, null);
        try
        {
            _sharedGeometrySnapshot = known;
            for (var round = 1; ; round++)
            {
                _placing = placing = new PlacedBoxes { Before = placing };
                var projection = CreateRenderProjection(drawn: false);
                if (placing.At.Count == 0)
                    return (known is null && _sharedGeometrySnapshot is { } plain ? plain : LayOut(projection), null);

                if (known is null || placing.AllKnown)
                {
                    var geometry = LayOut(projection);
                    var areAsLarge = placing.AreAsLargeIn(geometry);
                    if (round >= MaxPlacements || areAsLarge && placing.HasNotMovedIn(geometry, RoomIn))
                        return (geometry, placing);

                    if (known is null || areAsLarge)
                    {
                        _sharedGeometrySnapshot = geometry;
                        continue;
                    }
                }

                // A box with other content than before is as large as that only where nothing has placed it.
                (_sharedGeometrySnapshot, known, placing) = (null, null, null);
            }
        }
        finally
        {
            _placing = null;
            _sharedGeometrySnapshot = null;
        }
    }

    /// <summary>
    /// The box of <paramref name="element"/> in the layout, which another one is placed by: its anchor, or what contains
    /// it. It goes along with a box that it is in, and that has just been placed.
    /// </summary>
    private bool TryGetBoxToPlaceBy(DomElement element, out BoxGeometry geometry)
    {
        geometry = default;
        if (!UseSharedLayoutGeometry)
            return false;

        var isLaidOut = TryGetSharedLayoutGeometry(element, out geometry);
        if (_placing is { } placing)
        {
            var moved = MovedWithPlaced(element, placing);
            RectangleF Move(RectangleF box) => new(box.X + (float)moved.X, box.Y + (float)moved.Y, box.Width, box.Height);
            if (isLaidOut)
                geometry = new BoxGeometry(Move(geometry.BorderBox), Move(geometry.PaddingBox), Move(geometry.ContentBox));
            placing.By[ResolveRenderSource(element)] = isLaidOut ? geometry : null;
        }

        return isLaidOut;
    }

    /// <summary>How much room there is in <paramref name="scroller"/> for what it contains (<see cref="RoomIn"/>).</summary>
    private bool TryGetRoomToPlaceIn(DomElement scroller, out SizeF room)
    {
        room = default;
        var source = ResolveRenderSource(scroller);
        if (!UseSharedLayoutGeometry || RoomIn(source, GetSharedLayoutGeometry()) is not { } found)
            return false;

        room = found;
        if (_placing is { } placing)
            placing.Rooms[source] = found;
        return true;
    }

    private Shift MovedWithPlaced(DomElement? element, PlacedBoxes placing)
    {
        if (element is null || placing.Moved.Count == 0)
            return default;

        foreach (var box in BoxesAround(element).Select(static around => around.Box).Prepend(element))
        {
            if (placing.Moved.TryGetValue(ResolveRenderSource(box), out var moved))
                return moved;
        }

        return default;
    }

    /// <summary>
    /// How large <paramref name="box"/>, which the bridge places, is laid out where nothing gives it another size, in its
    /// own pixels.
    /// </summary>
    private SizeF? SizeByItself(DomElement box)
    {
        if (!UseSharedLayoutGeometry || !TryGetSharedLayoutGeometry(box, out var geometry))
            return null;

        // What is drawn goes by the same size as the layout for scripts, so that it is the same fallback that fits.
        var source = ResolveRenderSource(box);
        var size = PlacedInLayout is { } known && known.Resized.Contains(source) && known.Sizes.TryGetValue(source, out var before)
            ? before
            : geometry.BorderBox.Size;
        if (_placing is not null)
            _placing.Sizes[source] = size;
        return size / (float)PixelOf(box);
    }

    /// <summary>
    /// Whether the layout has <paramref name="box"/> between two insets on an axis: those that it has by itself, unless the
    /// bridge had placed it there. Then it does not show how large the box is by itself.
    /// </summary>
    private bool IsStretchedInLayout(DomElement box, bool vertical)
    {
        if (PlacedInLayout is { } placed && placed.At.TryGetValue(ResolveRenderSource(box), out var given))
            return vertical ? given is { Top: not null, Bottom: not null } : given is { Left: not null, Right: not null };

        var (start, end) = vertical ? ("top", "bottom") : ("left", "right");
        var style = GetSyncedScopedEngine(box).GetCascadedStyle(box, includeInlineStyle: true);
        return !IsAutoInset(style.GetValueOrDefault(start)) && !IsAutoInset(style.GetValueOrDefault(end));
    }

    /// <summary>The boxes that the bridge had placed in the layout that others are now placed by.</summary>
    private PlacedBoxes? PlacedInLayout => _placing is { } placing ? placing.Before : _retainedGeometry?.Placed;

    /// <summary>
    /// Notes that the bridge has placed <paramref name="box"/>, and not the layout engine, and how far that is from where
    /// the layout has it. On the page that a host draws, a press has to find it there (<see cref="Shifts.AsDrawn"/>).
    /// </summary>
    /// <remarks>
    /// Most go with their anchor when that is scrolled. A box that is stretched from it to the edge of the window does on
    /// one side alone, one at the end of its area does not, and another fallback can fit where the anchor is then.
    /// </remarks>
    private void NotePlaced(DomElement box)
    {
        _placedByBridge?.Add(box);
        var source = ResolveRenderSource(box);
        var (given, laidOut) = (InsetsOf(box), InsetsInLayout(box));
        var (across, down) = (Between(laidOut.Left, laidOut.Right, given.Left, given.Right), Between(laidOut.Top, laidOut.Bottom, given.Top, given.Bottom));
        var pixel = PixelOf(box);
        if (_placing is { } placing)
        {
            placing.At[source] = given;
            placing.Moved[source] = new Shift(across * pixel ?? 0, down * pixel ?? 0) + MovedWithPlaced(FindContainingBlockElement(box), placing);
            return;
        }

        if (SizeAtAnchor(box, given) is var size && size != default)
            _sizesAtAnchor[source] = size;
        else
            _sizesAtAnchor.Remove(source);

        _placedByAnchor[source] = new Shift(across * pixel ?? -AnchorAway(vertical: false).X, down * pixel ?? -AnchorAway(vertical: true).Y);

        // Where its insets do not say where it is, the engine has it go with its anchor, if it has one on that axis.
        (double X, double Y) AnchorAway(bool vertical) =>
            FollowedAnchorOf(source, GetComputedProps(source), vertical) is { } followed ? ScrolledAway(followed, box) : default;

        static double? Between(double? startWas, double? endWas, double? start, double? end) =>
            (start is null ? endWas - end : start - startWas) is { } distance ? Math.Abs(distance) < 0.01 ? 0 : distance : null;
    }

    // How large a host draws the boxes that are not as large in the layout for scripts, in the pixels of that.
    private readonly Dictionary<DomElement, (double? Width, double? Height)> _sizesAtAnchor = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// How large <paramref name="box"/> is drawn on each axis on which it is so by where it goes, when the layout for
    /// scripts has it otherwise: a menu that ends at the edge of the window is higher the further up its button has been
    /// scrolled, and one that is further down than the window is high has no height in that layout at all.
    /// </summary>
    private (double? Width, double? Height) SizeAtAnchor(DomElement box, Insets given)
    {
        if (!UseSharedLayoutGeometry || !TryGetSharedLayoutGeometry(box, out var geometry))
            return default;

        var (written, style, pixel) = (BakedInlineStyle(box), GetSyncedScopedEngine(box).GetCascadedStyle(box, includeInlineStyle: true), PixelOf(box));
        var source = ResolveRenderSource(box);
        var own = PlacedInLayout is { } known && known.Resized.Contains(source) ? known.Sizes.TryGetValue(source, out var before) ? before : SizeF.Empty : (SizeF?)null;
        var (width, height) = ContainingBlockSizeOf(box);
        return (
            On("width", width, given.Left + given.Right, geometry.BorderBox.Width, own?.Width),
            On("height", height, given.Top + given.Bottom, geometry.BorderBox.Height, own?.Height));

        // What the layout has is not to be worked out here, as long as it is what is drawn, too.
        double? On(string property, double available, double? insets, double laidOut, double? byItself)
        {
            var (margins, edges) = AroundSize(style, vertical: property == "height", width);
            var declared = style.GetValueOrDefault(property);
            var length = written.GetValueOrDefault(property) ?? declared;
            double size;
            if ((length != declared || byItself is not null) && TryEvaluateCssLengthWithViewport(length ?? "", box, forLineHeight: false, available, out var pixels))
                size = pixels + edges;
            else if (length != declared)
                return null;
            else if (insets is { } taken && IsAutoSize(box, style, property))
                size = available - taken - margins;
            else if (byItself is > 0 and var unplaced)
                size = unplaced / pixel;
            else
                return null;

            if (WithinLimits(box, name => written.GetValueOrDefault(name) ?? style.GetValueOrDefault(name), property, size, edges, available) is not { } limited)
                return null;

            size = Math.Max(0, limited) * pixel;
            return Math.Abs(size - laidOut) < 0.5 ? null : size;
        }
    }

    /// <summary>Notes that the bridge has given <paramref name="box"/> a size, by which the layout engine has to place it.</summary>
    private void NoteSized(DomElement box)
    {
        if (_placing is { } placing)
            placing.At.TryAdd(ResolveRenderSource(box), default);
        else
            _sizedByAnchor.Add(ResolveRenderSource(box));
    }

    // The boxes that have only a size from the bridge on the page that a host draws.
    private readonly HashSet<DomElement> _sizedByAnchor = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What the bridge has written for <paramref name="property"/> of <paramref name="box"/>, of what a host draws, to have
    /// it at its anchor. It is in the pixels of the box, so a <c>zoom</c> is still to be applied, as to what a box declares.
    /// </summary>
    private bool TryGetWrittenForAnchor(DomElement box, string property, out string value)
    {
        value = string.Empty;
        var source = ResolveRenderSource(box);
        if (!_placedByAnchor.ContainsKey(source) && !_sizedByAnchor.Contains(source) || !AnchoredBoxProperties.Contains(property) ||
            !BakedInlineStyle(box).TryGetValue(property, out var written))
        {
            return false;
        }

        // A gap to the anchor is a calc(), which cannot be made larger as it is.
        value = written.Contains('(') && TryCalculatePx(written) is { } pixels ? $"{pixels.ToString(CultureInfo.InvariantCulture)}px" : written;
        return true;
    }

    /// <summary>The insets that <paramref name="box"/> has been given, on each axis on which they are what places it.</summary>
    private Insets InsetsOf(DomElement box)
    {
        var (given, style) = (BakedInlineStyle(box), GetSyncedScopedEngine(box).GetCascadedStyle(box, includeInlineStyle: true));

        // The user agent's sheet has an inset of 0 on every side of a popover and of a modal dialog.
        double? byUserAgent = HasAttr(box, "popover") || IsModalDialog(box) ? 0 : null;
        return new Insets(Of("left", "justify-self"), Of("top", "align-self"), Of("right", "justify-self"), Of("bottom", "align-self"));

        double? Of(string side, string alignment) =>
            (given.GetValueOrDefault(alignment) ?? AlignmentOf(style, alignment)) == "anchor-center" ? null
            : (given.GetValueOrDefault(side) ?? style.GetValueOrDefault(side)) is { } inset ? TryCalculatePx(inset)
            : byUserAgent;
    }

    /// <summary>
    /// The insets that the bridge had given <paramref name="box"/> in the layout, and for any other side the one that would
    /// have it where it is there.
    /// </summary>
    private Insets InsetsInLayout(DomElement box)
    {
        var given = PlacedInLayout?.At.GetValueOrDefault(ResolveRenderSource(box)) ?? default;
        if (!UseSharedLayoutGeometry || !TryGetSharedLayoutGeometry(box, out var geometry))
            return given;

        var container = FindContainingBlockElement(box) is { } around && TryGetSharedLayoutGeometry(around, out var outer)
            ? outer.PaddingBox
            : new RectangleF(default, WindowInLayout);
        var style = GetSyncedScopedEngine(box).GetCascadedStyle(box, includeInlineStyle: true);
        var (border, pixel) = (geometry.BorderBox, PixelOf(box));
        double Inset(string side, float distance) => distance / pixel - ResolvePctOrPx(style.GetValueOrDefault("margin-" + side), container.Width / pixel);

        return new Insets(
            given.Left ?? Inset("left", border.Left - container.Left),
            given.Top ?? Inset("top", border.Top - container.Top),
            given.Right ?? Inset("right", container.Right - border.Right),
            given.Bottom ?? Inset("bottom", container.Bottom - border.Bottom));
    }
}
