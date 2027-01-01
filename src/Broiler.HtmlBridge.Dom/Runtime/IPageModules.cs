using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Broiler.Dom;
using Broiler.HtmlBridge.Scripting;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The modules of a page and of the frames in it, which share one realm and so one module map. Loading and linking them is
/// the engine's; which document asks for one, and what that document may fetch, is the bridge's to say.
/// </summary>
internal interface IPageModules
{
    /// <summary>
    /// The network of the document the bridge has been attached to: modules are fetched through it, for its document, and no
    /// longer than that lives. <see langword="null"/> without a profile transport, where a fallback client fetches them.
    /// </summary>
    void BindDocument(ScriptFetchContext? fetch);

    /// <summary>
    /// Has an <c>import()</c> that a classic script calls be a request of the document whose script it is, on an engine that
    /// does not say whose it was. <paramref name="current"/> answers which one is running, or <see langword="null"/> for the
    /// page's own.
    /// </summary>
    void AttributeScriptImports(IJsRealm realm, Func<ModuleClient?> current);

    /// <summary>
    /// The label to evaluate a classic script of the frame document <paramref name="document"/> under, on an engine that says
    /// whose script calls <c>import()</c> by its label: <paramref name="label"/> with the document in it.
    /// </summary>
    string LabelScript(string label, DomDocument document);

    /// <summary>
    /// Records a frame document's module roots and answers them as <see cref="StartDocumentRoot"/> takes them: no other
    /// document of the page can have a module under the same keys already.
    /// </summary>
    /// <param name="document">The frame document.</param>
    /// <param name="roots">Its module roots, in document order.</param>
    /// <param name="client">The document as they are requested for it.</param>
    /// <param name="fallbackBaseUrl">The document's base URL, for a root that carries none.</param>
    IReadOnlyList<ModuleRoot> RegisterDocumentRoots(
        DomDocument document, IReadOnlyList<ModuleRoot> roots, ModuleClient client, string? fallbackBaseUrl);

    /// <summary>
    /// Starts a root <see cref="RegisterDocumentRoots"/> answered, on the calling thread and as a job of the frame's window:
    /// nothing waits for it. The task completes when the root has been evaluated, top-level <c>await</c>s included, and
    /// faults with what it threw.
    /// </summary>
    Task StartDocumentRoot(ModuleRoot root);
}
