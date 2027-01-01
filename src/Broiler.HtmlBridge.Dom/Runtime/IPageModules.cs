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
    /// The label to evaluate a classic script under, on an engine that says whose script calls <c>import()</c> by its label:
    /// <paramref name="label"/>, with the document in it. Script that has another label is no document's, and imports nothing.
    /// </summary>
    /// <param name="label">What the label is to say. It may be a page's text, as the address of a script is.</param>
    /// <param name="document">The frame document whose script it is, or <see langword="null"/> for the page's own.</param>
    string LabelScript(string label, DomDocument? document);

    /// <summary>
    /// Runs <paramref name="callback"/>, which the bridge calls functions of a page in while a script is running, as if the
    /// script with <paramref name="label"/> had called it, on an engine that goes by labels.
    /// </summary>
    /// <remarks>
    /// The text that <c>eval.bind(null, text)</c> evaluates as a listener is in no script of its own. Such an engine takes an
    /// <c>import()</c> in it for the running script's, and that can be another document's: the page's, whose script has just
    /// inserted the frame that is loading.
    /// </remarks>
    void RunCallback(string label, Action callback);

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
