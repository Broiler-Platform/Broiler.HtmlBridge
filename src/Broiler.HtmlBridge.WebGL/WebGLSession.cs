using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.WebGL;
using Broiler.Graphics.WebGL.JSeal;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>WebGL for one page: what the bridge asks goes to the binding, and what the binding asks to the page.</summary>
internal sealed class WebGLSession : ICanvasContextSession, IWebGLScriptHost
{
    private readonly WebGLCanvasContexts _owner;
    private readonly ICanvasContextHost _page;
    private readonly WebGLBudget _budget;
    private readonly WebGLBinding _binding;

    /// <summary>The context of each canvas, for as long as the page has the canvas.</summary>
    private readonly ConditionalWeakTable<object, CanvasContext> _contexts = [];

    private int _turn;
    private int _taskThread;
    private bool _runsElsewhere;

    public WebGLSession(WebGLCanvasContexts owner, ICanvasContextHost page)
    {
        _owner = owner;
        _page = page;
        _budget = new WebGLBudget(owner.MaxBytesPerPage, owner.MaxContextsPerPage);
        _binding = WebGLBinding.Install(page.Realm, this);
    }

    public ICanvasContext? GetContext(JsValue canvas, string type, JsValue options)
    {
        if (_taskThread != 0)
            _runsElsewhere = _taskThread != Environment.CurrentManagedThreadId;

        JsValue found = _binding.GetContext(canvas, type, options);
        if (!found.IsObject || !_contexts.TryGetValue(canvas.ObjectIdentity!, out CanvasContext? context))
            return null;

        context.Object = found;
        return context;
    }

    /// <summary>
    /// A script's first call makes its context current, and the end of the task lets go of it.
    /// </summary>
    /// <remarks>
    /// Broiler.VM runs scripts on a thread of the realm's, and nobody can say there when a task ends. So there is no turn for a whole
    /// task, and the binding opens one for every call. One on this thread would do harm: it would keep a context that the page needs
    /// on the other one.
    /// </remarks>
    public void BeginTask()
    {
        _taskThread = Environment.CurrentManagedThreadId;
        _turn = _runsElsewhere ? 0 : WebGLTurn.Begin();
    }

    public void EndTask()
    {
        _taskThread = 0;
        WebGLTurn.End(_turn);
    }

    public void EndFrame()
    {
        foreach ((_, CanvasContext context) in _contexts)
            context.EndFrame();
    }

    public void Dispose() => _binding.Dispose();

    // ---- what the binding asks ---------------------------------------------------------------------

    public bool HasOtherContext(JsValue canvas) => _page.HasOwnContext(canvas);

    public bool TryCreateContext(JsValue canvas, WebGLContextAttributes attributes, bool isWebGL2, [NotNullWhen(true)] out WebGLContext? context, out string diagnostic)
    {
        context = null;
        if (attributes.FailIfMajorPerformanceCaveat && _owner.HasPerformanceCaveat)
        {
            diagnostic = "The page would rather have none than one whose pictures go through the memory of the CPU.";
            return false;
        }

        if (!_owner.TryGetDevice(out WebGLDevice? device))
        {
            diagnostic = _owner.Diagnostic ?? "The host has closed the graphics driver.";
            return false;
        }

        (int width, int height) = _page.GetSize(canvas);
        if (isWebGL2)
        {
            device.TryCreateWebGL2Context(attributes, width, height, out WebGL2Context? created, out diagnostic, _budget);
            context = created;
        }
        else
        {
            device.TryCreateContext(attributes, width, height, out context, out diagnostic, _budget);
        }

        if (context is null)
        {
            RenderLogger.LogWarning(LogCategory.JavaScript, nameof(WebGLSession), $"A canvas gets no context for WebGL. {diagnostic}");
            return false;
        }

        _contexts.AddOrUpdate(canvas.ObjectIdentity!, new CanvasContext(context, width, height));
        return true;
    }

    public bool TryGetImage(JsValue value, [NotNullWhen(true)] out WebGLImage? image)
    {
        image = _page.GetImage(value) is { } it
            ? new WebGLImage { Picture = it.Pixels, IsOriginClean = it.IsOriginClean, Unsupported = it.Unsupported }
            : null;
        return image is not null;
    }

    public bool DispatchContextEvent(JsValue canvas, string type, string statusMessage) =>
        _page.DispatchEvent(canvas, _binding.NewContextEvent(type, statusMessage));

    public void QueueTask(Action task, TimeSpan delay) => _page.QueueTask(task, delay);

    private sealed class CanvasContext(WebGLContext context, int width, int height) : ICanvasContext
    {
        private int _width = width;
        private int _height = height;

        public JsValue Object { get; set; }

        public ILiveSurface Surface => context.Surface;

        // A lost context has no picture, and the canvas looks as if nobody had ever drawn on it.
        public BBitmap CopyPicture() =>
            context.IsContextLost ? new BBitmap(Math.Max(_width, 1), Math.Max(_height, 1)) : context.CopyDrawingBuffer();

        public void Resize(int width, int height)
        {
            (_width, _height) = (width, height);
            context.Resize(width, height);
        }

        public void EndFrame() => context.EndFrame();
    }
}
