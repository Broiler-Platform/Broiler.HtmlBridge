using System.Runtime.CompilerServices;
using System.Text;
using Broiler.Dom;
using Broiler.Graphics;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.JSeal;
using Broiler.Media;
using Broiler.Media.Image;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The HTML <c>canvas.getContext("2d")</c> binding and its 2D drawing context, co-located as an HtmlBridge
/// feature module: <c>getContext</c> resolves a <c>&lt;canvas&gt;</c> element to a
/// <see cref="CanvasRenderingContext2D"/>-backed JS object exposing the drawing-state properties, the
/// <c>save</c>/<c>restore</c> state stack, the drawing methods, and the pixel APIs
/// (<c>getImageData</c>/<c>putImageData</c>/<c>createImageData</c>/<c>toDataURL</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>One context per canvas.</b> <c>getContext</c> returns the <em>same</em> object every call — the
/// spec requires it, and with a real backing store it also decides whether anything drawn survives:
/// building a fresh context per call handed back a blank bitmap each time. The context is keyed off the
/// element rather than off its JS wrapper so it survives the wrapper being rebuilt.
/// </para>
/// <para>
/// <b>The JavaScript vocabulary is JSEAL's</b> (<see cref="IJsRealm"/>): objects, accessors, methods,
/// coercions and errors all come from the realm, which is handed in when the members are installed and
/// arrives on the call frame for every body afterwards. <c>ImageData.data</c> is the window's
/// <c>Uint8ClampedArray</c> over a realm-minted copy of the bytes just read back
/// (<see cref="IJsValues.NewArrayBuffer"/>). The plain array built element by element stays as the
/// fallback below and costs a 24-byte handle per <em>byte</em>, so it is what a realm without
/// <c>Uint8ClampedArray</c> or without <see cref="JsCapabilities.BinaryData"/> gets, and not what
/// every <c>getImageData</c> pays.
/// </para>
/// </remarks>
internal static partial class CanvasBinding
{
    // Keyed off the element: a DomElement can be handed a new JS wrapper (a re-projection, a re-entry
    // through a different accessor), and the pixels a page has already drawn must not depend on that.
    private static readonly ConditionalWeakTable<DomElement, CanvasContext> Contexts = new();

    /// <summary>
    /// The JS context object a page holds and the C# context that owns its bitmap, kept together so the
    /// element's own <c>toDataURL</c> can reach the pixels the context's drawing calls wrote.
    /// </summary>
    private sealed record CanvasContext(JsValue JsObject, CanvasRenderingContext2D State);

    /// <summary>
    /// Installs the <c>HTMLCanvasElement</c> members on <paramref name="obj"/>. Called for every
    /// element, so it does nothing unless this one is a <c>&lt;canvas&gt;</c>: these names belong to
    /// that interface, and a page asking <c>'getContext' in el</c> or <c>el.width</c> must not find
    /// them on a <c>&lt;div&gt;</c>. A tag check inside the member instead would make the <em>call</em>
    /// right and the <em>name</em> wrong, and <c>width</c>/<c>height</c> could not be staged that way
    /// at all: installed unconditionally they would shadow the reflected dimensions every other
    /// element has.
    /// </summary>
    /// <param name="realm">The realm the installed members and everything they build belong to.</param>
    /// <param name="host">The bridge, for the window the pixel APIs read their constructor off.</param>
    /// <param name="obj">The element's JS wrapper.</param>
    /// <param name="element">The element the members read.</param>
    public static void Install(IJsRealm realm, ICanvasHost host, JsValue obj, DomElement element)
    {
        if (!string.Equals(element.TagName, "canvas", StringComparison.OrdinalIgnoreCase))
            return;

        realm.DefineMethod(obj, "getContext", 1, (in call) => GetContext(host, obj, element, in call));

        realm.DefineMethod(obj, "toDataURL", 2, (in call) => ElementToDataUrl(host, element, in call));

        // width/height are unsigned longs reflecting the content attributes, and assigning either
        // resets the bitmap. Without these the canvas kept whatever size it had when getContext was
        // first called, so a page that sized its canvas afterwards — or cleared it with the standard
        // `canvas.width = canvas.width` — drew into a bitmap of the wrong size and never cleared.
        InstallDimension(realm, host, obj, element, "width", DefaultWidth);
        InstallDimension(realm, host, obj, element, "height", DefaultHeight);
    }

    /// <summary>Whether the canvas has a context of this binding. Then it can have none of another kind for life.</summary>
    internal static bool HasContext(DomElement canvas) => Contexts.TryGetValue(canvas, out _);

    /// <summary>What a canvas with a context of this binding shows.</summary>
    internal static BBitmapSurface? SurfaceOf(DomElement canvas) => Contexts.TryGetValue(canvas, out var context) ? context.State.Surface : null;

    /// <summary>The size of a canvas in its own pixels.</summary>
    internal static (int Width, int Height) SizeOf(DomElement canvas) =>
        (Dimension(canvas, "width", DefaultWidth), Dimension(canvas, "height", DefaultHeight));

    private const int DefaultWidth = 300;
    private const int DefaultHeight = 150;

    /// <summary>Largest rectangle <c>getImageData</c>/<c>createImageData</c> will allocate, in pixels.</summary>
    private const long MaxImageDataPixels = 64L * 1024 * 1024;

    private static void InstallDimension(IJsRealm realm, ICanvasHost host, JsValue obj, DomElement element, string name, int fallback)
    {
        // The realm mints both accessor functions and names them "get width"/"set width" itself.
        realm.DefineAccessor(obj, name,
            (in _) => JsValue.Number(Dimension(element, name, fallback)),
            (in call) => SetDimension(host, element, name, in call));
    }

    /// <summary>
    /// HTML's rules for parsing non-negative integers: white space, a sign, and digits. Whatever follows them is ignored, so
    /// <c>7.9px</c> is 7, and a number that is no <c>long</c> of Web IDL is none.
    /// </summary>
    private static int Dimension(DomElement element, string name, int fallback)
    {
        if (!DomBridgeUtils.TryGetAttribute(element, name, out var raw))
            return fallback;

        var digits = raw.AsSpan().TrimStart(" \t\n\f\r");
        var isNegative = digits is ['-', ..];
        if (digits is ['-' or '+', ..])
            digits = digits[1..];
        if (digits.IndexOfAnyExceptInRange('0', '9') is >= 0 and var end)
            digits = digits[..end];
        return int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var size) && (!isNegative || size == 0)
            ? size
            : fallback;
    }

    private static JsValue SetDimension(ICanvasHost host, DomElement element, string name, in JsCall call)
    {
        if (call.Length == 0)
            return JsValue.Undefined;

        // An unsigned long, and the default for one that is greater than a long can be, as every negative number is. It does not
        // leave the previous value in place. The attribute does the rest (OnSizeChanged).
        var number = Math.Truncate(call.Realm.ToNumber(call[0])) % 4294967296;
        var size = double.IsFinite(number) ? unchecked((int)(long)number) : 0;
        if (size < 0)
            size = name == "width" ? DefaultWidth : DefaultHeight;
        host.WriteAttribute(element, name, size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return JsValue.Undefined;
    }

    /// <summary>
    /// The <c>width</c> or the <c>height</c> attribute of a canvas was set, or taken away. Its context is as new after that, and its
    /// bitmap empty, even if it was the value that it had: <c>canvas.width = canvas.width</c> is how pages clear a canvas.
    /// </summary>
    internal static void OnSizeChanged(DomElement canvas)
    {
        if (Contexts.TryGetValue(canvas, out var context))
        {
            var (width, height) = SizeOf(canvas);
            context.State.ResetSurface(width, height);
        }
    }

    // getContext(contextType) — returns the 2D context for a <canvas>, else null (only "2d" is supported).
    private static JsValue GetContext(ICanvasHost host, JsValue canvasObject, DomElement element, in JsCall call)
    {
        if (call.Length == 0)
            return JsValue.Null;
        // Any context type other than "2d" is one this engine does not implement itself. A host can supply it, and
        // null is what the spec says to answer for an unsupported type. ToJsString, not the handle's rendering: an
        // object argument must run its own toString, which is the coercion a page observes here.
        var type = call.Realm.ToJsString(call[0]);
        if (type != "2d")
            return host.GetSuppliedContext(canvasObject, element, type, call[1])?.Object ?? JsValue.Null;

        // A canvas has one kind of context for life.
        if (host.SuppliedContextOf(element) is not null)
            return JsValue.Null;

        return GetOrCreateContext(call.Realm, host, canvasObject, element).JsObject;
    }

    private static CanvasContext GetOrCreateContext(IJsRealm realm, ICanvasHost host, JsValue canvasObject, DomElement element)
    {
        if (Contexts.TryGetValue(element, out var existing))
            return existing;

        var created = BuildCanvas2DContext(realm, host, canvasObject, element);
        // GetValue rather than Add: two lookups racing on the same element must agree on one context,
        // because the loser's bitmap is the one a page would silently keep drawing into.
        var context = Contexts.GetValue(element, _ => created);
        host.OnContextCreated(element);
        return context;
    }

    /// <summary>
    /// <c>canvas.toDataURL(type, quality)</c> — on the element, not the context. A canvas that was never
    /// asked for a context still has a bitmap to serialize (a transparent one), which is why this does
    /// not require <c>getContext</c> to have been called first.
    /// </summary>
    private static JsValue ElementToDataUrl(ICanvasHost host, DomElement element, in JsCall call)
    {
        var pixels = host.PixelsOf(element);
        return ToDataUrl(pixels.Bitmap, pixels.OriginClean, in call);
    }

    /// <summary>
    /// Builds the Canvas 2D rendering context: the drawing-state properties, the drawing methods that
    /// now rasterise into the context's bitmap, and the pixel APIs that read it back.
    /// </summary>
    private static CanvasContext BuildCanvas2DContext(IJsRealm realm, ICanvasHost host, JsValue canvasObject, DomElement canvas)
    {
        var ctx = realm.NewObject();
        var (width, height) = SizeOf(canvas);
        var context2d = new CanvasRenderingContext2D(width, height) { DrawingBegan = host.OnDrawingBegan };

        // The three string-valued drawing-state setters share one body (SetString); only the target
        // differs. They are bound here, once per context, rather than inside the setter lambdas,
        // where each assignment a drawing loop makes would allocate a fresh delegate.
        // A value that does not parse as a CSS font is ignored (HTML §canvas), which TrySetFont decides.
        Action<string> setFont = s => { context2d.TrySetFont(s); };

        // fillStyle (get/set)
        realm.DefineAccessor(ctx, "fillStyle",
            (in _) => context2d.FillPaint?.Handle ?? JsValue.String(context2d.FillStyle),
            (in call) => SetPaint(context2d, false, in call));

        // strokeStyle (get/set)
        realm.DefineAccessor(ctx, "strokeStyle",
            (in _) => context2d.StrokePaint?.Handle ?? JsValue.String(context2d.StrokeStyle),
            (in call) => SetPaint(context2d, true, in call));

        // lineWidth (get/set)
        realm.DefineAccessor(ctx, "lineWidth",
            (in _) => JsValue.Number(context2d.LineWidth),
            (in call) => SetLineWidth(context2d, in call));

        // font (get/set)
        realm.DefineAccessor(ctx, "font",
            (in _) => JsValue.String(context2d.Font),
            (in call) => SetString(in call, setFont));

        // textAlign (get/set)
        realm.DefineAccessor(ctx, "textAlign",
            (in _) => JsValue.String(context2d.TextAlign),
            (in call) => SetTextAlign(context2d, in call));

        // globalAlpha (get/set)
        realm.DefineAccessor(ctx, "globalAlpha",
            (in _) => JsValue.Number(context2d.GlobalAlpha),
            (in call) => SetGlobalAlpha(context2d, in call));

        // globalCompositeOperation (get/set) — a real accessor rather than the plain own property an
        // extensible object grew on assignment, so an operator the rasteriser cannot honour is rejected
        // at the setter (the spec's "ignore an invalid value") instead of round-tripping as if it had
        // been applied.
        realm.DefineAccessor(ctx, "globalCompositeOperation",
            (in _) => JsValue.String(CanvasRenderingContext2D.CompositeOperationKeyword(context2d.GlobalCompositeOperation)),
            (in call) => SetGlobalCompositeOperation(context2d, in call));

        // canvas — the element that owns this context. Was a fresh empty object, so ctx.canvas.width did
        // not answer and ctx.canvas === theCanvas was false. A null setter is how a read-only IDL
        // attribute is spelled.
        realm.DefineAccessor(ctx, "canvas", (in _) => canvasObject, null);

        // Drawing methods. The registration order is the enumeration order a page sees, so it is the
        // order below and not a tidier one.
        RectMethod("fillRect", context2d.FillRect);
        RectMethod("strokeRect", context2d.StrokeRect);
        RectMethod("clearRect", context2d.ClearRect);
        VoidMethod("beginPath", static c => c.BeginPath());
        realm.DefineMethod(ctx, "moveTo", 2, (in call) => MoveTo(context2d, in call));
        realm.DefineMethod(ctx, "lineTo", 2, (in call) => LineTo(context2d, in call));
        realm.DefineMethod(ctx, "arc", 5, (in call) => Arc(context2d, in call));
        InstallPaths(realm, ctx, context2d);
        InstallTransforms(realm, ctx, context2d);
        InstallLines(realm, ctx, context2d);
        realm.DefineMethod(ctx, "createPattern", 2, (in call) => CreatePattern(host, in call));
        realm.DefineMethod(ctx, "rect", 4, (in call) => Rect(context2d, in call));
        VoidMethod("closePath", static c => c.ClosePath());
        realm.DefineMethod(ctx, "fill", (in call) =>
        {
            context2d.Fill(FillRule(in call, 0));
            return JsValue.Undefined;
        });
        VoidMethod("stroke", static c => c.Stroke());
        realm.DefineMethod(ctx, "fillText", 3, (in call) => FillText(context2d, in call));
        realm.DefineMethod(ctx, "strokeText", 3, (in call) => StrokeText(context2d, in call));
        realm.DefineMethod(ctx, "drawImage", 3, (in call) => DrawImage(context2d, host, in call));
        VoidMethod("save", static c => c.Save());
        VoidMethod("restore", static c => c.Restore());

        // measureText(text) — returns { width: ... }
        realm.DefineMethod(ctx, "measureText", 1, (in call) => MeasureText(context2d, in call));

        // Pixel access
        realm.DefineMethod(ctx, "getImageData", 4, (in call) => GetImageData(context2d, host, in call));
        realm.DefineMethod(ctx, "putImageData", 3, (in call) => PutImageData(context2d, in call));
        realm.DefineMethod(ctx, "createImageData", 2, (in call) => CreateImageData(host, in call));

        // No toDataURL here: HTML puts it on HTMLCanvasElement only, and a page reaches it from a context
        // through ctx.canvas. Adding it to the context would be a name feature detection could trip on.
        return new CanvasContext(ctx, context2d);

        // An operation that takes no arguments and answers undefined. The arity is left to NewMethod's
        // own default of zero, which is what each of these five was registered with.
        void VoidMethod(string name, Action<CanvasRenderingContext2D> draw) =>
            realm.DefineMethod(ctx, name, (in _) =>
            {
                draw(context2d);
                return JsValue.Undefined;
            });

        // One of the three (x, y, width, height) rectangle operations: all four coordinates or nothing.
        // The draw delegate is bound once per context here, not once per JS call.
        void RectMethod(string name, Action<float, float, float, float> draw) =>
            realm.DefineMethod(ctx, name, 4, (in call) =>
            {
                if (call.Length >= 4)
                    draw(Coordinate(call, 0), Coordinate(call, 1), Coordinate(call, 2), Coordinate(call, 3));
                return JsValue.Undefined;
            });
    }

    // ---- drawing-state setters --------------------------------------------------------------------

    /// <summary>
    /// The body behind <c>fillStyle</c>, <c>strokeStyle</c> and <c>font</c>: the ECMAScript
    /// <c>ToString</c> of the argument, handed to <paramref name="set"/>, and nothing at all when the
    /// assignment carried no argument.
    /// </summary>
    private static JsValue SetString(in JsCall call, Action<string> set)
    {
        if (call.Length > 0)
            set(call.Realm.ToJsString(call[0]));
        return JsValue.Undefined;
    }

    private static JsValue SetLineWidth(CanvasRenderingContext2D context2d, in JsCall call)
    {
        // A type test, not a coercion: only an actual JS number moves the pen width, so `ctx.lineWidth
        // = "4"` is ignored.
        if (call.Length > 0 && call[0].IsNumber)
            context2d.LineWidth = (float)call[0].AsNumber;
        return JsValue.Undefined;
    }

    private static JsValue SetTextAlign(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length == 0)
            return JsValue.Undefined;
        var value = call.Realm.ToJsString(call[0]);
        if (value is "start" or "end" or "left" or "right" or "center")
            context2d.TextAlign = value;
        return JsValue.Undefined;
    }

    private static JsValue SetGlobalAlpha(CanvasRenderingContext2D context2d, in JsCall call)
    {
        // Out-of-range and non-finite values are ignored rather than clamped (HTML §canvas): the state
        // keeps its previous value. As with lineWidth this is a type test rather than a coercion.
        if (call.Length > 0 && call[0].IsNumber && call[0].AsNumber is >= 0 and <= 1)
            context2d.GlobalAlpha = (float)call[0].AsNumber;
        return JsValue.Undefined;
    }

    private static JsValue SetGlobalCompositeOperation(CanvasRenderingContext2D context2d, in JsCall call)
    {
        // Coerced twice, as it always was: an object argument whose toString answers differently on the
        // second call sets a value the check did not approve, and reproducing that is what "preserve the
        // behaviour" means here. The state is the operator now rather than the string, so a second answer
        // that names no supported operator has nothing to be stored as and leaves the state unchanged.
        if (call.Length > 0
            && CanvasRenderingContext2D.IsSupportedCompositeOperation(call.Realm.ToJsString(call[0]))
            && CanvasRenderingContext2D.TryParseCompositeOperation(call.Realm.ToJsString(call[0]), out BCanvas.BlendMode operation))
            context2d.GlobalCompositeOperation = operation;
        return JsValue.Undefined;
    }

    // ---- drawing ----------------------------------------------------------------------------------

    private static JsValue MoveTo(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length >= 2)
            context2d.MoveTo(Coordinate(call, 0), Coordinate(call, 1));
        return JsValue.Undefined;
    }

    private static JsValue LineTo(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length >= 2)
            context2d.LineTo(Coordinate(call, 0), Coordinate(call, 1));
        return JsValue.Undefined;
    }

    private static JsValue Arc(CanvasRenderingContext2D context2d, in JsCall call)
    {
        var v = Numbers(in call, 5);
        if (v.All(double.IsFinite))
        {
            if (v[2] < 0) throw call.Realm.DomError("IndexSizeError", "Arc radius must not be negative.");
            context2d.Ellipse(v[0], v[1], v[2], v[2], 0, v[3], v[4], call.Length > 5 && call.Realm.ToBoolean(call[5]));
        }
        return JsValue.Undefined;
    }

    private static JsValue Rect(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length >= 4)
        {
            float x = Coordinate(call, 0), y = Coordinate(call, 1);
            float w = Coordinate(call, 2), h = Coordinate(call, 3);
            context2d.MoveTo(x, y);
            context2d.LineTo(x + w, y);
            context2d.LineTo(x + w, y + h);
            context2d.LineTo(x, y + h);
            context2d.ClosePath();
        }
        return JsValue.Undefined;
    }

    private static JsValue FillText(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length >= 3)
            context2d.FillText(call.Realm.ToJsString(call[0]), Coordinate(call, 1), Coordinate(call, 2));
        return JsValue.Undefined;
    }

    private static JsValue StrokeText(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length >= 3)
            context2d.StrokeText(call.Realm.ToJsString(call[0]), Coordinate(call, 1), Coordinate(call, 2));
        return JsValue.Undefined;
    }

    private static JsValue MeasureText(CanvasRenderingContext2D context2d, in JsCall call)
    {
        var text = call.Length > 0 ? call.Realm.ToJsString(call[0]) : string.Empty;
        var result = call.Realm.NewObject();
        call.Realm.DefineValue(result, "width", JsValue.Number(context2d.MeasureTextWidth(text)));
        return result;
    }

    /// <summary>
    /// A drawing coordinate: the ECMAScript <c>ToNumber</c> of the argument, because every one of these
    /// is a place a page may legitimately hand a string (<c>ctx.fillRect(x, y, "100", "50")</c>).
    /// </summary>
    private static float Coordinate(in JsCall call, int index) => (float)call.Realm.ToNumber(call[index]);

    // ---- pixel access -----------------------------------------------------------------------------

    internal static CanvasImageSource ImageSource(DomElement canvas) =>
        Contexts.TryGetValue(canvas, out var context)
            ? new(context.State.Bitmap, context.State.OriginClean, (context.State.Width, context.State.Height))
            : new(null, true, (Dimension(canvas, "width", DefaultWidth), Dimension(canvas, "height", DefaultHeight)));

    /// <summary>The image that a page wants to paint with. A canvas without an area is none, and that comes before everything else.</summary>
    private static CanvasImageSource ReadImageSource(IJsRealm realm, ICanvasHost host, JsValue value)
    {
        var image = host.ImageSource(value);
        if (image.CanvasSize is { Width: 0 } or { Height: 0 })
            throw realm.DomError("InvalidStateError", "The canvas has no pixels.");
        return image;
    }

    private static JsValue DrawImage(CanvasRenderingContext2D context, ICanvasHost host, in JsCall call)
    {
        if (call.Length < 3 || call.Length is 4 or 6 or 7 or 8)
            throw call.Realm.Error(JsErrorKind.TypeError, "drawImage requires 3, 5 or 9 arguments.");
        var image = ReadImageSource(call.Realm, host, call[0]);
        if (image.Bitmap is not { } bitmap) return JsValue.Undefined;
        float sx = 0, sy = 0, sw = bitmap.Width, sh = bitmap.Height;
        float dx, dy, dw = sw, dh = sh;
        if (call.Length >= 9)
        {
            sx = Coordinate(call, 1); sy = Coordinate(call, 2);
            sw = Coordinate(call, 3); sh = Coordinate(call, 4);
            dx = Coordinate(call, 5); dy = Coordinate(call, 6);
            dw = Coordinate(call, 7); dh = Coordinate(call, 8);
        }
        else
        {
            dx = Coordinate(call, 1); dy = Coordinate(call, 2);
            if (call.Length >= 5) { dw = Coordinate(call, 3); dh = Coordinate(call, 4); }
        }
        if (!float.IsFinite(sx) || !float.IsFinite(sy) || !float.IsFinite(sw) || !float.IsFinite(sh) ||
            !float.IsFinite(dx) || !float.IsFinite(dy) || !float.IsFinite(dw) || !float.IsFinite(dh))
            return JsValue.Undefined;
        if (sw < 0) { sx += sw; sw = -sw; }
        if (sh < 0) { sy += sh; sh = -sh; }
        if (dw < 0) { dx += dw; dw = -dw; }
        if (dh < 0) { dy += dh; dh = -dh; }
        if (sw == 0 || sh == 0 || dw == 0 || dh == 0) return JsValue.Undefined;
        // Crop to the source, shrinking the destination by the same fraction (no edge smearing).
        float left = Math.Max(0, sx), top = Math.Max(0, sy);
        float right = Math.Min(bitmap.Width, sx + sw), bottom = Math.Min(bitmap.Height, sy + sh);
        if (right <= left || bottom <= top) return JsValue.Undefined;
        context.DrawImage(bitmap,
            new System.Drawing.RectangleF(dx + (left - sx) * dw / sw, dy + (top - sy) * dh / sh,
                (right - left) * dw / sw, (bottom - top) * dh / sh),
            new System.Drawing.RectangleF(left, top, right - left, bottom - top), image.OriginClean);
        return JsValue.Undefined;
    }

    private static JsValue GetImageData(CanvasRenderingContext2D context2d, ICanvasHost host, in JsCall call)
    {
        if (!context2d.OriginClean)
            throw call.Realm.DomError("SecurityError", "The canvas contains cross-origin image pixels.");
        if (call.Length < 4)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'getImageData' on 'CanvasRenderingContext2D': 4 arguments required.");

        int sx = ToInt(call.Realm, call[0]), sy = ToInt(call.Realm, call[1]);
        int width = ToInt(call.Realm, call[2]), height = ToInt(call.Realm, call[3]);
        // Negative extents address the rectangle in the other direction rather than being an error.
        if (width < 0) { sx += width; width = -width; }
        if (height < 0) { sy += height; height = -height; }
        if (width == 0 || height == 0)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'getImageData' on 'CanvasRenderingContext2D': the source rectangle is empty.");
        // The rectangle is not clipped to the canvas — out-of-bounds pixels read as transparent black —
        // so its size is bounded by the argument alone and a page can name one no allocation could hold.
        if ((long)width * height > MaxImageDataPixels)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'getImageData' on 'CanvasRenderingContext2D': the source rectangle is too large.");

        byte[] pixels = context2d.GetImageData(sx, sy, width, height);
        return BuildImageData(call.Realm, host, pixels, width, height);
    }

    private static JsValue PutImageData(CanvasRenderingContext2D context2d, in JsCall call)
    {
        if (call.Length < 3)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'putImageData' on 'CanvasRenderingContext2D': 3 arguments required.");
        if (!call[0].IsObject)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'putImageData' on 'CanvasRenderingContext2D': parameter 1 is not of type 'ImageData'.");

        var imageData = call[0];
        int width = ToInt(call.Realm, call.Realm.GetProperty(imageData, "width"));
        int height = ToInt(call.Realm, call.Realm.GetProperty(imageData, "height"));
        if (width <= 0 || height <= 0)
            return JsValue.Undefined;

        byte[] pixels = ReadPixelBytes(call.Realm, call.Realm.GetProperty(imageData, "data"), width, height);
        context2d.PutImageData(pixels, width, height, ToInt(call.Realm, call[1]), ToInt(call.Realm, call[2]));
        return JsValue.Undefined;
    }

    // No context parameter: createImageData yields transparent black of the requested size and reads
    // nothing from the canvas it was called on.
    private static JsValue CreateImageData(ICanvasHost host, in JsCall call)
    {
        int width, height;
        if (call.Length >= 2)
        {
            // Magnitude, not Math.Abs: the sign is ignored here, and Math.Abs(int.MinValue) throws.
            width = Magnitude(ToInt(call.Realm, call[0]));
            height = Magnitude(ToInt(call.Realm, call[1]));
        }
        else if (call.Length == 1 && call[0].IsObject)
        {
            // createImageData(imagedata) — same dimensions, but transparent black rather than a copy.
            var source = call[0];
            width = ToInt(call.Realm, call.Realm.GetProperty(source, "width"));
            height = ToInt(call.Realm, call.Realm.GetProperty(source, "height"));
        }
        else
        {
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'createImageData' on 'CanvasRenderingContext2D': 2 arguments required.");
        }

        if (width == 0 || height == 0)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'createImageData' on 'CanvasRenderingContext2D': the source dimensions are zero.");
        if ((long)width * height > MaxImageDataPixels)
            throw call.Realm.Error(JsErrorKind.Error,
                "Failed to execute 'createImageData' on 'CanvasRenderingContext2D': the dimensions are too large.");

        return BuildImageData(call.Realm, host, new byte[(long)width * height * 4], width, height);
    }

    private static int Magnitude(int value) => value == int.MinValue ? int.MaxValue : Math.Abs(value);

    /// <summary>
    /// Builds an <c>ImageData</c>: <c>width</c>, <c>height</c> and a <c>data</c> array holding
    /// straight-alpha RGBA. <c>data</c> is built through the realm's <c>Uint8ClampedArray</c> so it is a
    /// real typed array; a realm without one falls back to a plain array, which keeps indexing working
    /// where the alternative would be no <c>ImageData</c> at all.
    /// </summary>
    private static JsValue BuildImageData(IJsRealm realm, ICanvasHost host, byte[] pixels, int width, int height)
    {
        var imageData = realm.NewObject();
        realm.DefineValue(imageData, "width", JsValue.Number(width));
        realm.DefineValue(imageData, "height", JsValue.Number(height));
        realm.DefineValue(imageData, "data", BuildPixelArray(realm, host, pixels));
        return imageData;
    }

    private static JsValue BuildPixelArray(IJsRealm realm, ICanvasHost host, byte[] pixels)
    {
        var window = host.Window;
        if (window.IsObject && realm.GetProperty(window, "Uint8ClampedArray") is { IsFunction: true } clampedArrayCtor)
        {
            try
            {
                return realm.Construct(clampedArrayCtor, [realm.NewArrayBuffer(pixels)]);
            }
            catch
            {
                // Fall through to the plain array below.
            }
        }

        var values = new JsValue[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
            values[i] = JsValue.Number(pixels[i]);
        return realm.NewArray(values);
    }

    /// <summary>
    /// The pixels of an <c>ImageData</c>, or <see langword="null"/> if the value is none. An object that looks like one is one
    /// here, as it is for <c>instanceof</c>.
    /// </summary>
    /// <param name="isView">The realm's own <c>ArrayBuffer.isView</c>.</param>
    internal static BBitmap? ReadImageData(IJsRealm realm, JsValue value, JsValue isView)
    {
        var (width, height) = (realm.GetProperty(value, "width"), realm.GetProperty(value, "height"));
        if (!width.IsNumber || !height.IsNumber || width.AsNumber is not (>= 1 and <= MaxImageDataPixels) ||
            height.AsNumber is not (>= 1 and <= MaxImageDataPixels) || width.AsNumber * height.AsNumber > MaxImageDataPixels)
            return null;

        return BufferSources.TryGetBytes(realm, realm.GetProperty(value, "data"), isView, out var bytes) &&
            bytes.Length == (long)width.AsNumber * (long)height.AsNumber * 4
                ? new BBitmap((int)width.AsNumber, (int)height.AsNumber, bytes, takeOwnership: true)
                : null;
    }

    /// <summary>
    /// Reads an <c>ImageData.data</c> back into bytes, whichever of the two shapes
    /// <see cref="BuildPixelArray"/> produced — and equally an <c>ImageData</c> the page built itself.
    /// </summary>
    private static byte[] ReadPixelBytes(IJsRealm realm, JsValue data, int width, int height)
    {
        var pixels = new byte[(long)width * height * 4];
        if (!data.IsObject)
            return pixels;

        for (uint i = 0; i < pixels.Length; i++)
        {
            var value = realm.GetIndex(data, i);
            if (value.IsMissing || value.IsUndefined)
                continue;
            // A typed array answers numbers, which need no engine entry; anything else is a page-built
            // ImageData whose elements go through the ECMAScript coercion, as they did before.
            double number = value.IsNumber ? value.AsNumber : realm.ToNumber(value);
            pixels[i] = (byte)Math.Clamp((int)Math.Round(number), 0, 255);
        }

        return pixels;
    }

    // ---- serialization ----------------------------------------------------------------------------

    /// <summary>
    /// <c>toDataURL(type, quality)</c>. An image format the encoders do not support is <b>not</b> an
    /// error: HTML requires falling back to <c>image/png</c>, and the returned URL names the type that
    /// was actually produced — which is exactly how a feature detector tells the difference. What is
    /// supported is whatever the registered codec catalog can encode (<see cref="ResolveEncodeFormat"/>).
    /// </summary>
    private static JsValue ToDataUrl(BBitmap? bitmap, bool isOriginClean, in JsCall call)
    {
        if (!isOriginClean)
            throw call.Realm.DomError("SecurityError", "The canvas contains cross-origin image pixels.");
        // "data:," is the spec's answer for a canvas with no pixels to serialize.
        if (bitmap is null || !BImageCodecs.IsRegistered)
            return JsValue.String("data:,");

        string requested = call.Length > 0 && !call[0].IsUndefined
            ? call.Realm.ToJsString(call[0])
            : "image/png";
        (ImageEncodeFormat format, string mediaType) = ResolveEncodeFormat(BImageCodecs.Catalog, requested);
        int quality = EncodeQuality(format, call[1]);

        byte[] encoded;
        try
        {
            encoded = bitmap.Encode(format, quality);
        }
        catch (Exception)
        {
            // An encoder that cannot produce this bitmap leaves the canvas unserializable rather than
            // taking the page's script down with it.
            return JsValue.String("data:,");
        }

        return encoded.Length == 0
            ? JsValue.String("data:,")
            : JsValue.String($"data:{mediaType};base64,{Convert.ToBase64String(encoded)}");
    }

    /// <summary>
    /// The format <c>toDataURL</c> produces for <paramref name="requested"/>, and the media type its URL
    /// names: a format whose MIME type matches ASCII case-insensitively (no trimming, no
    /// <c>image/jpg</c> alias) and that <paramref name="catalog"/> can encode, else <c>image/png</c> — even
    /// when PNG has no encoder either, and the encode then fails into <c>data:,</c>. The catalog is a
    /// parameter so tests can pin this without <c>BImageCodecs.Use</c>, which is process-global and final.
    /// </summary>
    internal static (ImageEncodeFormat Format, string MediaType) ResolveEncodeFormat(MediaCodecCatalog catalog, string requested)
    {
        // Ascii.EqualsIgnoreCase is HTML's "ASCII case-insensitive" by definition: any non-ASCII character
        // is a mismatch, whatever Unicode case mapping would make of it.
        foreach (ImageEncodeFormat format in Enum.GetValues<ImageEncodeFormat>())
        {
            string mediaType = format.GetMimeType();
            if (Ascii.EqualsIgnoreCase(requested, mediaType) && catalog.FindEncoder(format) is not null)
                return (format, mediaType);
        }

        return (ImageEncodeFormat.Png, ImageEncodeFormat.Png.GetMimeType());
    }

    /// <summary>
    /// The quality handed to the encoder. HTML reads <paramref name="quality"/> only for a lossy format and
    /// only when it is a number in [0, 1] (a type test, not a coercion); the default is ours to pick.
    /// <c>ImageEncodeOptions</c> rejects anything outside 1..100, so a lossless format always gets 100 and a
    /// lossy 0 is clamped to 1: forwarding the page's value is what made <c>toDataURL('image/png', 0)</c>
    /// answer <c>data:,</c>.
    /// </summary>
    internal static int EncodeQuality(ImageEncodeFormat format, JsValue quality)
    {
        if (format is not (ImageEncodeFormat.Jpeg or ImageEncodeFormat.WebP))
            return 100;
        return quality.IsNumber && quality.AsNumber is >= 0 and <= 1
            ? Math.Clamp((int)Math.Round(quality.AsNumber * 100), 1, 100)
            : 92;
    }

    /// <summary>
    /// An integer argument, truncated the way the canvas APIs take one. <c>Missing</c> is zero without
    /// entering the engine: <c>ToNumber</c> of a value that was never supplied is not a question the
    /// realm should be asked.
    /// </summary>
    private static int ToInt(IJsRealm realm, JsValue value)
    {
        if (value.IsMissing)
            return 0;

        double number = realm.ToNumber(value);
        if (double.IsNaN(number) || double.IsInfinity(number))
            return 0;
        return (int)Math.Clamp(Math.Truncate(number), int.MinValue, int.MaxValue);
    }
}
