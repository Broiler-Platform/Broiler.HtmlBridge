using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

public sealed partial class DomBridge
{
    private void RegisterDocumentBasics(JsValue document)
    {
        var realm = Realm;

        // document.documentElement (the <html> element) — a getter, like the scrollingElement below
        // that answers with the same element, and like the accessor a browser has on
        // Document.prototype.
        //
        // It was a value, and materializing it here is the one place an element wrapper is minted
        // before the interface prototypes exist: this runs during document registration, and the
        // constructors and their members are registered by the polyfill pass afterwards. So <html>
        // alone took the pre-realm fallback and installed its own copy of every interface member,
        // and the re-link sweep at the end of registration then gave it the prototype as well — it
        // ended up with both, at 164 own properties against an ordinary element's 77, and
        // `document.documentElement.getAttribute === Element.prototype.getAttribute` was false. A
        // page patching Element.prototype reached every element except the root one.
        //
        // Deferring the mint to the first read is what makes the fallback unreachable for it rather
        // than compensated for afterwards. It also stops a re-parse handing back the previous
        // document's wrapper: the registry is cleared, and the value property was not.
        realm.DefineAccessor(
            document, "documentElement", (in _) => DocumentElement is { } root ? WrapNode(root) : JsValue.Null, null);

        // document.scrollingElement (getter — returns document.documentElement
        // in standards mode, or document.body in quirks mode; we always use
        // standards mode so it's always the root element).
        realm.DefineAccessor(
            document, "scrollingElement", (in _) => DocumentElement is { } root ? WrapNode(root) : JsValue.Null, null);

        // Fullscreen §document API. `fullscreenElement` is a getter over the per-element fullscreen
        // flag rather than a stored reference, so it stays correct when the element is exited or
        // detached. `fullscreenEnabled` is constant here: the runner has no user-permission model
        // and nothing in the corpus needs it to be false.
        realm.DefineAccessor(
            document, "fullscreenElement",
            (in _) => FindFullscreenElement() is { } el ? WrapNode(el) : JsValue.Null, null);
        realm.DefineAccessor(
            document, "webkitFullscreenElement",
            (in _) => FindFullscreenElement() is { } el ? WrapNode(el) : JsValue.Null, null);
        realm.DefineValue(document, "fullscreenEnabled", JsValue.True);
        realm.DefineMethod(document, "exitFullscreen", 0, (in _) => _dialogs.ExitFullscreenCore());
        realm.DefineMethod(document, "webkitExitFullscreen", 0, (in _) => _dialogs.ExitFullscreenCore());

        // HTML §3.1.7 document.readyState: "loading" while parsing, "interactive" once parsing is
        // done, "complete" once the load event is about to fire. It is read, not just written to:
        // the standard way a script decides whether the DOM is ready is
        //
        //     if (document.readyState === 'interactive' || document.readyState === 'complete') go();
        //     else document.addEventListener('DOMContentLoaded', go);
        //
        // and `undefined` fails that test, so such a script takes the listener branch — after
        // DOMContentLoaded has already fired, which means `go` is never called at all. That is not
        // a degraded rendering but a missing one: it is how MediaWiki's Vector skin starts, so on
        // www.mediawiki.org none of the skin's JavaScript ran, and the appearance panel it moves
        // into the header stayed in the page column, displacing the whole article.
        realm.DefineAccessor(document, "readyState", (in _) => JsValue.String(_documentReadyState), null);

        // document structural accessors — body/head/title, co-located in the DocumentStructureBinding
        // feature module, and written against JSEAL.
        realm.DefineAccessor(
            document, "body", (in c) => Dom.Features.DocumentStructureBinding.GetBody(this, in c), null);
        realm.DefineAccessor(
            document, "head", (in c) => Dom.Features.DocumentStructureBinding.GetHead(this, in c), null);
        realm.DefineAccessor(
            document, "title",
            (in c) => Dom.Features.DocumentStructureBinding.GetTitle(this, in c),
            (in c) => Dom.Features.DocumentStructureBinding.SetTitle(this, in c));

        // document element-query methods — getElementById/getElementsByTagName/getElementsByClassName/
        // getElementsByName/querySelector/querySelectorAll, co-located in the DocumentQueryBinding
        // feature module. The six keep the name, arity and constructable shape they had.
        realm.DefineMethod(document, "getElementById", 1, (in c) => Dom.Features.DocumentQueryBinding.GetElementById(this, in c));
        realm.DefineMethod(document, "getElementsByTagName", 1, (in c) => Dom.Features.DocumentQueryBinding.GetElementsByTagName(this, in c));
        realm.DefineMethod(document, "getElementsByClassName", 1, (in c) => Dom.Features.DocumentQueryBinding.GetElementsByClassName(this, in c));
        realm.DefineMethod(document, "getElementsByName", 1, (in c) => Dom.Features.DocumentQueryBinding.GetElementsByName(this, in c));
        realm.DefineMethod(document, "querySelector", 1, (in c) => Dom.Features.DocumentQueryBinding.QuerySelector(this, in c));
        realm.DefineMethod(document, "querySelectorAll", 1, (in c) => Dom.Features.DocumentQueryBinding.QuerySelectorAll(this, in c));
        // document.elementFromPoint / elementsFromPoint (hit-testing), co-located in the HitTestBinding
        // feature module. The two keep the name, arity and constructable shape they had, and
        // the module coerces its two coordinates through the realm.
        realm.DefineMethod(document, "elementFromPoint", 2, (in c) => Dom.Features.HitTestBinding.ElementFromPoint(this, _document, in c));
        realm.DefineMethod(document, "elementsFromPoint", 2, (in c) => Dom.Features.HitTestBinding.ElementsFromPoint(this, _document, in c));

        // document.getAnimations() and document.timeline — Web Animations (DomBridge/AnimationEvents.cs).
        realm.DefineMethod(document, "getAnimations", 0, (in _) => BuildAnimationList(null, withSubtree: true));
        var timeline = realm.NewObject();
        realm.DefineAccessor(timeline, "currentTime", (in _) => JsValue.Number(_eventLoop.VirtualNowMs), null);
        realm.DefineValue(document, "timeline", timeline);

        // document node factories — createElement/createTextNode/createAttribute/createDocumentFragment,
        // co-located in the DocumentFactoryBinding feature module. No script context travels with a
        // call: the name validations are on the module's host contract, and its DOM exceptions are
        // minted through the call's own realm.
        realm.DefineMethod(document, "createElement", 1, (in c) => Dom.Features.DocumentFactoryBinding.CreateElement(this, in c));
        realm.DefineMethod(document, "createTextNode", 1, (in c) => Dom.Features.DocumentFactoryBinding.CreateTextNode(this, in c));
        realm.DefineMethod(document, "createAttribute", 1, (in c) => Dom.Features.DocumentFactoryBinding.CreateAttribute(this, in c));
        realm.DefineMethod(document, "createDocumentFragment", 0, (in c) => Dom.Features.DocumentFactoryBinding.CreateDocumentFragment(this, in c));
        realm.DefineMethod(document, "importNode", 2, (in c) => Dom.Features.DocumentFactoryBinding.ImportNode(this, in c));
        // adoptNode moves the node itself rather than copying it, which is the half importNode
        // cannot do and the one a custom element hears as adoptedCallback.
        realm.DefineMethod(document, "adoptNode", 1, (in c) => Dom.Features.DocumentFactoryBinding.AdoptNode(this, in c));

        // document.createEvent(type) — DOM Events Level 3 — co-located LegacyEventBinding module
        realm.DefineMethod(document, "createEvent", 1, Dom.Features.LegacyEventBinding.Create);

        // document.startViewTransition(updateCallback | { update, types }) — CSS View Transitions
        // (see DomBridge/ViewTransition.cs). Runs the callback and returns a resolved ViewTransition;
        // the pseudo tree is baked at serialize time. The operation reads one argument — the update
        // callback, or the dictionary carrying it — and a handle over it is the whole of that.
        realm.DefineMethod(document, "startViewTransition", 1, (in c) => StartViewTransition(c[0]));
    }

    private void RegisterDocumentWriting(JsValue document)
    {
        var realm = Realm;

        // document.write(html) — parse and insert at the current script position (the
        // co-located DocumentWriteBinding feature module).
        var writeFn = realm.NewMethod("write", (in c) => Dom.Features.DocumentWriteBinding.Write(this, in c), 1);
        realm.DefineValue(document, "write", writeFn);

        // document.writeln(html) — same as write, with trailing newline. It is handed the very
        // function object installed above, which is what reading document["write"] back gave before.
        realm.DefineMethod(document, "writeln", 1, (in c) => Dom.Features.DocumentWriteBinding.Writeln(writeFn, in c));
    }

    private void RegisterDocumentNodeAndCollectionApis(JsValue document)
    {
        var realm = Realm;

        // Node interface constants on document (a Document IS a Node) — types and the
        // DOCUMENT_POSITION_* bits.
        Dom.Features.NodeConstantsBinding.Install(realm, document);

        // document.nodeType = DOCUMENT_NODE (9)
        realm.DefineAccessor(document, "nodeType", (in _) => JsValue.Number(9), null);

        // document.nodeName = "#document"
        realm.DefineAccessor(document, "nodeName", (in _) => JsValue.String("#document"), null);

        // document.firstChild (getter — returns first child of document: DOCTYPE if present, else documentElement)
        realm.DefineAccessor(document, "firstChild",
            (in _) => _document.ChildNodes.Count > 0 ? WrapNode(ChildAt(_document, 0)) : JsValue.Null, null);

        // document.lastChild (getter — returns last child of document, typically documentElement)
        realm.DefineAccessor(document, "lastChild",
            (in _) => _document.ChildNodes.Count > 0 ? WrapNode(ChildAt(_document, ^1)) : JsValue.Null, null);

        // document-node mutation — childNodes/removeChild/appendChild/insertBefore/replaceChild, co-located in
        // the NodeMutationBinding feature module. The module raises its DOM exceptions through
        // the call's own realm now, so it takes no script context.
        realm.DefineAccessor(document, "childNodes", (in c) => Dom.Features.NodeMutationBinding.GetChildNodes(this, in c), null);
        realm.DefineMethod(document, "removeChild", 1, (in c) => Dom.Features.NodeMutationBinding.RemoveChild(this, in c));
        realm.DefineMethod(document, "appendChild", 1, (in c) => Dom.Features.NodeMutationBinding.AppendChild(this, in c));
        realm.DefineMethod(document, "insertBefore", 2, (in c) => Dom.Features.NodeMutationBinding.InsertBefore(this, in c));
        realm.DefineMethod(document, "replaceChild", 2, (in c) => Dom.Features.NodeMutationBinding.ReplaceChild(this, in c));

        // Document includes the ParentNode mixin (DOM §4.2.6), so append/prepend/replaceChildren
        // exist on the document node just as they do on an element. Only the Node-level methods
        // above were bound, which made `document.append(x)` a TypeError mid-script.
        realm.DefineMethod(document, "append", 0, (in c) => Dom.Features.NodeMutationBinding.Append(this, in c));
        realm.DefineMethod(document, "prepend", 0, (in c) => Dom.Features.NodeMutationBinding.Prepend(this, in c));
        realm.DefineMethod(document, "replaceChildren", 0, (in c) => Dom.Features.NodeMutationBinding.ReplaceChildren(this, in c));

        // document.forms/images/links/anchors/scripts/embeds/plugins/styleSheets — the live
        // collections, each built once and closed over so the identity a browser guarantees holds.
        RegisterDocumentCollections(document);

        // document.doctype/dir/designMode — the metadata accessors DOM §4.5 and HTML §3.2 name.
        RegisterDocumentMetadata(document);

        // document.createElementNS(namespace, tagName)  — DocumentFactoryBinding
        realm.DefineMethod(document, "createElementNS", 2, (in c) => Dom.Features.DocumentFactoryBinding.CreateElementNS(this, in c));

        // document.createAttributeNS(namespace, qualifiedName)  — DocumentFactoryBinding
        realm.DefineMethod(document, "createAttributeNS", 2, (in c) => Dom.Features.DocumentFactoryBinding.CreateAttributeNS(this, in c));

        // document.currentScript — the <script> element being executed, null when none is. The
        // element the bridge already tracks for document.write's insertion point, read from the
        // property a loader script uses to find its own <src>.
        realm.DefineAccessor(document, "currentScript", (in _) => Dom.Features.DocumentCollectionBinding.GetCurrentScript(this), null);

        // document.adoptedStyleSheets — the live array of constructed stylesheets applied to the
        // document (CSSOM). Readable (supports .push) and assignable (= [sheet, …]). The assignment
        // still copies the assigned array in engine terms — see SetAdoptedStyleSheets for the one
        // thing JSEAL cannot yet express about an array's elements.
        realm.DefineAccessor(
            document,
            "adoptedStyleSheets",
            (in _) => AdoptedStyleSheets(),
            (in c) =>
            {
                SetAdoptedStyleSheets(c[0]);
                return JsValue.Undefined;
            });

        // document.open() — for main document
        realm.DefineMethod(document, "open", 0, (in _) => document);

        // document.close() — for main document
        realm.DefineValue(document, "close", UndefinedMember("close", 0));

        // document.implementation — DOMImplementation
        var implementation = realm.NewObject();

        // implementation.hasFeature() — always returns true per spec
        realm.DefineValue(implementation, "hasFeature", TrueMember("hasFeature", 2));

        // document.implementation factories — createDocumentType/createDocument/createHTMLDocument,
        // co-located in the DocumentLevelFactoryBinding feature module.
        realm.DefineMethod(implementation, "createDocumentType", 3, (in c) => Dom.Features.DocumentLevelFactoryBinding.CreateDocumentType(this, in c));

        // implementation.createDocument(namespace, qualifiedName, doctype)
        realm.DefineMethod(implementation, "createDocument", 3, (in c) => Dom.Features.DocumentLevelFactoryBinding.CreateDocument(this, in c));

        // implementation.createHTMLDocument(title)
        realm.DefineMethod(implementation, "createHTMLDocument", 1, (in c) => Dom.Features.DocumentLevelFactoryBinding.CreateHTMLDocument(this, in c));

        realm.DefineValue(document, "implementation", implementation);
    }

    private void RegisterDocumentEventTargetAndMetadata(JsValue document)
    {
        var realm = Realm;

        // document-level addEventListener / removeEventListener / dispatchEvent, co-located in the
        // DocumentEventTargetBinding feature module.
        // On EventTarget.prototype now, routed by receiver — the document's wrapper is registered
        // as its node's and its listener store is the same per-node one, so the routed method
        // reaches exactly what these did (DomBridge/Events.cs).
        if (!_eventTargetRoutingReady)
        {
            realm.DefineMethod(document, "addEventListener", 3, (in c) => Dom.Features.DocumentEventTargetBinding.AddEventListener(this, in c));
            realm.DefineMethod(document, "removeEventListener", 3, (in c) => Dom.Features.DocumentEventTargetBinding.RemoveEventListener(this, in c));
            realm.DefineMethod(document, "dispatchEvent", 1, (in c) => Dom.Features.DocumentEventTargetBinding.DispatchEvent(this, in c));
        }

        // document.contentType — returns the MIME type of the document
        realm.DefineAccessor(document, "contentType", (in c) => Dom.Features.WindowDocumentMiscBinding.GetContentType(this, in c), null);

        // document.URL — returns the document URL
        realm.DefineAccessor(document, "URL", (in _) => JsValue.String(CurrentPageUrl), null);

        // document.documentURI — same as document.URL
        realm.DefineAccessor(document, "documentURI", (in _) => JsValue.String(CurrentPageUrl), null);

        // document.compatMode — "CSS1Compat" for standards mode, "BackCompat" for quirks
        realm.DefineAccessor(document, "compatMode", (in _) => JsValue.String("CSS1Compat"), null);

        // document.characterSet — always UTF-8
        realm.DefineAccessor(document, "characterSet", (in _) => JsValue.String("UTF-8"), null);

        // document.inputEncoding — alias for characterSet
        realm.DefineAccessor(document, "inputEncoding", (in _) => JsValue.String("UTF-8"), null);

        // document.charset — the other historical alias of characterSet (DOM §4.5). It reads the same
        // value as the two above; it was simply not registered, so the oldest of the three spellings —
        // and the one legacy encoding-sniffing code reaches for first — was the one that answered
        // `undefined`.
        realm.DefineAccessor(document, "charset", (in _) => JsValue.String("UTF-8"), null);

        // document.referrer — the URL of the page that linked here (HTML §3.1.5). A capture navigates
        // to its URL directly, with no referring document, and the empty string is precisely what the
        // specification (and a browser following a typed URL or a bookmark) reports for that: "If the
        // document has no referrer, return the empty string." Analytics and same-site-entry checks read
        // it unguarded, where `undefined` stringifies into a bogus referrer rather than reading as none.
        realm.DefineAccessor(document, "referrer", (in _) => JsValue.String(string.Empty), null);

        // document.domain — the origin's effective domain, i.e. this document's host.
        realm.DefineAccessor(document, "domain", (in c) => Dom.Features.WindowDocumentMiscBinding.GetDocumentDomain(this, in c), null);

        // document.lastModified — MM/DD/YYYY hh:mm:ss in local time; the current time when the source's
        // own modification date is unknown, which is the specification's stated fallback.
        realm.DefineAccessor(document, "lastModified", (in c) => Dom.Features.WindowDocumentMiscBinding.GetLastModified(in c), null);

        // document.activeElement — the focused element; the frame element when focus is in one of the
        // page's frames; or, when nothing is focused, the body element: HTML's algorithm ends "if
        // candidate is null, set candidate to the body element", so `body` is the answer for an
        // unfocused document rather than null. See DomBridge/Focus.cs.
        realm.DefineAccessor(
            document, "activeElement", (in _) => ActiveElementOf(_document) is { } active ? WrapNode(active) : JsValue.Null, null);

        // document.hasFocus() — whether focus is in this document or in one of its frames. The page's
        // window is taken to have the system's focus, so until a frame takes it, that is true.
        realm.DefineMethod(document, "hasFocus", 0, (in _) => JsValue.Boolean(HasFocusIn(_document)));

        // document.hidden / document.visibilityState (Page Visibility, HTML §6.6). A capture
        // renders one document in one viewport and never backgrounds it, so the answer is always
        // "visible" — but it has to be *an* answer. Absent, `document.hidden` reads `undefined`,
        // and the idiom scripts spell it with is a loose comparison: Google Search's bot-check VM
        // gates its "may I yield to the event loop?" predicate on `document.hidden == 0`, which is
        // true for `false` and false for `undefined`. A missing property does not read as
        // "not hidden"; it reads as a third state no page has a branch for.
        realm.DefineAccessor(document, "hidden", (in _) => JsValue.False, null);
        realm.DefineAccessor(document, "visibilityState", (in _) => JsValue.String("visible"), null);

        // document.onvisibilitychange — the event handler IDL attribute that completes the pair above,
        // null until a page assigns one. Its event never fires here, and that is the accurate outcome
        // rather than a missing implementation: the capture's document is visible for its whole life,
        // so its visibility never *changes*. The slot has to exist all the same, because
        // `'onvisibilitychange' in document` is the feature test pages use to decide whether the Page
        // Visibility API is available at all — answering false sent them to legacy focus/blur polling
        // even though `visibilityState` above answers correctly.
        realm.DefineValue(document, "onvisibilitychange", JsValue.Null);

        RegisterDocumentEventHandlers(document, _document);
    }

    /// <summary>
    /// Defines <paramref name="documentNode"/>'s <c>onscroll</c>, <c>onclick</c> and the rest an element
    /// reflects (<c>InlineEventNames</c> and <c>onfullscreenchange</c>), and the document's own
    /// <c>onreadystatechange</c>, on <paramref name="document"/>: the page's document and each one
    /// <c>SubDocumentBinding</c> builds.
    /// </summary>
    /// <remarks>
    /// None was defined, so assigning one set a plain property that no dispatch reads:
    /// <c>document.onscroll</c> never heard the viewport's scroll, which is fired at the document, nor
    /// <c>document.onreadystatechange</c> the document's readyState moving on. They keep the handler in the
    /// document node's map, which the dispatch at the document reads.
    /// </remarks>
    private void RegisterDocumentEventHandlers(JsValue document, DomNode documentNode)
    {
        foreach (var name in InlineEventNames.Append("fullscreenchange").Append("readystatechange"))
        {
            // Captured per iteration, as the element's reflectors are (DomBridge/ElementInterface.cs).
            var eventName = name;
            Realm.DefineAccessor(document, "on" + eventName,
                (in call) => Dom.Features.EventHandlerReflectorBinding.GetOn(this, documentNode, eventName, in call),
                (in call) => Dom.Features.EventHandlerReflectorBinding.SetOn(this, documentNode, eventName, in call));
        }
    }
}

/// <summary>
/// The <c>document</c> surface that is neither a node operation nor a factory: its eight live
/// collections, and the three metadata accessors that were simply absent — <c>doctype</c>,
/// <c>dir</c> and <c>designMode</c>.
/// </summary>
public sealed partial class DomBridge
{
    /// <summary>
    /// Registers <c>forms</c>, <c>images</c>, <c>links</c>, <c>anchors</c>, <c>scripts</c>,
    /// <c>embeds</c>, <c>plugins</c> and <c>styleSheets</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each collection object is built <em>once</em> and closed over, so the getter hands back the
    /// same object on every read. That is the identity a browser guarantees
    /// (<c>document.forms === document.forms</c>), and for <c>plugins</c> it is the specification's
    /// literal requirement rather than a nicety: HTML §3.1.5 says <c>plugins</c> must return the same
    /// object <c>embeds</c> does, which one shared local expresses exactly.
    /// </para>
    /// <para>
    /// Built lazily on first read rather than here, because the interface constructors these
    /// collections take their prototypes from are registered later in the attach sequence (the
    /// polyfill pass, after the document object is populated). Constructing eagerly would leave every
    /// collection prototype-less and <c>document.forms instanceof HTMLCollection</c> false. A context
    /// is single-threaded by construction, so the null check needs no guard.
    /// </para>
    /// <para>
    /// The cached local is a <see cref="JsValue"/> and the accessor is the realm's: the module's
    /// collection builders are JSEAL's, and a handle is what "built once and closed over" now holds.
    /// <see cref="JsValue.Missing"/> is the not-yet-built state rather than a nullable, because a
    /// built collection is always an object and Missing is a kind no builder can answer with.
    /// </para>
    /// </remarks>
    private void RegisterDocumentCollections(JsValue document)
    {
        var realm = Realm;

        Live("forms", Dom.Features.DocumentCollectionBinding.Forms);
        Live("images", Dom.Features.DocumentCollectionBinding.Images);
        Live("links", Dom.Features.DocumentCollectionBinding.Links);
        Live("anchors", Dom.Features.DocumentCollectionBinding.Anchors);
        Live("scripts", Dom.Features.DocumentCollectionBinding.Scripts);
        Live("styleSheets", Dom.Features.DocumentCollectionBinding.StyleSheets);

        // embeds and plugins are one collection under two names, not two collections that agree.
        var embeds = JsValue.Missing;
        JsValue Embeds()
        {
            if (embeds.IsMissing)
                embeds = Dom.Features.DocumentCollectionBinding.Embeds(this);
            return embeds;
        }

        Getter("embeds", Embeds);
        Getter("plugins", Embeds);

        void Live(string name, Func<Dom.Features.IDocumentCollectionHost, JsValue> build)
        {
            var collection = JsValue.Missing;
            Getter(name, () =>
            {
                if (collection.IsMissing)
                    collection = build(this);
                return collection;
            });
        }

        void Getter(string name, Func<JsValue> read) =>
            realm.DefineAccessor(document, name, (in _) => read(), null);
    }

    /// <summary>
    /// <c>document.doctype</c>, <c>document.dir</c> and <c>document.designMode</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>doctype</c> is the one of the three that was not merely unimplemented but <em>invisible</em>:
    /// the parser has produced a canonical <see cref="DomDocumentType"/> and appended it as the
    /// document's first child for some time, and <c>document.firstChild</c> already returned it — only
    /// the accessor DOM §4.5 names for it was missing, so the node was reachable by position and not
    /// by name.
    /// </para>
    /// </remarks>
    private void RegisterDocumentMetadata(JsValue document)
    {
        var realm = Realm;

        realm.DefineAccessor(
            document,
            "doctype",
            (in _) => DocumentTypeNode() is { } doctype ? WrapNode(doctype) : JsValue.Null,
            null);

        // HTML §3.2.6: `dir` reflects the document element's dir attribute *limited to only known
        // values* — the getter answers the canonical lower-case keyword or the empty string, while
        // the setter writes through unchanged. So `document.dir = 'LTR'` reads back as "ltr" with
        // the attribute still spelled "LTR", and an unknown value reads back as "" with the
        // attribute set to whatever was assigned.
        //
        // The setter's coercion is the realm's ToJsString, not the handle's diagnostic rendering:
        // `document.dir = {toString(){return 'rtl'}}` is entitled to run that toString, which is what
        // the engine's own value-to-string did here before.
        realm.DefineAccessor(
            document,
            "dir",
            (in _) => JsValue.String(DocumentDirection()),
            (in c) =>
            {
                var direction = c.Length > 0 ? c.Realm.ToJsString(c[0]) : string.Empty;
                if (DocumentElement is { } root && IsDocumentElement(root))
                    SetAttr(root, "dir", direction);
                return JsValue.Undefined;
            });

        // HTML §3.2.7: an enumerated document state, not an attribute, so it lives on the bridge.
        // Assigning anything but "on"/"off" (ASCII case-insensitively) is ignored rather than
        // stored — `document.designMode = 'zzz'` leaves the previous value in place.
        realm.DefineAccessor(
            document,
            "designMode",
            (in _) => JsValue.String(_designMode),
            (in c) =>
            {
                var requested = c.Length > 0 ? c.Realm.ToJsString(c[0]) : string.Empty;
                if (string.Equals(requested, "on", StringComparison.OrdinalIgnoreCase))
                    _designMode = "on";
                else if (string.Equals(requested, "off", StringComparison.OrdinalIgnoreCase))
                    _designMode = "off";
                return JsValue.Undefined;
            });
    }

    private string _designMode = "off";

    /// <summary>The document's <see cref="DomDocumentType"/> child, or <see langword="null"/>.</summary>
    private DomDocumentType? DocumentTypeNode()
    {
        foreach (var child in _document.ChildNodes)
        {
            if (child is DomDocumentType doctype)
                return doctype;
        }

        return null;
    }

    /// <summary>
    /// The document element's <c>dir</c>, limited to the three keywords HTML defines; none of a root that is not an
    /// <c>&lt;html&gt;</c> (measured).
    /// </summary>
    private string DocumentDirection()
    {
        if (DocumentElement is not { } root || !IsDocumentElement(root) || !TryGetAttribute(root, "dir", out var value))
            return string.Empty;

        var keyword = value.ToLowerInvariant();
        return keyword is "ltr" or "rtl" or "auto" ? keyword : string.Empty;
    }
}

/// <summary>
/// Registers the Custom Elements surface: the <c>CustomElementRegistry</c> interface, the
/// <c>customElements</c> instance, the constructible <c>HTMLElement</c> base, and the subscription
/// that turns canonical DOM mutations into reaction callbacks.
/// </summary>
public sealed partial class DomBridge
{
    private Dom.Features.CustomElementsBinding? _customElements;

    internal Dom.Features.CustomElementsBinding CustomElements =>
        _customElements ??= new Dom.Features.CustomElementsBinding(this);

    /// <summary>
    /// Replaces the non-constructible <c>HTMLElement</c> with the base a custom element extends, and
    /// installs the registry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The base is JavaScript for one reason: it needs <c>new.target</c>. <c>new X()</c> runs
    /// <c>X</c>'s constructor, which calls <c>super()</c>, and only <c>new.target</c> says which
    /// subclass is being constructed — so which prototype the element must get and, through the
    /// registry, which tag name it has. The base reads it there and calls the host for the element
    /// itself.
    /// </para>
    /// <para>
    /// <b>The base stays JavaScript even though <see cref="JsCall.NewTarget"/> now exists.</b> A host
    /// constructor built with <c>NewConstructor</c> does receive <c>new.target</c>, so this one shim
    /// could move — but it is not the only caller of the host hook below. Every per-tag interface
    /// constructor calls it too, and those are generated by <c>DomBridgeUtils/DomInterfaces.cs</c>
    /// in exactly this <c>(new.target, interfaceName)</c> shape. The hook is one function serving both,
    /// so the argument convention is one decision; moving half of it would leave the host reading a
    /// call frame that belongs to the ordinary call the shim makes rather than to the <c>new</c> that
    /// began it, which is a different value. It moves when that file does.
    /// </para>
    /// <para>
    /// Returning an object from a base constructor is what makes this work: <c>super()</c>'s result
    /// becomes <c>this</c>, so the subclass constructor goes on to run against a real DOM element.
    /// Re-pointing its prototype at <c>new.target.prototype</c> keeps what it inherits from
    /// <c>EventTarget</c>, <c>Node</c>, <c>Element</c> and <c>HTMLElement</c> reachable: the class chain
    /// reaches <c>HTMLElement.prototype</c>, which its hyphenated tag linked it to, and what it still
    /// owns stays put.
    /// </para>
    /// <para>
    /// <b>The JavaScript below is host script</b> — authored in this repository and shipped with it —
    /// so it runs through <see cref="IJsSource.EvaluateHostScript"/>, the member the page's
    /// Content-Security-Policy has no say over.
    /// </para>
    /// </remarks>
    /// <param name="window">
    /// The window object <c>customElements</c> is installed on, as a handle. Under this engine it
    /// is the global itself, but it is taken rather than derived so this pass installs on the same
    /// object the registration hub built everything else on — and a handle carries that object
    /// rather than wrapping it, so the property defined below lands on the very window every other
    /// registration pass wrote to, not on a second view of it.
    /// </param>
    private void RegisterCustomElements(JsValue window)
    {
        var realm = Realm;

        var registry = realm.NewObject();
        realm.DefineMethod(registry, "define", 2, (in call) => CustomElements.Define(in call));
        realm.DefineMethod(registry, "get", 1, (in call) => CustomElements.Get(in call));
        realm.DefineMethod(registry, "getName", 1, (in call) => CustomElements.GetName(in call));
        realm.DefineMethod(registry, "whenDefined", 1, (in call) => CustomElements.WhenDefined(in call));
        realm.DefineMethod(registry, "upgrade", 1, (in call) => CustomElements.Upgrade(in call));

        // The host half of the base, reached only from the JavaScript below and from the per-tag
        // interface constructors. Named with the bridge's reserved prefix and deleted from the global
        // once the base has closed over it, so a page cannot call it and mint an element out of band.
        realm.SetProperty(realm.Global, "__broilerConstructCustomElement",
            realm.NewMethod("constructCustomElement", (in call) => CustomElements.ConstructForNewTarget(in call), 2));
        realm.SetProperty(realm.Global, "__broilerCustomElementRegistry", registry);

        realm.EvaluateHostScript("""
            (function () {
                var construct = __broilerConstructCustomElement;
                var registry = __broilerCustomElementRegistry;

                // The per-tag interface globals were registered before this pass and left their
                // construction hook unbound, because constructing is this registry's job: a
                // customized built-in reaches HTMLButtonElement (or whichever) through super(), and
                // the element it must produce is one of ours. Binding it here, once, is what makes
                // `class Fancy extends HTMLButtonElement` work; the setter deletes itself.
                if (typeof __broilerBindInterfaceConstructor === 'function')
                    __broilerBindInterfaceConstructor(construct);

                // The custom element base. Replaces the illegal-constructor HTMLElement, which is
                // still what a bare `new HTMLElement()` gets: without a new.target there is no
                // subclass to build, and the host answers that with a TypeError.
                function HTMLElement() {
                    var target = new.target;
                    if (!target) throw new TypeError('Illegal constructor');
                    // The host answers null for a new.target with no definition — a bare
                    // `new HTMLElement()`, whose new.target is HTMLElement itself, and any subclass
                    // that was never registered — and a string when the definition exists but names
                    // a different interface, which is a customized built-in reached through
                    // HTMLElement. Throwing here rather than there is what makes either a real
                    // TypeError with a name and a message: a host throw would surface as a bare
                    // string with neither.
                    var element = construct(target, 'HTMLElement');
                    if (typeof element === 'string') throw new TypeError(element);
                    if (!element) throw new TypeError('Illegal constructor');
                    // The element carries its DOM members as own properties, so re-pointing the
                    // prototype adds the class without taking anything away.
                    Object.setPrototypeOf(element, target.prototype);
                    return element;
                }

                // Keep the prototype the interface linking already built, so the element's chain
                // still reaches Element, Node and EventTarget through it and every wrapper linked to
                // HTMLElement.prototype keeps the object it was linked to.
                HTMLElement.prototype = __broilerHTMLElementPrototype;
                Object.defineProperty(HTMLElement.prototype, 'constructor', {
                    value: HTMLElement, writable: true, enumerable: false, configurable: true
                });
                globalThis.HTMLElement = HTMLElement;

                function CustomElementRegistry() { throw new TypeError('Illegal constructor'); }
                globalThis.CustomElementRegistry = CustomElementRegistry;
                Object.setPrototypeOf(registry, CustomElementRegistry.prototype);
                globalThis.customElements = registry;

                delete globalThis.__broilerConstructCustomElement;
                delete globalThis.__broilerCustomElementRegistry;
            })();
            """,
            "broiler:custom-elements");

        realm.DefineValue(window, "customElements", registry);
        SubscribeCustomElementReactions();
    }
}
