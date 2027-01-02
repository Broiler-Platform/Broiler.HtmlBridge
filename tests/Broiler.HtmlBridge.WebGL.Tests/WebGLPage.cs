#if BROILER_VM_JS
global using ScriptEngine = Broiler.HtmlBridge.VmScriptEngine;
#endif

using System.Net;
using System.Runtime.CompilerServices;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.WebGL;
using Broiler.Media;
using Broiler.Media.Image.Managed;

namespace Broiler.HtmlBridge.WebGL.Tests;

/// <summary>A page with WebGL, and what its scripts answer.</summary>
/// <remarks>
/// What the tests expect was measured in Chromium 159, over the same page and the same helpers. Without a graphics driver, as on
/// most computers that build for Windows, they are skipped. With <c>BROILER_REQUIRE_OPENGL=1</c>, they fail instead.
/// </remarks>
internal static class WebGLPage
{
    internal const string Url = "https://example.test/webgl";

    internal const string Markup = "<!DOCTYPE html><html><body><canvas id=\"c\" width=\"8\" height=\"4\"></canvas><div id=\"out\"></div></body></html>";

    /// <summary>
    /// What the scripts of these pages begin with. <c>done(…)</c> writes the answers down, <c>canvas(w, h)</c> makes one, and
    /// <c>clear(gl, r, g, b, a)</c> fills its picture. <c>px(gl, x, y)</c> is a pixel of the drawing buffer as <c>r,g,b,a</c>,
    /// counted from below, and <c>of(image)</c> the one that an image, or whatever can stand for one, has at the top left.
    /// <c>later(f)</c> runs something once the picture was on the screen, and <c>listen(canvas, log)</c> writes down what the
    /// canvas hears of its context.
    /// </summary>
    internal const string Helpers = """
        var c = document.getElementById('c'), out = document.getElementById('out');
        function done() { out.textContent = [].map.call(arguments, String).join(' | '); }
        function canvas(width, height) { var it = document.createElement('canvas'); it.width = width; it.height = height; return it; }
        function clear(gl, r, g, b, a) { gl.clearColor(r, g, b, a); gl.clear(gl.COLOR_BUFFER_BIT); }
        function px(gl, x, y) { var p = new Uint8Array(4); gl.readPixels(x || 0, y || 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, p); return [].join.call(p); }
        function of(image) { var ctx = canvas(1, 1).getContext('2d'); ctx.drawImage(image, 0, 0); return [].join.call(ctx.getImageData(0, 0, 1, 1).data); }
        function later(f) { requestAnimationFrame(function () { setTimeout(f, 100); }); }
        function decoded(url, f) { var image = new Image(); image.onload = function () { f(of(image)); }; image.onerror = function () { f('broken'); }; image.src = url; }
        function listen(it, log) {
            ['webglcontextlost', 'webglcontextrestored', 'webglcontextcreationerror'].forEach(function (type) {
                it.addEventListener(type, function (e) {
                    log.push([type.slice(12), '"' + e.statusMessage + '"', e.isTrusted, e.bubbles, e.cancelable, e instanceof WebGLContextEvent, e.target === it].join(' '));
                });
            });
        }
        """;

    private static readonly Lazy<WebGLCanvasContexts> Shared = new(static () => new(new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.UntrustedAtOwnRisk }));

    [ModuleInitializer]
    internal static void RegisterCodecs() => BImageCodecs.Use(new MediaCodecCatalog(ManagedImageCodecs.CreateCodecs()));

    /// <summary>WebGL for the pages of all tests, as a browser would have it. Without a graphics driver, the test ends here.</summary>
    internal static WebGLCanvasContexts Contexts
    {
        get
        {
            var contexts = Shared.Value;
            if (contexts.HasDriver)
                return contexts;
            if (Environment.GetEnvironmentVariable("BROILER_REQUIRE_OPENGL") == "1")
                Assert.Fail(contexts.Diagnostic ?? "There is no graphics driver.");
            Assert.Skip(contexts.Diagnostic ?? "There is no graphics driver.");
            return contexts;
        }
    }

    /// <summary>What <paramref name="script"/> hands to <c>done()</c>.</summary>
    internal static string Run(string script, string markup = Markup) => Run(Contexts, script, markup);

    internal static string Run(ICanvasContextProvider contexts, string script, string markup = Markup)
    {
        using var session = Open(contexts, script, markup);
        return OutOf(session.SettleLoadWindow());
    }

    internal static InteractiveSession Open(ICanvasContextProvider contexts, string script, string markup = Markup)
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new() { CanvasContexts = contexts }));
        var session = engine.ExecuteInteractive([Helpers, script], [], markup, Url);
        Assert.NotNull(session);
        return session;
    }

    internal static string OutOf(string html)
    {
        const string open = "<div id=\"out\">";
        var start = html.IndexOf(open, StringComparison.Ordinal) + open.Length;
        return WebUtility.HtmlDecode(html[start..html.IndexOf("</div>", start, StringComparison.Ordinal)]);
    }
}
