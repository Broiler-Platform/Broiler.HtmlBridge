using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Broiler.JSeal;

// No engine type appears in this file, not even as a weak table's key. OperationsByMap, the
// ConditionalWeakTable that finds a NamedNodeMap's operations, keys on JsValue.ObjectIdentity (see
// IdentityOf): the reference the handle carries, not the struct handle itself.

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// <c>NodeList</c> and <c>HTMLCollection</c> (DOM §4.2.10 and §4.2.10.2), CSSOM's <c>StyleSheetList</c>
/// (§6.1), and the <c>NamedNodeMap</c> and <c>FileList</c> that share their machinery, as real
/// interfaces with real prototypes rather than plain JavaScript arrays.
/// </summary>
/// <remarks>
/// <para>
/// An array is wrong in three separate ways, and the third is the one that silently changes results.
/// With no <c>NodeList</c> or <c>HTMLCollection</c> defined, <c>instanceof</c> is a
/// <c>ReferenceError</c> and <c>childNodes.constructor.name</c> answers <c>"Array"</c>.
/// <c>item()</c> and <c>namedItem()</c> are missing while <c>map</c>, <c>filter</c> and
/// <c>slice</c> are present — the opposite of a browser both ways round, so feature-detecting code
/// branches wrongly in both directions. And <b>an array is a snapshot</b>: <c>childNodes</c> and
/// <c>getElementsByTagName</c> are specified as <em>live</em>, so
/// <c>var kids = el.childNodes; el.appendChild(x); kids.length</c> grows in a browser and would not
/// here. That last one produces a wrong number rather than an error, which is why it can sit under
/// passing tests.
/// </para>
/// <para>
/// <b>Liveness is the whole design.</b> A collection object holds the <em>function</em> that
/// produces its contents, not the contents, and answers <c>length</c> and every index from a fresh
/// call to it — which is what <see cref="DomCollection"/> completes the object's property lookup for.
/// A static collection (<c>querySelectorAll</c>, which the specification defines as static) is the
/// same object over a function that returns a fixed list, so one type serves both and the difference
/// is visible at the call site rather than buried in two classes.
/// </para>
/// <para>
/// <b>The collection is an <see cref="IJsExotic"/> handler rather than an engine subclass.</b> A
/// collection's members are not a fixed list — every integer below <c>length</c> and, for an
/// <c>HTMLCollection</c>, every <c>id</c> and <c>name</c> its members carry — so rather than derive
/// from an engine object type and override its lookup protocol, it declares the hook:
/// <see cref="IJsValues.NewExotic"/> takes the handler and the provider owns the protocol.
/// <b>The ordering the contract mandates</b> — ordinary properties and the prototype chain are
/// consulted first and the handler answers only what they did not — is what keeps a collection
/// containing an element named <c>item</c> from shadowing its own <c>item()</c> method. That rule is
/// written in <see cref="IJsExotic"/> and enforced by the realm.
/// </para>
/// <para>
/// <b>The index materialisation belongs to the provider, because it was never a fact about the
/// DOM.</b> The indices are real own properties rather than intercepted reads, because an array
/// generic asks whether index <c>i</c> is <em>present</em> before reading it and
/// <c>Object.keys</c>/<c>for…in</c>/spread ask the same way — presence, enumeration and retrieval are
/// separate entry points with no single hook between them. Which of those entry points exist, and
/// that they cannot be served by one override, is a property of an engine's property storage. So the
/// handler says only how many indexed elements there are
/// (<see cref="IJsExotic.IndexedLength"/>) and what is at each one, and the provider materialises —
/// growing <em>and</em> shrinking, which matters as much: a live collection whose element was removed
/// must stop offering the index rather than keep a stale wrapper at it.
/// </para>
/// <para>
/// <b>The methods are plain JavaScript on a real prototype.</b> Every one of them is expressible in
/// terms of <c>this.length</c> and <c>this[i]</c>, which the live lookup already answers, so
/// writing them in JavaScript costs nothing and buys the parts that are awkward from C#:
/// <c>Symbol.iterator</c>, the generator-based <c>entries</c>/<c>keys</c>/<c>values</c>, and
/// correct <c>this</c> handling for a method held on the prototype rather than on each instance. It
/// also means <c>NodeList.prototype.item</c> exists and is shared, as Web IDL requires — a page
/// reading it off the prototype finds the same function the instance uses.
/// </para>
/// <para>
/// None of the five is one of the <c>@@hasInstance</c> shims the per-tag <c>HTML*Element</c>
/// interfaces use. Each instance's prototype really is its interface's
/// (<c>NodeList.prototype</c> and so on), so <c>instanceof</c> answers through the chain rather than
/// through a hook.
/// </para>
/// </remarks>
internal static class DomCollectionBinding
{
    /// <summary>
    /// Defines <c>NodeList</c>, <c>HTMLCollection</c>, <c>StyleSheetList</c>, <c>NamedNodeMap</c>,
    /// <c>FileList</c>, <c>PluginArray</c> and <c>MimeTypeArray</c> with their prototype methods,
    /// once per realm beside the other interfaces.
    /// </summary>
    public static void RegisterInterfaces(IJsRealm realm)
    {
        var existing = realm.GetProperty(realm.Global, "PluginArray");
        if (existing.IsObject)
            return;

        realm.EvaluateHostScript("""
            // Not constructible, as in a browser: a collection comes from the DOM, never from `new`.
            function NodeList() { throw new TypeError('Illegal constructor'); }
            function HTMLCollection() { throw new TypeError('Illegal constructor'); }
            // CSSOM §6.1. Not a NodeList and not an HTMLCollection — it holds stylesheet objects
            // rather than nodes — but the same indexed-property interface, so it shares the
            // machinery below and carries only the two members CSSOM gives it.
            function StyleSheetList() { throw new TypeError('Illegal constructor'); }
            // DOM §4.9.1. An element's `attributes`, and the one collection here whose members can
            // mutate the tree — see the host operations installed on its prototype below.
            function NamedNodeMap() { throw new TypeError('Illegal constructor'); }
            // File API §3.2. `<input type=file>.files`, and nothing else — which is why it is here
            // rather than with Blob and File: it is an indexed collection, and this is where the
            // indexed-collection machinery lives.
            function FileList() { throw new TypeError('Illegal constructor'); }
            // HTML §2.6.3. A select's `options`: an HTMLCollection that can also change the select -- a
            // settable length, selectedIndex, add(), remove() and an indexed setter. Its members are host
            // functions on this prototype (RegisterOptionsCollectionOperations), which inherits
            // HTMLCollection's. Chromium's message, measured.
            function HTMLOptionsCollection() { throw new TypeError("Failed to construct 'HTMLOptionsCollection': Illegal constructor"); }
            // HTML §8.9.1.5. PluginArray and MimeTypeArray, and their element interfaces Plugin and MimeType.
            function PluginArray() { throw new TypeError('Illegal constructor'); }
            function MimeTypeArray() { throw new TypeError('Illegal constructor'); }
            function Plugin() { throw new TypeError('Illegal constructor'); }
            function MimeType() { throw new TypeError('Illegal constructor'); }

            (function () {
                // Every method here is written against `this.length` and `this[i]` only. The host
                // answers both from the collection's live contents, so a method defined once on the
                // prototype is correct for a live and a static collection alike, and needs to know
                // which it is holding no more than a caller does.
                // Enumerable, which is what Web IDL says of an interface's members and what a
                // browser has: `for (var k in el.childNodes)` yields `item`, `forEach` and the rest
                // beside the indices. They were non-enumerable here, so it yielded only indices.
                function define(target, name, value) {
                    Object.defineProperty(target, name, {
                        value: value, writable: true, enumerable: true, configurable: true
                    });
                }

                function item(index) {
                    // Out of range is null, not undefined — the two are distinguishable and DOM
                    // §4.2.10 specifies null.
                    var i = index >>> 0;
                    return i < this.length ? this[i] : null;
                }

                function forEach(callback, thisArg) {
                    if (typeof callback !== 'function')
                        throw new TypeError('Failed to execute forEach: the callback is not a function.');
                    // `this.length` is re-read each step: a callback that mutates the tree changes a
                    // live collection underneath the walk, and the specification's iteration order
                    // is over the collection as it is, not as it was.
                    for (var i = 0; i < this.length; i++)
                        callback.call(thisArg, this[i], i, this);
                }

                function values() {
                    var list = this, i = 0;
                    return makeIterator(function () {
                        return i < list.length ? { value: list[i++], done: false } : { value: undefined, done: true };
                    });
                }

                function keys() {
                    var list = this, i = 0;
                    return makeIterator(function () {
                        return i < list.length ? { value: i++, done: false } : { value: undefined, done: true };
                    });
                }

                function entries() {
                    var list = this, i = 0;
                    return makeIterator(function () {
                        if (i >= list.length) return { value: undefined, done: true };
                        var pair = [i, list[i]];
                        i++;
                        return { value: pair, done: false };
                    });
                }

                // A hand-rolled iterator rather than a generator, so this does not depend on
                // generator support in the host to hand back something `for...of` and spread accept.
                function makeIterator(next) {
                    var iterator = { next: next };
                    iterator[Symbol.iterator] = function () { return this; };
                    return iterator;
                }

                [NodeList, HTMLCollection, StyleSheetList, NamedNodeMap, FileList, PluginArray, MimeTypeArray].forEach(function (ctor) {
                    define(ctor.prototype, 'item', item);
                    define(ctor.prototype, Symbol.iterator, values);
                    // Web IDL's class string: Object.prototype.toString.call(select.options) is
                    // "[object HTMLCollection]" and of input.files "[object FileList]", as in a browser,
                    // where it was "[object Object]". Not writable, not enumerable, configurable.
                    Object.defineProperty(ctor.prototype, Symbol.toStringTag, {
                        value: ctor.name, writable: false, enumerable: false, configurable: true
                    });
                });

                // An HTMLOptionsCollection is an HTMLCollection: item, namedItem and the iterator come
                // from there; its class string is its own.
                Object.setPrototypeOf(HTMLOptionsCollection.prototype, HTMLCollection.prototype);
                Object.defineProperty(HTMLOptionsCollection.prototype, Symbol.toStringTag, {
                    value: 'HTMLOptionsCollection', writable: false, enumerable: false, configurable: true
                });

                // HTMLCollection, PluginArray, MimeTypeArray and Plugin provide namedItem.
                [HTMLCollection, PluginArray, MimeTypeArray, Plugin].forEach(function (ctor) {
                    define(ctor.prototype, 'namedItem', function (name) {
                        var value = this[String(name)];
                        return value === undefined ? null : value;
                    });
                });

                // PluginArray.prototype.refresh() (HTML §8.9.1.5).
                define(PluginArray.prototype, 'refresh', function () {});

                // Plugin and MimeType element interfaces (HTML §8.9.1.5).
                [Plugin, MimeType].forEach(function (ctor) {
                    Object.defineProperty(ctor.prototype, Symbol.toStringTag, {
                        value: ctor.name, writable: false, enumerable: false, configurable: true
                    });
                });
                define(Plugin.prototype, 'item', item);
                define(Plugin.prototype, Symbol.iterator, values);

                function defineGetter(target, name, fn) {
                    Object.defineProperty(target, name, {
                        get: fn, enumerable: true, configurable: true
                    });
                }

                defineGetter(Plugin.prototype, 'name', function () { return (this && this.name) || ''; });
                defineGetter(Plugin.prototype, 'description', function () { return (this && this.description) || ''; });
                defineGetter(Plugin.prototype, 'filename', function () { return (this && this.filename) || ''; });
                defineGetter(Plugin.prototype, 'length', function () { return (this && this.length) || 0; });

                defineGetter(MimeType.prototype, 'type', function () { return (this && this.type) || ''; });
                defineGetter(MimeType.prototype, 'description', function () { return (this && this.description) || ''; });
                defineGetter(MimeType.prototype, 'suffixes', function () { return (this && this.suffixes) || ''; });
                defineGetter(MimeType.prototype, 'enabledPlugin', function () { return (this && this.enabledPlugin) || null; });

                // NamedNodeMap's members all come from C# (see NamedNodeMapOperations): even
                // getNamedItem cannot be written as `this[name]` the way HTMLCollection's namedItem
                // is, because an interface member wins the property lookup over a named one — an
                // element carrying `length="x"` has `attributes.length === 3`, while
                // `getNamedItem('length')` must still hand back the attribute. Measured.

                // NodeList is iterable and HTMLCollection is NOT (DOM §4.2.10.2 declares no
                // iterable<> on it), so only NodeList gets the iteration helpers. HTMLCollection
                // keeps Symbol.iterator above because a browser's does too — it comes from the
                // indexed-property support, not from an iterable declaration — but a page that
                // calls htmlCollection.forEach gets the TypeError a browser gives it rather than a
                // convenience this engine invented.
                define(NodeList.prototype, 'forEach', forEach);
                define(NodeList.prototype, 'entries', entries);
                define(NodeList.prototype, 'keys', keys);
                define(NodeList.prototype, 'values', values);
            })();
            """, "interfaces:dom-collections");
    }

    /// <summary>
    /// A <c>NodeList</c> over <paramref name="contents"/>. Pass a function that recomputes for a
    /// live list (<c>childNodes</c>), or one that returns a fixed list for a static one
    /// (<c>querySelectorAll</c>, which DOM §4.2.6 defines as static).
    /// </summary>
    public static JsValue NodeList(IJsRealm realm, Func<List<JsValue>> contents) =>
        Create(realm, "NodeList", contents, namedLookup: null);

    /// <summary>
    /// An <c>HTMLCollection</c> over <paramref name="contents"/>, always live — every collection
    /// specified to be an <c>HTMLCollection</c> is. <paramref name="namedLookup"/> answers the named
    /// getter; it is given the requested name and returns the matching element or
    /// <see langword="null"/>.
    /// </summary>
    public static JsValue HtmlCollection(
        IJsRealm realm, Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup = null) =>
        Create(realm, "HTMLCollection", contents, namedLookup);

    /// <summary>
    /// A select's <c>options</c> (HTML §2.6.3): an <c>HTMLOptionsCollection</c>, live over
    /// <paramref name="contents"/>, whose prototype's <c>length</c>, <c>selectedIndex</c>, <c>add</c> and
    /// <c>remove</c> act on the select through <paramref name="operations"/>, as its indexed setter does.
    /// </summary>
    /// <remarks>
    /// It was an <c>HTMLCollection</c> with a named setter for <c>options.length = n</c>, and with
    /// <c>add</c>, <c>remove</c> and <c>selectedIndex</c> as own properties. With the members on the
    /// prototype an assignment to <c>length</c> reaches its setter by the ordinary lookup, and the own
    /// property names are the indices alone, as in Chromium.
    /// </remarks>
    public static JsValue HtmlOptionsCollection(
        IJsRealm realm, Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup, OptionsCollectionOperations operations)
    {
        var collection = Create(realm, "HTMLOptionsCollection", new IndexedSettableCollection(contents, namedLookup, operations.SetIndex));
        OptionsByCollection.Add(IdentityOf(collection), operations);
        return collection;
    }

    /// <summary>
    /// A <c>StyleSheetList</c> over <paramref name="contents"/> (CSSOM §6.1) — <c>document.styleSheets</c>
    /// and nothing else. Live, and with no named getter: CSSOM declares neither <c>namedItem</c> nor
    /// supported property names on it.
    /// </summary>
    public static JsValue StyleSheetList(IJsRealm realm, Func<List<JsValue>> contents) =>
        Create(realm, "StyleSheetList", contents, namedLookup: null);

    /// <summary>
    /// A <c>FileList</c> over <paramref name="contents"/> (File API §3.2) — a file input's
    /// <c>files</c> and nothing else.
    /// </summary>
    /// <remarks>
    /// Broiler has no file selection, so the list a file input reports is always empty — which is
    /// exactly what a browser reports for an input the user has not touched. The collection is live
    /// over its contents function regardless, so the day a selection exists it needs no second shape.
    /// </remarks>
    public static JsValue FileList(IJsRealm realm, Func<List<JsValue>> contents) =>
        Create(realm, "FileList", contents, namedLookup: null);

    /// <summary>
    /// A <c>PluginArray</c> over <paramref name="contents"/> (HTML §8.9.1.5).
    /// </summary>
    public static JsValue PluginArray(
        IJsRealm realm, Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup = null) =>
        Create(realm, "PluginArray", contents, namedLookup);

    /// <summary>
    /// A <c>MimeTypeArray</c> over <paramref name="contents"/> (HTML §8.9.1.5).
    /// </summary>
    public static JsValue MimeTypeArray(
        IJsRealm realm, Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup = null) =>
        Create(realm, "MimeTypeArray", contents, namedLookup);

    private static JsValue Create(
        IJsRealm realm, string interfaceName, Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup) =>
        Create(realm, interfaceName, new DomCollection(contents, namedLookup));

    private static JsValue Create(IJsRealm realm, string interfaceName, DomCollection handler)
    {
        RegisterInterfaces(realm);
        handler.IsCountedBeforeNames = CountingRealms.GetValue(realm, static asked => new CountingRealm(asked)).CountsBeforeNames;
        var collection = realm.NewExotic(handler);

        // A realm that does not yet hold the interface constructors leaves the collection
        // prototype-less rather than failing: it still answers length, the indices and the named
        // lookups the handler serves, and only the shared methods are missing.
        var constructor = realm.GetProperty(realm.Global, interfaceName);
        if (constructor.IsObject)
        {
            var prototype = realm.GetProperty(constructor, "prototype");
            if (prototype.IsObject)
                realm.SetPrototype(collection, prototype);
        }

        return collection;
    }

    private static readonly ConditionalWeakTable<IJsRealm, CountingRealm> CountingRealms = [];

    /// <summary>
    /// Whether a realm asks an object how many indices it has each time before it asks it for a name, tried with one that
    /// has none.
    /// </summary>
    /// <remarks>
    /// <see cref="IJsExotic"/> leaves it open. Broiler.JS does, before whatever it reads, and a page reads <c>length</c> in
    /// every round of a loop: a second walk of the tree for it made such loops half as slow again. Broiler.VM asks for what it
    /// needs and nothing else.
    /// </remarks>
    private sealed class CountingRealm : IJsExotic
    {
        private bool _counted;

        public CountingRealm(IJsRealm realm) => realm.GetProperty(realm.NewExotic(this), "length");

        public bool CountsBeforeNames { get; private set; }

        public uint IndexedLength
        {
            get
            {
                _counted = true;
                return 0;
            }
        }

        public bool TryGetNamed(string name, out JsValue value)
        {
            CountsBeforeNames = _counted;
            value = JsValue.Number(0);
            return true;
        }

        public bool TryGetIndex(uint index, out JsValue value)
        {
            value = JsValue.Undefined;
            return false;
        }

        public bool TrySetNamed(string name, JsValue value) => false;

        public IReadOnlyList<string> SupportedNames => [];
    }

    /// <summary>
    /// The lookup a collection object completes for itself: its live <c>length</c>, its indexed
    /// elements, and — for an <c>HTMLCollection</c> — the named getter DOM §4.2.10.2 gives it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>What is <em>not</em> here is the ordering.</b> The class this replaces called the engine's
    /// base lookup before its own on every path, and said so in a comment; the realm does that now,
    /// for every handler, because <see cref="IJsExotic"/> states it. The consequence is the one worth
    /// restating: a collection holding an element whose <c>id</c> is <c>item</c> still has its
    /// <c>item()</c> method, because the prototype answers before this does.
    /// </para>
    /// <para>
    /// <b><c>length</c> is answered rather than installed</b>, so it stays off <c>Object.keys</c>,
    /// out of <c>for…in</c> and out of <c>Object.getOwnPropertyNames</c> — a browser's is an accessor
    /// on the prototype, not an own property, and the difference is observable exactly there. It is
    /// answered before the named lookup is consulted, so a member named
    /// <c>length</c> cannot displace the count.
    /// </para>
    /// </remarks>
    private class DomCollection(Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup) : IJsExotic
    {
        /// <summary>
        /// The contents as of the last <see cref="IndexedLength"/> ask.
        /// </summary>
        /// <remarks>
        /// <b>One walk of the tree per property access, which is what the subclass cost too.</b>
        /// <see cref="IJsExotic.IndexedLength"/> is documented as being asked immediately before the
        /// indices are used, and the provider does exactly that — every read entry point synchronises
        /// first, and synchronising begins by asking for the length. So the list that answer was
        /// computed from is the list the indices and <c>length</c> are then read out of, and a
        /// collection over a whole-document walk is walked once per access rather than once per
        /// element. Nothing runs between the two: the realm is single-threaded and no page script can
        /// interleave with a single property lookup.
        /// </remarks>
        private List<JsValue>? _contents;

        /// <summary>
        /// Whether that holds for a name, too (<see cref="CountingRealm"/>). Otherwise the last ask can be from before a
        /// change, and <c>length</c> walks for itself.
        /// </summary>
        public bool IsCountedBeforeNames { get; set; }

        /// <inheritdoc />
        public uint IndexedLength
        {
            get
            {
                _contents = contents();
                return (uint)_contents.Count;
            }
        }

        /// <inheritdoc />
        public bool TryGetIndex(uint index, out JsValue value)
        {
            var items = _contents ??= contents();
            if (index < (uint)items.Count)
            {
                value = items[(int)index];
                return true;
            }

            // Past the end declines, so the read falls through to the ordinary miss — undefined,
            // which is what an out-of-range index must answer.
            value = JsValue.Undefined;
            return false;
        }

        /// <inheritdoc />
        public bool TryGetNamed(string name, out JsValue value)
        {
            if (name == "length")
            {
                value = JsValue.Number((IsCountedBeforeNames && _contents is { } counted ? counted : contents()).Count);
                return true;
            }

            if (namedLookup?.Invoke(name) is { } named)
            {
                value = named;
                return true;
            }

            value = JsValue.Undefined;
            return false;
        }

        /// <summary>None: a collection has no named setter, so an assignment to a name is an ordinary one.</summary>
        public bool TrySetNamed(string name, JsValue value) => false;

        /// <summary>
        /// None. A collection's names were never enumerable — the subclass supplied no keys of its
        /// own, so <c>Object.keys(document.forms)</c> is the indices and nothing else — and adding
        /// the supported names here would be browser-correct and a behaviour change rather than a
        /// refactor.
        /// </summary>
        public IReadOnlyList<string> SupportedNames => [];
    }

    /// <summary>
    /// A collection with WebIDL's indexed setter -- an <c>HTMLOptionsCollection</c>, where
    /// <c>options[i] = option</c> replaces, appends or (with <c>null</c>) removes an option. Declaring
    /// <see cref="IJsExoticIndexedSet"/> is what has a provider mint it able to take the write.
    /// </summary>
    private sealed class IndexedSettableCollection(
        Func<List<JsValue>> contents, Func<string, JsValue?>? namedLookup, Func<uint, JsValue, bool> setIndex)
        : DomCollection(contents, namedLookup), IJsExoticIndexedSet
    {
        public bool TrySetIndex(uint index, JsValue value) => setIndex(index, value);
    }

    /// <summary>
    /// What a select's <c>options</c> does to its select: the members of <c>HTMLOptionsCollection</c>'s
    /// prototype, found from their receiver, and the collection's indexed setter.
    /// </summary>
    internal sealed class OptionsCollectionOperations
    {
        public required JsNativeFunction GetLength { get; init; }
        public required JsNativeFunction SetLength { get; init; }
        public required JsNativeFunction GetSelectedIndex { get; init; }
        public required JsNativeFunction SetSelectedIndex { get; init; }
        public required JsNativeFunction Add { get; init; }
        public required JsNativeFunction Remove { get; init; }

        /// <summary>The indexed setter: <c>options[index] = value</c>. Answers whether it took the write.</summary>
        public required Func<uint, JsValue, bool> SetIndex { get; init; }
    }

    /// <summary>Which select each live <c>options</c> belongs to, for its prototype's members; weak, as <see cref="OperationsByMap"/> is.</summary>
    private static readonly ConditionalWeakTable<object, OptionsCollectionOperations> OptionsByCollection = new();

    /// <summary>
    /// Installs <c>HTMLOptionsCollection</c>'s members on its prototype: <c>length</c> and
    /// <c>selectedIndex</c>, accessors, and <c>add</c> and <c>remove</c>, as Chromium has them (measured --
    /// enumerable and configurable, <c>length</c> settable). Called once per
    /// realm, after <see cref="RegisterInterfaces"/>.
    /// </summary>
    public static void RegisterOptionsCollectionOperations(IJsRealm realm)
    {
        var constructor = realm.GetProperty(realm.Global, "HTMLOptionsCollection");
        if (!constructor.IsObject)
            return;

        var prototype = realm.GetProperty(constructor, "prototype");
        if (!prototype.IsObject)
            return;

        realm.DefineAccessor(prototype, "length",
            Member("length", static operations => operations.GetLength),
            Member("length", static operations => operations.SetLength));
        realm.DefineAccessor(prototype, "selectedIndex",
            Member("selectedIndex", static operations => operations.GetSelectedIndex),
            Member("selectedIndex", static operations => operations.SetSelectedIndex));
        realm.DefineValue(prototype, "add", realm.NewMethod("add", Member("add", static operations => operations.Add), 1));
        realm.DefineValue(prototype, "remove", realm.NewMethod("remove", Member("remove", static operations => operations.Remove), 1));

        static JsNativeFunction Member(string name, Func<OptionsCollectionOperations, JsNativeFunction> pick) =>
            (in JsCall call) =>
            {
                if (!call.This.IsObject || !OptionsByCollection.TryGetValue(IdentityOf(call.This), out var operations))
                {
                    throw call.Realm.Error(
                        JsErrorKind.TypeError, $"Failed to execute '{name}' on 'HTMLOptionsCollection': Illegal invocation.");
                }

                return pick(operations)(in call);
            };
    }

    /// <summary>
    /// A <c>NamedNodeMap</c> over <paramref name="contents"/> (DOM §4.9.1) — an element's
    /// <c>attributes</c> and nothing else. Live, with the qualified-name getter the interface
    /// declares.
    /// </summary>
    /// <remarks>
    /// The members that mutate, or that need the owning element rather than the collection, cannot
    /// be written against <c>this.length</c> and <c>this[i]</c> the way every other method here is,
    /// so they are host functions rather than JavaScript. They still live on the
    /// <em>prototype</em>, shared, as Web IDL requires: each reads its element back from
    /// <paramref name="operations"/> keyed on the receiver, so no per-instance slot appears on the
    /// object and <c>Object.getOwnPropertyNames(el.attributes)</c> stays the indices alone.
    /// </remarks>
    public static JsValue NamedNodeMap(
        IJsRealm realm,
        Func<List<JsValue>> contents,
        Func<string, JsValue?> namedLookup,
        NamedNodeMapOperations operations)
    {
        var map = Create(realm, "NamedNodeMap", contents, namedLookup);
        // Keyed on the reference the handle carries. A ConditionalWeakTable needs a reference key
        // and a JsValue is a struct - but the struct is not the key, and JsValue.ObjectIdentity is
        // the reference a provider already has to make canonical per object.
        OperationsByMap.Add(IdentityOf(map), operations);
        return map;
    }

    /// <summary>The element-dependent members of <c>NamedNodeMap</c>, supplied by the attribute
    /// binding, which owns the attribute write path.</summary>
    internal sealed class NamedNodeMapOperations
    {
        public required JsNativeFunction GetNamedItem { get; init; }
        public required JsNativeFunction GetNamedItemNS { get; init; }
        public required JsNativeFunction SetNamedItem { get; init; }
        public required JsNativeFunction SetNamedItemNS { get; init; }
        public required JsNativeFunction RemoveNamedItem { get; init; }
        public required JsNativeFunction RemoveNamedItemNS { get; init; }
    }

    /// <summary>
    /// Which element each live <c>NamedNodeMap</c> belongs to, so a prototype method can find it from
    /// its receiver. A weak table, so a map that a page has dropped does not pin its element.
    /// </summary>
    private static readonly ConditionalWeakTable<object, NamedNodeMapOperations> OperationsByMap = new();

    /// <summary>
    /// The identity a weak per-object registry keys on: the reference the handle carries.
    /// </summary>
    /// <remarks>
    /// See <see cref="Runtime.JsObjectRegistry"/> for why the reference the handle carries, and
    /// not the <see cref="JsValue"/> struct itself, is the weak-table key.
    /// </remarks>
    private static object IdentityOf(JsValue value) =>
        value.ObjectIdentity ?? throw new InvalidOperationException(
            "a per-object registry was keyed on a handle that is not an object");

    /// <summary>
    /// Installs the six host-backed <c>NamedNodeMap</c> methods on the interface prototype. Called
    /// once per realm, after the interface registration above has defined the interface.
    /// </summary>
    /// <remarks>
    /// Each looks its operations up from the receiver, so calling one on something that is not a
    /// <c>NamedNodeMap</c> is a <c>TypeError</c> rather than a silent wrong answer — which is what a
    /// browser gives for an illegal invocation.
    /// <para>
    /// <b>That <c>TypeError</c> is now a real one, and it is this migration's single behaviour
    /// change.</b> The engine-framed version threw a bare <em>string</em> whose text began with
    /// <c>TypeError:</c>, so a page's <c>catch (e)</c> saw <c>typeof e === 'string'</c> with no
    /// <c>name</c> and no <c>message</c>. JSEAL has no "throw this value" — <see cref="IJsCalls.Error"/>
    /// mints against the realm's intrinsic constructor — so the string cannot be reproduced, and the
    /// nearest expressible thing is also what a browser throws. The message text is carried over with
    /// the redundant prefix dropped, which is where the constructor now puts it.
    /// </para>
    /// </remarks>
    public static void RegisterNamedNodeMapOperations(IJsRealm realm)
    {
        var constructor = realm.GetProperty(realm.Global, "NamedNodeMap");
        if (!constructor.IsObject)
            return;

        var prototype = realm.GetProperty(constructor, "prototype");
        if (!prototype.IsObject)
            return;

        Install("getNamedItem", 1, static operations => operations.GetNamedItem);
        Install("getNamedItemNS", 2, static operations => operations.GetNamedItemNS);
        Install("setNamedItem", 1, static operations => operations.SetNamedItem);
        Install("setNamedItemNS", 1, static operations => operations.SetNamedItemNS);
        Install("removeNamedItem", 1, static operations => operations.RemoveNamedItem);
        Install("removeNamedItemNS", 2, static operations => operations.RemoveNamedItemNS);

        void Install(string name, int length, Func<NamedNodeMapOperations, JsNativeFunction> pick) =>
            realm.DefineValue(
                prototype,
                name,
                realm.NewMethod(
                    name,
                    (in call) =>
                    {
                        if (!call.This.IsObject ||
                            !OperationsByMap.TryGetValue(IdentityOf(call.This), out var operations))
                        {
                            throw call.Realm.Error(
                                JsErrorKind.TypeError,
                                $"Failed to execute '{name}' on 'NamedNodeMap': Illegal invocation.");
                        }

                        return pick(operations)(in call);
                    },
                    length));
    }
}
