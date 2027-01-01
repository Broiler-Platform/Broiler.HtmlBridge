namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A target that is neither a node nor a window: <c>new EventTarget()</c>, and what a class that extends it makes
/// (<c>Polyfills/event-target.js</c>).
/// </summary>
/// <remarks>
/// <b>Every answer is Chromium's, measured with the same scripts.</b> A page's class could extend <c>EventTarget</c> before, but
/// dispatch nothing: the interface was Broiler.JS's, which takes no events but its own.
/// </remarks>
public class PlainEventTargetTests
{
    private const string PageHtml = "<!DOCTYPE html><body><div id=\"out\"></div></body>";

    [Theory]
    [InlineData("is told of its event", "var x = new EventTarget(), got; x.addEventListener('a', function (e) { got = [e.type, e.target === x, e.currentTarget === x, e.eventPhase, this === x, e.composedPath().length]; }); var r = x.dispatchEvent(new Event('a')); return got + ' ' + r;", "ok a,true,true,2,true,1 true")]
    [InlineData("the event afterwards", "var x = new EventTarget(), e = new Event('a'); x.dispatchEvent(e); return [e.target === x, e.currentTarget, e.eventPhase, e.composedPath().length] + '';", "ok true,,0,0")]
    [InlineData("a custom event", "var x = new EventTarget(), got; x.addEventListener('a', function (e) { got = e.detail; }); x.dispatchEvent(new CustomEvent('a', { detail: 7 })); return got;", "ok 7")]
    [InlineData("a class that extends it", "class Y extends EventTarget { constructor() { super(); this.z = 1; } } var y = new Y(), n = 0; y.addEventListener('a', function () { n++; }); y.dispatchEvent(new Event('a')); return [n, y.z, y instanceof EventTarget] + '';", "ok 1,1,true")]
    [InlineData("another type", "var x = new EventTarget(), n = 0; x.addEventListener('a', function () { n++; }); x.dispatchEvent(new Event('b')); x.dispatchEvent(new Event('A')); return n;", "ok 0")]
    [InlineData("once", "var x = new EventTarget(), n = 0; x.addEventListener('a', function () { n++; x.dispatchEvent(new Event('a')); }, { once: true }); x.dispatchEvent(new Event('a')); x.dispatchEvent(new Event('a')); return n;", "ok 1")]
    [InlineData("added twice", "var x = new EventTarget(), n = 0, f = function () { n++; }; x.addEventListener('a', f); x.addEventListener('a', f, { once: true }); x.addEventListener('a', f, true); x.dispatchEvent(new Event('a')); return n;", "ok 2")]
    [InlineData("removed", "var x = new EventTarget(), n = 0, f = function () { n++; }; x.addEventListener('a', f); x.removeEventListener('a', f, true); x.dispatchEvent(new Event('a')); x.removeEventListener('a', f); x.dispatchEvent(new Event('a')); return n;", "ok 1")]
    [InlineData("an object", "var x = new EventTarget(), o = { handleEvent: function (e) { this.got = [this === o, e.currentTarget === x] + ''; } }; x.addEventListener('a', o); x.dispatchEvent(new Event('a')); return o.got;", "ok true,true")]
    [InlineData("prevented", "var x = new EventTarget(); x.addEventListener('a', function (e) { e.preventDefault(); }); return [x.dispatchEvent(new Event('a', { cancelable: true })), x.dispatchEvent(new Event('a'))] + '';", "ok false,true")]
    [InlineData("prevented by a passive listener", "var x = new EventTarget(); x.addEventListener('a', function (e) { e.preventDefault(); }, { passive: true }); return x.dispatchEvent(new Event('a', { cancelable: true }));", "ok true")]
    [InlineData("prevented by returnValue", "var x = new EventTarget(), e = new Event('a', { cancelable: true }); x.addEventListener('a', function (e) { e.returnValue = false; }); return [x.dispatchEvent(e), e.defaultPrevented] + '';", "ok false,true")]
    [InlineData("those that capture come first", "var x = new EventTarget(), s = ''; x.addEventListener('a', function () { s += 'b'; }); x.addEventListener('a', function () { s += 'c'; }, true); x.dispatchEvent(new Event('a')); return s;", "ok bc")]
    [InlineData("stopped by one that captures", "var x = new EventTarget(), s = ''; x.addEventListener('a', function () { s += 'b'; }); x.addEventListener('a', function (e) { s += 'c'; e.stopPropagation(); }, true); x.addEventListener('a', function () { s += 'd'; }, true); x.dispatchEvent(new Event('a')); return s;", "ok bcd")]
    [InlineData("stopped at once", "var x = new EventTarget(), s = ''; x.addEventListener('a', function (e) { s += 'b'; e.stopImmediatePropagation(); }); x.addEventListener('a', function () { s += 'c'; }); x.dispatchEvent(new Event('a')); return s;", "ok b")]
    [InlineData("a listener that throws", "var x = new EventTarget(), s = ''; x.addEventListener('a', function () { s += 'b'; throw new Error('x'); }); x.addEventListener('a', function () { s += 'c'; }); var r = x.dispatchEvent(new Event('a')); return s + ' ' + r;", "ok bc true")]
    [InlineData("changes during a dispatch", "var x = new EventTarget(), s = '', f = function () { s += 'f'; }; x.addEventListener('a', function () { s += 'b'; x.removeEventListener('a', f); x.addEventListener('a', function () { s += 'n'; }); }); x.addEventListener('a', f); x.dispatchEvent(new Event('a')); return s;", "ok b")]
    [InlineData("a signal", "var x = new EventTarget(), n = 0, c = new AbortController(); x.addEventListener('a', function () { n++; }, { signal: c.signal }); x.dispatchEvent(new Event('a')); c.abort(); x.dispatchEvent(new Event('a')); x.addEventListener('a', function () { n += 10; }, { signal: c.signal }); x.dispatchEvent(new Event('a')); return n;", "ok 1")]
    [InlineData("nothing to call", "var x = new EventTarget(); x.addEventListener('a', null); x.addEventListener('a', undefined); return x.dispatchEvent(new Event('a'));", "ok true")]
    [InlineData("no such target", "EventTarget.prototype.addEventListener.call({}, 'a', function () { });", "TypeError: Illegal invocation")]
    [InlineData("no such event", "new EventTarget().dispatchEvent({ type: 'a' }.nothing);", "TypeError: Failed to execute 'dispatchEvent' on 'EventTarget': parameter 1 is not of type 'Event'.")]
    [InlineData("no such listener", "new EventTarget().addEventListener('a', 'text');", "TypeError: Failed to execute 'addEventListener' on 'EventTarget': parameter 2 is not of type 'Object'.")]
    [InlineData("too few arguments", "new EventTarget().addEventListener('a');", "TypeError: Failed to execute 'addEventListener' on 'EventTarget': 2 arguments required, but only 1 present.")]
    [InlineData("no such signal", "new EventTarget().addEventListener('a', function () { }, { signal: {} });", "TypeError: Failed to execute 'addEventListener' on 'EventTarget': Failed to read the 'signal' property from 'AddEventListenerOptions': Failed to convert value to 'AbortSignal'.")]
    [InlineData("without new", "EventTarget();", "TypeError: Failed to construct 'EventTarget': Please use the 'new' operator, this DOM object constructor cannot be called as a function.")]
    [InlineData("what it looks like", "var p = EventTarget.prototype; return [Object.prototype.toString.call(new EventTarget()), ['addEventListener', 'dispatchEvent', 'removeEventListener'].every(function (n) { return Object.keys(p).indexOf(n) >= 0; }), p.addEventListener.length, p.removeEventListener.length, p.dispatchEvent.length, p.addEventListener.name, EventTarget.length, Object.keys(new EventTarget()).length, Object.getOwnPropertyDescriptor(globalThis, 'EventTarget').enumerable].join(' ');", "ok [object EventTarget] true 2 2 1 addEventListener 0 0 false")]
    [InlineData("its listeners are its own", "var x = new EventTarget(), n = 0; document.addEventListener('a', function () { n += 10; }); addEventListener('a', function () { n += 100; }); x.addEventListener('a', function () { n++; }); x.dispatchEvent(new Event('a', { bubbles: true })); return n;", "ok 1")]
    public void ItIsATargetLikeAnyOther(string what, string script, string expected)
    {
        Assert.NotEmpty(what);
        Assert.Equal(expected, PageProbe.RunAgainst(
            PageHtml, "https://example.test/",
            "(function () { try { return 'ok ' + String((function () { " + script + " })()); } catch (e) { return e.name + ': ' + e.message; } })()",
            decode: true));
    }
}
