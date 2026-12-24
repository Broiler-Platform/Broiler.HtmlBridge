using System.Globalization;
using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.Graphics.Imaging;
using Broiler.JSeal;
using Broiler.Net.Http;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>Image requests owned by DOM elements, including detached images created by Image().</summary>
public sealed partial class DomBridge
{
    private readonly ConditionalWeakTable<DomElement, ImageState> _images = new();
    private readonly Func<byte[], BBitmap> _decodeImage;

    private sealed class ImageState
    {
        public int Generation;
        public bool Complete = true;
        public bool Broken;
        public bool OriginClean = true;
        public BBitmap? Bitmap;
    }

    private static bool IsImageElement(DomElement element) =>
        IsHtmlNamespace(element) && element.TagName.Equals("img", StringComparison.OrdinalIgnoreCase);

    private void RegisterImageConstructor(JsValue window)
    {
        var constructor = Realm.NewConstructor("Image", (in call) =>
        {
            if (call.NewTarget.IsMissing)
                throw call.Realm.Error(JsErrorKind.TypeError, "Image must be constructed with new.");
            var element = CurrentScriptDomDocument().CreateElementNS(DomNamespaces.Html, "img");
            if (call.Length > 0)
                SetAttr(element, "width", ToImageDimension(call.Realm.ToNumber(call[0])).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (call.Length > 1)
                SetAttr(element, "height", ToImageDimension(call.Realm.ToNumber(call[1])).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return WrapNode(element);
        }, 0);
        var prototype = PrototypeHandleOfInterface("HTMLImageElement");
        if (prototype.IsObject)
            Realm.SetProperty(constructor, "prototype", prototype);
        DefineWindowGlobal(window, "Image", constructor);
    }

    private static uint ToImageDimension(double value)
    {
        if (!double.IsFinite(value)) return 0;
        var integer = Math.Truncate(value) % 4294967296d;
        return (uint)(integer < 0 ? integer + 4294967296d : integer);
    }

    private ImageState ImageStateFor(DomElement element)
    {
        if (_images.TryGetValue(element, out var state)) return state;
        state = new ImageState();
        _images.Add(element, state);
        if (HasAttr(element, "src")) UpdateImage(element);
        return state;
    }

    private void InstallImageState(JsValue wrapper, DomElement element)
    {
        var state = ImageStateFor(element);
        Realm.DefineAccessor(wrapper, "complete", (in _) => JsValue.Boolean(state.Complete), null);
        Realm.DefineAccessor(wrapper, "naturalWidth", (in _) => JsValue.Number(state.Bitmap?.Width ?? 0), null);
        Realm.DefineAccessor(wrapper, "naturalHeight", (in _) => JsValue.Number(state.Bitmap?.Height ?? 0), null);
        DefineCrossOrigin(wrapper, element);
    }

    /// <summary>
    /// <c>crossOrigin</c>, which an image and a script have. It is a nullable <c>DOMString</c>: <c>null</c> stands for no
    /// attribute, and takes it away. An attribute that says "null" would have the resource fetched with CORS.
    /// </summary>
    private void DefineCrossOrigin(JsValue wrapper, DomElement element) =>
        Realm.DefineAccessor(wrapper, "crossOrigin",
            (in _) => JsValue.String(GetAttr(element, "crossorigin")),
            (in call) =>
            {
                if (call.Length == 0 || call[0].IsNullish) RemoveAttr(element, "crossorigin");
                else SetAttr(element, "crossorigin", call.Realm.ToJsString(call[0]));
                return JsValue.Undefined;
            });

    // An unsigned long: null is 0, and so is what is no number.
    private static JsValue SetImageDimension(DomElement element, string dimension, in JsCall call)
    {
        SetAttr(element, dimension, ToImageDimension(call.Length > 0 ? call.Realm.ToNumber(call[0]) : 0).ToString(CultureInfo.InvariantCulture));
        return JsValue.Undefined;
    }

    private JsValue ImageDimension(DomElement element, string dimension)
    {
        var bitmap = ImageStateFor(element).Bitmap;
        return Dom.Features.ComputedStyleBinding.GetUsedDimension(this, dimension, element,
            bitmap is null ? 0 : dimension == "width" ? bitmap.Width : bitmap.Height);
    }

    private void UpdateImage(DomElement element)
    {
        if (_disposed) return;
        var state = _images.GetValue(element, static _ => new ImageState());
        int generation = ++state.Generation;
        state.Bitmap = null;
        state.Broken = false;
        var source = GetAttr(element, "src");
        state.Complete = string.IsNullOrWhiteSpace(source);
        if (source is null) return;

        var document = GetOwningDocument(element);
        var client = DocumentContextFor(element);
        var request = RequestContext.Subresource(client, RequestDestination.Image,
            CorsSettings.Parse(GetAttr(element, "crossorigin")));
        var url = ResolveInDocumentOf(element, source);
        var timing = new ResourceTimingRequest("img", client, ResourceTimingSink);

        // Like inserted scripts, loading is a due-now host task. The load window sees the work,
        // listeners can be assigned after src, and no JavaScript runs on a worker thread.
        if (string.IsNullOrWhiteSpace(source))
        {
            _eventLoop.QueueTask(() =>
            {
                if (!IsCurrent()) return;
                state.Broken = true;
                state.Complete = true;
                NoteRenderStateChange();
                DispatchEvent("error");
            });
        }
        else
        {
            _eventLoop.StartAsync(
                token => _resources.LoadImageAsync(url, request, timing, token),
                (resource, ex) =>
                {
                    if (!IsCurrent()) return;
                    string eventType;
                    if (ex is null && resource.Bytes is not null)
                    {
                        try
                        {
                            var bitmap = _decodeImage(resource.Bytes);
                            if (!IsCurrent()) { bitmap.Dispose(); return; }
                            state.Bitmap = bitmap;
                            state.OriginClean = resource.OriginClean;
                            eventType = "load";
                        }
                        catch (Exception decodeEx) when (decodeEx is not OutOfMemoryException && decodeEx is not StackOverflowException)
                        {
                            if (!IsCurrent()) return;
                            state.Broken = true;
                            eventType = "error";
                        }
                    }
                    else
                    {
                        state.Broken = true;
                        eventType = "error";
                    }

                    state.Complete = true;
                    NoteRenderStateChange();
                    DispatchEvent(eventType);
                });
        }

        // As the script of the image's document: the window was the page's for an image in a document without
        // one, which a frame's script can make, and the handler it gave the image ran as the page's.
        void DispatchEvent(string eventType)
        {
            RunAsScriptOf(document, () =>
            {
                WrapNode(element);
                var evt = Realm.NewObject();
                Realm.DefineValue(evt, "type", JsValue.String(eventType));
                Realm.DefineValue(evt, "bubbles", JsValue.False);
                _eventDispatch.DispatchEventOnElement(element, evt);
            });
        }

        bool IsCurrent() => !_disposed && _images.TryGetValue(element, out var current) &&
            ReferenceEquals(current, state) && generation == state.Generation &&
            ReferenceEquals(document, GetOwningDocument(element)) &&
            TryGetDocumentContext(ResponsibleDocumentOf(document), out _);
    }

    Dom.Features.CanvasImageSource Dom.Features.ICanvasHost.ImageSource(JsValue value)
    {
        if (!value.IsObject || !_jsObjects.TryGetNode(value, out var node) || node is not DomElement element)
            throw Realm.Error(JsErrorKind.TypeError, "drawImage requires an image or canvas element.");
        if (IsImageElement(element))
        {
            var state = ImageStateFor(element);
            if (state.Broken) throw Realm.DomError("InvalidStateError", "The image is broken.");
            return new(state.Bitmap, state.OriginClean);
        }
        if (IsHtmlNamespace(element) && element.TagName.Equals("canvas", StringComparison.OrdinalIgnoreCase))
            return Dom.Features.CanvasBinding.ImageSource(element);
        throw Realm.Error(JsErrorKind.TypeError, "Unsupported drawImage source.");
    }
}
