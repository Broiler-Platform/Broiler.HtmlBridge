using System.Collections.Frozen;
using System.Globalization;
using Broiler.CSS;
using Broiler.CSS.Dom;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The CSS animations and transitions of the page. A browser finds them as it draws a frame: a name that an element did not have in the last
/// one starts an animation, and another value of a property starts a transition. So does the bridge, which draws none, for the scripts that
/// wait for them.
/// </summary>
/// <remarks>
/// <para>
/// <b>When.</b> Where a browser would have drawn a frame: before time passes on the page's clock, after the callbacks of an animation frame,
/// and when a script asks for a computed style or a layout (<see cref="IAnimationClock.DrawFrame"/>).
/// </para>
/// <para>
/// <b>Whose.</b> A style takes a quarter of a millisecond on a page with much CSS, and one class can drop the styles of the whole page. So
/// only those elements are looked at that a rule or their own <c>style</c> can give an animation or a transition (<see cref="MotionRules"/>).
/// Of them the style is worked out where the page has changed, as nearly every transition is that of an element whose class or style was
/// written, or of one in it. Elsewhere it is worked out only if somebody can hear of it, and not without end.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>
    /// For how many elements the style is worked out where the page has changed and no script listens yet: one often does only after it has
    /// written the class. They take about a second, on a page with much CSS. What the user does gives a new number of them.
    /// </summary>
    private const int UnheardStyles = 1000;

    /// <summary>For how many it is for who listens, away from what has changed, where a style can still follow: that of a sibling.</summary>
    private const int StylesElsewhere = 500;

    private readonly PageAnimations _pageAnimations;
    private readonly Dictionary<(DomElement Element, string? Pseudo), ShownStyle> _shownStyles = [];
    private readonly HashSet<DomNode> _changedNodes = [];
    private readonly HashSet<DomNode> _removedNodes = [];
    private readonly Dictionary<DomDocument, MotionRules> _followedRules = [];
    private bool _isMuchChanged;
    private long _frame;
    private long _shownVersion;
    private int _unheardStylesLeft = UnheardStyles, _stylesLeftElsewhere = StylesElsewhere;
    private bool _isFollowingStyles;

    /// <summary>What the last frame has shown of an element that can have an animation or a transition.</summary>
    private sealed class ShownStyle
    {
        public IReadOnlyDictionary<string, string>? Style { get; set; }

        /// <summary>For a pseudo-element, the style of its element when this one was worked out: one changes with the other.</summary>
        public IReadOnlyDictionary<string, string>? StyleOfElement { get; set; }

        public bool IsRendered { get; set; }

        public long Frame { get; set; }

        public List<PageAnimation> Animations { get; set; } = [];

        public Dictionary<string, PageAnimation> Transitions { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>One item of a <c>transition</c>.</summary>
    /// <param name="IsDiscrete">Whether it is also for values with none between them: <c>allow-discrete</c>.</param>
    private readonly record struct TransitionItem(string Property, double DurationMs, double DelayMs, string Easing, bool IsDiscrete)
    {
        public bool TakesTime => DurationMs + DelayMs > 0;
    }

    /// <summary>Notes where the page has changed since the last frame.</summary>
    private void OnMotionMutation(DomMutationRecord record)
    {
        // Before the first frame all is new.
        if (_frame == 0 || _isMuchChanged || record.Type is not (DomMutationType.Attributes or DomMutationType.ChildList))
            return;

        if (record.Type == DomMutationType.Attributes)
        {
            _changedNodes.Add(record.Target);
        }
        else
        {
            // moveBefore() leaves a node what it is; any other way to another place is out and in again.
            _changedNodes.UnionWith(record.AddedNodes ?? []);
            _removedNodes.UnionWith((record.RemovedNodes ?? []).Where(node => !ReferenceEquals(node, _movedNode)));
        }

        if (_changedNodes.Count + _removedNodes.Count <= 1000)
            return;
        _isMuchChanged = true;
        _changedNodes.Clear();
        _removedNodes.Clear();
    }

    /// <summary>The user has done something, and what the page does of it is followed anew.</summary>
    private void FollowStylesAfterInput() => (_unheardStylesLeft, _stylesLeftElsewhere) = (UnheardStyles, StylesElsewhere);

    /// <summary>A frame is drawn: what has changed since the last one starts and ends animations.</summary>
    private void FollowStyles()
    {
        if (_isFollowingStyles || _renderProjectionDepth != 0 || _realm is null)
            return;

        var version = RenderVersion;
        if (_frame != 0 && version == _shownVersion)
            return;

        _isFollowingStyles = true;
        try
        {
            _frame++;
            _shownVersion = version;
            FollowStylesOf(_document);

            // Nothing can hear of a frame that has no window, and asking for its styles would load its sheets.
            foreach (var document in _browsingContexts.ContentDocuments.ToList())
            {
                if (GetFrameForContentDocument(document) is { } frame && _browsingContexts.TryGetSubWindow(frame, out _))
                    FollowStylesOf(document);
            }

            foreach (var gone in _followedRules.Keys.Where(document => !ReferenceEquals(document, _document) && GetFrameForContentDocument(document) is null).ToList())
                _followedRules.Remove(gone);
            _changedNodes.Clear();
            _removedNodes.Clear();
            _isMuchChanged = false;
            FollowStylesElsewhere();
            _pageAnimations.Sweep();
        }
        catch (Exception ex)
        {
            // An event that does not come is the lesser evil against a page that stops here.
            RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.FollowStyles", $"Following the styles failed: {ex.Message}", ex);
        }
        finally
        {
            _isFollowingStyles = false;
            _canHearMotion.Clear();
            _canWindowHearMotion = null;
        }
    }

    private void ForgetAnimations()
    {
        _pageAnimations.Clear();
        _shownStyles.Clear();
        _followedRules.Clear();
        _changedNodes.Clear();
        _removedNodes.Clear();
        (_frame, _isMuchChanged) = (0, false);
        FollowStylesAfterInput();
    }

    /// <summary>Follows the styles where <paramref name="document"/> has changed: all of it at first, and when its sheets are others.</summary>
    private void FollowStylesOf(DomDocument document)
    {
        if (document.DocumentElement is not { } root)
            return;

        GetSyncedScopedEngine(root);
        var rules = _styleContext.MotionRulesOf(GetStyleRootFor(root));
        if (_isMuchChanged || !_followedRules.TryGetValue(document, out var followed) || !ReferenceEquals(followed, rules))
        {
            _followedRules[document] = rules;
            FollowStylesIn(root, rules);
            return;
        }

        foreach (var node in _changedNodes)
        {
            if (!ReferenceEquals(node.OwnerDocument, document) || node is not DomElement element || !element.IsConnected)
                continue;

            var isInAnother = false;
            for (var parent = ShadowIncludingParentOf(node); parent is not null && !isInAnother; parent = ShadowIncludingParentOf(parent))
                isInAnother = _changedNodes.Contains(parent);
            if (!isInAnother)
                FollowStylesIn(element, rules);
        }
    }

    private static DomNode? ShadowIncludingParentOf(DomNode node) => node.ParentNode ?? (node as DomShadowRoot)?.Host;

    private void FollowStylesIn(DomElement top, MotionRules rules)
    {
        var open = new Stack<(DomNode Node, bool IsNew)>();
        open.Push((top, false));
        while (open.TryPop(out var next))
        {
            var (node, isNew) = next;
            isNew |= _removedNodes.Contains(node);
            if (node is DomElement element)
            {
                if (isNew)
                {
                    foreach (var pseudoElement in s_withPseudoElements)
                        ForgetShownStyle(element, pseudoElement);
                }

                if (rules.Elements.CanBe(element) || HasInlineMotion(element) || _shownStyles.ContainsKey((element, null)))
                    FollowStyleOf(element, pseudoElement: null, rules, isChanged: true);
                if (rules.Before.CanBe(element))
                    FollowStyleOf(element, "::before", rules, isChanged: true);
                if (rules.After.CanBe(element))
                    FollowStyleOf(element, "::after", rules, isChanged: true);
                if (element.InternalShadowRoot is { } shadowRoot)
                    open.Push((shadowRoot, isNew));
            }

            var children = node.ChildNodes;
            for (var i = children.Count - 1; i >= 0; i--)
            {
                if (children[i] is DomElement)
                    open.Push((children[i], isNew));
            }
        }
    }

    /// <summary>Follows the styles of the elements that are known and not in what has changed, and lets go of those that have left the page.</summary>
    private void FollowStylesElsewhere()
    {
        foreach (var ((element, pseudoElement), shown) in _shownStyles.Where(entry => entry.Value.Frame != _frame).ToList())
        {
            if (!element.IsConnected || element.OwnerDocument is not { } document || !_followedRules.TryGetValue(document, out var rules))
            {
                ForgetShownStyle(element, pseudoElement);
                continue;
            }

            FollowStyleOf(element, pseudoElement, rules, isChanged: false);
        }
    }

    /// <summary>An element that leaves the page takes its animations with it.</summary>
    private void ForgetShownStyle(DomElement element, string? pseudoElement)
    {
        if (!_shownStyles.Remove((element, pseudoElement), out var shown))
            return;
        foreach (var animation in shown.Animations.Concat(shown.Transitions.Values))
            CancelByStyle(animation);
    }

    private static bool HasInlineMotion(DomElement element) =>
        element.GetAttribute("style") is { Length: > 0 } style &&
        (style.Contains("animation", StringComparison.OrdinalIgnoreCase) || style.Contains("transition", StringComparison.OrdinalIgnoreCase));

    private void FollowStyleOf(DomElement element, string? pseudoElement, MotionRules rules, bool isChanged)
    {
        if (!_shownStyles.TryGetValue((element, pseudoElement), out var shown))
            _shownStyles.Add((element, pseudoElement), shown = new ShownStyle());

        shown.Frame = _frame;
        bool? mayWorkOut = null;
        bool MayWorkOut() => mayWorkOut ??= CanHearMotion(element) ? isChanged || _stylesLeftElsewhere-- > 0 : isChanged && _unheardStylesLeft-- > 0;
        if (StyleFor(element, MayWorkOut) is not { } style || IsRendered(element, style, MayWorkOut) is not { } isRendered)
            return;

        if (pseudoElement is not null)
        {
            if (ReferenceEquals(shown.StyleOfElement, style) && (!isRendered || shown.Style is not null) && isRendered == shown.IsRendered || !MayWorkOut())
                return;

            shown.StyleOfElement = style;
            style = BuildComputedStyleMapViaEngine(element, pseudoElement);
            isRendered = isRendered && !IsDisplayNone(style) && style.GetValueOrDefault("content") is not (null or "normal" or "none");
        }

        var (before, wasRendered) = (shown.Style, shown.IsRendered);
        if (ReferenceEquals(before, style) && wasRendered == isRendered)
            return;

        (shown.Style, shown.IsRendered) = (style, isRendered);
        var now = _eventLoop.AnimationNowMs;
        FollowTransitions(element, pseudoElement, shown, wasRendered ? before : null, now);
        FollowStyleAnimations(element, pseudoElement, shown, rules, now);
    }

    /// <summary>The style of <paramref name="element"/>, or <see langword="null"/> if it is not known and may not be worked out.</summary>
    private Dictionary<string, string>? StyleFor(DomElement element, Func<bool> mayWorkOut) =>
        _styleContext.TryGetComputedProps(element, out var known) ? known : mayWorkOut() ? GetComputedProps(element) : null;

    /// <summary>Whether <paramref name="element"/> is drawn, or <see langword="null"/> if that is not known and may not be worked out.</summary>
    private bool? IsRendered(DomElement element, IReadOnlyDictionary<string, string> style, Func<bool> mayWorkOut)
    {
        if (IsDisplayNone(style))
            return false;

        for (var parent = FlatParentOf(element); parent is not null; parent = FlatParentOf(parent))
        {
            if (StyleFor(parent, mayWorkOut) is not { } styleOfParent)
                return null;
            if (IsDisplayNone(styleOfParent))
                return false;
        }

        return true;
    }

    private static bool IsDisplayNone(IReadOnlyDictionary<string, string> style) =>
        string.Equals(style.GetValueOrDefault("display")?.Trim(), "none", StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------
    //  Animations
    // ------------------------------------------------------------------

    private void FollowStyleAnimations(DomElement element, string? pseudoElement, ShownStyle shown, MotionRules rules, double now)
    {
        var names = shown.IsRendered ? ItemsOf(shown.Style!, "animation-name") : [];
        if (names.Count == 0 && shown.Animations.Count == 0)
            return;

        var animations = new List<PageAnimation>();
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i].Trim('"', '\'');
            if (name.Length == 0 || names[i].Equals("none", StringComparison.OrdinalIgnoreCase) || !rules.HasKeyframes(name))
                continue;

            var timing = new AnimationTiming(
                TimeOf(ItemAt(shown.Style!, "animation-duration", i)),
                TimeOf(ItemAt(shown.Style!, "animation-delay", i)),
                ItemAt(shown.Style!, "animation-timing-function", i) ?? "ease",
                ItemAt(shown.Style!, "animation-fill-mode", i) ?? "none",
                ItemAt(shown.Style!, "animation-iteration-count", i) is not { } count ? 1
                    : count.Equals("infinite", StringComparison.OrdinalIgnoreCase) ? double.PositiveInfinity
                    : double.TryParse(count, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 1,
                IterationStart: 0,
                Direction: ItemAt(shown.Style!, "animation-direction", i) ?? "normal");
            var isPaused = "paused".Equals(ItemAt(shown.Style!, "animation-play-state", i), StringComparison.OrdinalIgnoreCase);

            // An animation goes on as long as its name is there, whatever else about it changes.
            var animation = shown.Animations.FindLast(a => a.Name == name && !animations.Contains(a));
            if (animation is null)
            {
                animation = new PageAnimation(element, pseudoElement, AnimationSource.Style, name, timing);
                animation.Play(now);
            }

            animation.Timing = timing;
            if (animation.IsPausedByStyle != isPaused)
            {
                animation.IsPausedByStyle = isPaused;
                if (isPaused)
                    animation.Pause(now);
                else
                    animation.Play(now);
            }

            animations.Add(animation);
            if (!animation.IsOverAt(now) || !animation.IsEndTold)
                _pageAnimations.Add(animation);
        }

        foreach (var animation in shown.Animations.Except(animations))
            CancelByStyle(animation);
        shown.Animations = animations;
    }

    private static IReadOnlyList<string> ItemsOf(IReadOnlyDictionary<string, string> style, string property) =>
        style.GetValueOrDefault(property) is { Length: > 0 } value
            ? [.. CssSyntax.SplitTopLevel(value, ',').Select(static item => item.Trim())]
            : [];

    /// <summary>The value of the animation at <paramref name="index"/>; a list that is too short begins again.</summary>
    private static string? ItemAt(IReadOnlyDictionary<string, string> style, string property, int index) =>
        ItemsOf(style, property) is { Count: > 0 } items ? items[index % items.Count] : null;

    private static double TimeOf(string? text) => text is not null && CssAnimation.TryParseTime(text, out var seconds) ? Math.Round(seconds * 1000, 6) : 0;

    // ------------------------------------------------------------------
    //  Transitions
    // ------------------------------------------------------------------

    private void FollowTransitions(
        DomElement element, string? pseudoElement, ShownStyle shown, IReadOnlyDictionary<string, string>? before, double now)
    {
        var style = shown.Style!;
        var items = TransitionsOf(style);
        if (!shown.IsRendered)
        {
            // display: none takes an element away at once, unless it has a transition of its own.
            var isLeaving = before is not null || shown.Transitions.TryGetValue("display", out var display) && !display.IsOverAt(now);
            if (!isLeaving || pseudoElement is not null || !items.Exists(static item => item is { IsDiscrete: true, TakesTime: true } && Covers(item.Property, "display")) ||
                FlatParentOf(element) is { } parent && IsRendered(parent, GetComputedProps(parent), static () => true) == false)
            {
                foreach (var transition in shown.Transitions.Values)
                    CancelByStyle(transition);
                shown.Transitions.Clear();
                return;
            }
        }

        // There is no transition to the first style of an element, nor from nowhere.
        if (before is null)
            return;

        foreach (var (property, transition) in shown.Transitions.ToList())
        {
            if (transition.IsOverAt(now) || !items.Exists(item => Covers(item.Property, property)))
            {
                shown.Transitions.Remove(property);
                CancelByStyle(transition);
            }
        }

        if (!items.Exists(static item => item.TakesTime))
            return;

        foreach (var property in s_transitional)
        {
            var (from, to) = (ValueOf(before, property), ValueOf(style, property));
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) || IsSameValue(element, property, from, to))
                continue;

            var item = items.FindLast(item => Covers(item.Property, property));
            if (item.Property is null)
                continue;

            var (duration, delay) = (item.DurationMs, item.DelayMs);
            var values = (From: from, To: to, Shortened: 1.0);
            if (shown.Transitions.Remove(property, out var running))
            {
                // Back to where it came from takes as long as it was on its way.
                if (IsSameValue(element, property, running.Values.From, to) && running.ProgressAt(now) is { } progress)
                {
                    var eased = CssEasing.Evaluate(progress, running.Timing.Easing);
                    var shortened = Math.Clamp(Math.Abs(eased * running.Values.Shortened + 1 - running.Values.Shortened), 0, 1);
                    duration *= shortened;
                    if (delay < 0)
                        delay *= shortened;
                    values = (running.Values.To, to, shortened);
                }

                CancelByStyle(running);
            }

            if (duration + delay <= 0 || !item.IsDiscrete && !(CanBlend(property, from) && CanBlend(property, to)))
                continue;

            var transition = new PageAnimation(element, pseudoElement, AnimationSource.Transition, property,
                new AnimationTiming(duration, delay, item.Easing, "backwards", Iterations: 1, IterationStart: 0))
            {
                Values = values,
            };
            transition.Play(now);
            shown.Transitions[property] = transition;
            _pageAnimations.Add(transition);
        }
    }

    /// <summary>
    /// The transitions that <paramref name="style"/> asks for. The cascade does not take the shorthand apart; a longhand that is there
    /// beside it is taken to be the later one.
    /// </summary>
    private static List<TransitionItem> TransitionsOf(IReadOnlyDictionary<string, string> style)
    {
        var items = new List<TransitionItem>();
        foreach (var text in ItemsOf(style, "transition"))
        {
            var (property, easing, isDiscrete, times) = ("all", "ease", false, new List<double>());
            foreach (var part in CssAnimation.TokenizeShorthand(text))
            {
                if (CssAnimation.TryParseTime(part, out var seconds))
                    times.Add(Math.Round(seconds * 1000, 6));
                else if (CssAnimation.IsTimingFunction(part) || part.StartsWith("linear(", StringComparison.OrdinalIgnoreCase))
                    easing = part;
                else if (part is "normal" or "allow-discrete")
                    isDiscrete = part == "allow-discrete";
                else
                    property = part;
            }

            items.Add(new TransitionItem(property, Math.Max(0, times.ElementAtOrDefault(0)), times.ElementAtOrDefault(1), easing, isDiscrete));
        }

        var properties = ItemsOf(style, "transition-property");
        var (durations, delays) = (ItemsOf(style, "transition-duration"), ItemsOf(style, "transition-delay"));
        var (easings, behaviors) = (ItemsOf(style, "transition-timing-function"), ItemsOf(style, "transition-behavior"));
        if (properties.Count + durations.Count + delays.Count + easings.Count + behaviors.Count == 0)
            return items;

        if (properties.Count == 0)
            properties = items.Count == 0 ? ["all"] : [.. items.Select(static item => item.Property)];
        return
        [
            .. properties.Select((property, i) =>
            {
                var item = items.Count == 0 ? default : items[i % items.Count];
                return new TransitionItem(
                    property,
                    durations.Count == 0 ? item.DurationMs : Math.Max(0, TimeOf(durations[i % durations.Count])),
                    delays.Count == 0 ? item.DelayMs : TimeOf(delays[i % delays.Count]),
                    easings.Count == 0 ? item.Easing ?? "ease" : easings[i % easings.Count],
                    behaviors.Count == 0 ? item.IsDiscrete : behaviors[i % behaviors.Count].Equals("allow-discrete", StringComparison.OrdinalIgnoreCase));
            }),
        ];
    }

    /// <summary>Whether <paramref name="name"/> in a <c>transition-property</c> is for the longhand <paramref name="property"/>.</summary>
    private static bool Covers(string name, string property)
    {
        if (name.Equals(property, StringComparison.OrdinalIgnoreCase) || name.Equals("all", StringComparison.OrdinalIgnoreCase))
            return true;

        return name.ToLowerInvariant() switch
        {
            "margin" or "padding" or "background" or "outline" or "text-decoration" or "font" or "flex" or "mask" or "-webkit-mask" =>
                property.StartsWith(name.Replace("-webkit-", "", StringComparison.OrdinalIgnoreCase) + "-", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("font", StringComparison.OrdinalIgnoreCase) && property == "line-height",
            "border" => property.StartsWith("border-", StringComparison.Ordinal) && !property.EndsWith("-radius", StringComparison.Ordinal) && property != "border-spacing",
            "border-top" or "border-right" or "border-bottom" or "border-left" =>
                property.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase) && !property.EndsWith("-radius", StringComparison.Ordinal),
            "border-color" or "border-width" or "border-radius" =>
                property.StartsWith("border-", StringComparison.Ordinal) && property.EndsWith(name.AsSpan(6), StringComparison.OrdinalIgnoreCase),
            "inset" => property is "top" or "right" or "bottom" or "left",
            "gap" or "grid-gap" => property is "row-gap" or "column-gap",
            "background-position" => property is "background-position-x" or "background-position-y",
            "grid-template" or "grid" => property is "grid-template-columns" or "grid-template-rows",
            "columns" => property is "column-width" or "column-count",
            "column-rule" => property is "column-rule-width" or "column-rule-color",
            "-webkit-transform" or "-webkit-filter" or "-webkit-box-shadow" or "-webkit-backdrop-filter" or "-webkit-clip-path" or "-webkit-transform-origin" =>
                name.AsSpan(8).Equals(property, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static string ValueOf(IReadOnlyDictionary<string, string> style, string property) =>
        style.GetValueOrDefault(property) ?? CssComputedDefaults.InitialValues.GetValueOrDefault(property) ?? string.Empty;

    /// <summary>Whether two values come to the same: <c>red</c> and <c>#f00</c>, or <c>32px</c> and <c>2em</c> in a text of 16px.</summary>
    private bool IsSameValue(DomElement element, string property, string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            return true;
        if (CssValueParser.TryParseColor(from, out var fromColor) && CssValueParser.TryParseColor(to, out var toColor))
            return fromColor.Equals(toColor);
        if (double.TryParse(from, NumberStyles.Float, CultureInfo.InvariantCulture, out var fromNumber) &&
            double.TryParse(to, NumberStyles.Float, CultureInfo.InvariantCulture, out var toNumber))
        {
            return Math.Abs(fromNumber - toNumber) < 1e-6;
        }

        return !from.Contains('%') && !to.Contains('%') && !s_keywordsBlend.Contains(property) &&
               TryEvaluateCssLengthWithViewport(from, element, forLineHeight: false, percentageBasis: null, out var fromLength) &&
               TryEvaluateCssLengthWithViewport(to, element, forLineHeight: false, percentageBasis: null, out var toLength) &&
               Math.Abs(fromLength - toLength) < 1e-3;
    }

    /// <summary>
    /// Whether there are values between <paramref name="value"/> and another one: none for <c>auto</c> and its like, whose property then
    /// changes at once, unless it says itself what its keywords stand for.
    /// </summary>
    private static bool CanBlend(string property, string value) =>
        s_keywordsBlend.Contains(property) || value.Length > 0 && !value.All(static c => char.IsAsciiLetter(c) || c == '-');

    /// <summary>The properties with values to go through between two others, in the order in which Chromium tells of their transitions.</summary>
    private static readonly string[] s_transitional =
    [
        .. new[]
        {
            "backdrop-filter", "background-color", "background-position-x", "background-position-y", "background-size",
            "border-bottom-color", "border-bottom-left-radius", "border-bottom-right-radius", "border-bottom-width",
            "border-left-color", "border-left-width", "border-right-color", "border-right-width", "border-spacing",
            "border-top-color", "border-top-left-radius", "border-top-right-radius", "border-top-width", "bottom", "box-shadow",
            "caret-color", "clip-path", "color", "column-count", "column-gap", "column-rule-color", "column-rule-width", "column-width",
            "content-visibility", "cx", "cy", "d", "display", "fill", "fill-opacity", "filter", "flex-basis", "flex-grow", "flex-shrink", "flood-color", "flood-opacity",
            "font-size", "font-stretch", "font-weight", "grid-template-columns", "grid-template-rows", "height", "left", "letter-spacing",
            "line-height", "margin-bottom", "margin-left", "margin-right", "margin-top", "mask-position", "mask-size", "max-height",
            "max-width", "min-height", "min-width", "object-position", "offset-distance", "opacity", "order", "outline-color",
            "outline-offset", "outline-width", "padding-bottom", "padding-left", "padding-right", "padding-top", "perspective",
            "perspective-origin", "r", "right", "rotate", "row-gap", "rx", "ry", "scale", "stop-color", "stop-opacity", "stroke",
            "stroke-dasharray", "stroke-dashoffset", "stroke-opacity", "stroke-width", "tab-size", "text-decoration-color", "text-indent",
            "text-shadow", "top", "transform", "transform-origin", "translate", "vertical-align", "visibility", "width", "word-spacing",
            "x", "y", "z-index", "zoom",
        }.Order(StringComparer.Ordinal),
    ];

    /// <summary>Those of them whose keywords stand for a value: <c>none</c> is no transform at all, and <c>thin</c> a width.</summary>
    private static readonly FrozenSet<string> s_keywordsBlend = s_transitional.Where(static property =>
        property.EndsWith("color", StringComparison.Ordinal) || property.EndsWith("-origin", StringComparison.Ordinal) ||
        property.EndsWith("-position", StringComparison.Ordinal) || property.StartsWith("background-position", StringComparison.Ordinal) ||
        property.StartsWith("border-", StringComparison.Ordinal) ||
        property is "backdrop-filter" or "box-shadow" or "fill" or "filter" or "font-size" or "font-stretch" or "font-weight" or
            "letter-spacing" or "opacity" or "outline-width" or "column-rule-width" or "rotate" or "scale" or "stroke" or "text-shadow" or
            "transform" or "translate" or "visibility" or "word-spacing").ToFrozenSet(StringComparer.Ordinal);
}
