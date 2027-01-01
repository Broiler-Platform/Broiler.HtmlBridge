using Broiler.Dom;
using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom.Features;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The canvas members that take or give more than numbers, in a realm of every engine there is.
/// </summary>
/// <remarks>
/// A page runs on Broiler.JS in every configuration, as <c>VmScriptEngine</c> hands each one that has a document on to it. So the
/// tests with pages say nothing of the Broiler.VM profile. The binding needs no page, only a realm, and has one of each here.
/// </remarks>
public class CanvasRealmTests
{
    static CanvasRealmTests()
    {
        JsEngineHosting.EnsureRegistered();
#if BROILER_VM_JS
        VmJsealHosting.EnsureRegistered();
#endif
    }

    public static TheoryData<string> Engines => [.. JsEngineRegistry.All.Select(static provider => provider.Name)];

    private sealed class NoPage : ICanvasHost
    {
        public JsValue Window => JsValue.Undefined;

        public CanvasImageSource ImageSource(JsValue value) =>
            new(new Broiler.Graphics.Imaging.BBitmap(1, 1, [255, 0, 0, 255]), true, (1, 1));
    }

#if BROILER_VM_JS
    [Fact]
    public void TheVmIsOneOfThem() => Assert.True(JsEngineRegistry.All.Count > 1);
#endif

    [Theory]
    [MemberData(nameof(Engines))]
    public void TheCanvasAnswersAlike(string engine)
    {
        using var realm = JsEngineRegistry.Find(engine)!.CreateRealm(JsRealmOptions.Default);
        var canvas = realm.NewObject();
        CanvasBinding.Install(realm, new NoPage(), canvas, new DomDocument().CreateElement("canvas"));
        realm.SetProperty(realm.Global, "canvas", canvas);

        var answer = realm.EvaluateClassicScript("""
            (function () {
              var ctx = canvas.getContext('2d'), said = [];
              function err(f) { try { f(); return 'no error'; } catch (e) { return e.name; } }
              function dash(list) { ctx.setLineDash(list); return ctx.getLineDash().join(); }
              said.push(dash([1, 2, 3]), dash(new Set([5, 6])), dash([]), dash((function* () { yield 2; yield '3'; })()));
              said.push(err(function () { ctx.setLineDash({}); }), err(function () { ctx.setLineDash('12'); }));
              ctx.lineDashOffset = '4'; said.push(ctx.lineDashOffset);
              ctx.roundRect(0, 0, 20, 20, [{ x: 8, y: 8 }, 0]);
              said.push(ctx.isPointInPath(1, 1), ctx.isPointInPath(19, 1), ctx.isPointInPath(10, 10, 'evenodd'));
              said.push(err(function () { ctx.roundRect(0, 0, 9, 9, []); }), err(function () { ctx.clip('x'); }));
              ctx.clip(); ctx.fillStyle = ctx.createPattern(canvas, 'repeat'); ctx.fillRect(0, 0, 40, 40);
              said.push(String(ctx.fillStyle), ctx.getImageData(10, 10, 1, 1).data.join(), ctx.getImageData(30, 10, 1, 1).data.join());
              return said.join('|');
            })()
            """, "canvas-realm");

        Assert.Equal(
            "1,2,3,1,2,3|5,6||2,3|TypeError|TypeError|4|false|true|true|RangeError|TypeError|[object CanvasPattern]|255,0,0,255|0,0,0,0",
            realm.ToJsString(answer));
    }
}
