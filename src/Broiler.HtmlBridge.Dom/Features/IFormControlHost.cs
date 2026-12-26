using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow bridge services the <see cref="FormControlBinding"/> feature module needs. The
/// form-control IDL reflectors live in the module, but the
/// per-element form-control state they read/write — the input's dirty IDL <c>value</c> and <c>checked</c>
/// state — lives in the bridge's <c>FormControlRuntimeState</c> table. It is exposed here as named
/// primitives so the module never touches the runtime-state object, together with the
/// realm, the <c>&lt;select&gt;</c> value resolution (owned by <see cref="SelectBinding"/>), the
/// radio-group mutual-exclusion walk, and style-scope invalidation for the reflected boolean setters.
/// Neutral attribute reflection uses the assembly's static <c>DomBridge</c> helpers directly.
/// </summary>
/// <remarks>
/// The JavaScript vocabulary is JSEAL's (<see cref="IJsRealm"/>), so nothing here names an engine
/// type. The bridge builds the <c>FileList</c> through <see cref="DomCollectionBinding"/>, which
/// takes the realm and answers a handle, and keeps one per element; this contract asks for that
/// finished list.
/// </remarks>
internal interface IFormControlHost : IRealmHost, IStyleInvalidationHost
{
    /// <summary>
    /// The file input's <c>FileList</c> — one object per element, so <c>input.files ===
    /// input.files</c> holds as it does in a browser. Always empty: there is no file selection.
    /// </summary>
    JsValue GetFileList(DomElement element);

    /// <summary>The input's dirty IDL <c>value</c> (set via the property, not the attribute), if any.</summary>
    bool TryGetFormControlValue(DomElement element, out string value);

    /// <summary>Sets the input's dirty IDL <c>value</c>.</summary>
    void SetFormControlValue(DomElement element, string value);

    /// <summary>Resolves the <c>&lt;select&gt;</c> element's current value (delegates to SelectBinding).</summary>
    string GetSelectValue(DomElement element);

    /// <summary>A file input's <c>value</c>: <c>C:\fakepath\</c> and the first chosen file's name, or empty.</summary>
    string GetFileInputValue(DomElement element);

    /// <summary>Sets a file input's <c>value</c>: the empty string clears the chosen files; anything else throws.</summary>
    void SetFileInputValue(DomElement element, string value, IJsRealm realm);

    /// <summary>Sets the <c>&lt;select&gt;</c> element's value (delegates to SelectBinding).</summary>
    void SetSelectValue(DomElement element, string value);

    /// <summary>The input's dirty IDL <c>checked</c> state, if any.</summary>
    bool TryGetFormControlChecked(DomElement element, out bool value);

    /// <summary>Sets the input's dirty IDL <c>checked</c> state.</summary>
    void SetFormControlChecked(DomElement element, bool value);

    /// <summary>Whether the input's IDL <c>indeterminate</c> is set.</summary>
    bool IsIndeterminate(DomElement input);

    /// <summary>Sets the input's IDL <c>indeterminate</c>.</summary>
    void SetIndeterminate(DomElement input, bool value);

    /// <summary>Whether the sheet of a <c>&lt;style&gt;</c> is turned off.</summary>
    bool IsStyleSheetDisabled(DomElement style);

    /// <summary>Turns the sheet of a <c>&lt;style&gt;</c> off, or on again.</summary>
    void SetStyleSheetDisabled(DomElement style, bool value);
}
