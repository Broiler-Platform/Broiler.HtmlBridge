using Broiler.Graphics.Imaging;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Contexts that a host supplies for canvases (<see cref="DomBridgeSessionOptions.CanvasContexts"/>), with one that draws
/// nothing in the place of WebGL. What pages are to see was measured in Chromium 159, with <c>webgl</c> in its place.
/// </summary>
public class CanvasContextTests
{
    private const string Url = "https://example.test/canvas-contexts";

    private const string Page = "<!DOCTYPE html><html><body><canvas id=\"c\" width=\"4\" height=\"2\"></canvas><div id=\"out\"></div></body></html>";

    private const string Helpers =
        "var c = document.getElementById('c');" +
        "function done() { document.getElementById('out').textContent = [].map.call(arguments, String).join(' | '); }";

    private static string Run(ICanvasContextProvider? contexts, string script, string page = Page)
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new() { CanvasContexts = contexts, ImageDecoder = OnePixel }));
        var html = engine.Execute([Helpers, script], page, Url);
        Assert.NotNull(html);
        return PageProbe.OutOf(html, decode: true);
    }

    private static BBitmap OnePixel(byte[] _) => new(1, 1, [1, 2, 3, 255]);

    [Fact]
    public void WithoutAHostsContextsThereIsOnlyTheOneOfTwoDimensions() =>
        Assert.Equal("null | null | null | true | undefined", Run(null,
            "done(c.getContext('webgl'), c.getContext('webgl2'), c.getContext('stand-in'), !!c.getContext('2d'), typeof StandInRenderingContext);"));

    [Fact]
    public void AHostCanHaveItsOwnKind()
    {
        var contexts = new StandInContexts();

        Assert.Equal("true | null | true", Run(contexts, """
            var first = c.getContext('stand-in');
            done(typeof first === 'object', c.getContext('bitmaprenderer'), c.getContext('stand-in', { wish: 1 }) === first);
            """));
        Assert.Equal(["begin", "get stand-in", "get bitmaprenderer", "get stand-in with options", "end"], contexts.Log);
    }

    /// <summary>A canvas has one kind of context for life, whichever it gets first. It is asked for by its exact name.</summary>
    [Fact]
    public void ACanvasHasOneKindOfContextForLife() =>
        Assert.Equal("true | null | true | null | null | true", Run(new StandInContexts(), """
            var d = document.createElement('canvas'), e = document.createElement('canvas');
            done(!!c.getContext('stand-in'), c.getContext('2d'),
                !!d.getContext('2d'), d.getContext('stand-in'),
                e.getContext('STAND-IN'), !!e.getContext('2d'));
            """));

    /// <summary>To read the options can run the page's script. If that gets a context of two dimensions, it is the one.</summary>
    [Fact]
    public void AContextThatCameWhileTheOptionsWereReadStays() =>
        Assert.Equal("null | true | true", Run(new StandInContexts(), """
            var two, answer = c.getContext('stand-in', { get wish() { two = c.getContext('2d'); } });
            done(answer, !!two, c.getContext('2d') === two && c.getContext('stand-in') === null);
            """));

    /// <summary>A canvas that is only looked at gets no context by that, and can have one of any kind afterwards.</summary>
    [Fact]
    public void ALookAtACanvasGivesItNoContext() =>
        Assert.Equal("data:, | true", Run(new StandInContexts(), "done(c.toDataURL(), !!c.getContext('stand-in'));"));

    /// <summary>
    /// The context hears of each size that the page gives the canvas, in whatever way, and also of the one that it has. In
    /// Chromium, this one keeps the picture of WebGL, and that is for the context to know.
    /// </summary>
    [Fact]
    public void TheContextHearsOfEachSize()
    {
        var contexts = new StandInContexts();

        Assert.Equal("(7, 2) | (300, 2)", Run(contexts, """
            c.width = 5;
            c.getContext('stand-in');
            c.width = 6;
            c.width = 6;
            c.setAttribute('HEIGHT', '3');
            c.setAttribute('height', '2px');
            c.setAttribute('height', '2px');
            c.setAttribute('title', 'x');
            c.setAttributeNS('urn:other', 'other:width', '9');
            c.setAttribute('width', '7.9');
            var first = sizeOf(c);
            c.height = 0;
            c.getAttributeNode('height').value = '2';
            c.removeAttribute('width');
            c.removeAttribute('width');
            done(first, sizeOf(c));
            """));
        Assert.Equal(["begin", "get stand-in", "6x2", "6x2", "6x3", "6x2", "6x2", "7x2", "7x0", "7x2", "300x2", "end"], contexts.Log);
    }

    /// <summary>What empties a canvas of two dimensions and makes its context as new, and what does not.</summary>
    [Fact]
    public void ASizeEmptiesACanvasOfTwoDimensions() =>
        Assert.Equal(
            "20x10 0,0,0,0 #000000 | 20x10 0,0,0,0 #000000 | 20x10 0,0,0,0 #000000 | 300x10 0,0,0,0 #000000 | 20x10 255,0,0,255 #ff0000 | 20x10 255,0,0,255 #ff0000",
            Run(null, """
                done.apply(null, [
                    function (c) { c.width = c.width; }, function (c) { c.setAttribute('width', c.getAttribute('width')); },
                    function (c) { c.getAttributeNode('height').value = c.height; }, function (c) { c.removeAttribute('width'); },
                    function (c) { c.setAttribute('title', 'x'); }, function (c) { c.setAttributeNS('urn:other', 'other:width', '5'); }
                ].map(function (change) {
                    var c = document.createElement('canvas');
                    c.width = 20; c.height = 10;
                    var ctx = c.getContext('2d');
                    ctx.fillStyle = '#ff0000';
                    ctx.fillRect(0, 0, 20, 10);
                    change(c);
                    return [c.width + 'x' + c.height, [].join.call(ctx.getImageData(1, 1, 1, 1).data), ctx.fillStyle].join(' ');
                }));
                """));

    /// <summary>How a size is read from its attribute, and what a number from a script becomes.</summary>
    [Fact]
    public void SizesAreReadAsHtmlSays() =>
        Assert.Equal("7 8 10 0 300 300 300 1 2147483647 300 300 5 | 5 300 0 12 0 300 0 5 6", Run(null, """
            function read(text) { c.setAttribute('width', text); return c.width; }
            function write(value) { c.width = value; return c.width; }
            done(['7.9px', ' \n8', '+10', '-0', '-5', '', 'x', '1e3', '2147483647', '2147483648', '\u00a07', '5-'].map(read).join(' '),
                [5.9, -5, NaN, '12', 'x', 4294967295, 4294967296, 4294967301, -4294967290].map(write).join(' '));
            """));

    /// <summary>
    /// <c>drawImage()</c>, <c>createPattern()</c> and <c>toDataURL()</c> ask the context for its picture. A canvas without an
    /// area has none, and nobody asks.
    /// </summary>
    [Fact]
    public void ScriptsGetThePicture()
    {
        var contexts = new StandInContexts();

        Assert.Equal("0,0,255,128 | 0,0,0,0 | 0,0,255,128 | InvalidStateError | data:,", Run(contexts, """
            c.getContext('stand-in');
            var ctx = document.createElement('canvas').getContext('2d');
            function px(x, y) { return [].join.call(ctx.getImageData(x, y, 1, 1).data); }
            ctx.drawImage(c, 10, 10);
            ctx.fillStyle = ctx.createPattern(c, 'repeat');
            ctx.fillRect(50, 50, 20, 20);
            var error, url = c.toDataURL();
            c.width = 0;
            try { ctx.drawImage(c, 0, 0); } catch (e) { error = e.name; }
            done(px(13, 11), px(14, 11), px(69, 69), error, c.toDataURL());
            """));
        Assert.Equal(["begin", "get stand-in", "copy", "copy", "copy", "0x2", "end"], contexts.Log);
    }

    /// <summary>
    /// A task is a script or a callback with its promise jobs, and none begins within another one. A frame ends after its
    /// callbacks, between two tasks. One without callbacks is none: then only whoever paints the page knows of it.
    /// </summary>
    [Fact]
    public void AFrameEndsBetweenTwoTasks()
    {
        var contexts = new StandInContexts { LogsTasks = true };

        Run(contexts, """
            function log(text) { imageOf(text); c.getContext(text); }
            requestAnimationFrame(function () { log('first'); Promise.resolve().then(function () { log('job'); }); });
            requestAnimationFrame(function () { log('second'); c.click(); });
            c.onclick = function () { log('click'); };
            setTimeout(function () { log('timer'); }, 100);
            """);

        var log = string.Join(' ', contexts.Log.Select(static entry => entry.StartsWith("get ", StringComparison.Ordinal) ? entry[4..] : entry));
        Assert.Contains("( first job ) ( second click ) frame ", log);
        Assert.Contains("( timer ) ", log);
        Assert.Equal(1, contexts.Log.Count(static entry => entry == "frame"));
        Assert.DoesNotContain("( (", log);
        Assert.Equal("end", contexts.Log[^1]);
    }

    /// <summary>The events that a host fires are as the browser's own, and the page can prevent their default.</summary>
    [Fact]
    public void TheHostsEventsAreTheBrowsersOwn()
    {
        Assert.Equal("false | true | true true c", Run(new StandInContexts(), """
            var heard = [], prevents = false;
            c.addEventListener('made', function (e) { heard.push(e.isTrusted, e.target === c, e.target.id); if (prevents) e.preventDefault(); });
            function fresh() { return new Event('made', { cancelable: true }); }
            var first = fire(c, fresh());
            prevents = true;
            done(first, fire(c, fresh()), heard.slice(0, 3).join(' '));
            """));
    }

    /// <summary>
    /// What can stand for an image: an image, a canvas with any context or none, and an <c>ImageData</c>. Everything else can
    /// not, and of a video the host learns what it is.
    /// </summary>
    [Fact]
    public void TheHostGetsThePixelsOfWhatStandsForAnImage() =>
        Assert.Equal(
            "2x1 9,8,7,6 | 2x1 9,8,7,6 | 3x1 0,0,0,0 | 4x2 0,0,255,128 | 5x1 1,2,3,4 | 3x3 0,0,0,0 | no pixels | no pixels | HTMLVideoElement | none none none none none none | 1x1 1,2,3,255",
            Run(new StandInContexts(), """
                function canvas(width, height) { return Object.assign(document.createElement('canvas'), { width: width, height: height }); }
                var bytes = new Uint8ClampedArray([0, 0, 0, 0, 9, 8, 7, 6, 5, 4, 3, 2, 0]);
                var real = new ImageData(new Uint8ClampedArray(bytes.buffer, 4, 8), 2, 1), two = canvas(5, 1).getContext('2d');
                two.putImageData(new ImageData(new Uint8ClampedArray([1, 2, 3, 4]), 1, 1), 0, 0);
                c.getContext('stand-in');
                var image = new Image();
                image.onload = function () {
                    done(imageOf(real), imageOf({ width: 2, height: 1, data: real.data }), imageOf(two.createImageData(3, 1)),
                        imageOf(c), imageOf(two.canvas), imageOf(canvas(3, 3)), imageOf(canvas(0, 3)), imageOf(new Image()), imageOf(document.createElement('video')),
                        [document.body, {}, [], 'text', { width: 2, height: 2, data: real.data }, document].map(imageOf).join(' '),
                        imageOf(image));
                };
                image.src = 'data:image/test,%01';
                """));

    /// <summary>Work for later is a task of the page, whether it comes at once or has to wait, and no page waits for it.</summary>
    [Fact]
    public async Task WorkForLaterIsATaskOfThePage()
    {
        var contexts = new StandInContexts { LogsTasks = true };
        var engine = new ScriptEngine(new DomBridgeFactory(new() { CanvasContexts = contexts }));
        using var session = engine.ExecuteInteractive(
            [Helpers, "var order = []; later(function () { order.push('never'); }, 60000); later(function () { order.push('soon'); }, 0); order.push('script'); setTimeout(function () { done(order); }, 5);"],
            [], Page, Url)!;

        Assert.Equal("script,soon", PageProbe.OutOf(session.SettleLoadWindow()));
        Assert.False(session.HasPendingWork);

        contexts.Log.Clear();
        var arrived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.WorkArrived += () => arrived.TrySetResult(session.HasPendingWork);
        contexts.Page!.QueueTask(() => contexts.Log.Add("later"), TimeSpan.FromMilliseconds(20));
        Assert.True(await arrived.Task.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        Assert.NotNull(session.Step());
        Assert.Equal(["(", "later", ")"], contexts.Log);
    }

    /// <summary>What the host's contexts put on the global, a frame's window has too, and it is made when somebody asks.</summary>
    [Fact]
    public void TheWindowsOfFramesHaveWhatTheGlobalHas()
    {
        var contexts = new StandInContexts();

        Assert.Equal("true | true | (30, 40) | false true", Run(contexts,
            """
            var w = document.getElementById('f').contentWindow, d = w.document.getElementById('g');
            var heard = [];
            d.addEventListener('made', function (e) { heard.push(e.defaultPrevented, e.target.ownerDocument === w.document); });
            fire(d, new Event('made'));
            done(w.StandInRenderingContext === StandInRenderingContext, !!d.getContext('stand-in'), sizeOf(d), heard.join(' '));
            """,
            "<!DOCTYPE html><html><body><canvas id=\"c\"></canvas><iframe id=\"f\" srcdoc=\"<canvas id=g width=30 height=40></canvas>\"></iframe><div id=\"out\"></div></body></html>"));
        Assert.Equal(1, contexts.Log.Count(static entry => entry == "interface"));
        Assert.Equal(1, contexts.Log.Count(static entry => entry == "begin"));
    }

    /// <summary>A page ends its contexts once, and the host's provider goes on to serve the next one.</summary>
    [Fact]
    public void EachPageHasItsOwnContexts()
    {
        var contexts = new StandInContexts();
        var engine = new ScriptEngine(new DomBridgeFactory(new() { CanvasContexts = contexts }));
        using (var session = engine.ExecuteInteractive([Helpers, "c.getContext('stand-in');"], [], Page, Url))
        {
            session!.SettleLoadWindow();
            Assert.Equal(["begin", "get stand-in"], contexts.Log);
            session.Dispose();
        }

        Assert.Equal(["begin", "get stand-in", "end"], contexts.Log);
        Assert.Equal("true", Run(contexts, "done(!!c.getContext('stand-in'));"));
        Assert.Equal(["begin", "get stand-in", "end", "begin", "get stand-in", "end"], contexts.Log);
    }
}
