using System.Runtime.CompilerServices;
using Broiler.Graphics.Geometry;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

internal static partial class CanvasBinding
{
    /// <summary>The function of each realm that says of a pattern what it is (<see cref="SpreadFunctions"/> says why it is kept).</summary>
    private static readonly ConditionalWeakTable<IJsRealm, StrongBox<JsValue>> PatternTagFunctions = [];

    /// <summary>
    /// <c>createPattern(image, repetition)</c>: null for an image that has not loaded. The pixels are those of now, whatever
    /// is drawn on a canvas later.
    /// </summary>
    private static JsValue CreatePattern(ICanvasHost host, in JsCall call)
    {
        var realm = call.Realm;
        if (call.Length < 2)
            throw realm.Error(JsErrorKind.TypeError, "2 arguments required.");

        var image = host.ImageSource(call[0]);
        var (repeatX, repeatY) = (call[1].IsNull ? string.Empty : realm.ToJsString(call[1])) switch
        {
            "repeat" or "" => (true, true),
            "repeat-x" => (true, false),
            "repeat-y" => (false, true),
            "no-repeat" => (false, false),
            _ => throw realm.DomError("SyntaxError", "The repetition must be 'repeat', 'repeat-x', 'repeat-y' or 'no-repeat'."),
        };
        if (image.CanvasSize is { Width: 0 } or { Height: 0 })
            throw realm.DomError("InvalidStateError", "The canvas has no pixels.");
        if (image.Bitmap is null && image.CanvasSize is null)
            return JsValue.Null;

        var paint = new CanvasPatternPaint(image.Bitmap?.Copy(), repeatX, repeatY, image.OriginClean);
        var pattern = realm.NewObject();
        paint.Handle = pattern;
        Paints.Add(pattern.ObjectIdentity!, paint);
        realm.DefineMethod(pattern, "setTransform", (in set) =>
        {
            var v = set.Length > 0 && set[0].IsObject ? MatrixOf(set.Realm, set[0]) : [1, 0, 0, 1, 0, 0];
            if (v.All(double.IsFinite)) paint.SetTransform(new BMatrix3x2(v[0], v[1], v[2], v[3], v[4], v[5]));
            return JsValue.Undefined;
        });

        // Chart.js tells a pattern from a color by what its toString says.
        var tag = PatternTagFunctions.GetValue(realm, static realm => new StrongBox<JsValue>(realm.EvaluateHostScript("""
            (function (pattern) {
                Object.defineProperty(pattern, Symbol.toStringTag, { value: 'CanvasPattern', configurable: true });
            })
            """, "broiler:canvas-pattern")));
        realm.Invoke(tag.Value, JsValue.Undefined, [pattern]);
        return pattern;
    }
}
