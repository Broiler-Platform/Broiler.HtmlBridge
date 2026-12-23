using Broiler.Dom;
using Broiler.Layout;
using Broiler.Layout.Engine;

namespace Broiler.HtmlBridge;

/// <summary>
/// Which of its <c>position-try-fallbacks</c> each box is placed by, for the markup a host draws from to say.
/// </summary>
/// <remarks>
/// <para>
/// <b>That goes by where the page has been scrolled to before.</b> Chromium looks for another way to place a box only once
/// it does not fit there any more (measured): a menu that has gone below its button, as there was no room above it, stays
/// there when the page is scrolled back, for as long as there is room. A page that is opened there, or drawn from new
/// markup, has nothing to tell that from.
/// </para>
/// <para>
/// <b>Host and bridge find it out apart from each other.</b> A host scrolls the page without new markup, and its renderer
/// goes by each place that it draws it at. It tells the bridge of these as well (<see cref="ScrollViewportTo"/>), but as it
/// draws, when there is no time for anything. So they are kept here until someone asks where such a box is, and are gone
/// through then with the engine's own objects (<see cref="CssBox.AnchoredPlace"/>), which come to the same as in the
/// renderer.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>What a layout has given each element, and what in the window it places by an anchor.</summary>
    private sealed class LaidOutPage() : Dictionary<DomElement, BoxGeometry>(ReferenceEqualityComparer.Instance)
    {
        /// <summary>The boxes that an anchor has a say in, each with the element that is its own anchor, if there is one.</summary>
        public Dictionary<DomElement, (CssBox.AnchoredPlace Place, DomElement? Anchor)> Anchored { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>What does not just go with what is around it when the page is scrolled: what sticks, and what an anchor places.</summary>
        public HashSet<DomElement>? Movers { get; set; }

        /// <summary>Whether each of them is placed as it is where the page is scrolled to.</summary>
        public bool IsSettled { get; set; }
    }

    /// <summary>How a box is placed: by which option, and what size that asks for.</summary>
    private readonly record struct OptionInUse(int Option, string? Width, string? Height);

    // Of the boxes that have several, by the page's own elements.
    private Dictionary<DomElement, OptionInUse> _optionsInUse = new(ReferenceEqualityComparer.Instance);

    // Where the host has drawn the page since these were found out, and how many such places are kept at most.
    private readonly List<(double X, double Y)> _drawnAt = [];
    private const int MostDrawnAt = 1000;

    /// <summary>
    /// Takes note of a place that the host draws the page at, if there is a box that can go by it. It draws a page that moves
    /// many times a second, and one that is scrolled for long without anyone asking has them gone through now and then.
    /// </summary>
    private void NoteDrawnAt(double x, double y)
    {
        if (_optionsInUse.Count == 0 || _drawnAt.Count > 0 && _drawnAt[^1] == (x, y))
            return;

        _drawnAt.Add((x, y));
        if (_drawnAt.Count < MostDrawnAt)
            return;

        SettleByLastLayout();
        _drawnAt.Clear();
    }

    /// <summary>The boxes that an anchor has a say in, by the layout of this pass, each placed as it is now.</summary>
    private Dictionary<DomElement, (CssBox.AnchoredPlace Place, DomElement? Anchor)>? AnchoredBoxes
    {
        get
        {
            if (SharedLayoutGeometry() is not LaidOutPage page)
                return null;

            Settle(page);
            return page.Anchored;
        }
    }

    /// <summary>Has what the host has drawn since the last layout gone through by that one, before there is another.</summary>
    private void SettleByLastLayout()
    {
        if (_drawnAt.Count == 0 || _retainedGeometry?.Snapshot is not LaidOutPage page)
            return;

        var before = _sharedGeometrySnapshot;
        _sharedGeometrySnapshot = page;
        try
        {
            Settle(page);
        }
        finally
        {
            _sharedGeometrySnapshot = before;
        }
    }

    /// <summary>Has each box of <paramref name="page"/> placed as it is after all the scrolling since the last time.</summary>
    private void Settle(LaidOutPage page)
    {
        if (page.IsSettled && _drawnAt.Count == 0)
            return;

        var places = page.Anchored.Where(static box => box.Value.Place.HasOptions).ToList();
        List<(double X, double Y)> scrolls = places.Count > 0 ? [.. _drawnAt, ViewportScroll] : [];
        page.IsSettled = true;
        _drawnAt.Clear();
        foreach (var (x, y) in scrolls)
        {
            var shifts = Shifts.AsDrawn(this, x, y);
            foreach (var (element, (place, anchor)) in places)
                place.ScrollTo(new((float)x, (float)y), shifts.AnchorShiftFor(element, place, anchor).ToSize(), shifts.AnchorDrawnAt(element, place, anchor).ToSize());
        }

        var before = _optionsInUse;
        _optionsInUse = new(ReferenceEqualityComparer.Instance);
        foreach (var (element, (place, _)) in places)
            _optionsInUse[element] = new(place.OptionInUse, place.Declared("width"), place.Declared("height"));

        // One that is to have another size has yet to be laid out with it.
        if (_optionsInUse.Any(now => before.GetValueOrDefault(now.Key) is var was && (was.Width, was.Height) != (now.Value.Width, now.Value.Height)))
            DropRetainedGeometrySnapshot();
    }

    // The sizes that boxes have by an anchor in what was drawn last, by the page's own elements and their properties.
    private Dictionary<DomElement, Dictionary<string, string>> _anchorSizes = new(ReferenceEqualityComparer.Instance);

    private bool HasSameAnchorSizes(Dictionary<DomElement, Dictionary<string, string>> before) =>
        before.Count == _anchorSizes.Count && _anchorSizes.All(now =>
            before.TryGetValue(now.Key, out var sizes) && sizes.Count == now.Value.Count && !sizes.Except(now.Value).Any());

    /// <summary>Has the elements of a projection for geometry as large as they are drawn where that is by an anchor.</summary>
    private void StampAnchorSizes()
    {
        foreach (var (element, sizes) in _anchorSizes)
        {
            if (_renderProjectionTargets?.GetValueOrDefault(element) is not { } projected)
                continue;

            foreach (var (property, value) in sizes)
                BakedInlineStyle(projected)[property] = value;
        }
    }

    /// <summary>
    /// Says on the elements of a projection by which option each is placed, and has it as large as that asks for: the
    /// engine lays it out before it places it.
    /// </summary>
    private void StampOptionsInUse()
    {
        foreach (var (element, inUse) in _optionsInUse)
        {
            if (inUse.Option == 0 || _renderProjectionTargets?.GetValueOrDefault(element) is not { } projected)
                continue;

            DomBridgeUtils.SetAttr(projected, CssBox.PositionOptionAttr, inUse.Option.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var style = BakedInlineStyle(projected);
            if (inUse.Width is { } width)
                style["width"] = width;
            if (inUse.Height is { } height)
                style["height"] = height;
        }
    }
}
