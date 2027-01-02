using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.Graphics.Color;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

internal static partial class CanvasBinding
{
    /// <summary>The gradient or pattern that each object made by <c>create…Gradient</c> or <c>createPattern</c> stands for.</summary>
    private static readonly ConditionalWeakTable<object, CanvasPaint> Paints = new();

    private static JsValue SetPaint(CanvasRenderingContext2D state, bool stroke, in JsCall call)
    {
        if (call.Length == 0) return JsValue.Undefined;
        CanvasPaint? paint = null;
        if (call[0].IsObject && call[0].ObjectIdentity is { } key) Paints.TryGetValue(key, out paint);
        if (paint is not null)
        {
            if (stroke) state.StrokePaint = paint; else state.FillPaint = paint;
            // Whether it is used does not matter (HTML, "fill and stroke styles").
            if (paint is CanvasPatternPaint { OriginClean: false }) state.Taint();
        }
        else
        {
            var value = call.Realm.ToJsString(call[0]);
            if (!CssValueParser.TryParseColor(value, out _)) return JsValue.Undefined;
            if (stroke) { state.StrokePaint = null; state.StrokeStyle = value; }
            else { state.FillPaint = null; state.FillStyle = value; }
        }
        return JsValue.Undefined;
    }

    private static void InstallPaths(IJsRealm realm, JsValue ctx, CanvasRenderingContext2D state)
    {
        realm.DefineMethod(ctx, "createRadialGradient", 6, (in call) => Gradient(true, in call));
        realm.DefineMethod(ctx, "createLinearGradient", 4, (in call) => Gradient(false, in call));
        realm.DefineMethod(ctx, "ellipse", 7, (in call) =>
        {
            var v = Numbers(in call, 7);
            if (v.All(double.IsFinite))
            {
                if (v[2] < 0 || v[3] < 0) throw call.Realm.DomError("IndexSizeError", "Ellipse radii must not be negative.");
                state.Ellipse(v[0], v[1], v[2], v[3], v[4], v[5], v[6], call.Length > 7 && call.Realm.ToBoolean(call[7]));
            }
            return JsValue.Undefined;
        });
        realm.DefineMethod(ctx, "bezierCurveTo", 6, (in call) =>
        {
            var v = Numbers(in call, 6);
            if (v.All(double.IsFinite)) state.Bezier(v[0], v[1], v[2], v[3], v[4], v[5]);
            return JsValue.Undefined;
        });
        realm.DefineMethod(ctx, "quadraticCurveTo", 4, (in call) =>
        {
            var v = Numbers(in call, 4);
            if (v.All(double.IsFinite)) state.Quadratic(v[0], v[1], v[2], v[3]);
            return JsValue.Undefined;
        });
        realm.DefineMethod(ctx, "arcTo", 5, (in call) =>
        {
            var v = Numbers(in call, 5);
            if (v.All(double.IsFinite))
            {
                if (v[4] < 0) throw call.Realm.DomError("IndexSizeError", "Arc radius must not be negative.");
                state.ArcTo(v[0], v[1], v[2], v[3], v[4]);
            }
            return JsValue.Undefined;
        });
        realm.DefineMethod(ctx, "roundRect", 4, (in call) =>
        {
            var v = Numbers(in call, 4);
            var radii = Radii(in call);
            if (v.All(double.IsFinite) && CornerRadii(call.Realm, radii) is { } corners)
                state.RoundRect(v[0], v[1], v[2], v[3], corners);
            return JsValue.Undefined;
        });
    }

    private static double[] Numbers(in JsCall call, int count)
    {
        if (call.Length < count) throw call.Realm.Error(JsErrorKind.TypeError, $"{count} arguments required.");
        var values = new double[count];
        for (var i = 0; i < count; i++) values[i] = call.Realm.ToNumber(call[i]);
        return values;
    }

    private static JsValue Gradient(bool radial, in JsCall call)
    {
        var v = Numbers(in call, radial ? 6 : 4);
        if (!v.All(double.IsFinite)) throw call.Realm.Error(JsErrorKind.TypeError, "Gradient coordinates must be finite.");
        if (radial && (v[2] < 0 || v[5] < 0)) throw call.Realm.DomError("IndexSizeError", "Gradient radii must not be negative.");
        var paint = radial ? new CanvasGradientPaint(v[0], v[1], v[2], v[3], v[4], v[5], true)
            : new CanvasGradientPaint(v[0], v[1], 0, v[2], v[3], 0, false);
        var result = call.Realm.NewObject();
        paint.Handle = result;
        Paints.Add(result.ObjectIdentity!, paint);
        call.Realm.DefineMethod(result, "addColorStop", 2, (in stop) =>
        {
            if (!stop.This.IsObject || stop.This.ObjectIdentity is not { } key || !Paints.TryGetValue(key, out var made) || made is not CanvasGradientPaint target)
                throw stop.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");
            var offset = stop.Realm.ToNumber(stop[0]);
            if (!double.IsFinite(offset) || offset < 0 || offset > 1) throw stop.Realm.DomError("IndexSizeError", "Offset must be between zero and one.");
            if (!CssValueParser.TryParseColor(stop.Realm.ToJsString(stop[1]), out var color))
                throw stop.Realm.DomError("SyntaxError", "Invalid color.");
            target.Add(offset, new BColor(color.Red, color.Green, color.Blue, color.Alpha));
            return JsValue.Undefined;
        });
        return result;
    }
}
