#if !BROILER_VM_JS

using Broiler.JavaScript.Engine;

namespace Broiler.HtmlBridge.Tests;

/// <summary>A host that makes its Broiler.JS contexts itself and attaches a bridge to them (<see cref="ContextAdoption"/>).</summary>
public class ContextAdoptionTests
{
    [Fact]
    public void AHostsContextHasThePage()
    {
        using var context = new JSContext();
        using var bridge = new DomBridge();

        bridge.Attach(context, "<title>hello</title>", "https://example.test/");

        Assert.Equal("hello from example.test", context.Eval("document.title + ' from ' + location.host").ToString());
    }

    /// <summary>
    /// The host may attach the bridge again, to the context of its next document. What Broiler.JS does for a bridge beyond the
    /// contract, such as compiling its scripts only once, is done in that one then.
    /// </summary>
    [Fact]
    public void ABridgeGoesByTheContextItWasAttachedToLast()
    {
        using var first = new JSContext();
        using var second = new JSContext();
        using var bridge = new DomBridge();

        bridge.Attach(first, "<title>first</title>");
        var engine = bridge.Engine;
        bridge.Attach(second, "<title>second</title>");

        Assert.NotNull(engine);
        Assert.NotSame(engine, bridge.Engine);
        Assert.Equal("second", second.Eval("document.title").ToString());
    }
}

#endif
