using Broiler.CSS;
using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// <see cref="StyleDeclarationBinding"/> — the per-method CSSSStyleDeclaration callbacks, in three
/// families: <c>Inline*</c> (the writable <c>element.style</c>, over the inline-style store),
/// <c>Rule*</c> (the writable rule declaration, over a <see cref="RuleDeclarationStore"/>) and <c>Computed*</c> (the read-only
/// getComputedStyle result).
/// </summary>
/// <remarks>
/// The JavaScript vocabulary is JSEAL's: each callback reads its arguments off the
/// <see cref="JsCall"/> frame and coerces them through the frame's realm, so a string argument runs
/// the ECMAScript <c>ToString</c>/<c>ToNumber</c> a page observes. A callback that reads no argument
/// takes no frame at all.
/// </remarks>
internal static partial class StyleDeclarationBinding
{
    // -------- element.style (writable, inline-style store) --------

    private static JsValue InlineGetCssText(IInlineStyleHost host, DomElement element)
    {
        var parts = host.InlineStyleForRead(element).Select(kv => $"{kv.Key}: {kv.Value}");
        var text = string.Join("; ", parts);
        return JsValue.String(text.Length > 0 ? text + ";" : text);
    }

    /// <summary>Sets <c>style.cssText</c>, for the assignment to <c>element.style</c> as well, which forwards to it.</summary>
    internal static JsValue InlineSetCssText(IInlineStyleHost host, DomElement element, Action? onMutation, in JsCall call)
    {
        host.InlineStyle(element).Clear();
        host.ClearInlineStylePropsSetByJs(element);
        if (call.Length > 0)
        {
            foreach (var kv in DomBridgeUtils.ParseStyle(call.Realm.ToJsString(call[0]), reportDrops: true))
            {
                host.InlineStyle(element)[kv.Key] = kv.Value;
                host.MarkInlineStylePropSetByJs(element, kv.Key);
            }
        }

        // The element has the attribute from here on, even if it declares nothing: style = '' leaves style="".
        if (!DomBridgeUtils.HasAttr(element, "style"))
            DomBridgeUtils.SetAttr(element, "style", string.Empty);

        onMutation?.Invoke();
        return JsValue.Undefined;
    }

    /// <summary>
    /// Declares <paramref name="value"/> for <paramref name="property"/> (<see cref="DeclaredText"/>). The empty string takes
    /// the declaration away, and a value that is not valid is ignored, as CSSOM has it. Answers whether it was not.
    /// </summary>
    private static bool SetInlineProperty(IInlineStyleHost host, DomElement element, string property, string? value)
    {
        if (value is null)
            return false;

        if (value.Length == 0)
        {
            host.InlineStyle(element).Remove(property);
            host.UnmarkInlineStylePropSetByJs(element, property);
            return true;
        }

        if (!DomBridgeUtils.IsAcceptableInlineValue(property, value))
            return false;

        host.InlineStyle(element)[property] = DomBridgeUtils.WithKeywordsInLowerCase(property, value);
        host.MarkInlineStylePropSetByJs(element, property);
        return true;
    }

    /// <summary><c>setProperty()</c>'s third argument. It is optional, so <c>undefined</c> is none, as <c>null</c> is.</summary>
    private static string PriorityArgument(in JsCall call) =>
        call.Length > 2 && !call[2].IsNullish ? call.Realm.ToJsString(call[2]) : string.Empty;

    private static JsValue InlineSetProperty(IInlineStyleHost host, DomElement element, Action? onMutation, in JsCall call)
    {
        if (call.Length >= 2)
        {
            var prop = call.Realm.ToJsString(call[0]);
            var value = DeclaredText(call.Realm, prop, call[1]);
            var priority = PriorityArgument(in call);
            if (SetInlineProperty(host, element, prop, string.IsNullOrEmpty(value) ? value : CssPriority.Apply(value, priority)))
                onMutation?.Invoke();
        }

        return JsValue.Undefined;
    }

    private static JsValue InlineGetPropertyValue(IInlineStyleHost host, DomElement element, in JsCall call)
    {
        if (call.Length > 0)
        {
            var prop = call.Realm.ToJsString(call[0]);
            if (TryGetStylePropertyRawValue(host, element, prop, out var val))
                return JsValue.String(CssPriority.Strip(val));
        }

        return JsValue.String(string.Empty);
    }

    private static JsValue InlineRemoveProperty(IInlineStyleHost host, DomElement element, Action? onMutation, in JsCall call)
    {
        if (call.Length > 0)
        {
            var prop = call.Realm.ToJsString(call[0]);
            var removed = host.InlineStyle(element).TryGetValue(prop, out var val) ? val : string.Empty;
            host.InlineStyle(element).Remove(prop);
            host.UnmarkInlineStylePropSetByJs(element, prop);
            onMutation?.Invoke();
            return JsValue.String(removed);
        }

        return JsValue.String(string.Empty);
    }

    private static JsValue InlineGetCssFloat(IInlineStyleHost host, DomElement element)
    {
        if (host.InlineStyleForRead(element).TryGetValue("float", out var val))
            return JsValue.String(CssPriority.Strip(val));
        return JsValue.String(string.Empty);
    }

    private static JsValue InlineSetCssFloat(IInlineStyleHost host, DomElement element, Action? onMutation, in JsCall call)
    {
        if (call.Length > 0 && SetInlineProperty(host, element, "float", DeclaredText(call.Realm, "float", call[0])))
            onMutation?.Invoke();
        return JsValue.Undefined;
    }

    private static JsValue InlineItem(IInlineStyleHost host, DomElement element, in JsCall call)
    {
        if (call.Length > 0 && int.TryParse(call.Realm.ToJsString(call[0]), out var index))
        {
            var propertyNames = GetStylePropertyNames(host, element);
            if (index >= 0 && index < propertyNames.Count)
                return JsValue.String(propertyNames[index]);
        }

        return JsValue.String(string.Empty);
    }

    private static JsValue InlineGetPropertyPriority(IInlineStyleHost host, DomElement element, in JsCall call)
    {
        if (call.Length > 0 &&
            TryGetStylePropertyRawValue(host, element, call.Realm.ToJsString(call[0]), out var value))
        {
            return JsValue.String(CssPriority.Parse(value));
        }

        return JsValue.String(string.Empty);
    }

    // -------- rule.style (writable, over a RuleDeclarationStore) --------

    private static JsValue RuleGetCssText(RuleDeclarationStore store)
    {
        var parts = store.Declared.Select(kv => $"{kv.Key}: {kv.Value}");
        var text = string.Join("; ", parts);
        return JsValue.String(text.Length > 0 ? text + ";" : text);
    }

    private static JsValue RuleSetCssText(RuleDeclarationStore store, in JsCall call)
    {
        store.ReplaceWith(call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty);
        return JsValue.Undefined;
    }

    /// <summary>
    /// CSSOM <c>setProperty</c>: the name is looked up ASCII-lowercased
    /// (<see cref="RuleDeclarationEdits.CssomPropertyName"/>), and the call returns without an edit unless the
    /// priority is empty or an ASCII case-insensitive <c>important</c> and the value parses for the property.
    /// </summary>
    /// <remarks>
    /// The two early returns are what a detached map could skip and a store that writes through cannot:
    /// <c>CssPriority.Apply</c> reads any other priority as none and strips an <c>!important</c> written into
    /// the value, so <c>setProperty('color', 'red', 'bogus')</c> and <c>setProperty('color', 'red !important')</c>
    /// each wrote a normal <c>red</c> into the sheet — over an author's <c>!important</c> one, too — where CSSOM
    /// changes nothing. The priority is compared untrimmed and ASCII case-insensitively, as CSSOM compares it.
    /// </remarks>
    private static JsValue RuleSetProperty(RuleDeclarationStore store, in JsCall call)
    {
        if (call.Length >= 2)
        {
            var prop = RuleDeclarationEdits.CssomPropertyName(call.Realm.ToJsString(call[0]));
            var raw = DeclaredText(call.Realm, prop, call[1]);
            var priority = PriorityArgument(in call);
            if (priority.Length > 0 && !System.Text.Ascii.EqualsIgnoreCase(priority, "important"))
                return JsValue.Undefined;

            if (raw is { Length: 0 })
                store.Remove(prop);
            else if (raw is not null && IsRuleValue(prop, raw))
                store.Set(prop, CssPriority.Apply(raw, priority));
            // setProperty with an invalid value is a no-op per CSSOM.
        }

        return JsValue.Undefined;
    }

    /// <remarks>
    /// Answers from the store alone, with no fallback to the declaration object's own properties: a
    /// camel-cased attribute write leaves no copy there (<see cref="RuleDeclaration.TrySetNamed"/>),
    /// so such a fallback could only answer a stale copy — or, for
    /// <c>getPropertyValue('cssText')</c>, the declaration's own <c>cssText</c>.
    /// </remarks>
    private static JsValue RuleGetPropertyValue(RuleDeclarationStore store, in JsCall call)
    {
        if (call.Length > 0 &&
            TryGetStylePropertyRawValue(store.Declared, call.Realm.ToJsString(call[0]), out var val))
        {
            return JsValue.String(CssPriority.Strip(val));
        }

        return JsValue.String(string.Empty);
    }

    /// <remarks>
    /// Removes the one name CSSOM looks up, and answers that name's value. The camel-cased spelling
    /// (<c>removeProperty('marginTop')</c>) used to remove the kebab-cased property too — harmless on a
    /// detached map, but through the store it removed <c>margin-top</c> from the sheet, splitting an author's
    /// <c>margin</c>, where CSSOM looks up <c>margintop</c> and removes nothing; and <c>--myVar</c> removed
    /// <c>--my-var</c> as well, a different custom property.
    /// </remarks>
    private static JsValue RuleRemoveProperty(RuleDeclarationStore store, in JsCall call)
    {
        if (call.Length > 0)
        {
            var name = RuleDeclarationEdits.CssomPropertyName(call.Realm.ToJsString(call[0]));
            var removed = store.Declared.TryGetValue(name, out var val) ? CssPriority.Strip(val) : string.Empty;
            store.Remove(name);
            return JsValue.String(removed);
        }

        return JsValue.String(string.Empty);
    }

    private static JsValue RuleGetCssFloat(RuleDeclarationStore store)
    {
        if (store.Declared.TryGetValue("float", out var val))
            return JsValue.String(CssPriority.Strip(val));
        return JsValue.String(string.Empty);
    }

    private static JsValue RuleSetCssFloat(RuleDeclarationStore store, in JsCall call)
    {
        if (call.Length > 0)
        {
            // CSSOM: cssFloat is setProperty('float', value), so an empty value removes the declaration
            // rather than storing an empty one.
            var val = DeclaredText(call.Realm, "float", call[0]);
            if (val is { Length: 0 })
                store.Remove("float");
            else if (val is not null && IsRuleValue("float", val))
                store.Set("float", val);
        }
        return JsValue.Undefined;
    }

    private static JsValue RuleItem(RuleDeclarationStore store, in JsCall call)
    {
        if (call.Length > 0 && int.TryParse(call.Realm.ToJsString(call[0]), out var index))
        {
            var propertyNames = GetStylePropertyNames(store.Declared);
            if (index >= 0 && index < propertyNames.Count)
                return JsValue.String(propertyNames[index]);
        }

        return JsValue.String(string.Empty);
    }

    private static JsValue RuleGetPropertyPriority(RuleDeclarationStore store, in JsCall call)
    {
        if (call.Length > 0 &&
            TryGetStylePropertyRawValue(store.Declared, call.Realm.ToJsString(call[0]), out var value))
        {
            return JsValue.String(CssPriority.Parse(value));
        }

        return JsValue.String(string.Empty);
    }

    // -------- getComputedStyle (read-only, the style of the moment) --------

    private static JsValue ComputedGetPropertyValue(Func<ComputedStyleValues> read, in JsCall call)
    {
        if (call.Length > 0)
        {
            // An object as the name runs its own toString, which can change the style.
            var name = call.Realm.ToJsString(call[0]);
            var computed = read().Properties;
            if (computed.TryGetValue(name, out var val))
                return JsValue.String(CssPriority.Strip(val));

            // Try kebab-case conversion for camelCase input
            var kebab = ToCssPropertyName(name);
            if (kebab != name && computed.TryGetValue(kebab, out val))
                return JsValue.String(CssPriority.Strip(val));

            // Try camelCase conversion for kebab-case input
            var camel = CssPropertyNames.ToDomPropertyName(name);
            if (camel != name && computed.TryGetValue(camel, out val))
                return JsValue.String(CssPriority.Strip(val));
        }

        return JsValue.String(string.Empty);
    }

    private static JsValue ComputedItem(Func<ComputedStyleValues> read, in JsCall call)
    {
        if (call.Length > 0 && int.TryParse(call.Realm.ToJsString(call[0]), out var index))
        {
            var propertyNames = read().Names;
            if (index >= 0 && index < propertyNames.Count)
                return JsValue.String(propertyNames[index]);
        }

        return JsValue.String(string.Empty);
    }
}
