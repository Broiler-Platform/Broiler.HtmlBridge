namespace Broiler.HtmlBridge.WebGL.Tests;

/// <summary>Canvases with WebGL in a page: everything about them that is not WebGL itself.</summary>
public class WebGLPageTests
{
    /// <summary>A canvas has one kind of context for life. It hears of it if somebody wants WebGL too late.</summary>
    [Fact]
    public void ACanvasHasOneKindOfContextForLife() =>
        Assert.Equal("null | null | null | true | true | null | null | true | true | null | null | true | null | null | true | 4 | creationerror \"Canvas has an existing context of a different type\" true false true true true | creationerror \"Canvas has an existing context of a different type\" true false true true true", WebGLPage.Run("""
            var log = [], two = canvas(4, 4), one = canvas(4, 4), other = canvas(4, 4);
            [two, one, other].forEach(function (it) { listen(it, log); });
            two.getContext('2d');
            var gl = one.getContext('webgl'), gl2 = other.getContext('webgl2');
            done(two.getContext('webgl'), two.getContext('webgl2'), two.getContext('unknown'), !!two.getContext('2d'),
                gl instanceof WebGLRenderingContext, one.getContext('2d'), one.getContext('webgl2'), one.getContext('experimental-webgl', { alpha: false }) === gl,
                gl2 instanceof WebGL2RenderingContext, other.getContext('webgl'), other.getContext('2d'), other.getContext('webgl2') === gl2,
                one.getContext('WEBGL'), canvas(4, 4).getContext('2D'), gl.canvas === one, log.length, log[0], log[3]);
            """));

    /// <summary>To read the options runs the page's script. The context that it gets there is the canvas' only one.</summary>
    [Fact]
    public void AContextThatCameWhileTheOptionsWereReadStays() =>
        Assert.Equal("null | true | null | 2 | creationerror \"Canvas has an existing context of a different type\" true false true true true", WebGLPage.Run("""
            var log = [], it = canvas(4, 4), two, answer;
            listen(it, log);
            answer = it.getContext('webgl', { get alpha() { two = it.getContext('2d'); return true; } });
            done(answer, two === it.getContext('2d'), it.getContext('webgl2'), log.length, log[0]);
            """));

    /// <summary>A size that the canvas does not have yet empties the picture and leaves the viewport alone. The one that it has does nothing.</summary>
    [Fact]
    public void AnotherSizeEmptiesThePicture() =>
        Assert.Equal("new 8x4 8x4 0,0,0,0 0,0,8,4 | same 8x4 8x4 255,0,0,255 0,0,8,4 | same attribute 8x4 8x4 255,0,0,255 0,0,8,4 | wider 10x4 10x4 0,0,0,0 0,0,8,4 | attribute 10x5 10x5 0,0,0,0 0,0,8,4 | no height 10x0 10x1 0,0,0,0 0,0,8,4 | no width 300x0 300x1 0,0,0,0 0,0,8,4 | neither 300x150 300x150 0,0,0,0 0,0,8,4", WebGLPage.Run("""
            var gl = c.getContext('webgl'), log = [];
            function look(name) {
                log.push(name + ' ' + [c.width + 'x' + c.height, gl.drawingBufferWidth + 'x' + gl.drawingBufferHeight, px(gl), [].join.call(gl.getParameter(gl.VIEWPORT))].join(' '));
                clear(gl, 1, 0, 0, 1);
            }
            look('new');
            c.width = 8; look('same');
            c.setAttribute('width', '8'); look('same attribute');
            c.width = 10; look('wider');
            c.setAttribute('height', '5px'); look('attribute');
            c.height = 0; look('no height');
            c.removeAttribute('width'); look('no width');
            c.removeAttribute('height'); look('neither');
            done.apply(null, log);
            """));

    /// <summary>In the task that draws, everything that takes the canvas as an image finds the picture.</summary>
    [Fact]
    public void ThePictureIsThereInTheTaskThatDrawsIt() =>
        Assert.Equal("255,0,0,255 255,0,0,255 | 255,0,0,255 | 0,255,0,128 | 255,0,0,255 0,255,0,128 0 | data:image/png;base64, | 255,0,0,255", WebGLPage.Run("""
            var gl = c.getContext('webgl'), other = canvas(4, 4).getContext('webgl2'), ctx = canvas(8, 8).getContext('2d');
            clear(gl, 0, 0.5, 0, 0.5);
            gl.enable(gl.SCISSOR_TEST);
            gl.scissor(0, 3, 1, 1);
            clear(gl, 1, 0, 0, 1);
            ctx.fillStyle = ctx.createPattern(c, 'repeat');
            ctx.fillRect(0, 0, 8, 8);
            var texture = other.createTexture(), framebuffer = other.createFramebuffer();
            other.bindTexture(other.TEXTURE_2D, texture);
            other.texImage2D(other.TEXTURE_2D, 0, other.RGBA, other.RGBA, other.UNSIGNED_BYTE, c);
            other.bindFramebuffer(other.FRAMEBUFFER, framebuffer);
            other.framebufferTexture2D(other.FRAMEBUFFER, other.COLOR_ATTACHMENT0, other.TEXTURE_2D, texture, 0);
            var texel = px(other, 0, 0) + ' ' + px(other, 7, 3) + ' ' + other.getError(), url = c.toDataURL();
            Promise.resolve().then(function () {
                var job = px(gl, 0, 3) + ' ' + of(c);
                decoded(url, function (pixel) {
                    done(job, [].join.call(ctx.getImageData(0, 4, 1, 1).data), [].join.call(ctx.getImageData(1, 1, 1, 1).data), texel, url.slice(0, 22), pixel);
                });
            });
            """));

    /// <summary>Once the picture was on the screen, the buffer is empty for the page, unless it wants to keep it.</summary>
    [Theory]
    [InlineData("{}", "0,0,0,0 | 0,0,0,0 | 0,0,0,0 | 0")]
    [InlineData("{ preserveDrawingBuffer: true }", "255,0,0,255 | 255,0,0,255 | 255,0,0,255 | 0")]
    [InlineData("{ alpha: false }", "0,0,0,255 | 0,0,0,255 | 0,0,0,255 | 0")]
    public void LaterTheBufferIsEmptyUnlessItIsKept(string options, string expected) =>
        Assert.Equal(expected, WebGLPage.Run($$"""
            var gl = c.getContext('webgl', {{options}});
            clear(gl, 1, 0, 0, 1);
            later(function () {
                var seen = [of(c), px(gl)];
                decoded(c.toDataURL(), function (pixel) { done(seen[0], seen[1], pixel, gl.getError()); });
            });
            """));

    /// <summary>An animation draws each frame into an empty buffer, and what it leaves out is not there.</summary>
    [Fact]
    public void EachFrameOfAnAnimationBeginsEmpty() =>
        Assert.Equal("#.. .#. ..#", WebGLPage.Run("""
            var gl = c.getContext('webgl'), frames = 0, log = [];
            gl.enable(gl.SCISSOR_TEST);
            requestAnimationFrame(function draw() {
                gl.scissor(frames, 0, 1, 1);
                clear(gl, 1, 0, 0, 1);
                log.push([0, 1, 2].map(function (x) { return px(gl, x, 0) === '255,0,0,255' ? '#' : '.'; }).join(''));
                if (++frames < 3) setTimeout(function () { requestAnimationFrame(draw); }, 50); else done(log.join(' '));
            });
            """));

    /// <summary>A lost context draws nothing any more. The canvas looks as if nobody had drawn on it, and nothing throws.</summary>
    [Fact]
    public void ALostContextLeavesAnEmptyCanvas() =>
        Assert.Equal("true | 0,0,0,0 | 18,52,86,255 | true | true | null | 0 | 8 | lost \"\" true false true true true | restored \"\" true false true true true | 0,0,255,255 | true", WebGLPage.Run("""
            var gl = c.getContext('webgl'), log = [], ctx = canvas(4, 4).getContext('2d');
            listen(c, log);
            clear(gl, 1, 0, 0, 1);
            var ext = gl.getExtension('WEBGL_lose_context');
            c.addEventListener('webglcontextlost', function (e) { e.preventDefault(); setTimeout(function () { ext.restoreContext(); }, 20); });
            c.addEventListener('webglcontextrestored', function () {
                clear(gl, 0, 0, 1, 1);
                done.apply(null, seen.concat(log, [of(c), c.getContext('webgl') === gl]));
            });
            ext.loseContext();
            ctx.fillStyle = '#123456'; ctx.fillRect(0, 0, 4, 4);
            ctx.drawImage(c, 0, 0);
            var seen = [gl.isContextLost(), of(c), [].join.call(ctx.getImageData(0, 0, 1, 1).data), c.toDataURL() === canvas(8, 4).toDataURL(),
                c.getContext('webgl') === gl, c.getContext('2d'), gl.drawingBufferWidth, c.width];
            """));

    /// <summary>What a page can use as a texture, and how it comes out at the lower left corner of it.</summary>
    [Fact]
    public void WhatStandsForAnImageBecomesATexture() =>
        Assert.Equal("canvas 255,128,0,255 | pixels 255,128,0,255 | new pixels 1,2,3,4 | untouched 0,0,0,0 | no area 9,9,9,9 1281 | loading 9,9,9,9 1281 | body TypeError | nothing TypeError | object TypeError | image 255,128,0,255", WebGLPage.Run("""
            var gl = c.getContext('webgl'), log = [];
            gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
            gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer());
            function take(name, source) {
                gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([9, 9, 9, 9]));
                try { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, source); } catch (e) { log.push(name + ' ' + e.name); return; }
                var error = gl.getError();
                gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, gl.getParameter(gl.TEXTURE_BINDING_2D), 0);
                log.push(name + ' ' + px(gl) + (error ? ' ' + error : ''));
            }
            var two = canvas(2, 2), ctx = two.getContext('2d'), image = new Image();
            ctx.fillStyle = '#ff8000'; ctx.fillRect(0, 0, 2, 2);
            take('canvas', two);
            take('pixels', ctx.getImageData(0, 0, 1, 1));
            take('new pixels', new ImageData(new Uint8ClampedArray([1, 2, 3, 4]), 1, 1));
            take('untouched', canvas(2, 2));
            take('no area', canvas(0, 2));
            take('loading', image);
            take('body', document.body);
            take('nothing', null);
            take('object', {});
            image.onload = function () { take('image', image); done.apply(null, log); };
            image.src = two.toDataURL();
            """));

    /// <summary>A frame's canvas has its context in the frame's own window, and its events reach the frame's listeners.</summary>
    [Fact]
    public void AFramesCanvasHasAContextToo() =>
        Assert.Equal("function | function | true | 0,255,0,255 30 | true true", WebGLPage.Run("""
            document.getElementById('f').onload = function () {
                var w = this.contentWindow, d = w.document.getElementById('g'), log = [];
                d.addEventListener('webglcontextlost', function (e) { log.push(e.target === d, e.target.ownerDocument === w.document); done(typeof w.WebGLRenderingContext, typeof w.WebGL2RenderingContext, kind, first, log.join(' ')); });
                var gl = d.getContext('webgl'), kind = gl.canvas === d;
                clear(gl, 0, 1, 0, 1);
                var first = px(gl) + ' ' + gl.drawingBufferWidth;
                gl.getExtension('WEBGL_lose_context').loseContext();
            };
            """,
            "<!DOCTYPE html><html><body><iframe id=\"f\" srcdoc=\"<canvas id=g width=30 height=40></canvas>\"></iframe><div id=\"out\"></div></body></html>"));

    /// <summary>Several canvases in one task do not get into each other's way.</summary>
    [Fact]
    public void SeveralCanvasesDrawInOneTask() =>
        Assert.Equal("0,0,255,255 255,0,255,255 0,255,255,255 255,255,255,255 | 0,0,255,255 255,0,255,255 0,255,255,255 255,255,255,255", WebGLPage.Run("""
            var all = [0, 1, 2, 3].map(function (i) { return canvas(4, 4).getContext(i % 2 ? 'webgl2' : 'webgl'); });
            all.forEach(function (gl, i) { clear(gl, i & 1, (i >> 1) & 1, 1, 1); });
            done(all.map(function (gl) { return px(gl); }).join(' '), all.map(function (gl) { return of(gl.canvas); }).join(' '));
            """));
}
