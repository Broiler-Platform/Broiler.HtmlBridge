using System;
using System.Collections.Generic;

namespace Broiler.HtmlBridge.Scripting;

/// <summary>
/// The promise jobs of a page whose engine leaves it to the host when they run. Broiler.JS runs its own as the outermost
/// script ends, and has none of these.
/// </summary>
internal interface IEngineJobQueue
{
    /// <summary>Whether any waits that may run now. None may while script of the page is running.</summary>
    bool HasJobs { get; }

    /// <summary>Runs them, and those they queue, until none waits. What one throws goes to <paramref name="errors"/>.</summary>
    void Run(List<Exception> errors);
}
