using System.Diagnostics.CodeAnalysis;
using Broiler.Graphics.WebGL;
using Broiler.HtmlBridge.Logging;

namespace Broiler.HtmlBridge;

/// <summary>
/// Gives the canvases of pages their contexts for <c>webgl</c> and <c>webgl2</c>. A host hands it to
/// <see cref="DomBridgeSessionOptions.CanvasContexts"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is an early preview.</b> It does not conform to the specification yet, and nobody has reviewed it. Khronos asks such an
/// implementation not to be on unless somebody has turned it on, so a browser needs a setting for it that says so, and
/// <see cref="WebGLShaderTrust.UntrustedAtOwnRisk"/>.
/// </para>
/// <para>
/// One of these serves all pages of a host. It looks for the graphics driver when the first page wants a context, on a thread of its
/// own: Windows wants the device to go on the thread that has created it, and the thread of a page may be gone by then.
/// </para>
/// </remarks>
public sealed class WebGLCanvasContexts : ICanvasContextProvider, IDisposable
{
    private readonly WebGLDeviceOptions _options;
    private readonly Lock _gate = new();
    private readonly ManualResetEventSlim _isOver = new();
    private Thread? _deviceThread;
    private WebGLDevice? _device;
    private bool _isDisposed;

    /// <param name="options">How to open the graphics driver, and who has written the pages' scripts.</param>
    public WebGLCanvasContexts(WebGLDeviceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <summary>How many bytes of the graphics card's memory the contexts of one page may use together.</summary>
    public long MaxBytesPerPage { get; init; } = 1L << 30;

    /// <summary>
    /// How many contexts one page can have at a time. If it creates another one, the one that was not used for the longest time is
    /// lost. Chromium has the same number.
    /// </summary>
    public int MaxContextsPerPage { get; init; } = 16;

    /// <summary>
    /// Whether a page that asks for <c>failIfMajorPerformanceCaveat</c> gets no context. The pictures go through the memory of the
    /// CPU on their way to the screen, and the specification has that as an example of such a caveat. A host that takes them from
    /// the graphics card itself can say no here.
    /// </summary>
    public bool HasPerformanceCaveat { get; init; } = true;

    /// <summary>
    /// Whether there is a graphics driver that will do. To ask opens it, which takes a moment the first time, and pages do that
    /// only when they want a context.
    /// </summary>
    public bool HasDriver => TryGetDevice(out _);

    /// <summary>What kind of graphics driver there is, or why there is none. Null before anybody has asked for one.</summary>
    public string? Diagnostic { get; private set; }

    /// <inheritdoc/>
    public ICanvasContextSession Begin(ICanvasContextHost page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new WebGLSession(this, page);
    }

    /// <summary>Closes the graphics driver. Contexts that pages still have are lost.</summary>
    public void Dispose()
    {
        Thread? thread;
        lock (_gate)
        {
            _isDisposed = true;
            thread = _deviceThread;
            _deviceThread = null;
        }

        _isOver.Set();
        thread?.Join();
    }

    internal bool TryGetDevice([NotNullWhen(true)] out WebGLDevice? device)
    {
        lock (_gate)
        {
            if (!_isDisposed && _deviceThread is null)
            {
                using var isReady = new ManualResetEventSlim();
                _deviceThread = new Thread(() => KeepDevice(isReady)) { IsBackground = true, Name = "WebGL device" };
                _deviceThread.Start();
                isReady.Wait();
            }

            device = _isDisposed ? null : _device;
            return device is not null;
        }
    }

    private void KeepDevice(ManualResetEventSlim isReady)
    {
        string diagnostic = "";
        try
        {
            WebGLDevice.TryCreate(_options, out _device, out diagnostic);
        }
        catch (Exception exception)
        {
            diagnostic = $"There is no WebGL: {exception.Message}";
        }
        finally
        {
            Diagnostic = diagnostic;
            if (_device is null)
                RenderLogger.LogWarning(LogCategory.JavaScript, nameof(WebGLCanvasContexts), diagnostic);
            isReady.Set();
        }

        _isOver.Wait();
        _device?.Dispose();
        _device = null;
    }
}
