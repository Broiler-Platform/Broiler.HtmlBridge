using Broiler.JSeal;

namespace Broiler.HtmlBridge;

public static partial class DomBridgeUtils
{
    /// <summary>
    /// A value as Web IDL converts it for a <c>[LegacyNullToEmptyString] DOMString</c>, such as <c>innerHTML</c>, the
    /// <c>value</c> of a field or a property of <c>style</c>: <c>null</c> is the empty string. Everything else, <c>undefined</c>
    /// included, goes through the script's own <c>ToString</c>.
    /// </summary>
    internal static string ToStringNullAsEmpty(this IJsRealm realm, JsValue value) =>
        value.IsMissing || value.IsNull ? string.Empty : realm.ToJsString(value);

    /// <summary>What a setter was given, converted by <see cref="ToStringNullAsEmpty"/>, and the empty string for nothing.</summary>
    internal static string StringNullAsEmpty(in JsCall call) =>
        call.Length > 0 ? call.Realm.ToStringNullAsEmpty(call[0]) : string.Empty;
}
