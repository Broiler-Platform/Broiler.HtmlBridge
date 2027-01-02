using System.Runtime.CompilerServices;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The dashes, the clip and the hit tests of the 2D context, and the arguments they and the paths take that are more than
/// numbers: a fill rule, a list, the radii of a rectangle.
/// </summary>
internal static partial class CanvasBinding
{
    /// <summary>The most items that a list of lengths or radii can have here.</summary>
    private const int MaxItems = 1_000_000;

    /// <summary>The function of each realm that answers the items of what can be iterated over. Kept, as a realm may keep every script it evaluates.</summary>
    private static readonly ConditionalWeakTable<IJsRealm, StrongBox<JsValue>> SpreadFunctions = [];

    private static void InstallLines(IJsRealm realm, JsValue ctx, CanvasRenderingContext2D state)
    {
        realm.DefineMethod(ctx, "setLineDash", 1, (in call) =>
        {
            var realm = call.Realm;
            var items = ItemsOf(realm, call[0]) ?? throw realm.Error(JsErrorKind.TypeError, "The line dash must be a sequence of numbers.");
            state.SetLineDash([.. items.Select(realm.ToNumber)]);
            return JsValue.Undefined;
        });
        realm.DefineMethod(ctx, "getLineDash", (in call) =>
            call.Realm.NewArray([.. state.LineDash.Select(static length => JsValue.Number(length))]));
        realm.DefineAccessor(ctx, "lineDashOffset",
            (in _) => JsValue.Number(state.LineDashOffset),
            (in call) =>
            {
                var offset = (float)call.Realm.ToNumber(call.Length > 0 ? call[0] : JsValue.Undefined);
                if (float.IsFinite(offset)) state.LineDashOffset = offset;
                return JsValue.Undefined;
            });
        realm.DefineMethod(ctx, "clip", (in call) =>
        {
            state.Clip(FillRule(in call, 0));
            return JsValue.Undefined;
        });
        realm.DefineMethod(ctx, "isPointInPath", 2, (in call) =>
        {
            var v = Numbers(in call, 2);
            return JsValue.Boolean(state.IsPointInPath(v[0], v[1], FillRule(in call, 2)));
        });
        realm.DefineMethod(ctx, "isPointInStroke", 2, (in call) =>
        {
            var v = Numbers(in call, 2);
            return JsValue.Boolean(state.IsPointInStroke(v[0], v[1]));
        });
    }

    private static CanvasFillRule FillRule(in JsCall call, int index)
    {
        if (call.Length <= index || call[index].IsUndefined)
            return CanvasFillRule.NonZero;

        return call.Realm.ToJsString(call[index]) switch
        {
            "nonzero" => CanvasFillRule.NonZero,
            "evenodd" => CanvasFillRule.EvenOdd,
            _ => throw call.Realm.Error(JsErrorKind.TypeError, "The fill rule must be 'nonzero' or 'evenodd'."),
        };
    }

    /// <summary>The items of <paramref name="value"/>, or null when it is nothing that a script can iterate over (Web IDL, "sequences").</summary>
    private static List<JsValue>? ItemsOf(IJsRealm realm, JsValue value)
    {
        if (!value.IsObject)
            return null;

        if (!value.IsArray)
        {
            var spread = SpreadFunctions.GetValue(realm, static realm => new StrongBox<JsValue>(realm.EvaluateHostScript("""
                (function (value) {
                    var iterator = value[Symbol.iterator];
                    return iterator === undefined || iterator === null ? null : [...value];
                })
                """, "broiler:canvas-items")));
            value = realm.Invoke(spread.Value, JsValue.Undefined, [value]);
            if (!value.IsArray)
                return null;
        }

        var length = realm.GetProperty(value, "length").AsNumber;
        if (length > MaxItems)
            throw realm.Error(JsErrorKind.RangeError, "The list is too long.");

        var items = new List<JsValue>((int)length);
        for (var i = 0u; i < length; i++)
            items.Add(realm.GetIndex(value, i) is { IsMissing: false } item ? item : JsValue.Undefined);
        return items;
    }

    /// <summary>The radii that <c>roundRect</c> is given: one, or a list of them, each a number or a point; none at all is 0.</summary>
    private static List<(double X, double Y)> Radii(in JsCall call)
    {
        var realm = call.Realm;
        if (call.Length <= 4 || call[4].IsUndefined)
            return [(0, 0)];

        return ItemsOf(realm, call[4]) is { } items ? [.. items.Select(Radius)] : [Radius(call[4])];

        (double, double) Radius(JsValue value)
        {
            if (value.IsNullish)
                return (0, 0);
            if (value.IsObject)
                return (Coordinate("x"), Coordinate("y"));
            var both = realm.ToNumber(value);
            return (both, both);

            double Coordinate(string name) =>
                realm.GetProperty(value, name) is { IsMissing: false, IsUndefined: false } given ? realm.ToNumber(given) : 0;
        }
    }

    /// <summary>
    /// The radius of each corner, from the one at the origin of the rectangle on, as CSS hands out a list of one to four; null
    /// when one is not finite, which is no error and draws nothing.
    /// </summary>
    private static (double X, double Y)[]? CornerRadii(IJsRealm realm, List<(double X, double Y)> radii)
    {
        if (radii.Count is 0 or > 4)
            throw realm.Error(JsErrorKind.RangeError, "One to four radii are required.");
        if (radii.Exists(static radius => !double.IsFinite(radius.X) || !double.IsFinite(radius.Y)))
            return null;
        if (radii.Exists(static radius => radius.X < 0 || radius.Y < 0))
            throw realm.Error(JsErrorKind.RangeError, "Radii must not be negative.");

        var second = radii.Count > 1 ? radii[1] : radii[0];
        return [radii[0], second, radii.Count > 2 ? radii[2] : radii[0], radii.Count > 3 ? radii[3] : second];
    }
}
