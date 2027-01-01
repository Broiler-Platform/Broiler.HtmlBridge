using System;
using System.Threading;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// What the script engine that runs a page does for its bridge beyond JSEAL's contract, which is where engines differ.
/// The engine sets it before it attaches the bridge (<see cref="DomBridge.Engine"/>). A bridge without one still runs: a
/// frame's promise jobs then run wherever that engine runs them, and no frame runs modules.
/// </summary>
internal interface IPageEngine
{
    /// <summary>
    /// <paramref name="jobs"/> as a <see cref="SynchronizationContext"/> the engine treats as its job queue: a promise job
    /// the engine posts while it is current, or to a promise created while it was, goes there. <see langword="null"/> from
    /// an engine that asks whose a job is instead (<see cref="WindowJobContexts"/>).
    /// </summary>
    SynchronizationContext? AsJobQueue(WindowJobPump jobs);

    /// <summary>
    /// Offers <paramref name="job"/> to the engine's own job queue, behind every job the script running on this thread has
    /// queued so far, so that it keeps its place among the page's promise jobs (HTML has one microtask queue per event loop).
    /// </summary>
    /// <remarks>
    /// Whether it runs at all may not be knowable here: an engine with no execution in progress may hand the entry to
    /// another thread, where it does nothing. So a caller always queues the job on the host's queue as well, and runs it
    /// from whichever copy reaches it first (<see cref="OnceJob"/>).
    /// </remarks>
    /// <returns><see langword="false"/> when nothing was offered: none of this page's script is running on this thread.</returns>
    bool TryOfferToRunningScript(Action job);

    /// <summary>
    /// Told that the bridge evaluates script of its own until the scope is disposed of, for an engine that compiles such
    /// script once per process only when it is told: see <c>DomBridge.RegisterDocument</c>. No script of a page runs in it.
    /// </summary>
    IDisposable? EnterBridgeScript();

    /// <summary>What loads and runs the page's ES modules, or <see langword="null"/> where they do not run.</summary>
    IPageModules? Modules { get; }
}
