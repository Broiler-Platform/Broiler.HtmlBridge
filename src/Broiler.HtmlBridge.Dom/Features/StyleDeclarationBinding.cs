using System.Collections.Concurrent;
using Broiler.CSS;
using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The CSSOM <c>CSSStyleDeclaration</c> feature binding — the JS style-declaration object in its
/// three flavours: the writable <c>element.style</c>
/// (backed by the element's inline-style map), the writable rule declaration (<c>rule.style</c>, backed
/// by a <see cref="RuleDeclarationStore"/> — the rule in its sheet for a style rule, a plain property map for
/// the declaration blocks that are not written through) and the read-only <c>getComputedStyle</c> result
/// (built from an engine-produced computed map). Each exposes cssText/setProperty/getPropertyValue/removeProperty/
/// cssFloat/length/item/getPropertyPriority/parentRule plus camelCase↔kebab-case bracket access.
/// <para>
/// It is the cleanest kind of slice: pure CSSOM-IDL logic over an inline-style dictionary and the
/// canonical <see cref="Broiler.CSS.CssPropertyNames"/>/<see cref="Broiler.CSS.CssPriority"/> helpers, so
/// — like <see cref="ClassListBinding"/> — it is an <b>internal static class with no host contract</b>
/// beyond <see cref="IInlineStyleHost"/>. The map <em>production</em> (the inline-style store, the
/// engine cascade for computed style) and the invalidation side effects stay in the bridge: callers pass
/// the computed map, an <c>onMutation</c> callback and (for inline declarations) an
/// <c>onPositionAreaInvalidate</c> callback that clears the bridge-instance position-area memo, and the
/// module reaches the shared inline-style store and the "set via JS" bookkeeping through
/// <see cref="IInlineStyleHost"/> (<c>InlineStyle</c>, <c>MarkInlineStylePropSetByJs</c> and its
/// siblings), and parses with the static <c>DomBridge</c> helpers <c>ParseStyle</c>,
/// <c>IsAcceptableInlineValue</c> and <c>ExpandCssShorthands</c>.
/// </para>
/// </summary>
/// <remarks>
/// <para>
/// <b>The two writable declarations are <see cref="IJsExotic"/> handlers rather than engine
/// subclasses.</b> <c>el.style.backgroundColor</c> and <c>el.style["background-color"]</c> address the
/// same CSS property, which no fixed list of members can express, so the declaration used to derive from
/// the engine's own object type and override its lookup protocol. It now declares the hook instead:
/// <see cref="IJsValues.NewExotic"/> takes the handler and the provider owns the protocol. The ordering
/// the subclasses established is the ordering the contract mandates — <b>ordinary properties are
/// consulted first and the handler answers only what they did not</b>, so a CSS property can never
/// shadow <c>setProperty</c> — and a named <em>write</em> is offered to the handler first, which keeps a CSS
/// property from becoming an ordinary one.
/// </para>
/// <para>
/// <b>One widening, deliberate and reported.</b> The old <c>GetValue</c> answered the empty string for
/// <em>any</em> name it did not otherwise resolve, so <c>el.style.notAProperty</c> is <c>""</c> rather
/// than <c>undefined</c> — which is what a page's feature detection reads. Preserving that means
/// <see cref="IJsExotic.TryGetNamed"/> always answers, and the same hook also backs <c>in</c> and
/// <c>Object.getOwnPropertyDescriptor</c>, which the subclass did not override. Those two now answer for
/// any name where they used to answer only for the declaration's own members. The alternative — declining
/// unknown names — would turn every unresolved read into <c>undefined</c>, which is the far more
/// load-bearing of the two. What <c>element.style</c> lists are the properties that are declared.
/// </para>
/// </remarks>
internal static partial class StyleDeclarationBinding
{
    // Names that are JS methods / special properties on a declaration object, not CSS properties.
    private static readonly HashSet<string> NonCssNames = new(StringComparer.Ordinal)
    {
        "setProperty", "getPropertyValue", "removeProperty",
        "cssText", "cssFloat", "length", "parentRule",
        "item", "getPropertyPriority",
    };

    /// <summary>
    /// The CSS property a CSSOM attribute name addresses — <see cref="CssPropertyNames.ToCssPropertyName"/>
    /// plus the <em>webkit-cased attribute</em> of CSSOM §4.2.
    /// </summary>
    /// <remarks>
    /// CSSOM defines two IDL attributes per vendor-prefixed property: the
    /// camel-cased <c>WebkitLineClamp</c> and the webkit-cased
    /// <c>webkitLineClamp</c>, both addressing <c>-webkit-line-clamp</c>. Only the
    /// first falls out of the shared uppercase-to-hyphen rule; the second — the
    /// spelling authors and libraries actually write — came back as
    /// <c>webkit-line-clamp</c>, a property no part of the engine knows, so
    /// <c>el.style.webkitLineClamp = …</c> was accepted and then silently had no
    /// effect. Applied here, at the CSSOM boundary, rather than in the shared
    /// helper: the rule is a property of this IDL surface, and the same helper
    /// converts names on paths where a leading <c>webkit</c> is just a name.
    /// </remarks>
    private static string ToCssPropertyName(string domName)
    {
        if (domName.Length > 6
            && domName.StartsWith("webkit", StringComparison.Ordinal)
            && char.IsUpper(domName[6]))
        {
            return "-" + CssPropertyNames.ToCssPropertyName(domName);
        }

        return CssPropertyNames.ToCssPropertyName(domName);
    }

    private static readonly ConcurrentDictionary<string, bool> KnownProperties = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the engine knows the CSS property <paramref name="property"/>. Any other name may be one that a page keeps
    /// something of its own under, as it can on every object.
    /// </summary>
    private static bool IsKnownProperty(string property)
    {
        if (KnownProperties.ContainsKey(property))
            return true;

        // Every property takes "initial". Only what is known is kept: a page can make up any number of names.
        var isKnown = CSS.Dom.CssStyleEngine.EvaluatesSupportsCondition($"({property}: initial)");
        if (isKnown && !RuleDeclarationEdits.IsCustom(property))
            KnownProperties.TryAdd(property, true);
        return isKnown;
    }

    /// <summary>
    /// The text that a script declares for <paramref name="property"/> with <paramref name="value"/>. That of <c>null</c> is
    /// empty, which takes the declaration away. Answers <see langword="null"/> for what is to change nothing: <c>undefined</c>, a
    /// boolean and <c>NaN</c> are words that next to no property takes (measured in Chromium: 26 of 716, such as
    /// <c>font-family</c>), and the validator does not know that of all of them. A custom property takes any word.
    /// </summary>
    private static string? DeclaredText(IJsRealm realm, string property, JsValue value) =>
        (value.IsUndefined || value.IsBoolean || value.IsNumber && double.IsNaN(value.AsNumber)) && !RuleDeclarationEdits.IsCustom(property)
            ? null
            : realm.ToStringNullAsEmpty(value);

    // -------- element.style (writable, inline-style store) --------

    /// <summary>Builds the writable <c>element.style</c> CSSStyleDeclaration.</summary>
    internal static JsValue BuildInlineDeclaration(IJsRealm realm, IInlineStyleHost host, DomElement element,
        Action? onMutation = null, JsValue parentRule = default,
        Action<DomElement>? onPositionAreaInvalidate = null)
    {
        var style = realm.NewExotic(new InlineDeclaration(realm, host, element, onMutation, onPositionAreaInvalidate));

        realm.DefineAccessor(style, "cssText",
            (in _) => InlineGetCssText(host, element),
            (in call) => InlineSetCssText(host, element, onMutation, in call));

        realm.DefineMethod(style, "setProperty", 2, (in call) => InlineSetProperty(host, element, onMutation, in call));

        realm.DefineMethod(style, "getPropertyValue", 1, (in call) => InlineGetPropertyValue(host, element, in call));

        realm.DefineMethod(style, "removeProperty", 1,
            (in call) => InlineRemoveProperty(host, element, onMutation, in call));

        realm.DefineAccessor(style, "cssFloat",
            (in _) => InlineGetCssFloat(host, element),
            (in call) => InlineSetCssFloat(host, element, onMutation, in call));

        realm.DefineAccessor(style, "length",
            (in _) => JsValue.Number(GetStylePropertyNames(host, element).Count), null);

        realm.DefineMethod(style, "item", 1, (in call) => InlineItem(host, element, in call));

        realm.DefineMethod(style, "getPropertyPriority", 1,
            (in call) => InlineGetPropertyPriority(host, element, in call));

        realm.DefineAccessor(style, "parentRule",
            (in _) => parentRule.IsMissing ? JsValue.Null : parentRule, null);

        return style;
    }

    /// <summary>Builds the writable rule (<c>CSSRule.style</c>) CSSStyleDeclaration over a property map that
    /// lives only on the declaration (<see cref="MapRuleDeclarationStore"/>). Was
    /// <c>DomBridge.BuildStyleObject(styleMap, parentRule)</c>.</summary>
    internal static JsValue BuildRuleDeclaration(IJsRealm realm, Dictionary<string, string> styleMap,
        JsValue parentRule = default) =>
        BuildRuleDeclaration(realm, new MapRuleDeclarationStore(styleMap), parentRule);

    /// <summary>Builds the writable rule (<c>CSSRule.style</c>) CSSStyleDeclaration over
    /// <paramref name="store"/>, which decides whether an edit reaches the rule's sheet. The store is the only
    /// place the declaration keeps a property: a camel-cased attribute write is not also left behind as an
    /// ordinary property (see <see cref="RuleDeclaration.TrySetNamed"/>).</summary>
    internal static JsValue BuildRuleDeclaration(IJsRealm realm, RuleDeclarationStore store,
        JsValue parentRule = default)
    {
        var style = realm.NewExotic(new RuleDeclaration(realm, store));

        realm.DefineAccessor(style, "cssText",
            (in _) => RuleGetCssText(store),
            (in call) => RuleSetCssText(store, in call));

        realm.DefineMethod(style, "setProperty", 2, (in call) => RuleSetProperty(store, in call));

        realm.DefineMethod(style, "getPropertyValue", 1, (in call) => RuleGetPropertyValue(store, in call));

        realm.DefineMethod(style, "removeProperty", 1, (in call) => RuleRemoveProperty(store, in call));

        realm.DefineAccessor(style, "cssFloat",
            (in _) => RuleGetCssFloat(store),
            (in call) => RuleSetCssFloat(store, in call));

        realm.DefineAccessor(style, "length",
            (in _) => JsValue.Number(GetStylePropertyNames(store.Declared).Count), null);

        realm.DefineMethod(style, "item", 1, (in call) => RuleItem(store, in call));

        realm.DefineMethod(style, "getPropertyPriority", 1, (in call) => RuleGetPropertyPriority(store, in call));

        realm.DefineAccessor(style, "parentRule",
            (in _) => parentRule.IsMissing ? JsValue.Null : parentRule, null);

        return style;
    }

    /// <summary>Builds the read-only <c>getComputedStyle</c> declaration from an engine-produced
    /// <paramref name="computed"/> map (the bridge still produces the map). Was the object-construction
    /// half of <c>DomBridge.BuildComputedStyleObject</c>.</summary>
    /// <remarks>
    /// An ordinary object, not an exotic: a computed declaration is a snapshot, so every property it
    /// answers is installed up front and nothing has to complete a lookup. That is what it always was.
    /// </remarks>
    internal static JsValue BuildComputedDeclaration(IJsRealm realm, Dictionary<string, string> computed)
    {
        var propertyNames = computed.Keys.ToList();
        var obj = realm.NewObject();

        // Expose all computed properties as both camelCase and kebab-case
        foreach (var kv in computed)
        {
            var camel = CssPropertyNames.ToDomPropertyName(kv.Key);
            var normalized = CssPriority.Strip(kv.Value);
            realm.DefineValue(obj, kv.Key, JsValue.String(normalized));
            if (camel != kv.Key)
                realm.DefineValue(obj, camel, JsValue.String(normalized));
        }

        // getPropertyValue method (supports both kebab-case and camelCase lookups)
        realm.DefineMethod(obj, "getPropertyValue", 1, (in call) => ComputedGetPropertyValue(computed, in call));
        realm.DefineAccessor(obj, "length", (in _) => JsValue.Number(propertyNames.Count), null);

        realm.DefineMethod(obj, "item", 1, (in call) => ComputedItem(propertyNames, in call));
        realm.DefineMethod(obj, "getPropertyPriority", 1, (in _) => JsValue.String(string.Empty));

        realm.DefineAccessor(obj, "parentRule", (in _) => JsValue.Null, null);

        return obj;
    }

    // -------- declaration lookup handlers --------

    /// <summary>
    /// The <c>element.style</c> named-property hook: a CSS property is read out of the inline-style store and
    /// written to it.
    /// </summary>
    /// <remarks>
    /// The store is the only place that a property is kept in, as for a rule (<see cref="RuleDeclaration"/>). A write
    /// used to leave what was assigned behind as an ordinary property too, and those are read first: it went on to answer
    /// after <c>setProperty()</c>, <c>removeProperty()</c>, <c>cssText</c> or the <c>style</c> attribute had changed the
    /// style, and answered a number for <c>zIndex = 5</c>. A name that is no property of the engine's still is one of the
    /// object's own, as in Chromium.
    /// </remarks>
    private sealed class InlineDeclaration(
        IJsRealm realm,
        IInlineStyleHost host,
        DomElement element,
        Action? onMutation,
        Action<DomElement>? onPositionAreaInvalidate) : IJsExotic
    {
        /// <inheritdoc />
        /// <remarks>
        /// Reached for a name that is not one of the declaration's own members. It always answers — with the
        /// property's value when there is one and the empty string when there is not; see the remarks on
        /// <see cref="StyleDeclarationBinding"/>.
        /// </remarks>
        public bool TryGetNamed(string name, out JsValue value)
        {
            if (!NonCssNames.Contains(name) &&
                TryGetStylePropertyRawValue(host, element, name, out var raw))
            {
                value = JsValue.String(CssPriority.Strip(raw));
                return true;
            }

            value = JsValue.String(string.Empty);
            return true;
        }

        /// <summary>A declaration has no indexed properties — <c>item(i)</c> is the indexed read.</summary>
        public bool TryGetIndex(uint index, out JsValue value)
        {
            value = JsValue.Missing;
            return false;
        }

        /// <inheritdoc />
        /// <remarks>
        /// Declined, and so an ordinary assignment, are the declaration's own members and names that are no CSS
        /// property (<see cref="IsKnownProperty"/>).
        /// </remarks>
        public bool TrySetNamed(string name, JsValue value)
        {
            if (NonCssNames.Contains(name))
                return false;

            // The realm's ToString, not the handle's: an object assigned to a CSS property runs its own
            // toString, and that is the coercion the page observes.
            var kebab = ToCssPropertyName(name);
            var isKnown = IsKnownProperty(kebab);
            if (!SetInlineProperty(host, element, kebab, DeclaredText(realm, kebab, value)))
                return isKnown;

            // Invalidate cached position-area resolution when relevant properties change so offset
            // queries recompute. The memo is a per-bridge-instance table, so the owning bridge threads
            // its clear in via onPositionAreaInvalidate (was a static DomBridge.ClearPositionAreaResolution).
            if (kebab is "position-area" or "position-anchor")
                onPositionAreaInvalidate?.Invoke(element);

            onMutation?.Invoke();
            return isKnown;
        }

        /// <summary>The properties that are declared, so that a loop over the declaration finds them.</summary>
        public IReadOnlyList<string> SupportedNames =>
        [
            .. host.InlineStyleForRead(element).Keys
                .Where(static name => !RuleDeclarationEdits.IsCustom(name) && IsKnownProperty(name))
                .Select(CssPropertyNames.ToDomPropertyName)
        ];

        /// <inheritdoc />
        public uint IndexedLength => 0;
    }

    /// <summary>
    /// Whether <paramref name="value"/>, as a page passed it with no priority of its own, may be written to a rule
    /// declaration's <paramref name="property"/>: valid for the property, and not carrying <c>!important</c>, which
    /// CSSOM takes only as <c>setProperty</c>'s third argument. Accepting it was invisible while every rule
    /// declaration was a detached map; a store that writes through puts it in the sheet as an important
    /// declaration the cascade applies.
    /// </summary>
    private static bool IsRuleValue(string property, string value) =>
        CssPriority.Parse(value).Length == 0 && DomBridgeUtils.IsAcceptableInlineValue(property, value);

    /// <summary>The <c>rule.style</c> named-property hook, over the rule's <see cref="RuleDeclarationStore"/>.</summary>
    private sealed class RuleDeclaration(IJsRealm realm, RuleDeclarationStore store) : IJsExotic
    {
        /// <inheritdoc />
        public bool TryGetNamed(string name, out JsValue value)
        {
            if (!NonCssNames.Contains(name) &&
                TryGetStylePropertyRawValue(store.Declared, name, out var raw))
            {
                value = JsValue.String(CssPriority.Strip(raw));
                return true;
            }

            value = JsValue.String(string.Empty);
            return true;
        }

        /// <inheritdoc />
        public bool TryGetIndex(uint index, out JsValue value)
        {
            value = JsValue.Missing;
            return false;
        }

        /// <inheritdoc />
        /// <remarks>
        /// <para>
        /// <b>Every write to a CSS property is intercepted, the accepted ones included</b>, as in
        /// <see cref="InlineDeclaration.TrySetNamed"/>. Declining after an accepted write would have the value
        /// also land as an ordinary property. Ordinary properties are read before <see cref="TryGetNamed"/>,
        /// so that copy would answer every later read of the attribute. A rule's store is shared by every
        /// declaration of the rule, and changed by <c>setProperty</c>, <c>removeProperty</c> and <c>cssText</c>
        /// as well, so the copy goes stale on the first such edit: <c>a.display = 'flex'; b.display = 'grid'</c>
        /// left <c>a.display</c> answering <c>flex</c> over a cascade applying <c>grid</c>. Intercepting leaves
        /// the store the only answer.
        /// </para>
        /// <para>
        /// <b>What is still declined</b>, and so becomes an ordinary property as on any object: the
        /// declaration's own members, and a name beginning <c>--</c>. CSSOM gives a custom property no
        /// attribute, so <c>style['--myVar'] = v</c> is an expando; handing it to the store instead wrote
        /// <c>--my-var</c>, the name the camel-to-kebab rewrite makes of it, which is a different custom
        /// property the cascade applies.
        /// </para>
        /// <para>
        /// A value carrying <c>!important</c> is ignored like any other invalid one: the attribute setter is
        /// <c>setProperty</c> with no priority, and <c>!important</c> is no part of a property's value.
        /// </para>
        /// </remarks>
        public bool TrySetNamed(string name, JsValue value)
        {
            if (NonCssNames.Contains(name) || RuleDeclarationEdits.IsCustom(name))
                return false;

            var kebab = ToCssPropertyName(name);
            var val = DeclaredText(realm, kebab, value);
            if (val is { Length: 0 })
                store.Remove(kebab);
            else if (val is not null && IsRuleValue(kebab, val))
                store.Set(kebab, val);

            return true;
        }

        /// <inheritdoc />
        public IReadOnlyList<string> SupportedNames => [];

        /// <inheritdoc />
        public uint IndexedLength => 0;
    }

    // -------- shared property-name / raw-value helpers (exclusive to the declaration surface) --------

    private static List<string> GetStylePropertyNames(IReadOnlyDictionary<string, string> style) => [.. style.Keys];

    private static List<string> GetStylePropertyNames(IInlineStyleHost host, DomElement element) => GetStylePropertyNames(host.InlineStyleForRead(element));

    private static Dictionary<string, string> BuildDeclaredInlineStyleMap(IInlineStyleHost host, DomElement element)
    {
        var declared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (DomBridgeUtils.TryGetAttribute(element, "style", out var inlineStyle) &&
            !string.IsNullOrEmpty(inlineStyle))
        {
            foreach (var kv in DomBridgeUtils.ParseStyle(inlineStyle))
                declared[kv.Key] = kv.Value;
        }

        foreach (var property in host.InlineStylePropsSetByJs(element))
        {
            if (host.InlineStyleForRead(element).TryGetValue(property, out var value))
                declared[property] = value;
        }

        return declared;
    }

    private static bool TryGetExpandedInlineStyleRawValue(IInlineStyleHost host, DomElement element, string property, out string value)
    {
        var declared = BuildDeclaredInlineStyleMap(host, element);
        if (declared.Count == 0)
        {
            value = string.Empty;
            return false;
        }

        DomBridgeUtils.ExpandCssShorthands(declared);

        if (declared.TryGetValue(property, out value!))
            return true;

        var camel = CssPropertyNames.ToDomPropertyName(property);
        if (camel != property && declared.TryGetValue(camel, out value!))
            return true;

        var kebab = ToCssPropertyName(property);
        if (kebab != property && declared.TryGetValue(kebab, out value!))
            return true;

        value = string.Empty;
        return false;
    }

    private static bool TryGetStylePropertyRawValue(IReadOnlyDictionary<string, string> style, string property, out string value)
    {
        if (style.TryGetValue(property, out value!))
            return true;

        // A custom property is its exact name: the camel/kebab rewrites below read --myVar as --my-var, a
        // different property, so a rule declaration's getPropertyValue('--myVar') answered --my-var's value
        // once --myVar was gone. (element.style still reaches that rewrite through its shorthand-expanded
        // fallback, TryGetExpandedInlineStyleRawValue.)
        if (RuleDeclarationEdits.IsCustom(property))
        {
            value = string.Empty;
            return false;
        }

        var camel = CssPropertyNames.ToDomPropertyName(property);
        if (camel != property && style.TryGetValue(camel, out value!))
            return true;

        var kebab = ToCssPropertyName(property);
        if (kebab != property && style.TryGetValue(kebab, out value!))
            return true;

        value = string.Empty;
        return false;
    }

    private static bool TryGetStylePropertyRawValue(IInlineStyleHost host, DomElement element, string property, out string value)
    {
        if (TryGetStylePropertyRawValue(host.InlineStyleForRead(element), property, out value!))
            return true;

        return TryGetExpandedInlineStyleRawValue(host, element, property, out value!);
    }
}
