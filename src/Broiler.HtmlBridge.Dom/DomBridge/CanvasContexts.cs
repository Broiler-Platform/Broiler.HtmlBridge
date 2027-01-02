using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.Graphics.Imaging;
using Broiler.HtmlBridge.Dom.Features;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// The contexts that a host supplies for canvases (<see cref="DomBridgeSessionOptions.CanvasContexts"/>): their life, and what they
/// need to know of the page.
/// </summary>
public sealed partial class DomBridge
{
    private readonly ICanvasContextProvider? _canvasContextProvider;

    /// <summary>
    /// The context of each canvas that has one of these. It lives as long as the canvas, like the one of two dimensions that
    /// <see cref="CanvasBinding"/> keeps.
    /// </summary>
    private readonly ConditionalWeakTable<DomElement, ICanvasContext> _suppliedContexts = [];

    private ICanvasContextSession? _canvasContexts;
    private CanvasContextHost? _canvasContextHost;

    /// <summary>The names that the contexts have put on the global object, such as <c>WebGLRenderingContext</c>.</summary>
    private IReadOnlyList<string> _canvasContextGlobals = [];

    /// <summary>The realm's own <c>ArrayBuffer.isView</c>, from before any script of the page ran.</summary>
    private JsValue _isBufferView;

    private void RegisterCanvasContexts()
    {
        if (_canvasContextProvider is null)
            return;

        _isBufferView = BufferSources.IsViewFunction(Realm);
        HashSet<string> before = [.. GlobalOwnPropertyNames()];
        _canvasContexts = _canvasContextProvider.Begin(_canvasContextHost = new CanvasContextHost(this));
        _canvasContextGlobals = [.. GlobalOwnPropertyNames().Where(name => !before.Contains(name))];
    }

    private void EndCanvasContexts()
    {
        _canvasContexts?.Dispose();
        _canvasContextHost?.Dispose();
        (_canvasContexts, _canvasContextHost) = (null, null);
        _canvasContextGlobals = [];
        _suppliedContexts.Clear();
    }

    /// <summary>What <c>InteractiveSession.WorkArrived</c> tells a host.</summary>
    internal event Action? WorkArrived;

    void Dom.Runtime.ITaskMonitor.FrameEnded() => _canvasContexts?.EndFrame();

    private static bool IsCanvas(DomElement element) =>
        IsHtmlNamespace(element) && element.TagName.Equals("canvas", StringComparison.OrdinalIgnoreCase);

    ICanvasContext? ICanvasHost.SuppliedContextOf(DomElement element) =>
        _suppliedContexts.TryGetValue(element, out var context) ? context : null;

    ICanvasContext? ICanvasHost.GetSuppliedContext(JsValue canvas, DomElement element, string type, JsValue options)
    {
        if (_canvasContexts?.GetContext(canvas, type, options) is not { } context)
            return null;

        // To read the options can run the page's script, which can have asked for a context of two dimensions meanwhile.
        if (CanvasBinding.HasContext(element))
            return null;

        if (!_suppliedContexts.TryGetValue(element, out _))
        {
            _suppliedContexts.Add(element, context);
            OnCanvasContextCreated(element);
        }

        return context;
    }

    void IAttributesHost.WriteAttribute(DomElement element, string name, string value) => WriteAttribute(element, name, value);

    void ICanvasHost.WriteAttribute(DomElement canvas, string name, string value) => WriteAttribute(canvas, name, value);

    private void WriteAttribute(DomElement element, string name, string value)
    {
        // What changes, the tree tells (OnElementStateMutation).
        if (IsCanvas(element) && (name.Equals("width", StringComparison.OrdinalIgnoreCase) || name.Equals("height", StringComparison.OrdinalIgnoreCase)) &&
            TryGetAttribute(element, name, out var present) && present == value)
            OnCanvasSizeChanged(element);
        else
            SetAttr(element, name, value);
    }

    /// <summary>The page has set or taken away the <c>width</c> or the <c>height</c> of a canvas, in whatever way.</summary>
    private void OnCanvasSizeChanged(DomElement canvas)
    {
        if (!_suppliedContexts.TryGetValue(canvas, out var context))
        {
            CanvasBinding.OnSizeChanged(canvas);
            return;
        }

        var (width, height) = CanvasBinding.SizeOf(canvas);
        context.Resize(width, height);
    }

    /// <summary>
    /// The pixels of a canvas as a script finds them now, whatever context it has. One without a context is empty, and it gets
    /// none by this: then it could not have one of another kind any more.
    /// </summary>
    private CanvasImageSource PixelsOf(DomElement canvas)
    {
        var hasSuppliedContext = _suppliedContexts.TryGetValue(canvas, out var context);
        if (!hasSuppliedContext && CanvasBinding.HasContext(canvas))
            return CanvasBinding.ImageSource(canvas);

        var size = CanvasBinding.SizeOf(canvas);
        var pixels = size is not { Width: > 0, Height: > 0 } ? null
            : hasSuppliedContext ? context!.CopyPicture()
            : new CanvasRenderingContext2D(size.Width, size.Height).Bitmap;
        return new(pixels, OriginClean: true, size);
    }

    CanvasImageSource ICanvasHost.PixelsOf(DomElement canvas) => PixelsOf(canvas);

    private CanvasImage? ImageOf(JsValue value)
    {
        if (!value.IsObject)
            return null;
        if (!_jsObjects.TryGetNode(value, out var node))
            return CanvasBinding.ReadImageData(Realm, value, _isBufferView) is { } data ? new CanvasImage { Pixels = data } : null;
        if (node is not DomElement element)
            return null;

        if (IsImageElement(element))
        {
            var state = ImageStateFor(element);
            return new CanvasImage { Pixels = state.Bitmap, IsOriginClean = state.OriginClean };
        }

        if (IsCanvas(element))
        {
            var pixels = PixelsOf(element);
            return new CanvasImage { Pixels = pixels.Bitmap, IsOriginClean = pixels.OriginClean };
        }

        return IsHtmlNamespace(element) && element.TagName.Equals("video", StringComparison.OrdinalIgnoreCase)
            ? new CanvasImage { Unsupported = "HTMLVideoElement" }
            : null;
    }

    private sealed class CanvasContextHost(DomBridge bridge) : ICanvasContextHost, IDisposable
    {
        private readonly CancellationTokenSource _end = new();

        public IJsRealm Realm => bridge.Realm;

        public bool HasOwnContext(JsValue canvas) => ElementOf(canvas) is { } element && CanvasBinding.HasContext(element);

        public (int Width, int Height) GetSize(JsValue canvas) => ElementOf(canvas) is { } element ? CanvasBinding.SizeOf(element) : default;

        public CanvasImage? GetImage(JsValue value) => bridge.ImageOf(value);

        public bool DispatchEvent(JsValue canvas, JsValue @event)
        {
            if (ElementOf(canvas) is not { } element)
                return false;

            Realm.DefineValue(@event, "isTrusted", JsValue.True);
            return !bridge.DispatchAsScriptOfTarget(element, @event);
        }

        public void QueueTask(Action task, TimeSpan delay)
        {
            ArgumentNullException.ThrowIfNull(task);

            if (delay <= TimeSpan.Zero)
                bridge._eventLoop.QueueTask(task);
            else
                _ = QueueTaskAfter(delay, task);
        }

        // The event loop has a clock of its own, which goes on as soon as the page has nothing to do. This waits for the world
        // outside, in real time, and no page waits for it.
        private async Task QueueTaskAfter(TimeSpan delay, Action task)
        {
            try
            {
                await Task.Delay(delay, _end.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            bridge._eventLoop.QueueTask(task);
            bridge.WorkArrived?.Invoke();
        }

        public void Dispose() => _end.Cancel();

        private DomElement? ElementOf(JsValue canvas) =>
            bridge._jsObjects.TryGetNode(canvas, out var node) && node is DomElement element && IsCanvas(element) ? element : null;
    }
}
