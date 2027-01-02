using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;
using Broiler.Net.Http;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// Sibling partial peeled out of <c>SubDocuments.cs</c> to keep it
/// under the 750-line guideline: XML/XHTML/SVG sub-document construction. Builds a canonical
/// <see cref="DomDocument"/> tree from XML content
/// (<see cref="BuildSubDocumentFromXml"/> / <see cref="BuildDomElementFromXElement"/>), and — for
/// correctly-namespaced XHTML — collects the embedded <c>&lt;script&gt;</c> content and runs it as the
/// frame's (<see cref="ExecuteXmlSubDocumentScripts"/>).
/// </summary>
public sealed partial class DomBridge
{
    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";

    /// <summary>
    /// Builds a sub-document tree from XML/SVG/XHTML content using an XML parser, and answers the text
    /// of the document's HTML <c>script</c> elements — <c>script</c> in the XHTML namespace — whatever XML
    /// type it was served as, and the policy it declares. XML well-formedness errors result in an empty document.
    /// </summary>
    /// <remarks>
    /// Whether a script runs is the element's namespace, not the response's type: a browser runs an
    /// XHTML document's scripts when it arrives as <c>text/xml</c> or <c>application/xml</c> as well
    /// as <c>application/xhtml+xml</c>. Acid3's test 80 loads a well-formed XHTML file as
    /// <c>text/xml</c> and expects its script to run, and one whose root is in the namespace
    /// <c>http://www.w3.org/1999/xhtml#</c> not to. The scripts are found on the parsed XML tree,
    /// because <see cref="BuildDomElementFromXElement"/> keeps only an element's local name.
    /// </remarks>
    private DomDocument BuildSubDocumentFromXml(
        string xmlContent,
        string contentType,
        DomElement containerElement,
        out IReadOnlyList<string> scripts,
        out ContentSecurityPolicy? declaredPolicy)
    {
        var document = CreateBrowsingContextDocument();
        scripts = [];
        declaredPolicy = null;

        try
        {
            // Strip XML processing instructions before parsing (XDocument doesn't need them)
            var cleanXml = xmlContent;
            while (cleanXml.TrimStart().StartsWith("<?xml-stylesheet", StringComparison.OrdinalIgnoreCase))
            {
                var piEnd = cleanXml.IndexOf("?>", StringComparison.Ordinal);
                if (piEnd >= 0) cleanXml = cleanXml[(piEnd + 2)..].TrimStart();
                else break;
            }

            var xdoc = XDocument.Parse(cleanXml);
            if (xdoc.Root == null)
            {
                LinkContentDocument(containerElement, document);
                return document;
            }

            // Check XHTML namespace validity
            var rootNs = xdoc.Root.Name.NamespaceName;
            var isXhtml = string.Equals(contentType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase);
            var hasCorrectXhtmlNs = string.Equals(rootNs, XhtmlNamespace, StringComparison.Ordinal);

            if (isXhtml && !hasCorrectXhtmlNs)
            {
                // Wrong XHTML namespace — create empty doc, don't execute scripts. It links
                // the container to its own document.
                return BuildEmptySubDocument(containerElement);
            }

            // Build DOM tree from XML
            var rootEl = BuildDomElementFromXElement(xdoc.Root);
            document.AppendChild(rootEl);

            LinkContentDocument(containerElement, document);

            // The document's XHTML scripts, whatever XML type it was served as.
            scripts = xdoc.Root
                .DescendantsAndSelf(XName.Get("script", XhtmlNamespace))
                .Select(script => script.Value)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .ToList();
            declaredPolicy = DeclaredPolicy(xdoc.Root);
        }
        catch (XmlException)
        {
            // XML well-formedness error — return empty document, don't execute scripts
            LinkContentDocument(containerElement, document);
        }

        return document;
    }

    /// <summary>
    /// The first policy that an XHTML document declares, with a <c>&lt;meta http-equiv&gt;</c> anywhere in its head,
    /// or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="ContentSecurityPolicy.FromHtml"/> reads HTML, where a <c>&lt;title/&gt;</c> or a <c>&lt;script src="…"/&gt;</c>
    /// is not closed. A policy after one is its text there, and the scripts of the document would run without it. What counts
    /// was measured in Chromium.
    /// </remarks>
    private static ContentSecurityPolicy? DeclaredPolicy(XElement root) =>
        root.Element(XName.Get("head", XhtmlNamespace))?
            .Descendants(XName.Get("meta", XhtmlNamespace))
            .Where(static meta => string.Equals(meta.Attribute("http-equiv")?.Value, "Content-Security-Policy", StringComparison.OrdinalIgnoreCase))
            .Select(static meta => meta.Attribute("content")?.Value)
            .FirstOrDefault(static content => !string.IsNullOrWhiteSpace(content)) is { } policy
            ? PolicyOf(policy)
            : null;

    /// <summary>
    /// Recursively builds a Broiler.Dom.DomElement tree from an XElement.
    /// </summary>
    private DomElement BuildDomElementFromXElement(XElement xe)
    {
        var tagName = AsciiToLower(xe.Name.LocalName);
        var el = CreateBridgeElement(tagName);

        foreach (var attr in xe.Attributes())
        {
            if (!attr.IsNamespaceDeclaration)
                SetAttr(el, attr.Name.LocalName, attr.Value);
        }

        foreach (var child in xe.Nodes())
        {
            if (child is XElement childXe)
            {
                var childEl = BuildDomElementFromXElement(childXe);
                el.AppendChild(childEl);
            }
            else if (child is XText childText)
            {
                var textNode = CreateBridgeTextNode(childText.Value);
                el.AppendChild(textNode);
            }
        }

        return el;
    }

    /// <summary>
    /// The nodes of the XML document that <paramref name="text"/> is, or <see langword="null"/> when it is not well-formed.
    /// </summary>
    /// <remarks>
    /// The HTML parser read the XML of a response, and the names are still what it makes of them: in lower case, and with
    /// their prefix. But it goes by HTML in more with each version. What follows an <c>&lt;item/&gt;</c> is in it, an
    /// <c>image</c> is an <c>img</c>, and a <c>td</c> without a table is none.
    /// </remarks>
    private DomDocumentFragment? ParseXml(string text)
    {
        var read = CreateBridgeDocumentFragment();
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            for (DomNode open = read; reader.Read();)
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        var element = read.OwnerDocument.CreateElement(reader.Name);
                        open.AppendChild(element);
                        if (!reader.IsEmptyElement)
                            open = element;
                        while (reader.MoveToNextAttribute())
                            SetAttr(element, AsciiToLower(reader.Name), reader.Value);
                        break;

                    case XmlNodeType.EndElement:
                        open = open.ParentNode!;
                        break;

                    // The white space around the root is no node of the document.
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when open != read:
                        open.AppendChild(CreateBridgeTextNode(reader.Value));
                        break;

                    case XmlNodeType.Comment:
                        open.AppendChild(CreateBridgeCommentNode(reader.Value));
                        break;
                }
            }
        }
        catch (XmlException)
        {
            return null;
        }

        return read;
    }

    /// <summary>
    /// Executes the text of an XML sub-document's script elements, as the script of the frame's document.
    /// </summary>
    /// <param name="containerElement">The frame.</param>
    /// <param name="scripts">The text of its document's script elements, in document order.</param>
    /// <param name="policies">
    /// The Content-Security-Policies enforced for this sub-document: the first one its own markup
    /// declares, plus the one delivered to it — its embedder's when the frame has a local scheme and inherits
    /// it, or its response header's when it came off the network. Each script runs only if all of
    /// them admit it.
    /// </param>
    /// <remarks>
    /// <para>
    /// <b>They ran as the page's.</b> The document's builder ran them, before the frame had a window or a
    /// request context, and so with the page's <c>document</c>, <c>location</c>, storage and cookies: an XHTML
    /// document of any site, or an SVG one with an XHTML script, read the page that had it in a frame,
    /// sandboxed or not. Now they run once its document is the frame's, as an HTML document's do.
    /// </para>
    /// <para>
    /// <b>This path consulted no policy at all before, which is a different failure from consulting
    /// one that turned out to be null.</b> The HTML path at least asked, and got <c>null</c> for a
    /// frame that declared nothing; here nothing was ever looked for, so an XHTML frame ran its
    /// scripts under any policy whatever. <c>SubDocumentContentSecurityPolicyTests</c> pins it, with
    /// the control that says the same document still runs when nothing forbids it — without that
    /// control the test would pass on a path where scripts never run.
    /// </para>
    /// </remarks>
    private void ExecuteXmlSubDocumentScripts(DomElement containerElement, IReadOnlyList<string> scripts, ContentSecurityPolicySet policies)
    {
        if (_realm is null || GetContentDocument(containerElement) is not { } frameDocument)
            return;

        SetFrameScriptPolicies(frameDocument, policies);

        // An XML sub-document's scripts are inline by construction -- the caller takes an
        // element's text and never a src -- so the inline directive is the one that decides.
        //
        // What the filter admits is A CLASSIC SCRIPT, exactly as the HTML path's are, and evaluated
        // through the same member for the same reason: script-src governs a script element, the
        // decision was taken by the filter, and 'unsafe-eval' has nothing to say about either.
        //
        // The ordinal counts scripts ADMITTED rather than scripts found, so a label names the
        // n-th script that ran and not the n-th that was looked at. The two differ exactly
        // when a policy refused one, which is the moment a reader is most likely to be
        // reading these labels. Refusing before the shared loop sees the script is what keeps that
        // true: the counter only ever advances for a script that runs.
        var admitted = scripts.Where(Admits).ToList();
        if (admitted.Count == 0)
        {
            InstallFrameBodyLoadHandler(containerElement, frameDocument);
            return;
        }

        var inHead = scripts.Take(ScriptsBeforeBody(frameDocument, static script => !string.IsNullOrWhiteSpace(script.TextContent))).Count(Admits);
        RunAsFramesScripts(containerElement, frameDocument, admitted, _ =>
        {
            RunSubDocumentScripts(Realm, containerElement, frameDocument, admitted.Take(inHead), "subdocument:xml:");
            InstallFrameBodyLoadHandler(containerElement, frameDocument);
            RunSubDocumentScripts(Realm, containerElement, frameDocument, admitted.Skip(inHead), "subdocument:xml:", ordinal: inHead);
        });

        bool Admits(string scriptCode) => policies.AllowsInlineScript(scriptText: scriptCode);
    }
}


/// <summary>
/// What a nested browsing context's own scripts declare, published on that frame's <c>window</c>.
/// <para>
/// A sub-document's scripts are evaluated in the shared JS context, so a top-level
/// <c>function foo() {}</c> or <c>var foo</c> becomes a plain global. The frame's <c>window</c> object
/// is a different object again, so <c>frames[0].window.foo</c> — how a parent page reaches into a
/// frame it controls — stayed <c>undefined</c> even though the script had run and the function
/// existed. WPT <c>css-view-transitions/transition-in-empty-iframe</c> drives its whole test that way
/// (<c>frames[0].window.startTransition()</c>), so nothing in the frame ever happened.
/// </para>
/// <para>
/// Publishing the name is only half of it. The declarations are shared-context globals, so calling one
/// from the parent would run it in the <em>parent's</em> realm: its <c>document</c> would be the parent
/// document, and a frame function that means "my document" would silently operate on the wrong one. A
/// promoted function is therefore wrapped so that invoking it re-enters its own frame's context — the
/// same <c>window</c>/<c>document</c>/<c>location</c>/<c>parent</c> swap the frame's scripts were
/// evaluated under.
/// </para>
/// <para>
/// <b>That a declaration is reachable on the global object at all is a capability, not a given.</b>
/// The diff below is <see cref="JsCapabilities.GlobalIsVariableScope"/> in action: it works because
/// under this engine the global object <em>is</em> the variable scope a top-level <c>var</c> lands in,
/// so <c>Object.getOwnPropertyNames(globalThis)</c> grows by exactly the names the frame declared. An
/// engine that keeps its script scope elsewhere would report nothing here, and the frame's window
/// would carry only what the bridge itself put on it.
/// </para>
/// </summary>
public sealed partial class DomBridge
{
    private static readonly ConditionalWeakTable<IJsRealm, StrongBox<JsValue>> GlobalNamesFunctions = [];

    /// <summary>The own-property names of the global object right now — the "before" half of the
    /// diff that identifies what a sub-document's scripts went on to declare.</summary>
    /// <remarks>
    /// Host script, and read rather than enumerated: <c>Object.getOwnPropertyNames</c> reports the
    /// non-enumerable names too — which is most of the built-ins, and every name a
    /// <c>function</c> declaration adds — where the realm's own enumeration reports only the
    /// enumerable ones. The source is this repository's, so it is exempt from the page's content
    /// policy.
    /// </remarks>
    private List<string> GlobalOwnPropertyNames()
    {
        var names = new List<string>();
        if (_realm is not { } realm)
            return names;

        // Kept, as a realm may keep every script it evaluates, and each frame that loads asks twice.
        var list = realm.Invoke(
            GlobalNamesFunctions.GetValue(realm, static realm => new StrongBox<JsValue>(realm.EvaluateHostScript(
                "(function () { return Object.getOwnPropertyNames(globalThis); })", "broiler:global-names"))).Value,
            JsValue.Undefined);
        if (!list.IsObject)
            return names;

        var lengthValue = realm.GetProperty(list, "length");
        if (lengthValue.IsUndefined)
            return names;

        var length = (int)lengthValue.AsNumber;
        for (var i = 0; i < length; i++)
        {
            var item = realm.GetIndex(list, (uint)i);
            if (!item.IsNullish)
                names.Add(realm.ToJsString(item));
        }

        return names;
    }

    // The names that the global object has before a script of the page runs, and which document's scripts declared those
    // that have come since; the page's, where this does not say.
    private HashSet<string> _globalsOfTheBridge = [];
    private readonly Dictionary<string, DocumentRequestContext> _globalOwners = new(StringComparer.Ordinal);

    /// <summary>
    /// Those of <paramref name="names"/> that a document of another origin than <paramref name="context"/>'s has declared,
    /// and that a frame's scripts are not to take from it (<see cref="Dom.Runtime.RedeclaredGlobals"/>).
    /// </summary>
    private IEnumerable<string> GlobalsOfOtherOrigins(IEnumerable<string> names, DocumentRequestContext context) =>
        names.Where(name => !_globalsOfTheBridge.Contains(name) &&
            !_globalOwners.GetValueOrDefault(name, TopDocumentContext).Origin.IsSameOrigin(context.Origin));

    /// <summary>
    /// Publishes on <paramref name="subWindow"/>, a frame's, the globals its scripts have just declared: the names
    /// present now that were not in <paramref name="namesBefore"/>, which are those of <paramref name="context"/> from now
    /// on, and those in <paramref name="redeclared"/>, which a document of another origin has too.
    /// <para>Names the frame's window already carries are left alone, so the bridge's own window
    /// members always win over a page's same-named declaration.</para>
    /// </summary>
    /// <remarks>
    /// Right after the scripts have run, and before anything of the document's load does. A frame that is loaded by its
    /// element's <c>load</c>, as those in frames and those a script adds are, not by a script that reaches for its window,
    /// had none of its declarations.
    /// </remarks>
    private void PublishSubDocumentGlobals(
        JsValue subWindow, List<string> namesBefore, IReadOnlyDictionary<string, JsValue> redeclared, DocumentRequestContext context)
    {
        if (_realm is not { } realm)
            return;

        var before = new HashSet<string>(namesBefore, StringComparer.Ordinal);
        foreach (var name in GlobalOwnPropertyNames().Where(name => !before.Contains(name)).Concat(redeclared.Keys))
        {
            if (!redeclared.ContainsKey(name))
                _globalOwners[name] = context;
            if (!realm.GetProperty(subWindow, name).IsUndefined)
                continue;

            try
            {
                if (!redeclared.TryGetValue(name, out var value))
                    value = realm.GetProperty(realm.Global, name);
                if (value.IsUndefined)
                    continue;

                realm.DefineValue(
                    subWindow,
                    name,
                    value.IsFunction ? BindToFrameContext(value, subWindow, name) : value);
            }
            catch (Exception ex)
            {
                // One name that resists reading or defining must not cost the rest.
                RenderLogger.LogWarning(LogCategory.JavaScript, "DomBridge.PublishSubDocumentGlobals",
                    $"Could not publish sub-document global '{name}': {ex.Message}", ex);
            }
        }
    }

    /// <summary>
    /// Wraps a frame's declared function so that calling it — from anywhere, including the parent
    /// page — runs it inside that frame's context, where <c>document</c> is the frame's document.
    /// </summary>
    private JsValue BindToFrameContext(JsValue declared, JsValue subWindow, string name)
    {
        var realm = Realm;

        return realm.NewMethod(name, (in call) =>
        {
            // JsCall is a ref struct and cannot be captured, so the values are copied out first.
            var forwarded = new JsValue[call.Length];
            for (var i = 0; i < forwarded.Length; i++)
                forwarded[i] = call[i];

            var result = JsValue.Undefined;
            RunWithWindowContext(subWindow, () =>
            {
                result = realm.Invoke(declared, subWindow, forwarded);
            });
            return result;
        }, 0);
    }
}

/// <summary>
/// The top layer inside a nested browsing context — a modal <c>&lt;dialog&gt;</c> or an open
/// popover in a frame.
/// <para>
/// The renderer's UA sheet has no <c>dialog:modal</c> rule; the bridge supplies it, baking
/// <c>position: fixed</c>, the <c>inset: 0</c>/<c>margin: auto</c> centring, the top-layer marker
/// and the <c>::backdrop</c> scrim onto the element before serialization. That pass walked
/// <see cref="DomBridge.Elements"/> and the main document's tree, and a frame's document is severed
/// from both — so a modal dialog inside a frame got none of it. It laid out as an ordinary
/// absolutely-positioned box in its <c>&lt;body&gt;</c> and painted with no scrim behind it: in WPT
/// <c>css-view-transitions/dialog-in-rtl-iframe</c> the dialog landed in the frame's top corner
/// (right, the document being <c>dir=rtl</c>) instead of centred, over white instead of the
/// backdrop's grey.
/// </para>
/// <para>
/// Each frame is its own document, and everything the passes read is already per-document — the
/// cascade is resolved by that document's own style scope
/// (<see cref="DomBridge.GetSyncedScopedEngine"/>), and centring depends only on what the author
/// declared, not on resolved pixels. So the same passes are simply run again, once per frame.
/// </para>
/// </summary>
public sealed partial class DomBridge
{
    /// <summary>
    /// Applies the top-layer passes to every nested browsing context: the UA modal-dialog and
    /// popover positioning, then the <c>::backdrop</c> each generates.
    /// </summary>
    /// <remarks>
    /// The anchor-positioning machinery around these passes in the main document
    /// (<c>anchor()</c>, <c>position-area</c>, <c>position-try</c>) is not run here: it resolves
    /// against geometry this bridge only measures for the main frame. What is run needs no
    /// geometry. A frame's backdrop therefore takes the native marker path, and an author
    /// <c>::backdrop</c> with <c>position-try-fallbacks</c> — which needs the synthesized
    /// <c>&lt;div&gt;</c> and the viewport it is sized against — falls back to the frame's own
    /// viewport rather than the main one.
    /// </remarks>
    private void ApplySubDocumentTopLayer(
        Dictionary<string, AnchorInfo> anchorRegistry,
        Dictionary<string, IReadOnlyDictionary<string, string>> positionTryRules)
    {
        // Snapshot: a pass below can materialise a frame (reading a computed style loads a
        // sub-document), which would otherwise mutate the map mid-iteration.
        foreach (var contentDocument in _browsingContexts.ContentDocuments.ToList())
        {
            if (GetDocumentElement(contentDocument) is not { } subRoot)
                continue;

            var elements = subRoot.InclusiveDescendants().OfType<DomElement>().ToList();
            ApplyDialogUAPositioning(elements);
            ApplyPopoverUAPositioning(elements);

            var (frameWidth, frameHeight) = GetViewportForDocRoot(subRoot);
            InsertDialogBackdrops(subRoot, frameWidth, frameHeight, anchorRegistry, positionTryRules);
        }
    }
}
