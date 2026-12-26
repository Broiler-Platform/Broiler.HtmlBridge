using System;
using System.Diagnostics;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The window timer / animation-frame scheduling API — <c>setTimeout</c>/<c>clearTimeout</c>,
/// <c>setInterval</c>/<c>clearInterval</c>, <c>requestAnimationFrame</c>/<c>cancelAnimationFrame</c>
/// and <c>requestIdleCallback</c>/<c>cancelIdleCallback</c> — co-located as an HtmlBridge feature
/// module. Each entry point is a thin adapter that
/// unwraps the JS arguments and delegates to the <see cref="BrowserEventLoop"/> task-queue
/// owner. It holds no state of its own, so it takes the owner as a parameter rather than through a
/// host contract — and, for the three that register a callback, the
/// <see cref="WindowContextManager"/> as well, because deferred work has to remember which browsing
/// context handed it over.
/// </summary>
/// <remarks>
/// The JavaScript vocabulary is JSEAL's throughout: arguments are
/// read off the call frame, the callback wrapper and the <c>IdleDeadline</c> are minted by the realm,
/// a callback is invoked through it, and a callback handed to <see cref="BrowserEventLoop"/> stays the
/// handle the realm minted. This file names no engine type.
/// </remarks>
internal static class TimerBinding
{
    public static JsValue SetTimeout(BrowserEventLoop loop, WindowContextManager windows, in JsCall call) =>
        Schedule(loop, windows, in call, repeat: false);

    /// <summary>
    /// The timer initialization steps (HTML §8.6) for <c>setTimeout</c> and <c>setInterval</c>: the callback
    /// is invoked with the arguments that followed the delay, kept from the call, and with the window that
    /// registered it as <c>this</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The arguments.</b> Everything after the delay is handed to the callback every time it runs -- each
    /// tick of an interval gets the same values -- and was dropped, so the callback ran with none.
    /// reCAPTCHA's checkbox frame passes its batches of mouse events on this way
    /// (<c>setTimeout(handler, 0, batch)</c>, through <c>setTimeout.apply</c>), and its handler threw reading
    /// the batch it never got, once for every move.
    /// </para>
    /// <para>
    /// <b>The receiver.</b> HTML invokes the callback with the registering global's WindowProxy as
    /// <c>this</c>, which strict code sees as it stands: <c>this</c> was <c>undefined</c>. A frame's timer
    /// runs with the frame's window, which sloppy code sees too -- an absent receiver there becomes the
    /// shared global object, the page's window.
    /// </para>
    /// </remarks>
    private static JsValue Schedule(BrowserEventLoop loop, WindowContextManager windows, in JsCall call, bool repeat)
    {
        var realm = call.Realm;
        var frameWindow = call[0].IsFunction ? windows.ResolveCurrentSubWindow() : null;
        var id = 0;
        var callback = frameWindow is { } frame ? BindToFrame(realm, windows, frame, call[0], () => loop.ClearInterval(id)) : call[0];
        var thisArg = frameWindow ?? realm.Global;
        JsValue[]? arguments = call.Length > 2 ? call.Arguments[2..].ToArray() : null;
        var delay = ReadDelayMs(in call);

        id = repeat
            ? loop.SetInterval(callback, delay, thisArg, arguments)
            : loop.SetTimeout(callback, delay, thisArg, arguments);
        return JsValue.Number(id);
    }

    // The delay argument (call[1]) in ms; absent / NaN / negative are treated as 0 (the event loop
    // clamps too). ToNumber rather than the handle's own reading: `setTimeout(f, "100")` is ordinary
    // page code, and the string has to coerce the way the language says.
    private static double ReadDelayMs(in JsCall call) => call.Length > 1 ? call.Realm.ToNumber(call[1]) : 0;

    public static JsValue ClearTimeout(BrowserEventLoop loop, in JsCall call)
    {
        if (call.Length > 0)
            loop.ClearTimeout((int)call.Realm.ToNumber(call[0]));

        return JsValue.Undefined;
    }

    public static JsValue SetInterval(BrowserEventLoop loop, WindowContextManager windows, in JsCall call) =>
        Schedule(loop, windows, in call, repeat: true);

    public static JsValue ClearInterval(BrowserEventLoop loop, in JsCall call)
    {
        if (call.Length > 0)
            loop.ClearInterval((int)call.Realm.ToNumber(call[0]));

        return JsValue.Undefined;
    }

    public static JsValue RequestAnimationFrame(BrowserEventLoop loop, WindowContextManager windows, in JsCall call) =>
        JsValue.Number(loop.RequestAnimationFrame(
            BindToRegisteringContext(call.Realm, windows, call[0])));

    public static JsValue CancelAnimationFrame(BrowserEventLoop loop, in JsCall call)
    {
        if (call.Length > 0)
            loop.CancelAnimationFrame((int)call.Realm.ToNumber(call[0]));

        return JsValue.Undefined;
    }

    /// <summary>
    /// Ties a callback to the browsing context that registered it, so that when the queue drains it
    /// runs against its own <c>document</c>/<c>location</c>/<c>window</c> rather than against
    /// whichever context happens to be current at that moment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every document shares one JavaScript context here, and the drain runs from C# with no
    /// browsing context pushed — so it ran in the main one. A frame's synchronous script was already
    /// correct (the sub-document script runner pushes the frame's context around it), but the moment
    /// that script deferred anything, the callback woke up in the parent: its <c>document</c> was the
    /// parent's document, so <c>document.getElementById(…)</c> for one of its own elements returned
    /// null and the callback either threw — swallowed by the drain's catch, leaving no trace at all —
    /// or quietly mutated the wrong document. Deferring work to a timer is how most framed script
    /// does anything, so this was most of what a frame's scripting could do.
    /// </para>
    /// <para>
    /// The main window is the overwhelmingly common case and is returned unwrapped: the drain already
    /// runs in its context, so wrapping would buy nothing and cost an allocation per registration
    /// plus <c>RunWithWindowContext</c>'s save/restore on every tick — on the one call busy pages
    /// make constantly. Only a frame pays for being a frame.
    /// </para>
    /// <para>
    /// A value that is not callable is handed back untouched, and the loop reads it as "allocate an id
    /// and queue nothing" on its own: every registration allocates the id first and stores an entry only
    /// when <c>IsFunction</c> holds. Narrowing the value to a CLR <see langword="null"/> on the way
    /// through would leave the test at the other end unable to tell it from any other non-function.
    /// </para>
    /// <para>
    /// A frame's callback also belongs to the frame's document at the time it was registered: if the
    /// frame has since navigated to another document, it does not run (see
    /// <see cref="WindowContextManager.LivenessOf"/>). The window would otherwise resolve to the new
    /// document, and the old document's timer would fire as the new one.
    /// </para>
    /// </remarks>
    internal static JsValue BindToRegisteringContext(IJsRealm realm, WindowContextManager windows, JsValue callback) =>
        callback.IsFunction && windows.ResolveCurrentSubWindow() is { } frameWindow
            ? BindToFrame(realm, windows, frameWindow, callback)
            : callback;

    /// <summary>
    /// <paramref name="callback"/>, run in <paramref name="frameWindow"/>'s browsing context while the
    /// document that registered it is still the frame's. See <see cref="BindToRegisteringContext"/>.
    /// </summary>
    /// <param name="cancel">Called when it is not: an interval would go on ticking for nobody, and keep the page from settling.</param>
    private static JsValue BindToFrame(IJsRealm realm, WindowContextManager windows, JsValue frameWindow, JsValue callback, Action? cancel = null)
    {
        var isLive = windows.LivenessOf(frameWindow);
        return realm.NewMethod("callback", (in call) =>
        {
            if (isLive is not null && !isLive())
            {
                cancel?.Invoke();
                return JsValue.Undefined;
            }

            // The queue invokes the callback with its receiver and its arguments -- a timer's own, a rAF
            // timestamp, an IdleDeadline -- and a call frame cannot be captured by the closure below, so the
            // call is read out into locals here. `This` is already `undefined` rather than absent when the
            // caller supplied no receiver, so it forwards as it stands.
            var thisValue = call.This;
            JsValue[] arguments = call.Length == 0 ? [] : call.Arguments.ToArray();

            JsValue result = JsValue.Undefined;
            windows.RunWithWindowContext(frameWindow, () => result = realm.Invoke(callback, thisValue, arguments));
            return result;
        });
    }

    /// <summary>
    /// The budget an idle callback is given, in milliseconds — Background Tasks §2.2 caps
    /// <c>timeRemaining()</c> at 50 ms, and that cap is what a page draining a queue actually
    /// measures itself against.
    /// </summary>
    private const double IdleBudgetMs = 50;

    /// <summary>
    /// <c>requestIdleCallback(callback, { timeout })</c> — Background Tasks §2.3, queued as an
    /// ordinary task because a headless drain has no idle period to wait for. What makes it work is
    /// the <c>IdleDeadline</c> the callback is handed: a bare alias of
    /// <c>setTimeout</c> would give the callback the timer's zero arguments, so the first thing every
    /// caller does with the parameter — <c>deadline.timeRemaining()</c> — would throw "Cannot get
    /// property timeRemaining of undefined". That is not a peripheral API: MediaWiki's ResourceLoader
    /// evaluates its module implementations inside one (<c>asyncEvalTask</c> loops until
    /// <c>timeRemaining() &lt;= 0</c>), and its storage store walks localStorage in another.
    /// </summary>
    /// <remarks>
    /// The second argument is an options dictionary, not a delay, so routing it through
    /// <see cref="ReadDelayMs"/> would read <c>NaN</c> off the object and schedule at 0 regardless of
    /// what the page asked for; <c>timeout</c> is read out of it properly here.
    /// </remarks>
    public static JsValue RequestIdleCallback(BrowserEventLoop loop, WindowContextManager windows, in JsCall call)
    {
        var realm = call.Realm;
        var callback = BindToRegisteringContext(realm, windows, call[0]);
        if (!callback.IsFunction)
            return JsValue.Number(loop.SetTimeout(JsValue.Undefined));

        // A timeout means "run by then at the latest". There is no idle period here for the callback
        // to have been run in earlier, so a callback that carries one is always running because that
        // deadline arrived — which is what didTimeout reports.
        var timeoutMs = ReadIdleTimeoutMs(in call);
        var didTimeout = timeoutMs > 0;

        // The deadline is minted when the callback runs, not when it is registered: the budget is the
        // time this invocation has used, so a re-registered callback gets a fresh one each time.
        var withDeadline = realm.NewMethod("requestIdleCallback callback", (in _) =>
        {
            realm.Invoke(callback, JsValue.Undefined, [CreateIdleDeadline(realm, didTimeout)]);
            return JsValue.Undefined;
        });

        // Scheduling it on the timer queue is what keeps the handle cancellable: the id comes from the
        // same space clearTimeout/cancelIdleCallback act on.
        return JsValue.Number(loop.SetTimeout(withDeadline, timeoutMs));
    }

    /// <summary>
    /// <c>cancelIdleCallback</c> — the handle came from the timer id space, so this is
    /// <see cref="ClearTimeout"/> under the name Background Tasks gives it.
    /// </summary>
    public static JsValue CancelIdleCallback(BrowserEventLoop loop, in JsCall call) => ClearTimeout(loop, in call);

    // The `timeout` member of the options dictionary (call[1]), in ms. Absent, non-numeric or
    // non-positive means the page asked for no deadline at all. An argument that was never supplied
    // is Missing rather than undefined, and IsNullish covers all three of those the way the old
    // null / IsNull / IsUndefined trio did.
    private static double ReadIdleTimeoutMs(in JsCall call)
    {
        if (call.Length < 2 || !call[1].IsObject)
            return 0;

        var timeout = call.Realm.GetProperty(call[1], "timeout");
        if (timeout.IsNullish)
            return 0;

        var ms = call.Realm.ToNumber(timeout);
        return double.IsNaN(ms) || ms <= 0 ? 0 : ms;
    }

    /// <summary>
    /// An <c>IdleDeadline</c> (Background Tasks §2.2) over the wall clock, measured from the moment
    /// the callback is entered. Real elapsed time rather than the event loop's virtual clock,
    /// because the budget is what bounds the work the callback does inside a single synchronous
    /// call, which the virtual clock knows nothing about — and because a budget that never runs down
    /// is a page's `while (deadline.timeRemaining() > n)` loop that never yields.
    /// </summary>
    private static JsValue CreateIdleDeadline(IJsRealm realm, bool didTimeout)
    {
        var enteredAt = Stopwatch.GetTimestamp();

        var deadline = realm.NewObject();
        realm.DefineValue(deadline, "didTimeout", JsValue.Boolean(didTimeout));
        realm.DefineMethod(deadline, "timeRemaining", 0, (in _) => JsValue.Number(
            Math.Max(0, IdleBudgetMs - Stopwatch.GetElapsedTime(enteredAt).TotalMilliseconds)));
        return deadline;
    }
}
