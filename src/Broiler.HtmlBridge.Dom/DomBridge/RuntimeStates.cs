using Broiler.CSS;
using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// A listener registration with identity independent of its callback and options.
/// Dispatch snapshots share its removal state; re-adding a callback creates a new registration.
/// </summary>
internal sealed class EventListenerRegistration(JsValue listener, bool capture, bool once = false, bool passive = false)
{
    public JsValue Listener { get; } = listener;
    public bool Capture { get; } = capture;
    public bool Once { get; } = once;
    public bool Passive { get; } = passive;
    public bool Removed { get; set; }

    /// <summary>
    /// Whether this is no listener but the place of the target's <c>on…</c> handler among them. Without one the handler
    /// comes after them all.
    /// </summary>
    public bool IsHandlerPlace { get; init; }
}

/// <summary>
/// Per-element inline-style runtime state — the authoritative in-memory inline style, whether it has
/// been seeded from the <c>style=</c> attribute, the set of properties written through the JS
/// <c>element.style</c> path, and the inline <c>on*</c> event handlers. Reached through the bridge's
/// per-instance <c>InlineStyleStateFor</c> accessor.
///
/// Formerly <c>ElementRuntimeState</c>, the catch-all node-runtime-state composite; every other concern
/// (form control, scroll, dialog, shadow, stylesheet, document, animation — the classes below) has since
/// been split into its own per-bridge instance table, leaving only the inline-style
/// concern here. The node model deliberately does not own this state.
/// </summary>
internal sealed class InlineStyleRuntimeState
{
    // addEventListener listeners moved off this table into the instance-scoped EventTargetRegistry;
    // only the inline on* handlers remain node-runtime state here. (The table was process-global when that
    // happened. It is per-bridge now, as the note at the end of this class records, and this comment used
    // to call it process-global in the present tense.)
    //
    // The handlers are JSEAL handles. Every read and write of this map goes through
    // DomBridge.GetInlineEventHandlers, and every caller of that is in three files: DomBridge/Events.cs
    // compiles an on* attribute into it, DomBridge/Hosts.Window.cs fires from it, and
    // DomBridge/Hosts.Window.cs reflects it as element.onclick. All three already
    // held a handle on their own side and converted only at this map. EventListenerRegistration, above,
    // is a different declaration in the same file; this map's type never depended on it.
    public Dictionary<string, JsValue> InlineEventHandlers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The events whose handler above is passive, or null for none, as on nearly every element: a script set it where
    /// a listener would have been (<c>EventListenerBinding.IsPassiveByDefault</c>).
    /// </summary>
    public HashSet<string>? PassiveEventHandlers { get; set; }

    /// <summary>
    /// Inline-style property names last written through the JS <c>element.style</c> /
    /// <c>setAttribute("style", …)</c> path, tracked so serialization and computed-style
    /// invalidation preserve author-set intent. Relocated off the <c>Broiler.Dom.DomElement</c> facade —
    /// the node model does not own this bridge state.
    /// </summary>
    public HashSet<string> JsSetStyleProps { get; } = new(StringComparer.OrdinalIgnoreCase);

    // The OwnerDocRoot parallel-state field is deleted. A node's owning
    // (sub-)document is now derived from the canonical tree (a connected node's absolute root is a
    // Broiler.Dom.DomDocument after the sever) or the node's canonical OwnerDocument when
    // detached — see DomBridge.GetOwningDocument. Sub-document createElement nodes are adopted into
    // their content document (DomDocument.AdoptNode) so their detached OwnerDocument is correct.

    /// <summary>
    /// The node's inline style in CSS kebab-case — the authoritative in-memory inline
    /// style (mutated by JS <c>element.style</c>, the anchor resolver, and synthetic
    /// form-control styling; synced back to the <c>style=</c> attribute at serialization).
    /// Relocated off the <c>Broiler.Dom.DomElement</c> facade; reached through
    /// <c>DomBridge.InlineStyle(element)</c>, which lazily seeds it from the <c>style=</c>
    /// attribute on first access (see <see cref="StyleSeeded"/>).
    /// </summary>
    public Dictionary<string, string> Style { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <see cref="Style"/> has been seeded from the element's <c>style=</c>
    /// attribute yet. The lazy seed runs once on first <c>InlineStyle</c> access; the
    /// <c>style=</c> attribute setter and <c>cloneNode</c> set this explicitly.
    /// </summary>
    public bool StyleSeeded { get; set; }

    // The former ElementRuntimeState composite's other
    // concerns — FormControl, Scroll, Dialog, Shadow, StyleSheet, Document and Animation — were each split
    // into their own per-bridge instance table (DomBridge._formControlRuntimeStates via FormControlStateFor,
    // _scrollRuntimeStates via ScrollStateFor, _dialogRuntimeStates via DialogStateFor, _shadowRuntimeStates
    // via ShadowStateFor, _styleSheetRuntimeStates via StyleSheetStateFor, _documentRuntimeStates via
    // DocumentStateFor, _animationRuntimeStates via AnimationStateFor). The inline-style concern that
    // remained was itself de-globalized to a per-bridge table (DomBridge._inlineStyleStates via
    // InlineStyleStateFor) and this composite renamed to InlineStyleRuntimeState — no process-static
    // per-element runtime table remains. See the *RuntimeState classes below (still used by those tables).
    // each table's cloneNode copy is now a per-class CopyTo, aggregated by
    // DomBridge.CopyBridgeRuntimeStateTo (a single authority, replacing the scattered per-field CopyTo list
    // the earlier de-globalization had inlined into CloneDomElement).
}


internal sealed class ScrollRuntimeState
{
    // affectsLayout: false — a scroll offset is in no layout a geometry snapshot is made from, so writing one
    // leaves a retained snapshot valid. See the RuntimeValue<T> parameter docs below.
    public RuntimeValue<double> Left { get; } = new(affectsLayout: false);
    public RuntimeValue<double> Top { get; } = new(affectsLayout: false);

    public void CopyTo(ScrollRuntimeState target)
    {
        Left.CopyTo(target.Left);
        Top.CopyTo(target.Top);
    }
}

internal sealed class DialogRuntimeState
{
    public RuntimeValue<bool> Modal { get; } = new();
    public RuntimeValue<int> TopLayerOrder { get; } = new();

    // Popover API (HTML §popover): set by showPopover(), cleared by
    // hidePopover() — except when an `overlay` allow-discrete transition keeps
    // the element in the top layer as it animates out, in which case it stays
    // set so its ::backdrop still renders for the snapshot.
    public RuntimeValue<bool> PopoverOpen { get; } = new();

    // CSS Position §overlay: set when hidePopover() left the element in the top layer because its
    // `overlay` is transitioning out (see PopoverOpen note); cleared on the next showPopover(). It
    // distinguishes an element whose `overlay` is transitioning *out* (still in the top layer) from
    // one whose `overlay` is transitioning *in* on show (held *out* of the top layer until it
    // finishes) — both have PopoverOpen set and the same transition declarations.
    public RuntimeValue<bool> PopoverTransitioningOut { get; } = new();

    // Fullscreen §fullscreen-element: set by requestFullscreen(), cleared by exitFullscreen(). A
    // fullscreen element is in the top layer and generates a ::backdrop exactly as a modal dialog
    // does, which is why it shares this state rather than carrying its own table.
    public RuntimeValue<bool> Fullscreen { get; } = new();

    public void CopyTo(DialogRuntimeState target)
    {
        Modal.CopyTo(target.Modal);
        TopLayerOrder.CopyTo(target.TopLayerOrder);
        PopoverOpen.CopyTo(target.PopoverOpen);
        PopoverTransitioningOut.CopyTo(target.PopoverTransitioningOut);
        Fullscreen.CopyTo(target.Fullscreen);
    }
}

/// <summary>
/// What is known of the style sheet that an element has, with the little that is about the element itself. An element that gets
/// another sheet gets another one of these (<see cref="ForNextSheet"/>). The old one stays with the sheet, which a script may
/// still have.
/// </summary>
internal sealed class StyleSheetRuntimeState
{
    public RuntimeValue<string> FetchedCss { get; } = new();

    // The original href of a stylesheet link the parser placed in the document head.
    public string? ParserHeadHref { get; set; }

    /// <summary>
    /// Whether <see cref="FetchedCss"/> is not origin-clean (CSSOM): a linked sheet whose response was
    /// neither same-origin nor CORS-approved. Its rules apply, and <c>getComputedStyle</c> sees their
    /// effect, but <c>cssRules</c>, <c>insertRule</c> and <c>deleteRule</c> throw
    /// <c>SecurityError</c>, so the page cannot read another origin's sheet text.
    /// </summary>
    public bool FetchedCssIsCrossOrigin { get; set; }

    /// <summary>
    /// The live, mutable CSSOM rule list backing this style element's stylesheet —
    /// the single source of truth shared by the CSSOM (<c>cssRules</c>/<c>insertRule</c>/
    /// <c>deleteRule</c> and rule <c>style</c> writes), the renderer/legacy-cascade text, and the
    /// <c>getComputedStyle</c> engine sheet. <c>null</c>
    /// until first materialized from <see cref="RulesSourceText"/>.
    /// </summary>
    public List<CssRule>? Rules
    {
        get;
        set { field = value; BridgeRuntimeStateEpoch.Bump(); }
    }

    /// <summary>
    /// The source text <see cref="Rules"/> was last parsed from. When the element's
    /// current source text differs (e.g. <c>textContent</c> was replaced), the rules
    /// are reparsed — discarding any CSSOM mutations (<c>insertRule</c>/<c>deleteRule</c>
    /// and rule <c>style</c> writes), per CSSOM semantics.
    /// </summary>
    public string? RulesSourceText { get; set; }

    /// <summary>
    /// <c>true</c> once <c>insertRule</c>/<c>deleteRule</c> or a write to a style rule's <c>style</c>
    /// has mutated <see cref="Rules"/> away from the parsed source. While <c>false</c>, the renderer
    /// text is the raw author source (byte-identical to pre-Phase-6); once <c>true</c>, the renderer
    /// text is serialized from the model so the mutation is observed downstream.
    /// </summary>
    /// <remarks>
    /// The setter is also the CSSOM's mutation signal: those edits set it through
    /// <c>DomBridge.OnStyleSheetRulesMutated</c>, and they change the rule <em>list's contents</em>
    /// and so move the cascade without touching the DOM at all. <see cref="BridgeRuntimeStateEpoch"/>
    /// must see that, or a retained geometry snapshot goes stale. The computed-style memo must see it
    /// too, but that is cleared by <c>OnStyleSheetRulesMutated</c> rather than here: this state has no
    /// way back to the bridge, and the flag is also written on read paths (the reparse, and
    /// <see cref="CopyTo"/> while a render projection is built) where clearing the memo would be wrong.
    /// </remarks>
    public bool RulesMutated
    {
        get;
        set { field = value; BridgeRuntimeStateEpoch.Bump(); }
    }

    /// <summary>
    /// The CSSOM <c>disabled</c> flag of the element's sheet, which a script sets with
    /// <c>CSSStyleSheet.disabled</c> or <c>HTMLStyleElement.disabled</c>. A sheet with it does not
    /// apply to the cascade, and stays in <c>document.styleSheets</c> — CSSOM §2.3. It goes with the
    /// sheet: the next one that the element has is without it. The <c>disabled</c> content attribute of
    /// a <c>&lt;link&gt;</c> is another thing. With that the link has no sheet (HTML §4.2.4).
    /// </summary>
    public bool DisabledFlag
    {
        get;
        // Disabling a sheet removes its rules from the cascade — a layout input, and one no DOM
        // mutation records, so the epoch must move with it.
        set { field = value; BridgeRuntimeStateEpoch.Bump(); }
    }

    /// <summary>
    /// Whether a script has taken the <c>disabled</c> attribute off this <c>&lt;link&gt;</c>, which turns its sheet on
    /// whatever set of sheets it is in (HTML §4.2.4, "explicitly enabled").
    /// </summary>
    public bool IsEnabledByScript { get; set; }

    /// <summary>
    /// Whether this <c>&lt;link&gt;</c> has had the <c>load</c> or <c>error</c> of its sheet (DomBridge/LinkLoads.cs).
    /// That of the next one is to come again.
    /// </summary>
    public bool IsLoadTold { get; set; }

    /// <summary>
    /// The state for the next sheet that the element has: all that is about the element, and nothing of this sheet.
    /// </summary>
    public StyleSheetRuntimeState ForNextSheet() => new()
    {
        ParserHeadHref = ParserHeadHref,
        IsEnabledByScript = IsEnabledByScript,
    };

    // The rule list is deep-copied (a fresh List) so the clone's insertRule/deleteRule do not
    // mutate the source sheet; the source text / mutated flag are copied verbatim. The
    // script-set DisabledFlag is deliberately NOT copied: a clone re-derives its disabled
    // state from its own `disabled` content attribute. Nor is IsEnabledByScript
    // (HTMLLinkElement-disabled: the "explicitly enabled" state does not persist on clones).
    // IsLoadTold is likewise not copied — a clone has not fetched anything and so has not been told.
    public void CopyTo(StyleSheetRuntimeState target)
    {
        FetchedCss.CopyTo(target.FetchedCss);
        target.FetchedCssIsCrossOrigin = FetchedCssIsCrossOrigin;
        target.Rules = Rules is null ? null : [.. Rules];
        target.RulesSourceText = RulesSourceText;
        target.RulesMutated = RulesMutated;
    }
}

internal sealed class DocumentRuntimeState
{
    public RuntimeValue<bool> HasViewport { get; } = new();

    public void CopyTo(DocumentRuntimeState target) => HasViewport.CopyTo(target.HasViewport);
}

internal sealed class AnimationRuntimeState
{
    public RuntimeValue<double> CurrentTimeMilliseconds { get; } = new();

    /// <summary>Whether a script has read or set the time. Until then it is only what the bridge takes it for.</summary>
    public bool IsSeenByScript { get; set; }

    public void CopyTo(AnimationRuntimeState target)
    {
        CurrentTimeMilliseconds.CopyTo(target.CurrentTimeMilliseconds);
        target.IsSeenByScript = IsSeenByScript;
    }
}

/// <summary>
/// Monotonic counter over every write to layout-affecting bridge runtime state — the state that
/// <c>DomBridge.CopyBridgeRuntimeStateTo</c> carries into a render projection and that therefore
/// decides what the shared geometry snapshot lays out. It is the non-DOM half of the snapshot's
/// cache key (<c>DomDocument.Version</c> is the DOM half); see
/// <c>DomBridge.CurrentLayoutSnapshotKey</c>.
/// </summary>
/// <remarks>
/// <para>
/// Process-wide rather than per-bridge because <see cref="RuntimeValue{T}"/> holds no back-reference
/// to the bridge that owns it. A second document in the same process therefore invalidates this one's
/// snapshot too — conservative, never wrong: a spurious bump only costs a rebuild.
/// </para>
/// <para>
/// Writes made while this thread builds a render projection do not count
/// (<see cref="EnterProjection"/>). Building one copies the page's state onto the projection's
/// elements and bakes into those copies, element by element, and none of that changes the page. It
/// used to count, so every serialization of a page threw its retained snapshot away: in a window, which
/// serializes after each change it shows, the next pointer move over html5test.com laid the whole page
/// out again. A change of what the page renders that its DOM does not record bumps here explicitly
/// instead (<c>DomBridge.NoteRenderStateChange</c>), where it used to be caught only by the
/// serialization that followed it.
/// </para>
/// <para>
/// <b><see cref="CurrentOfSheets"/> is the same without the writes of inline styles</b>, for what is made of the style
/// sheets (<see cref="StyleSourcesStamp"/>): no sheet depends on one. A script that wrote a style and read another, in turns,
/// had the text of every sheet read again each time.
/// </para>
/// </remarks>
internal static class BridgeRuntimeStateEpoch
{
    private static long _value;
    private static long _valueOfSheets;

    // How many render projections this thread is building, one inside another.
    [ThreadStatic]
    private static int _projectionDepth;

    public static long Current => Interlocked.Read(ref _value);

    public static long CurrentOfSheets => Interlocked.Read(ref _valueOfSheets);

    public static void Bump()
    {
        if (_projectionDepth == 0)
            Interlocked.Increment(ref _valueOfSheets);
        BumpForInlineStyle();
    }

    /// <summary>As <see cref="Bump"/>, for a write of an inline style.</summary>
    public static void BumpForInlineStyle()
    {
        if (_projectionDepth == 0)
            Interlocked.Increment(ref _value);
    }

    /// <summary>
    /// Stops this thread's writes from counting until the returned scope is disposed: the writes of a
    /// render projection's build, which are to the projection's copies of the page's state.
    /// </summary>
    public static ProjectionScope EnterProjection()
    {
        _projectionDepth++;
        return new ProjectionScope();
    }

    public readonly struct ProjectionScope : IDisposable
    {
        public void Dispose() => _projectionDepth--;
    }
}

/// <param name="affectsLayout">
/// Whether writes to this slot can change what the renderer lays out, and so must invalidate a
/// retained geometry snapshot. True for every slot except scroll offsets: the bridge keeps those in
/// its own <c>_scrollRuntimeStates</c> table, which is not part of the projected
/// <see cref="DomDocument"/> handed to <c>ILayoutView.GetGeometry</c> — no attribute, inline-style
/// declaration or serialized text of that one carries them, only those of a projection a host draws
/// (DomBridge/Serialization.Scrolling.cs) — so box geometry cannot depend on one, and what reads it
/// shifts things by them (DomBridge/ScrolledPositions.cs). (The reader that does consult scroll state, the
/// bridge-side anchor resolver, places the boxes of a snapshot as if nothing were scrolled; see
/// <c>DomBridge.ScrolledAway</c>.) Excluding them is what lets a
/// loop of <c>scrollTop</c>/<c>scrollLeft</c> writes reuse one layout instead of forcing one per
/// write — the shape behind WPT issue #1682's twenty <c>css/css-overflow</c> timeouts.
/// </param>
internal sealed class RuntimeValue<T>(bool affectsLayout = true)
{
    public bool IsSet { get; private set; }

    public T? Value { get; private set; }

    public void Set(object? value)
    {
        Value = value is null ? default : (T)value;
        IsSet = true;
        if (affectsLayout)
            BridgeRuntimeStateEpoch.Bump();
    }

    public bool TryGet(out object? value)
    {
        value = Value;
        return IsSet;
    }

    public bool Remove()
    {
        var wasSet = IsSet;
        Value = default;
        IsSet = false;
        if (affectsLayout && wasSet)
            BridgeRuntimeStateEpoch.Bump();
        return wasSet;
    }

    public void CopyTo(RuntimeValue<T> target)
    {
        if (IsSet)
            target.Set(Value);
        else
            target.Remove();
    }
}
