using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A kind of context that a host has for canvases, <c>stand-in</c>. It draws nothing: each canvas with one is blue, half
/// transparent. And it writes down what the bridge asks of it.
/// </summary>
internal sealed class StandInContexts : ICanvasContextProvider
{
    /// <summary>What the bridge has asked, in order.</summary>
    public List<string> Log { get; } = [];

    /// <summary>The page that came last.</summary>
    public ICanvasContextHost? Page { get; private set; }

    /// <summary>The canvases with a context, in the order in which they got it.</summary>
    public List<JsValue> Canvases { get; } = [];

    /// <summary>Called when a page asks for a context, with its type.</summary>
    public event Action<string>? Asked;

    /// <summary>Whether the tasks and the frames are written down, too.</summary>
    public bool LogsTasks { get; init; }

    public ICanvasContextSession Begin(ICanvasContextHost page)
    {
        Page = page;
        Log.Add("begin");

        // As WebGL does it: the interface is made when somebody asks for it.
        var realm = page.Realm;
        realm.DefineAccessor(realm.Global, "StandInRenderingContext", (in call) =>
        {
            Log.Add("interface");
            var made = call.Realm.NewObject();
            call.Realm.DefineValue(call.Realm.Global, "StandInRenderingContext", made);
            return made;
        }, null);

        // What a page has to ask the host, for a script.
        Define("imageOf", 1, (in call) => JsValue.String(Describe(page.GetImage(call[0]))));
        Define("sizeOf", 1, (in call) => JsValue.String(page.GetSize(call[0]).ToString()));
        Define("fire", 2, (in call) => JsValue.Boolean(page.DispatchEvent(call[0], call[1])));
        Define("later", 2, (in call) =>
        {
            var (task, scripts) = (call[0], call.Realm);
            page.QueueTask(() => scripts.Invoke(task, JsValue.Undefined, []), TimeSpan.FromMilliseconds(call.Realm.ToNumber(call[1])));
            return JsValue.Undefined;
        });
        return new Session(this, page);

        void Define(string name, int length, JsNativeFunction body) => realm.DefineValue(realm.Global, name, realm.NewMethod(name, body, length));
    }

    private static string Describe(CanvasImage? image) => image switch
    {
        null => "none",
        { Unsupported: { } name } => name,
        { Pixels: null } => "no pixels",
        { Pixels: { } pixels } => $"{pixels.Width}x{pixels.Height} {Describe(pixels.GetPixel(0, 0))}{(image.IsOriginClean ? "" : " of another origin")}",
    };

    private static string Describe(BColor color) => $"{color.R},{color.G},{color.B},{color.A}";

    private sealed class Session(StandInContexts owner, ICanvasContextHost page) : ICanvasContextSession
    {
        private readonly Dictionary<object, Context> _contexts = [];
        private int _thread;

        public ICanvasContext? GetContext(JsValue canvas, string type, JsValue options)
        {
            owner.Log.Add($"get {type}{(options.IsMissing ? "" : " with options")}");
            owner.Asked?.Invoke(type);
            if (type != "stand-in" || page.HasOwnContext(canvas))
                return null;
            if (_contexts.TryGetValue(canvas.ObjectIdentity!, out var context))
                return context;

            // To read the options can run the page's script.
            if (options.IsObject)
                page.Realm.GetProperty(options, "wish");
            owner.Canvases.Add(canvas);
            return _contexts[canvas.ObjectIdentity!] = new Context(owner, page, page.GetSize(canvas));
        }

        public void BeginTask()
        {
            _thread = Environment.CurrentManagedThreadId;
            if (owner.LogsTasks)
                owner.Log.Add("(");
        }

        public void EndTask()
        {
            Assert.Equal(_thread, Environment.CurrentManagedThreadId);
            if (owner.LogsTasks)
                owner.Log.Add(")");
        }

        public void EndFrame()
        {
            if (owner.LogsTasks)
                owner.Log.Add("frame");
        }

        public void Dispose() => owner.Log.Add("end");
    }

    private sealed class Context(StandInContexts owner, ICanvasContextHost page, (int Width, int Height) size) : ICanvasContext
    {
        private (int Width, int Height) _size = size;

        public JsValue Object { get; } = page.Realm.NewObject();

        public ILiveSurface Surface { get; } = new BBitmapSurface();

        public BBitmap CopyPicture()
        {
            owner.Log.Add("copy");
            var picture = new BBitmap(_size.Width, _size.Height);
            picture.Clear(new BColor(0, 0, 255, 128));
            return picture;
        }

        public void Resize(int width, int height)
        {
            owner.Log.Add($"{width}x{height}");
            _size = (width, height);
        }
    }
}
