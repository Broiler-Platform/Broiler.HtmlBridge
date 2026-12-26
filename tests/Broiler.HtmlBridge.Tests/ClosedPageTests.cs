using System.Runtime.CompilerServices;
using Broiler.HtmlBridge.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What a page has goes when it is closed. For that, no script that the bridge itself runs in a page may ask for the iterator of an
/// array, as a <c>for…of</c> does: the engine files the page of whoever does under <c>JSGenerator.IteratorPrototypes</c>, and never
/// takes it out.
/// </summary>
/// <remarks>A page whose own scripts do that does stay.</remarks>
public class ClosedPageTests
{
    [Theory]
    [InlineData("var a = 1;")]
    [InlineData("tell(new URLSearchParams(new FormData(document.forms[0])));")]
    [InlineData("tell(new URLSearchParams([['q', 'a'], ['q', 'b']]));")]
    [InlineData("tell([...new FormData(document.forms[0])].join() + [...new URLSearchParams('q=1').keys()].join());")]
    public void ItIsLetGo(string script)
    {
        var bridges = Enumerable.Range(0, 12).Select(_ => OpenAndClose(script)).ToArray();

        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        // The last ones may still be looked at from somewhere.
        Assert.InRange(bridges.Count(static bridge => bridge.IsAlive), 0, 6);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndClose(string script)
    {
        var factory = new RememberingFactory();
        using var session = new ScriptEngine(factory).ExecuteInteractive(
            ["function tell(what) { document.title = String(what); if (!document.title) throw new Error('nothing'); }" + script], [],
            "<!DOCTYPE html><html><head><title>t</title></head><body><form><input name=\"q\" value=\"a b\"></form></body></html>",
            "https://example.test/page")!;
        session.SettleLoadWindow();
        return factory.Made!;
    }

    private sealed class RememberingFactory : IDomBridgeRuntimeFactory
    {
        internal WeakReference? Made { get; private set; }

        public IDomBridgeRuntime Create()
        {
            var bridge = new DomBridgeFactory().Create();
            Made = new WeakReference(bridge);
            return bridge;
        }
    }
}
