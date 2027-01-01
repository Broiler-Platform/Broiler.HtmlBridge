// EventTarget (DOM §2.7). It is the bridge's on every engine: one that is ECMAScript alone has none, and the
// one that Broiler.JS brings takes no events but its own, which the bridge's Event is not.
//
// In a page the host puts methods of its own over the three here (DomBridge/Events.cs). Those take what the
// bridge owns -- nodes, documents and windows -- and hand everything else on: new EventTarget(), and an object
// of a class that extends it. Such a target has no parent, so an event is only ever at it.
(function () {
    'use strict';

    var defineProperty = Object.defineProperty, apply = Reflect.apply;

    // By target, its listeners in the order they were added. A dispatch goes through a copy of them, in which
    // one that has been removed since says so.
    var targets = new WeakMap();

    var EventTarget = function EventTarget() {
        if (!new.target)
            throw new TypeError("Failed to construct 'EventTarget': Please use the 'new' operator, this DOM object constructor cannot be called as a function.");
        targets.set(this, []);
    };
    defineProperty(EventTarget, 'prototype', { writable: false });

    function listenersOf(target) {
        var listeners = targets.get(target);
        if (!listeners)
            throw new TypeError('Illegal invocation');
        return listeners;
    }

    function failedToExecute(method) {
        return "Failed to execute '" + method + "' on 'EventTarget': ";
    }

    function requireArguments(method, given, required) {
        if (given < required)
            throw new TypeError(failedToExecute(method) + required + (required === 1 ? ' argument' : ' arguments') + ' required, but only ' + given + ' present.');
    }

    function isObject(value) {
        return value !== null && (typeof value === 'object' || typeof value === 'function');
    }

    function captures(options) {
        return !!(isObject(options) ? options.capture : options);
    }

    function remove(listeners, listener) {
        listener.removed = true;
        var index = listeners.indexOf(listener);
        if (index >= 0)
            listeners.splice(index, 1);
    }

    function invoke(callback, target, event) {
        if (typeof callback === 'function')
            return apply(callback, target, [event]);
        var handleEvent = callback.handleEvent;
        if (typeof handleEvent !== 'function')
            throw new TypeError("'handleEvent' property of event listener should be callable.");
        return apply(handleEvent, callback, [event]);
    }

    // The event's members are its own, as in the host's dispatch (Features/MessagingBinding.EventTarget.cs),
    // and in the same order.
    function dispatch(target, event) {
        var type = `${event.type}`, listeners = listenersOf(target), stopped = false, stoppedAtOnce = false, passive = false, over = false;

        function define(name, value) {
            defineProperty(event, name, { value: value, writable: true, enumerable: true, configurable: true });
        }

        function cancel() {
            if (!passive && event.cancelable)
                event.defaultPrevented = true;
        }

        define('target', target);
        event.srcElement = target;
        define('currentTarget', target);
        define('eventPhase', 2);
        event.defaultPrevented = !!event.defaultPrevented;
        define('stopPropagation', function stopPropagation() { stopped = true; });
        define('stopImmediatePropagation', function stopImmediatePropagation() { stopped = stoppedAtOnce = true; });
        define('preventDefault', function preventDefault() { cancel(); });
        defineProperty(event, 'cancelBubble', {
            get: function () { return stopped; },
            set: function (value) { if (value) stopped = true; },
            enumerable: true, configurable: true
        });
        defineProperty(event, 'returnValue', {
            get: function () { return !event.defaultPrevented; },
            set: function (value) { if (!value) cancel(); },
            enumerable: true, configurable: true
        });
        define('composedPath', function composedPath() { return over ? [] : [target]; });

        // In the order they were added, those that capture among the others, and stopPropagation stops none:
        // Chromium's answer for a target that is no node, where the specification has the capturing ones first.
        listeners.slice().forEach(function (listener) {
            if (stoppedAtOnce || listener.removed || listener.type !== type)
                return;
            if (listener.once)
                remove(listeners, listener);
            passive = listener.passive;
            try {
                invoke(listener.callback, target, event);
            } catch (error) {
                // It is no business of the script that dispatches the event, nor of the listeners after it.
                setTimeout(function () { throw error; }, 0);
            } finally {
                passive = false;
            }
        });

        over = true;
        event.currentTarget = null;
        event.eventPhase = 0;
        return !event.defaultPrevented;
    }

    var operations = {
        addEventListener(type, callback) {
            var listeners = listenersOf(this);
            requireArguments('addEventListener', arguments.length, 2);
            type = `${type}`;
            if (!isObject(callback) && callback !== null && callback !== undefined)
                throw new TypeError(failedToExecute('addEventListener') + "parameter 2 is not of type 'Object'.");

            var options = arguments[2], capture = captures(options), given = isObject(options) ? options : {};
            var listener = { type: type, callback: callback, capture: capture, once: !!given.once, passive: !!given.passive, removed: false };
            var signal = given.signal;
            if (signal !== undefined && !(typeof AbortSignal === 'function' && signal instanceof AbortSignal))
                throw new TypeError(failedToExecute('addEventListener') + "Failed to read the 'signal' property from 'AddEventListenerOptions': Failed to convert value to 'AbortSignal'.");
            if (!callback || (signal && signal.aborted))
                return;
            if (listeners.some(function (other) { return other.type === type && other.callback === callback && other.capture === capture; }))
                return;

            listeners.push(listener);
            if (signal)
                signal.addEventListener('abort', function () { remove(listeners, listener); });
        },

        removeEventListener(type, callback) {
            var listeners = listenersOf(this);
            requireArguments('removeEventListener', arguments.length, 2);
            type = `${type}`;
            var capture = captures(arguments[2]);
            var listener = listeners.find(function (other) { return other.type === type && other.callback === callback && other.capture === capture; });
            if (listener)
                remove(listeners, listener);
        },

        dispatchEvent(event) {
            listenersOf(this);
            requireArguments('dispatchEvent', arguments.length, 1);
            if (event === null || typeof event !== 'object')
                throw new TypeError(failedToExecute('dispatchEvent') + "parameter 1 is not of type 'Event'.");
            return dispatch(this, event);
        }
    };

    Object.keys(operations).forEach(function (name) {
        defineProperty(EventTarget.prototype, name, { value: operations[name], writable: true, enumerable: true, configurable: true });
    });
    defineProperty(EventTarget.prototype, Symbol.toStringTag, { value: 'EventTarget', configurable: true });
    defineProperty(globalThis, 'EventTarget', { value: EventTarget, writable: true, configurable: true });
})();
