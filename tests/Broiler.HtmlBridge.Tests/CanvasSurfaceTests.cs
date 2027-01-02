using System.Net;
using Broiler.Graphics.Rendering;
using TextRegex = System.Text.RegularExpressions.Regex;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a host gets to draw canvases with: the document names a surface for each of them, and the session has these surfaces.
/// </summary>
public class CanvasSurfaceTests
{
    private const string Url = "https://example.test/canvas-surfaces";
    private const string Helpers = "function done() { document.getElementById('out').textContent = [].map.call(arguments, String).join(' | '); }";

    private static InteractiveSession Open(string body, string script, ICanvasContextProvider? contexts = null)
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new() { CanvasContexts = contexts }));
        var session = engine.ExecuteInteractive([Helpers, script], [], $"<!DOCTYPE html><html><body>{body}<div id=\"out\"></div></body></html>", Url);
        Assert.NotNull(session);
        return session;
    }

    /// <summary>What the document names for each canvas: its id, and the picture, as its size and the pixel at the top left.</summary>
    private static string Named(string html, IReadOnlyDictionary<ulong, ILiveSurface> surfaces) =>
        string.Join("; ", TextRegex.Matches(html, "<canvas ([^>]*)>").Select(tag =>
        {
            var attributes = tag.Groups[1].Value;
            var name = TextRegex.Match(attributes, "data-broiler-surface=\"([^\"]*)\"");
            return TextRegex.Match(attributes, "id=\"?(\\w+)").Groups[1].Value + " " +
                (!name.Success ? "nothing" : surfaces.TryGetValue(ulong.Parse(name.Groups[1].Value), out var surface) ? Look(surface) : "unknown");
        }));

    private static string Look(ILiveSurface surface)
    {
        var pixels = new byte[surface.PixelWidth * surface.PixelHeight * 4];
        return !surface.TryCopyFrame(surface.PixelWidth, surface.PixelHeight, pixels, surface.PixelWidth * 4)
            ? "not now"
            : $"{surface.PixelWidth}x{surface.PixelHeight} {string.Join(',', pixels.Take(4))}";
    }

    /// <summary>
    /// A canvas is named as soon as it has a context and an area, whatever it shows. What the page writes into the attribute means
    /// nothing, and a script does not get to see ours.
    /// </summary>
    [Fact]
    public void TheDocumentNamesWhatACanvasShows()
    {
        using var session = Open(
            "<canvas id=\"red\" width=\"3\" height=\"2\" data-broiler-surface=\"1\"></canvas><canvas id=\"plain\" data-broiler-surface=\"1\"></canvas>" +
            "<canvas id=\"flat\" width=\"0\"></canvas><canvas id=\"other\" width=\"5\" height=\"4\"></canvas><canvas id=\"clear\" width=\"1\" height=\"1\"></canvas>",
            """
            var red = document.getElementById('red'), ctx = red.getContext('2d');
            ctx.fillStyle = '#f00';
            ctx.fillRect(0, 0, 3, 2);
            document.getElementById('flat').getContext('2d');
            document.getElementById('clear').getContext('2d');
            document.getElementById('other').getContext('stand-in');
            done(red.getAttribute('data-broiler-surface'), document.getElementById('other').outerHTML);
            """,
            new StandInContexts());
        var html = session.SettleLoadWindow();

        Assert.Equal("red 3x2 255,0,0,255; plain nothing; flat nothing; other not now; clear 1x1 0,0,0,0", Named(html, session.CanvasSurfaces));
        Assert.Equal(3, session.CanvasSurfaces.Count);
        Assert.Equal("1 | <canvas id=\"other\" width=\"5\" height=\"4\"></canvas>", PageProbe.OutOf(html, decode: true));
        Assert.DoesNotContain("base64", html);
    }

    /// <summary>
    /// An animation leaves the document as it is, and <see cref="InteractiveSession.RenderVersion"/> too. Only the surface has
    /// another picture. When a canvas gets its context, or a size, the document changes.
    /// </summary>
    [Fact]
    public void DrawingLeavesTheDocumentAsItIs()
    {
        using var session = Open(
            "<canvas id=\"a\" width=\"2\" height=\"2\"></canvas><canvas id=\"b\" width=\"2\" height=\"2\"></canvas>",
            """
            var ctx = document.getElementById('a').getContext('2d'), frame = 0;
            requestAnimationFrame(function draw() {
                frame++;
                ctx.fillStyle = 'rgb(' + frame + ', 0, 0)';
                ctx.fillRect(0, 0, 2, 2);
                if (frame === 3) document.getElementById('b').getContext('2d');
                if (frame === 4) ctx.canvas.width = 3;
                requestAnimationFrame(draw);
            });
            """);

        var steps = Enumerable.Range(0, 5).Select(_ =>
        {
            var html = session.Step()!;
            return (Html: html, session.RenderVersion, Named: Named(html, session.CanvasSurfaces), Versions: session.CanvasSurfaces.Values.Sum(static surface => surface.ContentVersion));
        }).ToList();

        Assert.Equal(["a 2x2 1,0,0,255; b nothing", "a 2x2 2,0,0,255; b nothing", "a 2x2 3,0,0,255; b 2x2 0,0,0,0", "a 3x2 0,0,0,0; b 2x2 0,0,0,0", "a 3x2 5,0,0,255; b 2x2 0,0,0,0"],
            steps.Select(static step => step.Named));
        Assert.Equal([true, false, false, true], steps.Zip(steps.Skip(1), static (one, next) => one.Html == next.Html));
        Assert.Equal([true, false, false, true], steps.Zip(steps.Skip(1), static (one, next) => one.RenderVersion == next.RenderVersion));
        Assert.Equal([true, true, true, true], steps.Zip(steps.Skip(1), static (one, next) => one.Versions < next.Versions));
    }

    /// <summary>
    /// A picture is ready when the task that draws it is over. Until then, painters keep the one before, also those on another thread.
    /// </summary>
    [Fact]
    public void APictureIsReadyWhenItsTaskIsOver()
    {
        var contexts = new StandInContexts();
        using var session = Open(
            "<canvas id=\"a\" width=\"1\" height=\"1\"></canvas>",
            """
            var ctx = document.getElementById('a').getContext('2d'), calls = 0;
            function draw() {
                calls++;
                imageOf({ get width() { return 0; } });
                ctx.fillStyle = 'rgb(' + calls + ', 0, 0)';
                ctx.fillRect(0, 0, 1, 1);
                document.getElementById('a').getContext('look');
                Promise.resolve().then(function () { document.getElementById('a').getContext('look'); });
            }
            """,
            contexts);
        session.SettleLoadWindow();
        var surface = Assert.Single(session.CanvasSurfaces).Value;
        var seen = new List<string>();
        contexts.Asked += type =>
        {
            // A painter on a thread of its own, in the middle of the task.
            var painter = new Thread(() => seen.Add($"{type} {Look(surface)} {surface.ContentVersion}"));
            painter.Start();
            painter.Join();
        };

        var version = surface.ContentVersion;
        session.RunJavaScriptUrl("javascript:void draw()");
        session.Step();
        Assert.Equal([$"look not now {version}", $"look not now {version}"], seen);
        Assert.Equal((version + 1, "1x1 1,0,0,255"), (surface.ContentVersion, Look(surface)));

        session.RunJavaScriptUrl("javascript:void 0");
        session.Step();
        Assert.Equal(version + 1, surface.ContentVersion);
    }

    /// <summary>A frame's canvas shows, too. The markup that the frame is drawn from names its surface.</summary>
    [Fact]
    public void CanvasesInFramesAreNamed()
    {
        using var session = Open(
            "<iframe id=\"f\" srcdoc=\"<canvas id=g width=2 height=1 data-broiler-surface=1></canvas><canvas id=h data-broiler-surface=1></canvas>\"></iframe>",
            """
            var d = document.getElementById('f').contentWindow.document, ctx = d.getElementById('g').getContext('2d');
            ctx.fillStyle = '#00f';
            ctx.fillRect(0, 0, 2, 1);
            done(d.getElementById('g').outerHTML.indexOf('surface="1"') > 0);
            """);
        var html = session.SettleLoadWindow();

        Assert.Equal("g 2x1 0,0,255,255; h nothing", Named(WebUtility.HtmlDecode(html), session.CanvasSurfaces));
        Assert.Equal("true", PageProbe.OutOf(html));
    }

    /// <summary>A host can draw the document when the page is gone, if it has taken the pictures before.</summary>
    [Fact]
    public void PicturesCanOutliveThePage()
    {
        string html;
        IReadOnlyDictionary<ulong, ILiveSurface> pictures;
        using (var session = Open(
            "<canvas id=\"a\" width=\"1\" height=\"1\"></canvas>",
            "var ctx = document.getElementById('a').getContext('2d'); function draw(color) { ctx.fillStyle = color; ctx.fillRect(0, 0, 1, 1); } draw('#010203');"))
        {
            html = session.SettleLoadWindow();
            pictures = session.CopyCanvasPictures();
            session.RunJavaScriptUrl("javascript:void draw('#fff')");
            session.Step();
            Assert.Equal("a 1x1 255,255,255,255", Named(html, session.CanvasSurfaces));
        }

        Assert.Equal("a 1x1 1,2,3,255", Named(html, pictures));
    }
}
