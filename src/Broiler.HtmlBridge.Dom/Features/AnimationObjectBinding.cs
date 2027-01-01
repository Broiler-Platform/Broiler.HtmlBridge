using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The objects that a script has for the animations of the page: what <c>element.animate()</c> answers and <c>getAnimations()</c> lists,
/// with their promises and events. What an animation is at, and when, is in <see cref="PageAnimation"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>One object for each animation</b>, so that <c>getAnimations()[0]</c> is the same each time. Its members are on
/// <c>Animation.prototype</c>, as in a browser, and find the animation by their receiver.
/// </para>
/// <para>
/// <b>A script that polls is not kept waiting.</b> A page can ask in each frame whether an animation has got past its delay, and a capture is
/// made before a long one is over. So reading the time of one that waits takes it past that.
/// </para>
/// </remarks>
internal sealed class AnimationObjectBinding(IAnimationObjectHost host)
{
    private static readonly string[] s_handlers = ["onfinish", "oncancel", "onremove"];

    private readonly ConditionalWeakTable<object, ScriptSide> _objects = [];

    /// <summary>What a script has set and been given of an animation.</summary>
    private sealed class ScriptSide(PageAnimation animation)
    {
        public PageAnimation Animation { get; } = animation;

        public string Id { get; set; } = string.Empty;

        public Dictionary<string, JsValue> Handlers { get; } = [];

        /// <summary>A start of the animation, and the time on the timeline that a script has been told of it.</summary>
        public (double Start, double OnTimeline)? Start { get; set; }

        public JsValue Ready { get; set; } = JsValue.Missing;

        public JsValue Finished { get; set; } = JsValue.Missing;

        /// <summary>Keeps the promise of <see cref="Finished"/>, or breaks it; <see langword="null"/> once one of them is done.</summary>
        public (Action<JsValue> Keep, Action<JsValue> Break)? Promise { get; set; }
    }

    // ------------------------------------------------------------------
    //  Interfaces
    // ------------------------------------------------------------------

    /// <summary>Defines the constructors. Those of the three events are for scripts that send such an event themselves.</summary>
    internal void RegisterInterfaces()
    {
        var realm = host.Realm;
        realm.EvaluateHostScript("""
            (function () {
                function define(name, parent, make) {
                    Object.defineProperty(make, 'name', { value: name, configurable: true });
                    make.prototype = Object.create(parent.prototype, { constructor: { value: make, writable: true, configurable: true } });
                    Object.defineProperty(make.prototype, Symbol.toStringTag, { value: name, configurable: true });
                    Object.defineProperty(globalThis, name, { value: make, writable: true, configurable: true });
                    return make;
                }
                function event(name, members) {
                    define(name, Event, function (type) {
                        if (!new.target)
                            throw new TypeError("Failed to construct '" + name + "': Please use the 'new' operator, this DOM object constructor cannot be called as a function.");
                        if (arguments.length === 0)
                            throw new TypeError("Failed to construct '" + name + "': 1 argument required, but only 0 present.");
                        var options = arguments[1] || {};
                        var evt = new Event(type, options);
                        Object.setPrototypeOf(evt, new.target.prototype);
                        members(evt, options);
                        return evt;
                    });
                }
                function text(value) { return value === undefined ? '' : String(value); }
                function number(value) { return value === undefined ? 0 : Number(value); }
                function time(value) { return value === undefined || value === null ? null : Number(value); }
                event('AnimationEvent', function (evt, options) {
                    evt.animationName = text(options.animationName);
                    evt.elapsedTime = number(options.elapsedTime);
                    evt.pseudoElement = text(options.pseudoElement);
                });
                event('TransitionEvent', function (evt, options) {
                    evt.propertyName = text(options.propertyName);
                    evt.elapsedTime = number(options.elapsedTime);
                    evt.pseudoElement = text(options.pseudoElement);
                });
                event('AnimationPlaybackEvent', function (evt, options) {
                    evt.currentTime = time(options.currentTime);
                    evt.timelineTime = time(options.timelineTime);
                });
                function illegal(name) {
                    return function () { throw new TypeError("Failed to construct '" + name + "': Illegal constructor"); };
                }
                var base = typeof EventTarget === 'function' ? EventTarget : Object;
                define('Animation', base, illegal('Animation'));
                define('CSSAnimation', Animation, illegal('CSSAnimation'));
                define('CSSTransition', Animation, illegal('CSSTransition'));
            })();
            """, "interfaces:animations");

        InstallMembers(realm, PrototypeOf("Animation"));
        realm.DefineAccessor(PrototypeOf("CSSAnimation"), "animationName",
            (in call) => JsValue.String(SideOf(in call, "animationName").Animation.Name), null);
        realm.DefineAccessor(PrototypeOf("CSSTransition"), "transitionProperty",
            (in call) => JsValue.String(SideOf(in call, "transitionProperty").Animation.Name), null);
    }

    private JsValue PrototypeOf(string name) => host.Realm.GetProperty(host.Realm.GetProperty(host.Realm.Global, name), "prototype");

    private void InstallMembers(IJsRealm realm, JsValue prototype)
    {
        void Attribute(string name, Func<ScriptSide, JsValue> get, Action<ScriptSide, JsValue>? set = null) => realm.DefineAccessor(
            prototype, name,
            (in call) => get(SideOf(in call, name)),
            set is null ? null : (in call) =>
            {
                set(SideOf(in call, name), call.Length > 0 ? call[0] : JsValue.Undefined);
                return JsValue.Undefined;
            });

        void Operation(string name, int length, Func<ScriptSide, JsValue, JsValue> body) => realm.DefineMethod(
            prototype, name, length, (in call) => body(SideOf(in call, name), call.Length > 0 ? call[0] : JsValue.Undefined));

        Attribute("id", static side => JsValue.String(side.Id), (side, value) => side.Id = realm.ToJsString(value));
        Attribute("effect", EffectOf);
        Attribute("timeline", _ => realm.GetProperty(realm.GetProperty(realm.Global, "document"), "timeline") is { IsObject: true } timeline
            ? timeline : JsValue.Null);
        Attribute("startTime", side => NumberOrNull(StartOnTimeline(side)), (side, value) =>
        {
            if (value.IsNullish)
            {
                Move(side, static animation => animation.StartAt(null));
                return;
            }

            var onTimeline = realm.ToNumber(value);
            var start = onTimeline - host.TimelineTime + host.AnimationTime;
            side.Start = (start, onTimeline);
            Move(side, animation => animation.StartAt(start));
        });
        Attribute("currentTime", CurrentTimeOf, (side, value) =>
        {
            if (!value.IsNullish)
                Move(side, animation => animation.MoveTo(host.AnimationTime, realm.ToNumber(value)));
        });
        Attribute("playbackRate", static side => JsValue.Number(side.Animation.Rate), (side, value) =>
            Move(side, animation => animation.TurnTo(host.AnimationTime, realm.ToNumber(value))));
        Attribute("playState", side => JsValue.String(side.Animation.PlayStateAt(host.AnimationTime)));
        Attribute("pending", static _ => JsValue.False);
        Attribute("replaceState", static _ => JsValue.String("active"));
        Attribute("overallProgress", side => NumberOrNull(
            side.Animation.TimeAt(host.AnimationTime) is { } time && side.Animation.End is > 0 and < double.PositiveInfinity
                ? Math.Clamp(time / side.Animation.End, 0, 1)
                : null));
        Attribute("ready", ReadyOf);
        Attribute("finished", FinishedOf);
        foreach (var handler in s_handlers)
        {
            Attribute(handler, side => side.Handlers.TryGetValue(handler, out var value) ? value : JsValue.Null, (side, value) =>
                side.Handlers[handler] = value.IsFunction || value.IsObject ? value : JsValue.Null);
        }

        Operation("finish", 0, (side, _) =>
        {
            Move(side, animation =>
            {
                if (!animation.Finish(host.AnimationTime))
                    throw realm.DomError("InvalidStateError", "Failed to execute 'finish' on 'Animation': Cannot finish Animation with an infinite target effect end.");
            });

            // Its promise is kept at once, and its event comes with those of the next frame.
            Keep(side);
            return JsValue.Undefined;
        });
        Operation("play", 0, (side, _) =>
        {
            Play(side, "play");
            return JsValue.Undefined;
        });
        Operation("reverse", 0, (side, _) =>
        {
            var animation = side.Animation;
            animation.TurnTo(host.AnimationTime, -animation.Rate);
            Play(side, "reverse");
            return JsValue.Undefined;
        });
        Operation("pause", 0, (side, _) =>
        {
            Move(side, animation => animation.Pause(host.AnimationTime));
            return JsValue.Undefined;
        });
        Operation("cancel", 0, (side, _) =>
        {
            host.CancelAnimation(side.Animation);
            return JsValue.Undefined;
        });
        Operation("updatePlaybackRate", 1, (side, value) =>
        {
            Move(side, animation => animation.TurnTo(host.AnimationTime, realm.ToNumber(value)));
            return JsValue.Undefined;
        });
        Operation("persist", 0, static (_, _) => JsValue.Undefined);
        Operation("commitStyles", 0, (side, _) =>
        {
            host.CommitStyles(side.Animation);
            return JsValue.Undefined;
        });
    }

    private ScriptSide SideOf(in JsCall call, string member) =>
        call.This is { IsObject: true, ObjectIdentity: { } identity } && _objects.TryGetValue(identity, out var side)
            ? side
            : throw call.Realm.Error(JsErrorKind.TypeError, $"Failed to read '{member}' on 'Animation': Illegal invocation");

    // ------------------------------------------------------------------
    //  Objects
    // ------------------------------------------------------------------

    /// <summary>The object that a script has for <paramref name="animation"/>, made when the first one asks.</summary>
    internal JsValue ObjectOf(PageAnimation animation, string id = "")
    {
        if (animation.Wrapper.IsObject)
            return animation.Wrapper;

        var realm = host.Realm;
        var wrapper = realm.NewObject();
        realm.SetPrototype(wrapper, PrototypeOf(animation.Source switch
        {
            AnimationSource.Style => "CSSAnimation",
            AnimationSource.Transition => "CSSTransition",
            _ => "Animation",
        }));
        host.MakeEventTarget(wrapper);
        _objects.AddOrUpdate(wrapper.ObjectIdentity!, new ScriptSide(animation) { Id = id });
        return animation.Wrapper = wrapper;
    }

    private ScriptSide? SideOf(PageAnimation animation) =>
        animation.Wrapper is { IsObject: true, ObjectIdentity: { } identity } && _objects.TryGetValue(identity, out var side) ? side : null;

    private static JsValue NumberOrNull(double? value) => value is { } number ? JsValue.Number(number) : JsValue.Null;

    /// <summary>
    /// When the animation started, on the timeline. That also goes on while a script runs and the clock of the animations stands still, so
    /// it is worked out when a script first asks and stays.
    /// </summary>
    private double? StartOnTimeline(ScriptSide side)
    {
        if (side.Animation.StartTime is not { } start)
            return null;
        if (side.Start is not { } told || told.Start != start)
            side.Start = told = (start, start - host.AnimationTime + host.TimelineTime);
        return told.OnTimeline;
    }

    private JsValue CurrentTimeOf(ScriptSide side)
    {
        var animation = side.Animation;
        var now = host.AnimationTime;
        animation.IsSeenByScript = true;
        if (animation is { Source: AnimationSource.Style, Timing.DelayMs: > 0 } && animation.PlayStateAt(now) == "running" &&
            animation.TimeAt(now) <= animation.Timing.DelayMs)
        {
            animation.MoveTo(now, animation.Timing.DelayMs + 1);
        }

        return NumberOrNull(animation.TimeAt(now));
    }

    private void Play(ScriptSide side, string member) => Move(side, animation =>
    {
        if (!animation.Play(host.AnimationTime))
            throw host.Realm.DomError("InvalidStateError", $"Failed to execute '{member}' on 'Animation': Cannot play reversed Animation with infinite target effect end.");
    });

    private void Move(ScriptSide side, Action<PageAnimation> move)
    {
        move(side.Animation);
        side.Animation.IsSeenByScript = true;

        // One that runs again makes a new promise; the old one has been kept.
        if (side.Promise is null && !side.Finished.IsMissing && !side.Animation.IsOverAt(host.AnimationTime))
            side.Finished = JsValue.Missing;
        host.OnAnimationMoved(side.Animation);
    }

    private JsValue ReadyOf(ScriptSide side)
    {
        if (side.Ready.IsMissing)
        {
            side.Ready = host.Realm.NewPromise(out var keep, out _);
            keep(side.Animation.Wrapper);
        }

        return side.Ready;
    }

    private JsValue FinishedOf(ScriptSide side)
    {
        if (side.Finished.IsMissing)
        {
            side.Finished = host.Realm.NewPromise(out var keep, out var break_);
            side.Promise = (keep, break_);
            if (side.Animation.IsOverAt(host.AnimationTime) && side.Animation.IsEndTold)
                Keep(side);
        }

        return side.Finished;
    }

    private static void Keep(ScriptSide side)
    {
        side.Promise?.Keep(side.Animation.Wrapper);
        side.Promise = null;
    }

    // ------------------------------------------------------------------
    //  What happens to an animation
    // ------------------------------------------------------------------

    /// <summary>Whether a script waits for the end of <paramref name="animation"/>.</summary>
    internal bool IsEndAwaited(PageAnimation animation) => SideOf(animation) is { } side && (side.Promise is not null || Hears(side, "finish"));

    private bool Hears(ScriptSide side, string type) =>
        side.Handlers.TryGetValue("on" + type, out var handler) && handler.IsObject || host.HasListener(side.Animation.Wrapper, type);

    /// <summary><paramref name="animation"/> is over: whoever waits for its promise goes on.</summary>
    internal void OnEnd(PageAnimation animation)
    {
        if (SideOf(animation) is not { } side)
            return;

        if (side.Promise is not null || Hears(side, "finish"))
            animation.IsSeenByScript = true;
        Keep(side);
    }

    /// <summary>Sends the <c>finish</c> event, with the time that the animation was at.</summary>
    internal void SendFinish(PageAnimation animation) => Send(animation, "finish", animation.TimeAt(host.AnimationTime));

    /// <summary>A script or a style has taken <paramref name="animation"/> away, whose promise is broken.</summary>
    internal void OnCancel(PageAnimation animation)
    {
        if (SideOf(animation) is not { } side)
            return;

        if (side.Promise is { } promise)
        {
            // It is no error of the page that nobody has asked what becomes of it.
            var realm = host.Realm;
            realm.Invoke(realm.GetProperty(side.Finished, "then"), side.Finished, [JsValue.Undefined, realm.NewMethod("", static (in _) => JsValue.Undefined)]);
            promise.Break(MediaDevicesBinding.BuildDomException(realm, "The user aborted a request.", "AbortError"));
        }

        side.Promise = null;
        side.Finished = JsValue.Missing;
    }

    internal void SendCancel(PageAnimation animation) => Send(animation, "cancel", currentTime: null);

    internal bool HearsCancel(PageAnimation animation) => SideOf(animation) is { } side && Hears(side, "cancel");

    private void Send(PageAnimation animation, string type, double? currentTime)
    {
        if (SideOf(animation) is not { } side || !Hears(side, type))
            return;

        var realm = host.Realm;
        var options = realm.NewObject();
        realm.SetProperty(options, "currentTime", NumberOrNull(currentTime));
        realm.SetProperty(options, "timelineTime", JsValue.Number(host.TimelineTime));
        var evt = realm.Construct(realm.GetProperty(realm.Global, "AnimationPlaybackEvent"), [JsValue.String(type), options]);
        realm.DefineAccessor(evt, "isTrusted", static (in _) => JsValue.True, null, JsPropertyFlags.Enumerable);
        host.Dispatch(animation.Wrapper, evt);
    }

    // ------------------------------------------------------------------
    //  The effect
    // ------------------------------------------------------------------

    private JsValue EffectOf(ScriptSide side)
    {
        var realm = host.Realm;
        var animation = side.Animation;
        var effect = realm.NewObject();
        realm.DefineValue(effect, "target", host.WrapNode(animation.Target));
        realm.DefineValue(effect, "pseudoElement", animation.PseudoElement is { } pseudo ? JsValue.String(pseudo) : JsValue.Null);
        realm.DefineValue(effect, "composite", JsValue.String("replace"));
        realm.DefineMethod(effect, "getTiming", (in _) => TimingOf(animation, isComputed: false));
        realm.DefineMethod(effect, "getComputedTiming", (in _) => TimingOf(animation, isComputed: true));
        realm.DefineMethod(effect, "getKeyframes", (in _) => KeyframesOf(animation));
        realm.DefineMethod(effect, "updateTiming", (in call) =>
        {
            if (call.Length > 0 && call[0].IsObject)
            {
                var timing = DomBridgeUtils.ParseAnimationTiming(realm, call[0], animation.Timing);
                Move(side, moved => moved.Timing = timing);
            }

            return JsValue.Undefined;
        });
        return effect;
    }

    private JsValue TimingOf(PageAnimation animation, bool isComputed)
    {
        var realm = host.Realm;
        var timing = animation.Timing;
        var result = realm.NewObject();
        void Set(string name, JsValue value) => realm.DefineValue(result, name, value);
        Set("delay", JsValue.Number(timing.DelayMs));
        Set("direction", JsValue.String(timing.Direction));
        Set("duration", JsValue.Number(timing.DurationMs));
        Set("easing", JsValue.String(timing.Easing));
        Set("endDelay", JsValue.Number(timing.EndDelayMs));
        Set("fill", JsValue.String(timing.Fill));
        Set("iterationStart", JsValue.Number(timing.IterationStart));
        Set("iterations", JsValue.Number(timing.Iterations));
        if (!isComputed)
            return result;

        var now = host.AnimationTime;
        var time = animation.TimeAt(now);
        var progress = animation.ProgressAt(now);
        Set("activeDuration", JsValue.Number(animation.ActiveDuration));
        Set("currentIteration", progress is null || time is null ? JsValue.Null
            : JsValue.Number(timing.DurationMs > 0 ? Math.Clamp(Math.Floor((time.Value - timing.DelayMs) / timing.DurationMs), 0, Math.Max(0, Math.Ceiling(timing.Iterations) - 1)) : 0));
        Set("endTime", JsValue.Number(animation.End));
        Set("localTime", NumberOrNull(time));
        Set("progress", NumberOrNull(progress));
        return result;
    }

    private JsValue KeyframesOf(PageAnimation animation)
    {
        var realm = host.Realm;
        var frames = new List<JsValue>();
        foreach (var entry in host.KeyframesOf(animation))
        {
            var frame = realm.NewObject();
            realm.DefineValue(frame, "offset", JsValue.Number(Math.Round(entry.Position, 6)));
            realm.DefineValue(frame, "easing", JsValue.String("linear"));
            realm.DefineValue(frame, "composite", JsValue.String("auto"));
            realm.DefineValue(frame, "computedOffset", JsValue.Number(Math.Round(entry.Position, 6)));
            foreach (var (property, value) in entry.Properties)
                realm.DefineValue(frame, NameInScript(property), JsValue.String(value));
            frames.Add(frame);
        }

        return realm.NewArray(CollectionsMarshal.AsSpan(frames));
    }

    /// <summary><c>background-color</c> as <c>backgroundColor</c>.</summary>
    private static string NameInScript(string property) => property.StartsWith("--", StringComparison.Ordinal)
        ? property
        : string.Concat(property.Split('-').Select(static (part, i) =>
            i == 0 || part.Length == 0 ? part : char.ToUpper(part[0], CultureInfo.InvariantCulture) + part[1..]));
}
