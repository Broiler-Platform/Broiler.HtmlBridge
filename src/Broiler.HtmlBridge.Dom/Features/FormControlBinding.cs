using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The form-control IDL reflectors — <c>value</c>,
/// <c>checked</c>, <c>type</c>, <c>name</c>, <c>disabled</c> and <c>required</c> on every element
/// wrapper, <c>indeterminate</c> on an input's, and <c>hidden</c>/<c>tabIndex</c> on
/// <c>HTMLElement.prototype</c>.
/// <c>value</c>/<c>checked</c> read and write the input's dirty IDL state (and, for
/// <c>&lt;select&gt;</c>, delegate to <see cref="SelectBinding"/>) via the named primitives of the
/// <see cref="IFormControlHost"/> contract; the remaining members are plain
/// content-attribute reflection through the assembly's static <c>DomBridge</c> attribute helpers, with
/// the boolean setters invalidating the style scope (the <c>:disabled</c>/<c>[hidden]</c>/<c>:required</c>
/// selectors depend on it).
/// </summary>
/// <remarks>
/// <para>
/// The JavaScript vocabulary is JSEAL's (<see cref="IJsRealm"/>) throughout: every member is minted by
/// the realm and every body runs on a <see cref="JsCall"/>, so this file names no engine type.
/// </para>
/// <para>
/// <c>hidden</c> and <c>tabIndex</c> go on <c>HTMLElement.prototype</c>, so they serve every element
/// and have to resolve the receiver on each call — through <see cref="JsElementSource"/>, which
/// <c>DomBridge/ElementInterface.cs</c> installs against. Each body does nothing but read its
/// argument and call the shared CLR-typed operation, so the two spellings cannot drift apart.
/// </para>
/// <para>
/// The <c>tabIndex</c> setter coerces with the realm's <c>ToNumber</c>, which is
/// <see cref="IJsValues.ToNumber"/> — which matters, because <c>el.tabIndex = "3"</c> is a string a
/// page really does assign.
/// </para>
/// </remarks>
internal sealed class FormControlBinding(IFormControlHost host)
{
    private readonly IFormControlHost _host = host;

    /// <summary>Installs the form-control IDL reflector members on <paramref name="obj"/> for <paramref name="element"/>.</summary>
    internal void Install(JsValue obj, DomElement element)
    {
        var realm = _host.Realm;

        // value (read/write) — for input, textarea, select elements.
        // The IDL 'value' property is NOT reflected as a content attribute for inputs.
        realm.DefineAccessor(obj, "value",
            (in _) => JsValue.String(GetValue(element)),
            (in call) => SetValue(element, in call));

        // checked (read/write) — for checkbox and radio inputs. Uses the typed checked-state slot as the
        // "dirty" IDL state that tracks programmatic changes; setAttribute("checked") only sets the
        // content attribute and does NOT affect this IDL state.
        realm.DefineAccessor(obj, "checked",
            (in _) => JsValue.Boolean(GetChecked(element)),
            (in call) => SetChecked(element, in call));

        // indeterminate (read/write) — on an input alone: a checkbox that stands for some of what it
        // checks. No attribute reflects it. It was absent, so a script that set it made a property of its
        // own, and :indeterminate matched nothing.
        if (string.Equals(element.TagName, "input", StringComparison.OrdinalIgnoreCase))
        {
            realm.DefineAccessor(obj, "indeterminate",
                (in _) => JsValue.Boolean(_host.IsIndeterminate(element)),
                (in call) =>
                {
                    _host.SetIndeterminate(element, call[0].AsBoolean);
                    return JsValue.Undefined;
                });
        }

        // defaultValue (read/write) — the value a reset restores, and the counterpart to the dirty
        // IDL `value` above. It was absent, so `input.defaultValue` read `undefined`: a page
        // comparing the current value against the original to decide whether a field is unsaved
        // compared against `undefined` and concluded "changed" for every field, including the ones
        // it had just reset.
        realm.DefineAccessor(obj, "defaultValue",
            (in _) => JsValue.String(GetDefaultValue(element)),
            (in call) => SetDefaultValue(element, in call));

        // defaultChecked (read/write) — reflects the `checked` content attribute, which is exactly
        // the state `checked` falls back to when no dirty checkedness has been set.
        realm.DefineAccessor(obj, "defaultChecked",
            (in _) => JsValue.Boolean(Broiler.Dom.Html.HtmlFormQueries.GetDefaultChecked(element)),
            (in call) => SetDefaultChecked(element, in call));

        // type (read/write) — for input/button elements; getter returns lowercase.
        realm.DefineAccessor(obj, "type",
            (in _) => JsValue.String(GetType(element)),
            (in call) => SetType(element, in call));

        // name (read/write) — for form elements; syncs with content attribute.
        realm.DefineAccessor(obj, "name",
            (in _) => JsValue.String(GetName(element)),
            (in call) => SetName(element, in call));

        // disabled (read/write) — for form controls and links, which it reflects the attribute of. That of a
        // <style> is its sheet's (HTML §4.2.6), and an attribute of that name means nothing there.
        var isStyle = string.Equals(element.TagName, "style", StringComparison.OrdinalIgnoreCase);
        realm.DefineAccessor(obj, "disabled",
            (in _) => JsValue.Boolean(isStyle ? _host.IsStyleSheetDisabled(element) : DomBridgeUtils.HasAttr(element, "disabled")),
            (in call) => SetDisabled(element, isStyle, in call));

        // required (read/write) — form validation.
        realm.DefineAccessor(obj, "required",
            (in _) => JsValue.Boolean(DomBridgeUtils.HasAttr(element, "required")),
            (in call) => SetRequired(element, in call));

        // files (read-only) — a FileList on a file input, null on every other control, exactly as
        // HTML §4.10.5.1.18 has it. It read `undefined` on both, so the standard guard
        // `if (input.files && input.files.length)` was a TypeError on the input it was written for.
        // The list is empty because this engine has no file selection, which is also what a browser
        // reports for an input nobody has touched.
        realm.DefineAccessor(obj, "files", (in _) => GetFiles(element), null);
    }

    /// <summary>
    /// The two global reflected attributes that came with this module and are not form-control
    /// members at all: <c>hidden</c> and <c>tabIndex</c> belong to <c>HTMLElement</c> (HTML §3.2.6,
    /// and <c>tabIndex</c> through the <c>HTMLOrSVGElement</c> mixin), so they go on its prototype
    /// while the reflectors above stay per-instance until each control interface has one.
    /// </summary>
    /// <remarks>
    /// Both bodies do nothing but read their argument and call the shared operation; see the remarks
    /// on this class for the coercion that read performs.
    /// </remarks>
    internal void InstallHtmlElementMembers(JsValue target, JsElementSource element)
    {
        var realm = _host.Realm;

        // hidden (read/write) — global reflected boolean attribute.
        realm.DefineAccessor(target, "hidden",
            (in call) => JsValue.Boolean(DomBridgeUtils.HasAttr(element(in call, "hidden"), "hidden")),
            (in call) =>
            {
                SetHidden(element(in call, "hidden"), call.Length > 0 && call[0].AsBoolean);
                return JsValue.Undefined;
            });

        // tabIndex (read/write) — global reflected numeric attribute.
        realm.DefineAccessor(target, "tabIndex",
            (in call) => JsValue.Number(GetTabIndex(element(in call, "tabIndex"))),
            (in call) =>
            {
                if (call.Length > 0)
                    SetTabIndex(element(in call, "tabIndex"), call.Realm.ToNumber(call[0]));
                return JsValue.Undefined;
            });
    }

    private static bool IsFileInput(DomElement element) =>
        string.Equals(element.TagName, "input", StringComparison.OrdinalIgnoreCase) &&
        DomBridgeUtils.TryGetAttribute(element, "type", out var inputType) &&
        string.Equals(inputType.Trim(), "file", StringComparison.OrdinalIgnoreCase);

    private JsValue GetFiles(DomElement element) =>
        string.Equals(element.TagName, "input", StringComparison.OrdinalIgnoreCase) &&
        DomBridgeUtils.TryGetAttribute(element, "type", out var inputType) &&
        string.Equals(inputType, "file", StringComparison.OrdinalIgnoreCase)
            ? _host.GetFileList(element)
            : JsValue.Null;

    private string GetValue(DomElement element)
    {
        if (string.Equals(element.TagName, "select", StringComparison.OrdinalIgnoreCase))
            return _host.GetSelectValue(element);
        // A file input's value is the file the user chose, never its attribute (measured: C:\fakepath\name).
        if (IsFileInput(element))
            return _host.GetFileInputValue(element);
        if (_host.TryGetFormControlValue(element, out var sv))
            return sv;
        // A textarea has no `value` content attribute: its raw value starts as the child text
        // content (HTML §4.10.11).
        if (string.Equals(element.TagName, "textarea", StringComparison.OrdinalIgnoreCase))
            return Broiler.Dom.Html.HtmlFormQueries.GetDefaultValue(element);
        if (DomBridgeUtils.TryGetAttribute(element, "value", out var val))
            return val;
        // An option without a value attribute is valued by its text (HTML §4.10.10) — the same value
        // select.value reports for it and new FormData(form) collects for its select.
        if (SelectBinding.IsHtmlOption(element))
            return SelectBinding.OptionText(element);
        return string.Empty;
    }

    /// <summary>
    /// The value a control reverts to on reset: a textarea's child text content, and every other
    /// control's <c>value</c> content attribute.
    /// </summary>
    private static string GetDefaultValue(DomElement element) =>
        Broiler.Dom.Html.HtmlFormQueries.GetDefaultValue(element);

    /// <summary>
    /// Writing <c>defaultValue</c> writes the default itself, not the current value — the
    /// <c>value</c> content attribute, or for a textarea its child text, which is where its default
    /// lives. A control with no dirty value flag then reports the new default as its value too,
    /// which is the same coupling <c>setAttribute("value", …)</c> already has.
    /// </summary>
    private static JsValue SetDefaultValue(DomElement element, in JsCall call)
    {
        var value = call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty;
        if (string.Equals(element.TagName, "textarea", StringComparison.OrdinalIgnoreCase))
            element.TextContent = value;
        else
            DomBridgeUtils.SetAttr(element, "value", value);
        return JsValue.Undefined;
    }

    /// <summary>Writing <c>defaultChecked</c> sets or removes the <c>checked</c> content
    /// attribute, which is the default it reflects.</summary>
    private JsValue SetDefaultChecked(DomElement element, in JsCall call)
    {
        if (call[0].AsBoolean)
            DomBridgeUtils.SetAttr(element, "checked", string.Empty);
        else
            DomBridgeUtils.RemoveAttr(element, "checked");
        _host.InvalidateStyleScope(element);
        return JsValue.Undefined;
    }

    private JsValue SetValue(DomElement element, in JsCall call)
    {
        var tag = DomBridgeUtils.AsciiToLower(element.TagName);
        // ToJsString, not the handle's rendering: `input.value = obj` runs the object's own
        // toString, which is the coercion a page observes when it reads the value back. Null clears a
        // field, a file input too, and is a word like any other to everything else that has a value.
        var v = tag is "input" or "textarea" ? DomBridgeUtils.StringNullAsEmpty(in call)
            : call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty;
        // A textarea sets its dirty value flag exactly as an input does (HTML §4.10.11: "set the
        // element's raw value ... set its dirty value flag to true"), and specifically does NOT
        // touch its children — writing `value` does not rewrite the markup, which is what separates
        // it from writing `defaultValue`. Falling through to a `value` content attribute instead
        // would be a lost write, because the getter falls back to the child text the specification
        // names as the default and nothing reads that attribute on a textarea.
        if (tag == "input" && IsFileInput(element))
            _host.SetFileInputValue(element, v, call.Realm);
        else if (tag is "input" or "textarea")
            _host.SetFormControlValue(element, v); // IDL value, not reflected
        else if (tag == "select")
            _host.SetSelectValue(element, v);
        else
            DomBridgeUtils.SetAttr(element, "value", v);
        return JsValue.Undefined;
    }

    private bool GetChecked(DomElement element)
    {
        // IDL property takes precedence over content attribute
        if (_host.TryGetFormControlChecked(element, out var v))
            return v;
        return Broiler.Dom.Html.HtmlFormQueries.GetDefaultChecked(element);
    }

    private JsValue SetChecked(DomElement element, in JsCall call)
    {
        bool newVal = call[0].AsBoolean;
        _host.SetFormControlChecked(element, newVal);
        return JsValue.Undefined;
    }

    private static string GetType(DomElement element)
    {
        if (DomBridgeUtils.TryGetAttribute(element, "type", out var t))
            return t.ToLowerInvariant();
        // Default type values per HTML spec
        var tag = DomBridgeUtils.AsciiToLower(element.TagName);
        if (tag == "button")
            return "submit";
        return string.Empty;
    }

    private JsValue SetType(DomElement element, in JsCall call)
    {
        DomBridgeUtils.SetAttr(element, "type", call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty);
        // The page's selectors go by it, and so do the user agent's defaults for an input.
        _host.InvalidateStyleScope(element);
        return JsValue.Undefined;
    }

    private static string GetName(DomElement element)
    {
        if (DomBridgeUtils.TryGetAttribute(element, "name", out var n))
            return n;
        return string.Empty;
    }

    private static JsValue SetName(DomElement element, in JsCall call)
    {
        DomBridgeUtils.SetAttr(element, "name", call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty);
        return JsValue.Undefined;
    }

    private JsValue SetDisabled(DomElement element, bool isStyle, in JsCall call)
    {
        if (isStyle)
        {
            _host.SetStyleSheetDisabled(element, call[0].AsBoolean);
            return JsValue.Undefined;
        }

        if (call[0].AsBoolean)
            DomBridgeUtils.SetAttr(element, "disabled", "disabled");
        else
            DomBridgeUtils.RemoveAttr(element, "disabled");
        _host.InvalidateStyleScope(element);
        return JsValue.Undefined;
    }

    /// <summary>
    /// <c>hidden</c>'s write half, CLR-typed so that the prototype installer above holds nothing but
    /// the argument read — which is what let that installer migrate without this being rewritten.
    /// </summary>
    private void SetHidden(DomElement element, bool hidden)
    {
        if (hidden)
            DomBridgeUtils.SetAttr(element, "hidden", string.Empty);
        else
            DomBridgeUtils.RemoveAttr(element, "hidden");
        _host.InvalidateStyleScope(element);
    }

    /// <remarks>
    /// Without the attribute, 0 for an element a browser focuses anyway -- a link, a form control, a
    /// frame -- and -1 for the rest (HTML §6.6.3). It was -1 for every element, so a script asking
    /// <c>el.tabIndex &gt;= 0</c> whether it could focus a button was told it could not.
    /// </remarks>
    private static int GetTabIndex(DomElement element)
    {
        if (DomBridgeUtils.TryGetAttribute(element, "tabindex", out var rawTabIndex) && int.TryParse(rawTabIndex, out var parsedTabIndex))
        {
            return parsedTabIndex;
        }

        return DomBridge.IsFocusableByDefault(element) ? 0 : -1;
    }

    /// <summary>
    /// <c>tabIndex</c>'s write half. It takes the already-coerced number rather than the argument, so
    /// that the coercion stays where the argument is — the realm's <c>ToNumber</c>.
    /// </summary>
    private static void SetTabIndex(DomElement element, double tabIndex) =>
        DomBridgeUtils.SetAttr(element, "tabindex", ((int)Math.Truncate(tabIndex)).ToString());

    private JsValue SetRequired(DomElement element, in JsCall call)
    {
        if (call[0].AsBoolean)
            DomBridgeUtils.SetAttr(element, "required", "required");
        else
            DomBridgeUtils.RemoveAttr(element, "required");
        _host.InvalidateStyleScope(element);
        return JsValue.Undefined;
    }
}
