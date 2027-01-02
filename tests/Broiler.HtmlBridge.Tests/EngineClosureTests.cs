using System.Reflection;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Which engines are in the closure of a host: one. An application with Broiler.JS in it does not start when Native AOT has
/// compiled it, so an engine on Broiler.VM that brought it along would be of no use to the browser that is built that way.
/// </summary>
public class EngineClosureTests
{
    [Fact]
    public void AnEngineBringsNothingOfTheOther()
    {
        var other = TestEngine.IsVm ? "Broiler.JavaScript" : "Broiler.VM";

        Assert.DoesNotContain(Closure(typeof(ScriptEngine).Assembly), name => name.StartsWith(other, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Broiler.HtmlBridge.Core")]
    [InlineData("Broiler.HtmlBridge.Dom")]
    [InlineData("Broiler.HtmlBridge.DomBridgeUtils")]
    [InlineData("Broiler.HtmlBridge.Scripting.Core")]
    [InlineData("Broiler.HtmlBridge.WebGL")]
    public void WhatTheEnginesShareBringsNeither(string assembly)
    {
        Assert.DoesNotContain(
            Closure(Assembly.Load(assembly)),
            static name => name.StartsWith("Broiler.JavaScript", StringComparison.Ordinal) ||
                name.StartsWith("Broiler.VM", StringComparison.Ordinal) ||
                name.StartsWith("Broiler.JSeal.", StringComparison.Ordinal));
    }

    /// <summary>A host that does not want WebGL gets no graphics driver's bindings with its pages, and no front end for shaders.</summary>
    [Fact]
    public void WebGLComesOnlyWithItsOwnAssembly()
    {
        static bool IsOfWebGL(string name) => name.StartsWith("Broiler.Graphics.WebGL", StringComparison.Ordinal) || name.StartsWith("Broiler.Native", StringComparison.Ordinal);

        Assert.DoesNotContain(Closure(typeof(ScriptEngine).Assembly), IsOfWebGL);
        Assert.Contains(Closure(typeof(WebGLCanvasContexts).Assembly), IsOfWebGL);
    }

    /// <summary>The names of the assemblies <paramref name="root"/> references, and of those they do, and so on.</summary>
    private static HashSet<string> Closure(Assembly root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Stack<Assembly>([root]);
        while (waiting.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name!.StartsWith("Broiler.", StringComparison.Ordinal) && names.Add(reference.Name))
                    waiting.Push(Assembly.Load(reference));
            }
        }

        return names;
    }
}
