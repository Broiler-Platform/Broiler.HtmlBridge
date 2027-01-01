using System.Runtime.InteropServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Features;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// What scripts hear of the animations of the page: <c>animationend</c>, <c>transitionend</c> and the events before them, and the promise and
/// the <c>finish</c> event of an <c>Animation</c>.
/// </summary>
/// <remarks>
/// Nothing ever told a script that an animation or a transition was over. A page that waits for it to take its loading screen away was
/// covered for good, and what <c>element.animate()</c> let fade in stayed at its first frame, which is not to be seen.
/// </remarks>
public sealed partial class DomBridge : IPageAnimationHost, IAnimationObjectHost
{
    private readonly AnimationObjectBinding _animationObjects;

    // ------------------------------------------------------------------
    //  Events
    // ------------------------------------------------------------------

    void IPageAnimationHost.FollowStyles(bool onlyFirst)
    {
        if (!onlyFirst || _frame == 0)
            FollowStyles();
    }

    /// <summary>The events of animations and transitions, by their names and the old ones.</summary>
    private static readonly string[] s_motionEventTypes =
    [
        "animationstart", "animationiteration", "animationend", "animationcancel", "transitionrun", "transitionstart", "transitionend",
        "transitioncancel", "webkitAnimationStart", "webkitAnimationIteration", "webkitAnimationEnd", "webkitTransitionEnd",
    ];

    // Who can hear them, as far as this frame has asked. Elements have their ancestors in common, and no script runs in between.
    private readonly Dictionary<DomNode, bool> _canHearMotion = [];
    private bool? _canWindowHearMotion;

    /// <summary>Whether a script can hear any of these events at <paramref name="element"/>. Only for <see cref="FollowStyles"/>.</summary>
    private bool CanHearMotion(DomElement element)
    {
        var canHear = _canWindowHearMotion ??= Array.Exists(s_motionEventTypes, type =>
            _eventTargets.TryGetWindowListeners(type, out var listeners) && listeners.Count > 0 ||
            ((IEventDispatchHost)this).WindowEventHandler(WindowHandle, "on" + type).IsObject);
        if (canHear)
            return true;

        DomNode? known = element;
        while (known is not null && !_canHearMotion.TryGetValue(known, out canHear))
        {
            canHear = _eventTargets.HasNodeListenerFor(known, s_motionEventTypes) || HasInlineEventHandlerFor(known, s_motionEventTypes);
            if (canHear)
                break;
            known = known.ParentNode;
        }

        for (DomNode? node = element; node is not null && !ReferenceEquals(node, known); node = node.ParentNode)
            _canHearMotion[node] = canHear;
        return canHear;
    }

    bool IPageAnimationHost.IsHeard(PageAnimation animation, string type) =>
        _eventDispatch.IsHeard(animation.Target, type, bubbles: true, composed: false) ||
        EventDispatchBinding.LegacyTypeOf(type) is { } legacy && _eventDispatch.IsHeard(animation.Target, legacy, bubbles: true, composed: false);

    void IPageAnimationHost.Send(PageAnimation animation, AnimationChange change)
    {
        var isTransition = animation.Source == AnimationSource.Transition;
        if (!isTransition && change.Type == "animationend")
            animation.IsSeenByScript = true;

        var evt = NewTrustedEvent(Realm, change.Type, bubbles: true, cancelable: true, composed: false,
            InterfacePrototype(Realm, isTransition ? "TransitionEvent" : "AnimationEvent"));
        Define(Realm, evt, isTransition ? "propertyName" : "animationName", JsValue.String(animation.Name));
        Define(Realm, evt, "elapsedTime", JsValue.Number(Math.Round(change.Elapsed / 1000, 9)));
        Define(Realm, evt, "pseudoElement", JsValue.String(animation.PseudoElement ?? string.Empty));
        DispatchAsScriptOfTarget(animation.Target, evt);
    }

    bool IPageAnimationHost.IsEndAwaited(PageAnimation animation) => _animationObjects.IsEndAwaited(animation);

    void IPageAnimationHost.End(PageAnimation animation)
    {
        if (animation.Source == AnimationSource.Script)
            DrawScriptAnimations(animation.Target, animation.PseudoElement);
        _animationObjects.OnEnd(animation);
    }

    void IPageAnimationHost.SendFinish(PageAnimation animation) => _animationObjects.SendFinish(animation);

    // ------------------------------------------------------------------
    //  Objects
    // ------------------------------------------------------------------

    double IAnimationObjectHost.AnimationTime => _eventLoop.AnimationNowMs;

    double IAnimationObjectHost.TimelineTime => TimelineTime;

    /// <summary>
    /// The time of <c>document.timeline</c>: that of the frame that is being drawn. In another task it is the one at which the task has first
    /// asked, as it stands still while a script runs.
    /// </summary>
    private double TimelineTime => _eventLoop.FrameTime ?? (_taskDepth == 0 ? _eventLoop.Clock.Now : _timelineTime ??= _eventLoop.Clock.Now);

    private double? _timelineTime;

    void IAnimationObjectHost.FollowStyles() => FollowStyles();

    void IAnimationObjectHost.OnAnimationMoved(PageAnimation animation)
    {
        _pageAnimations.Add(animation);
        if (animation.Source == AnimationSource.Script)
        {
            KeepScriptAnimation(animation);
            DrawScriptAnimations(animation.Target, animation.PseudoElement);
        }
    }

    void IAnimationObjectHost.CancelAnimation(PageAnimation animation)
    {
        if (animation.TimeAt(_eventLoop.AnimationNowMs) is null)
            return;

        CancelAnimation(animation);
        if (_animationObjects.HearsCancel(animation))
            _eventLoop.QueueTask(() => _animationObjects.SendCancel(animation));
    }

    /// <summary>A style has no such animation any more, or another value for the property of a transition.</summary>
    private void CancelByStyle(PageAnimation animation)
    {
        var wasOver = animation.IsOverAt(_eventLoop.AnimationNowMs);
        _pageAnimations.Cancel(animation);
        if (wasOver)
            return;

        _animationObjects.OnCancel(animation);
        if (_animationObjects.HearsCancel(animation))
            _eventLoop.QueueTask(() => _animationObjects.SendCancel(animation));
    }

    private void CancelAnimation(PageAnimation animation)
    {
        _pageAnimations.Cancel(animation);
        _animationObjects.OnCancel(animation);
        if (animation.Source != AnimationSource.Script)
        {
            animation.IsSeenByScript = true;
            return;
        }

        if (_scriptAnimations.TryGetValue(animation.Target, out var drawn))
            drawn.Animations.Remove(animation);
        DrawScriptAnimations(animation.Target, animation.PseudoElement);
    }

    IReadOnlyList<KeyframeEntry> IAnimationObjectHost.KeyframesOf(PageAnimation animation) => animation.Source switch
    {
        AnimationSource.Script => animation.Keyframes,
        AnimationSource.Transition =>
        [
            new KeyframeEntry(0, new Dictionary<string, string> { [animation.Name] = animation.Values.From }),
            new KeyframeEntry(1, new Dictionary<string, string> { [animation.Name] = animation.Values.To }),
        ],
        _ => KeyframesNamed(animation.Name),
    };

    void IAnimationObjectHost.CommitStyles(PageAnimation animation)
    {
        if (animation.PseudoElement is not null || animation.ProgressAt(_eventLoop.AnimationNowMs) is not { } progress)
            return;

        var keyframes = ((IAnimationObjectHost)this).KeyframesOf(animation);
        foreach (var (property, value) in ResolveKeyframeProperties(animation.Target, [.. keyframes], (float)progress, animation.Timing.Easing))
            InlineStyle(animation.Target)[property] = value;
        InlineStyleMutation(animation.Target)();
    }

    void IAnimationObjectHost.MakeEventTarget(JsValue target) => _messaging.InstallEventTargetApi(target, "DomBridge.Animation");

    bool IAnimationObjectHost.HasListener(JsValue target, string type) =>
        _eventTargets.TryGetTargetListeners(target, out var byType) && byType.TryGetValue(type, out var listeners) && listeners.Count > 0;

    void IAnimationObjectHost.Dispatch(JsValue target, JsValue evt) => _messaging.DispatchEventTarget(target, evt, "DomBridge.Animation");

    /// <summary>
    /// <c>getAnimations()</c> of the document, or of <paramref name="target"/> and, with <paramref name="withSubtree"/>, of what is in it:
    /// the animations that are still to come or under way, and those that keep their last value.
    /// </summary>
    private JsValue BuildAnimationList(DomElement? target, bool withSubtree)
    {
        FollowStyles();
        var now = _eventLoop.AnimationNowMs;
        var animations = new List<PageAnimation>();
        IEnumerable<DomElement> elements = target is null ? Elements : withSubtree ? target.InclusiveDescendants().OfType<DomElement>() : [target];
        foreach (var element in elements)
        {
            foreach (var pseudoElement in target is null || withSubtree ? s_withPseudoElements : s_withoutPseudoElements)
            {
                if (!_shownStyles.TryGetValue((element, pseudoElement), out var shown))
                    continue;

                animations.AddRange(shown.Transitions.Values);
                animations.AddRange(shown.Animations);
                if (pseudoElement is null && shown.Animations.Count > 0)
                    EnsureAnimationCurrentTime(element, shown.Animations[0].Timing.DelayMs);
            }

            if (_scriptAnimations.TryGetValue(element, out var drawn))
                animations.AddRange(drawn.Animations);
        }

        // Transitions come before animations, and these before those of scripts; each in the order of the document.
        var relevant = animations.Where(animation => animation.IsRelevantAt(now)).OrderBy(static animation => animation.Source).ToList();
        foreach (var animation in relevant)
            _pageAnimations.Add(animation);
        var objects = relevant.ConvertAll(animation => _animationObjects.ObjectOf(animation));
        return Realm.NewArray(CollectionsMarshal.AsSpan(objects));
    }

    private static readonly string?[] s_withPseudoElements = [null, "::before", "::after"];
    private static readonly string?[] s_withoutPseudoElements = [null];

    private JsValue ElementGetAnimations(DomElement element, in JsCall call) =>
        BuildAnimationList(element, call.Length > 0 && call[0].IsObject && Realm.ToBoolean(Realm.GetProperty(call[0], "subtree")));

    // ------------------------------------------------------------------
    //  What element.animate() draws
    // ------------------------------------------------------------------

    /// <summary>The animations that scripts have started on an element, oldest first, and the properties that they have drawn.</summary>
    private sealed class ScriptAnimations
    {
        public List<PageAnimation> Animations { get; } = [];

        public HashSet<(string? Pseudo, string Property)> Drawn { get; } = [];
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<DomElement, ScriptAnimations> _scriptAnimations = [];

    private void KeepScriptAnimation(PageAnimation animation)
    {
        var animations = _scriptAnimations.GetValue(animation.Target, static _ => new ScriptAnimations()).Animations;
        if (!animations.Contains(animation))
            animations.Add(animation);
    }

    /// <summary>
    /// Draws <paramref name="element"/>, or its <paramref name="pseudoElement"/>, as its animations have it now: the last one that has a say
    /// decides about a property, and one that none has a say about is as the styles have it.
    /// </summary>
    private void DrawScriptAnimations(DomElement element, string? pseudoElement)
    {
        if (!_scriptAnimations.TryGetValue(element, out var state))
            return;

        var now = _eventLoop.AnimationNowMs;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var animation in state.Animations.Where(a => a.PseudoElement == pseudoElement))
        {
            if (animation.Keyframes.Count == 0 || animation.ProgressAt(now) is not { } progress)
                continue;
            foreach (var (property, value) in ResolveKeyframeProperties(element, [.. animation.Keyframes], (float)progress, animation.Timing.Easing))
                values[property] = value;
        }

        // Nothing is to be seen any more of one that is over and keeps nothing, or that a later one covers that is over, too.
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = state.Animations.Count - 1; i >= 0; i--)
        {
            var animation = state.Animations[i];
            if (animation.PseudoElement != pseudoElement || !animation.IsOverAt(now))
                continue;

            var properties = animation.Keyframes.SelectMany(static frame => frame.Properties.Keys).ToList();
            if (!animation.IsRelevantAt(now) || properties.TrueForAll(covered.Contains))
                state.Animations.RemoveAt(i);
            covered.UnionWith(properties);
        }

        foreach (var drawn in state.Drawn.Where(drawn => drawn.Pseudo == pseudoElement && !values.ContainsKey(drawn.Property)).ToList())
        {
            state.Drawn.Remove(drawn);
            if (pseudoElement is null)
                BakedStyleOverlayFor(element).Remove(drawn.Property);
            else
                AnimatedPseudoStyleFor(element, pseudoElement).Remove(drawn.Property);
        }

        foreach (var (property, value) in values)
        {
            state.Drawn.Add((pseudoElement, property));
            if (pseudoElement is null)
                BakedStyleOverlayFor(element)[property] = value;
            else
                AnimatedPseudoStyleFor(element, pseudoElement)[property] = value;
        }

        NoteRenderStateChange();
    }
}
