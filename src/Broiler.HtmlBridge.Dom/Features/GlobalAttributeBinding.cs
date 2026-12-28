using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The global content-attribute reflectors, co-located as an HtmlBridge feature module:
/// <c>id</c>, <c>className</c> (↔ <c>class</c>), <c>slot</c>, <c>title</c>, <c>lang</c>, <c>accessKey</c>
/// (↔ <c>accesskey</c>), <c>dir</c>, and the enumerated <c>draggable</c>. They are installed in two
/// halves because Web IDL splits them in two: <c>id</c>, <c>className</c> and <c>slot</c> belong to
/// <c>Element</c> and live on its prototype, the other five to <c>HTMLElement</c>. The selector-affecting four
/// (<c>id</c>/<c>className</c>/<c>slot</c>/<c>dir</c>) invalidate the style scope on write through the one-member
/// <see cref="IGlobalAttributeHost"/> contract; everything else is a plain reflected read/write over the
/// bridge's neutral <c>internal static</c> <c>SetAttr</c>/<c>TryGetAttribute</c> helpers, and the canonical
/// <c>id</c>/<c>class</c> mirrors are kept on <see cref="DomElement.Id"/>/<see cref="DomElement.ClassName"/>
/// directly.
/// </summary>
/// <remarks>
/// The JavaScript vocabulary is JSEAL's (<see cref="IJsRealm"/>), so nothing here names an engine type.
/// Every setter coerces with <see cref="IJsValues.ToJsString"/> and not with the handle's own
/// <c>ToString</c>: these are the reflectors a page assigns arbitrary values to — <c>el.className =
/// classListLikeObject</c> is the ECMAScript coercion, and running the object's <c>toString</c> is what
/// the engine was doing and what the handle deliberately does not do.
/// </remarks>
internal static class GlobalAttributeBinding
{
    /// <summary>
    /// <c>id</c>, <c>className</c> and <c>slot</c> — the three reflectors DOM §4.9 puts on <c>Element</c> rather than
    /// on <c>HTMLElement</c>, so they go on <c>Element.prototype</c> and an SVG element has them too.
    /// </summary>
    public static void InstallElementMembers(IGlobalAttributeHost host, IJsRealm realm, JsValue target, JsElementSource element)
    {
        realm.DefineAccessor(target, "id",
            (in call) => element(in call, "id") is { Id: { } id } ? JsValue.String(id) : JsValue.Null,
            (in call) => SetId(host, element(in call, "id"), in call));

        // className (read/write) — reflects the 'class' content attribute
        realm.DefineAccessor(target, "className",
            (in call) => GetClassName(element(in call, "className")),
            (in call) => SetClassName(host, element(in call, "className"), in call));

        // slot (read/write) — the name of the slot of its parent's shadow tree it is to be in
        realm.DefineAccessor(target, "slot",
            (in call) => ReflectedGet(element(in call, "slot"), "slot"),
            (in call) => ReflectedSetAndRestyle(host, element(in call, "slot"), "slot", in call));
    }

    /// <summary>
    /// The reflectors <c>HTMLElement</c> owns: <c>title</c>, <c>lang</c>, <c>accessKey</c>,
    /// <c>dir</c> and the enumerated <c>draggable</c>. Installed on <c>HTMLElement.prototype</c> by
    /// <c>DomBridge/ElementInterface.cs</c>, or on one wrapper that cannot inherit from it.
    /// </summary>
    public static void InstallHtmlElementMembers(IGlobalAttributeHost host, IJsRealm realm, JsValue target, JsElementSource element)
    {
        // title (read/write) — synced with attributes["title"]
        realm.DefineAccessor(target, "title",
            (in call) => ReflectedGet(element(in call, "title"), "title"),
            (in call) => ReflectedSet(element(in call, "title"), "title", in call));

        // lang (read/write) — synced with attributes["lang"]
        realm.DefineAccessor(target, "lang",
            (in call) => ReflectedGet(element(in call, "lang"), "lang"),
            (in call) => ReflectedSet(element(in call, "lang"), "lang", in call));

        // accessKey (read/write) — synced with attributes["accesskey"]
        realm.DefineAccessor(target, "accessKey",
            (in call) => ReflectedGet(element(in call, "accessKey"), "accesskey"),
            (in call) => ReflectedSet(element(in call, "accessKey"), "accesskey", in call));

        // dir (read/write) — synced with attributes["dir"]
        realm.DefineAccessor(target, "dir",
            (in call) => ReflectedGet(element(in call, "dir"), "dir"),
            (in call) => ReflectedSetAndRestyle(host, element(in call, "dir"), "dir", in call));

        // draggable (read/write) — reflected enumerated attribute
        realm.DefineAccessor(target, "draggable",
            (in call) => GetDraggable(element(in call, "draggable")),
            (in call) => SetDraggable(element(in call, "draggable"), in call));
    }

    private static JsValue SetId(IGlobalAttributeHost host, DomElement element, in JsCall call)
    {
        var val = StringArgument(in call);
        element.Id = val;
        DomBridgeUtils.SetAttr(element, "id", val);
        host.InvalidateStyleScope(element);
        return JsValue.Undefined;
    }

    private static JsValue GetClassName(DomElement element)
    {
        // Prefer Attributes['class'] (synced by setAttribute and className setter).
        // Fall back to element.ClassName for elements created with a class in the constructor
        // but not yet synced to Attributes (e.g. parsed HTML elements).
        if (DomBridgeUtils.TryGetAttribute(element, "class", out var cls))
            return JsValue.String(cls);
        return element.ClassName != null ? JsValue.String(element.ClassName) : JsValue.String(string.Empty);
    }

    private static JsValue SetClassName(IGlobalAttributeHost host, DomElement element, in JsCall call)
    {
        var val = StringArgument(in call);
        element.ClassName = val;
        DomBridgeUtils.SetAttr(element, "class", val);
        host.InvalidateStyleAfterWriteTo(element);
        return JsValue.Undefined;
    }

    // Reflected string setter for what selectors go by, shared by slot/dir.
    private static JsValue ReflectedSetAndRestyle(IGlobalAttributeHost host, DomElement element, string attribute, in JsCall call)
    {
        DomBridgeUtils.SetAttr(element, attribute, StringArgument(in call));
        host.InvalidateStyleScope(element);
        return JsValue.Undefined;
    }

    private static JsValue GetDraggable(DomElement element)
    {
        if (DomBridgeUtils.TryGetAttribute(element, "draggable", out var draggable))
            return JsValue.Boolean(string.Equals(draggable, "true", StringComparison.OrdinalIgnoreCase));
        return JsValue.False;
    }

    private static JsValue SetDraggable(DomElement element, in JsCall call)
    {
        DomBridgeUtils.SetAttr(element, "draggable", call.Length > 0 && call[0].AsBoolean ? "true" : "false");
        return JsValue.Undefined;
    }

    // Plain reflected string getter (default empty), shared by title/lang/accessKey.
    private static JsValue ReflectedGet(DomElement element, string attribute)
        => DomBridgeUtils.TryGetAttribute(element, attribute, out var v) ? JsValue.String(v) : JsValue.String(string.Empty);

    // Plain reflected string setter (default empty), shared by title/lang/accessKey.
    private static JsValue ReflectedSet(DomElement element, string attribute, in JsCall call)
    {
        DomBridgeUtils.SetAttr(element, attribute, StringArgument(in call));
        return JsValue.Undefined;
    }

    /// <summary>
    /// Argument zero as a string — the ECMAScript coercion, which may run a <c>toString</c> the page
    /// wrote — or the empty string when the setter was called with no argument at all.
    /// </summary>
    private static string StringArgument(in JsCall call)
        => call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty;
}
