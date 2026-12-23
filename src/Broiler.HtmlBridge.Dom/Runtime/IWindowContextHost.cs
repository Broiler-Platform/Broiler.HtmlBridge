using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The narrow surface <see cref="WindowContextManager"/> needs from the bridge: the realm the context
/// switch reads and writes its globals in, the top-level window and document objects, and the
/// sub-document builder a target window resolves its document through. Implemented by <c>DomBridge</c>
/// via explicit interface members (see <c>DomBridge/Hosts.Window.cs</c>). The sub-window identity
/// and owner-window state are not part of this contract — the manager reads them from the
/// <see cref="BrowsingContextManager"/> and <see cref="EventTargetRegistry"/> it holds directly.
/// </summary>
/// <remarks>
/// The whole contract is spelled in JSEAL, so nothing here names an engine type. Evaluation and
/// global get/set are operations on <see cref="IJsRealm"/> (<c>EvaluateHostScript</c>, and get/set on
/// <see cref="IJsRealm.Global"/>, which under an engine whose global <em>is</em> its variable scope is
/// the same binding a bare <c>window = …</c> would write). <see cref="Realm"/> is nullable because
/// the bridge has no realm before <c>Attach</c> and none after teardown, and the context switch is
/// expected to degrade to running its callback rather than to throw.
/// </remarks>
internal interface IWindowContextHost : Features.ISubDocumentFactoryHost
{
    /// <summary>
    /// The realm the window/document/location/parent/postMessage/self/top bindings live in, or
    /// <see langword="null"/> when no document is attached.
    /// </summary>
    IJsRealm? Realm { get; }

    /// <summary>The top-level window object (the identity a candidate is canonicalised against, and the
    /// <c>top</c> the context switch restores to), or <see cref="JsValue.Missing"/> when there is
    /// none.</summary>
    JsValue WindowObject { get; }

    /// <summary>The top-level document object, or <c>undefined</c> when absent.</summary>
    JsValue MainDocumentOrUndefined { get; }

    /// <summary>
    /// The host's microtask queue, which the jobs a window context queues are posted to (see
    /// <see cref="WindowJobPump"/>), or <see langword="null"/> when the host drives no queue and jobs
    /// stay where the engine puts them.
    /// </summary>
    Broiler.HtmlBridge.Scripting.MicroTaskQueue? MicroTasks { get; }

    /// <summary>
    /// What the engine that runs the page offers the window job pumps, or <see langword="null"/> when it
    /// offers nothing -- in which case its promise jobs are not attributed to a frame.
    /// </summary>
    IEngineJobs? EngineJobs { get; }

    /// <summary>
    /// The top window as the script of <paramref name="window"/> has it: the global object itself,
    /// unless <paramref name="window"/> is a frame's, whose script is handed a view of it.
    /// </summary>
    JsValue TopWindowAsSeenBy(JsValue window);

    /// <summary>Whether the frame <paramref name="container"/> has left the page, and so runs nothing any more.</summary>
    bool IsFrameGone(DomElement container);
}
