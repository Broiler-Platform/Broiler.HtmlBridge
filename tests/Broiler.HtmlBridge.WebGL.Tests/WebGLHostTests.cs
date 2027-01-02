using Broiler.Graphics.Rendering;
using Broiler.Graphics.WebGL;

namespace Broiler.HtmlBridge.WebGL.Tests;

/// <summary>WebGL as a host has it: threads, a driver that is not there, and what pages keep.</summary>
public class WebGLHostTests
{
    private const string Creation = "var log = []; listen(c, log); var gl = c.getContext('webgl', { failIfMajorPerformanceCaveat: true }); done(gl && gl.getContextAttributes().failIfMajorPerformanceCaveat, c.getContext('2d'), log);";

    /// <summary>A host that has closed its driver, or that has none, gives no contexts. The canvas can still have another kind.</summary>
    [Fact]
    public void WithoutADriverThereIsNoContext()
    {
        var contexts = new WebGLCanvasContexts(new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.UntrustedAtOwnRisk });
        contexts.Dispose();

        Assert.False(contexts.HasDriver);
        Assert.Equal(
            "null | [object Object] | creationerror \"WebGL is not available.\" true false true true true",
            WebGLPage.Run(contexts, "var log = []; listen(c, log); done(c.getContext('webgl'), c.getContext('2d'), log);"));
    }

    /// <summary>A page that would rather have no context than a slow one gets none, as long as pictures go through the CPU's memory.</summary>
    [Fact]
    public void APageCanRefuseASlowContext()
    {
        Assert.StartsWith("null | [object Object] | creationerror ", WebGLPage.Run(Creation), StringComparison.Ordinal);

        using var fast = new WebGLCanvasContexts(new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.UntrustedAtOwnRisk }) { HasPerformanceCaveat = false };
        Assert.Equal("true | null | ", WebGLPage.Run(fast, Creation));
    }

    /// <summary>
    /// A page can load on one thread and go on to live on another one, as it does in a browser. So no context stays with a
    /// thread between two tasks.
    /// </summary>
    [Fact]
    public void APageCanMoveToAnotherThread()
    {
        var contexts = WebGLPage.Contexts;
        InteractiveSession? session = null;
        var isOpen = true;
        var loading = new Thread(() =>
        {
            session = WebGLPage.Open(contexts, """
                var gl = c.getContext('webgl', { preserveDrawingBuffer: true }), seen = [];
                clear(gl, 1, 0, 0, 1);
                function look() { seen.push(px(gl), gl.getError()); clear(gl, 0, seen.length / 255, 0, 1); done(seen); }
                setTimeout(look, 1);
                """);
            session.SettleLoadWindow();
            isOpen = WebGLTurn.IsOpen;
        });
        loading.Start();
        Assert.True(loading.Join(TimeSpan.FromSeconds(60)));
        Assert.False(isOpen);

        using (session)
        {
            Assert.True(session!.RunJavaScriptUrl("javascript:void look()"));
            Assert.Equal("255,0,0,255,0,0,2,0,255,0", WebGLPage.OutOf(session.Step()!));
            Assert.False(WebGLTurn.IsOpen);
        }
    }

    /// <summary>
    /// A canvas in the document keeps its context, and everything that a page has put on it, although no script holds either of them.
    /// </summary>
    [Fact]
    public void ACanvasKeepsItsContextWhileItIsInTheDocument()
    {
        using var session = WebGLPage.Open(WebGLPage.Contexts, """
            (function () {
                var it = canvas(4, 4), gl = it.getContext('webgl');
                it.id = 'kept';
                it.mark = 1;
                gl.mark = 2;
                gl.clearColor(0.25, 0, 0, 1);
                document.body.appendChild(it);
            })();
            function look() { var it = document.getElementById('kept'), gl = it.getContext('webgl'); done(it.mark, gl.mark, gl.getParameter(gl.COLOR_CLEAR_VALUE)[0], gl.canvas === it); }
            """);
        session.SettleLoadWindow();
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.True(session.RunJavaScriptUrl("javascript:void look()"));
        Assert.Equal("1 | 2 | 0.25 | true", WebGLPage.OutOf(session.Step()!));
    }

    /// <summary>
    /// The host gets the picture of a canvas from the session, in the middle of an animation, too. Each look at it is a frame: the
    /// page begins the next one with an empty buffer. The document does not change by that.
    /// </summary>
    [Fact]
    public void TheHostGetsThePicture()
    {
        using var session = WebGLPage.Open(WebGLPage.Contexts, """
            var gl = c.getContext('webgl'), frame = 0;
            gl.enable(gl.SCISSOR_TEST);
            requestAnimationFrame(function draw() {
                gl.scissor(frame, 3, 1, 1);
                clear(gl, 0.5, 0, 0, 0.5);
                if (++frame < 8) requestAnimationFrame(draw);
            });
            """);

        var (html, seen) = ("", new List<string>());
        for (var frame = 0; frame < 3; frame++)
        {
            var next = session.Step()!;
            Assert.True(frame == 0 || next == html);
            html = next;
            var (id, surface) = Assert.Single(session.CanvasSurfaces);
            Assert.Contains($"data-broiler-surface=\"{id}\"", html);
            var pixels = new byte[8 * 4 * 4];
            Assert.True(surface.TryCopyFrame(8, 4, pixels, 32));
            seen.Add(string.Join(' ', Enumerable.Range(0, 4).Select(x => pixels[x * 4] + "/" + pixels[(x * 4) + 3])));
        }

        Assert.Equal(["128/128 0/0 0/0 0/0", "0/0 128/128 0/0 0/0", "0/0 0/0 128/128 0/0"], seen);
        Assert.Equal(BSurfaceAlpha.Premultiplied, session.CanvasSurfaces.Values.Single().Alpha);
    }

    /// <summary>When the page is closed, its contexts are gone. What the host has copied before stays.</summary>
    [Fact]
    public void CopiedPicturesOutliveTheContext()
    {
        var session = WebGLPage.Open(WebGLPage.Contexts, "clear(c.getContext('webgl'), 0, 1, 0, 1);");
        session.SettleLoadWindow();
        var (live, copied) = (session.CanvasSurfaces.Values.Single(), session.CopyCanvasPictures().Values.Single());
        session.Dispose();

        var pixels = new byte[8 * 4 * 4];
        Assert.False(live.TryCopyFrame(8, 4, pixels, 32));
        Assert.True(copied.TryCopyFrame(8, 4, pixels, 32));
        Assert.Equal([0, 255, 0, 255], pixels[..4]);
    }

    /// <summary>The page's contexts go with it, and the host's driver serves the next page.</summary>
    [Fact]
    public void ManyPagesShareOneDriver()
    {
        for (var i = 0; i < 20; i++)
            Assert.Equal("0,255,0,255 0", WebGLPage.Run("var gl = [1, 2, 3, 4, 5].map(function () { return canvas(64, 64).getContext('webgl2'); })[4]; clear(gl, 0, 1, 0, 1); done(px(gl) + ' ' + gl.getError());"));
    }
}
