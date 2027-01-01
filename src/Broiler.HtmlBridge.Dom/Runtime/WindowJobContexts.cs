using System;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// Whose a promise job is, for an engine that asks (<see cref="IJsJobContexts"/>): the window's whose script registered it.
/// It runs there, and not at all once the document it was registered in has gone. <see cref="WindowJobPump"/> says why.
/// </summary>
/// <remarks>The realm is made with it and the bridge comes after, so the bridge is given to it then.</remarks>
internal sealed class WindowJobContexts : IJsJobContexts
{
    /// <summary>The bridge whose windows they are. Without one there is only the page.</summary>
    public DomBridge? Bridge { get; set; }

    /// <inheritdoc />
    public object? Capture() => Bridge?.ActiveWindowJobs;

    /// <inheritdoc />
    public void Run(object? context, Action job)
    {
        if (Bridge is { } bridge)
            bridge.RunWindowJob((WindowJobPump?)context, job);
        else
            job();
    }
}
