using System.Collections.Generic;
using Broiler.Dom;
using Broiler.JSeal;
using Broiler.HtmlBridge.Logging;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// A click a page's script makes -- <c>element.click()</c>, or a <c>MouseEvent</c> named <c>click</c> it
/// dispatches -- with the activation behaviour of the element it activates, and the rule every call a
/// script makes into a default action follows: its events end with no microtask checkpoint.
/// </summary>
/// <remarks>
/// <para>
/// <b>A script's click did not do what a click does.</b> <c>click()</c> toggled a checkbox and fired
/// neither <c>input</c> nor <c>change</c>, flipped it back for no cancelled click, clicked a disabled
/// control, and fired an untrusted <c>submit</c> for a submit button, unvalidated and with no
/// <c>submitter</c>; a reset button, a label and a link did nothing. A dispatched
/// <c>new MouseEvent('click')</c> ran its listeners and nothing else.
/// </para>
/// <para>
/// <b>As Chromium clicks, measured.</b> <c>click()</c> on a disabled control -- its own <c>disabled</c>
/// or a disabled fieldset's -- does nothing, nor does it on an element whose <c>click()</c> is still
/// running. Otherwise an untrusted click is dispatched, and the nearest element on its path with an
/// activation behaviour acts: a checkbox or a radio button changes before the listeners run and back if
/// they cancel the click, and otherwise gets a trusted <c>input</c> and <c>change</c> when it is in a
/// document; a label focuses its control and clicks it the same way; a summary opens its details or
/// closes it; a submit button submits its form as a user's click would -- validated, with its
/// <c>submit</c> -- and a reset button resets it; a file input asks the host for its picker, if the user has
/// just activated the page (DomBridge/FileInputs.cs); a link is followed, a <c>javascript:</c> one by running
/// its script.
/// A dispatched click that is a <c>MouseEvent</c> does the same, and one that is a plain <c>Event</c>
/// only runs its listeners.
/// </para>
/// <para>
/// <b>Script calls run no microtasks.</b> A user's input ends its task, so the microtask checkpoint
/// follows the events it fires. A script's <c>click()</c>, <c>reset()</c>, <c>requestSubmit()</c>,
/// <c>checkValidity()</c> or <c>reportValidity()</c> is a call inside a script that is still running,
/// so the promises its listeners settle run when that script ends; the three validation calls ran them
/// in the middle of it.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    // How many calls a script made into the bridge's default actions are running: while any is, the
    // events they fire end with no microtask checkpoint (DispatchKeyboardEvent, DispatchTrusted).
    private int _scriptCallDepth;

    // The elements whose click() is running, or which their label is clicking: a click() on one of them does
    // nothing (HTML "click in progress flag").
    private readonly HashSet<DomElement> _clicksInProgress = new(ReferenceEqualityComparer.Instance);

    // The labels whose activation is running (ActivateLabel).
    private readonly HashSet<DomElement> _labelsActivating = new(ReferenceEqualityComparer.Instance);

    /// <summary>Runs <paramref name="call"/>, a script's call into a default action: the events it fires end with no microtask checkpoint.</summary>
    private T RunAsScriptCall<T>(Func<T> call)
    {
        _scriptCallDepth++;
        try
        {
            return call();
        }
        finally
        {
            _scriptCallDepth--;
        }
    }

    /// <inheritdoc cref="RunAsScriptCall{T}(Func{T})"/>
    private void RunAsScriptCall(Action call) => RunAsScriptCall(() =>
    {
        call();
        return true;
    });

    /// <summary>Whether the microtask checkpoint follows an event the bridge fires now: no script call into a default action is running.</summary>
    private bool EndsTaskWithCheckpoint => _scriptCallDepth == 0;

    /// <summary>
    /// <c>element.click()</c>: an untrusted click at <paramref name="element"/>, with the activation
    /// behaviour of the element it activates. A disabled form control is not clicked, nor is an element
    /// whose <c>click()</c> is still running.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="labelClick">The click on its label that this one follows from, if it does.</param>
    private void ClickByScript(DomElement element, JsValue labelClick = default)
    {
        if (!IsDisabledFormControl(element))
            RunAsClickOf(element, () => RunAsScriptCall(() => DispatchScriptClick(element, NewScriptClickEvent(element, labelClick))));
    }

    /// <summary>Runs <paramref name="click"/>, which clicks <paramref name="element"/>, unless a click is being made on it already.</summary>
    private void RunAsClickOf(DomElement element, Action click)
    {
        if (!_clicksInProgress.Add(element))
            return;

        try
        {
            click();
        }
        finally
        {
            _clicksInProgress.Remove(element);
        }
    }

    /// <summary>
    /// <c>dispatchEvent(evt)</c> at <paramref name="node"/>: the event's listeners, and for a
    /// <c>MouseEvent</c> named <c>click</c> at an element, the activation behaviour of the element it
    /// activates. Answers whether it was not cancelled.
    /// </summary>
    private bool DispatchEventByScript(DomNode node, JsValue evt) =>
        node is DomElement element && IsActivatingClick(evt)
            ? RunAsScriptCall(() => DispatchScriptClick(element, evt))
            : _eventDispatch.DispatchEventOnElement(node, evt).AsBoolean;

    /// <summary>
    /// Dispatches <paramref name="evt"/>, a click a script fired, at <paramref name="target"/>, with the
    /// activation behaviour of the element it activates (DOM "dispatch", steps 5.4, 5.9, 11 and 14).
    /// Answers whether it was not cancelled.
    /// </summary>
    private bool DispatchScriptClick(DomElement target, JsValue evt)
    {
        var realm = Realm;
        var activations = ActivationElementsOf(target, realm.GetProperty(evt, "bubbles").AsBoolean, realm.GetProperty(evt, "composed").AsBoolean);
        var undo = PreActivate(activations.FirstOrDefault(), out var changed);

        if (!DispatchKeyboardEvent(target, evt))
        {
            undo?.Invoke();
            return false;
        }

        foreach (var activation in activations)
        {
            if (ActivateByScript(activation, target, evt, changed))
                break;
        }

        return true;
    }

    /// <summary>
    /// The elements that a click at <paramref name="target"/> is for, in turn: the target or the nearest element after
    /// it on the event's path with an activation behaviour -- a form control, a label, a link or a summary -- and
    /// then each button and link around that. The first one that does something for the click keeps it. A user's click
    /// bubbles and is composed. One a script made need not be.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>An event that does not come to an element does not activate it</b> (DOM "dispatch", step 5.9;
    /// measured). A click that does not bubble activates its target alone, and one that is not composed nothing
    /// outside the shadow tree it is in. The bridge activated the button around the target of a click that does
    /// not bubble.
    /// </para>
    /// <para>
    /// <b>One that does nothing for a click lets it go on</b> to a button or a link, but to no label and no summary
    /// (all measured). A click on a text field in a label does not click the label's control, nor does one in a
    /// summary open the details, and in a link it follows the link. So it is with a select, a button that belongs to
    /// no form, a label that has nothing to click, and with a button that opens a popover, though it does open that.
    /// It ended at the first one: <c>&lt;button&gt;&lt;label&gt;Send&lt;/label&gt;&lt;/button&gt;</c> could not be
    /// pressed at its text, and Enter at the button in <c>&lt;a href&gt;&lt;button&gt;</c> did nothing.
    /// </para>
    /// <para>
    /// What is around the target is that before any listener of the click runs: one can take the target out. What each
    /// of them does is looked at only afterwards. (Both measured.)
    /// </para>
    /// </remarks>
    private static List<DomElement> ActivationElementsOf(DomElement target, bool bubbles = true, bool composed = true)
    {
        var beyond = !bubbles ? FlatParentOf(target) : !composed ? GetShadowHost(target) : null;
        var elements = new List<DomElement>();
        for (var current = target; current != null && !ReferenceEquals(current, beyond); current = FlatParentOf(current))
        {
            var tag = current.TagName.ToLowerInvariant();
            if (tag == "button" || IsHyperlink(current) ||
                elements.Count == 0 && tag is "input" or "select" or "textarea" or "label" or "summary")
            {
                elements.Add(current);
            }
        }

        return elements;
    }

    /// <summary>
    /// Whether <paramref name="element"/> does something for a click and keeps it from what is around it, as a label
    /// that has something to click, a summary, a checkbox and a radio button do as well: a link, a button that submits
    /// a form or resets it, and a color or a file input, which the host has a picker for. (All measured.)
    /// </summary>
    private static bool KeepsClick(DomElement element) =>
        IsHyperlink(element) ||
        !IsDisabledFormControl(element) &&
        (IsFileInput(element) || IsColorInput(element) ||
         (IsSubmitButton(element) || IsResetButton(element)) && FormOwnerOf(element) is not null);

    private static bool IsColorInput(DomElement element) =>
        element.TagName.Equals("input", StringComparison.OrdinalIgnoreCase) && InputTypeOf(element) == "color";

    /// <summary>
    /// The activation behaviour of <paramref name="activation"/> for <paramref name="evt"/>, a script's click at
    /// <paramref name="target"/> that nobody cancelled; <paramref name="changed"/> says whether a checkbox
    /// or a radio button it is changed before the click. Answers whether it keeps the click from what is around it.
    /// </summary>
    private bool ActivateByScript(DomElement activation, DomElement target, JsValue evt, bool changed)
    {
        if (IsLabel(activation))
            return ActivateLabel(activation, target, FocusOrigin.Script, control => ClickByScript(control, evt));

        if (DetailsOf(activation) is { } details)
        {
            ToggleDetails(details);
            return true;
        }

        if (IsCheckable(activation, out _))
        {
            // Not the user's change, so not :user-valid or :user-invalid (DomBridge/ElementStates.cs).
            if (changed && activation.IsConnected)
            {
                FireChangeNotification(activation, "input", composed: true);
                FireChangeNotification(activation, "change", composed: false);
            }

            return true;
        }

        if (!KeepsClick(activation))
        {
            // A popover is shown or hidden, and the click goes on all the same (DomBridge/Popovers.cs).
            ActivatePopoverTarget(activation, target);
            return false;
        }

        if (IsHyperlink(activation))
            FollowHyperlinkByScript(activation);
        else if (IsFileInput(activation))
            RequestFilePick(activation);
        else
            ActivateFormButton(activation);
        return true;
    }

    /// <summary>A trusted <c>input</c> or <c>change</c> at a control a script's click changed: not cancelable, and only <c>input</c> leaves a shadow tree.</summary>
    private void FireChangeNotification(DomElement control, string type, bool composed)
    {
        var realm = Realm;
        DispatchKeyboardEvent(control, NewTrustedEvent(realm, type, bubbles: true, cancelable: false, composed, InterfacePrototype(realm, "Event")));
    }

    /// <summary>
    /// Follows a link a script's click activated, as a user's would be -- unless following it would take
    /// the page somewhere this window cannot show: another window (<c>target="_blank"</c> or a name), or
    /// a download. A <c>javascript:</c> link runs its script (DomBridge/JavaScriptUrl.cs).
    /// </summary>
    /// <remarks>
    /// A script's click opens no window: Chromium blocks a pop-up a script opens without the user's
    /// activation, and this window has no other window to open one in. A download link would otherwise
    /// replace the page with the file it names.
    /// </remarks>
    private void FollowHyperlinkByScript(DomElement link)
    {
        var target = TryGetAttribute(link, "target", out var declared) ? declared.Trim().ToLowerInvariant() : string.Empty;
        if (target is not ("" or "_self" or "_top" or "_parent"))
        {
            RenderLogger.LogDebug(LogCategory.JavaScript, "DomBridge.click",
                $"A script's click on a link to another window (target=\"{declared}\") opens nothing");
            return;
        }

        if (HasAttr(link, "download"))
        {
            RenderLogger.LogDebug(LogCategory.JavaScript, "DomBridge.click",
                "A script's click on a download link downloads nothing, and does not navigate to the file");
            return;
        }

        FollowHyperlink(link);
    }

    /// <summary>
    /// Whether <paramref name="evt"/> is a click a dispatch activates an element with: a <c>MouseEvent</c>
    /// -- an instance of the window's <c>MouseEvent</c> -- named <c>click</c> (DOM "dispatch",
    /// <i>isActivationEvent</i>).
    /// </summary>
    private bool IsActivatingClick(JsValue evt)
    {
        var realm = Realm;
        var type = realm.GetProperty(evt, "type");
        if (!type.IsString || type.AsString != "click")
            return false;

        var mouseEvent = MouseEventPrototype(realm);
        if (!mouseEvent.IsObject)
            return false;

        // A prototype chain is finite, but a proxy's need not answer the same way twice; a bound keeps
        // the walk from following one round in circles.
        var prototype = realm.GetPrototype(evt);
        for (var depth = 0; depth < 64 && prototype.IsObject; depth++)
        {
            if (prototype == mouseEvent)
                return true;
            prototype = realm.GetPrototype(prototype);
        }

        return false;
    }

    /// <summary>
    /// The click <c>click()</c> fires, as Chromium makes it (measured): a pointer event with no pointer --
    /// <c>pointerId</c> -1 and an empty <c>pointerType</c> -- untrusted, bubbling, cancelable and composed,
    /// its coordinates, buttons and modifier keys all zero, but for the <c>pageX</c> and <c>pageY</c> of a page that is
    /// scrolled. A <c>PointerEvent</c>, and so a <c>MouseEvent</c>, to <c>instanceof</c>. One that follows from
    /// <paramref name="labelClick"/>, a click on the label of <paramref name="target"/>, has the coordinates and modifier
    /// keys of that (measured).
    /// </summary>
    private JsValue NewScriptClickEvent(DomElement target, JsValue labelClick)
    {
        var realm = Realm;
        var evt = NewEvent(realm, "click", bubbles: true, cancelable: true, composed: true, PointerEventPrototype(realm), trusted: false);
        var window = WindowOfDocument(GetOwningDocument(target));
        Define(realm, evt, "view", window.IsObject ? window : JsValue.Null);
        Define(realm, evt, "detail", JsValue.Number(0));
        foreach (var zero in ScriptClickZeroes)
            Define(realm, evt, zero, JsValue.Number(0));
        var (scrolledX, scrolledY) = DocumentScrollOf(target);
        foreach (var coordinate in ScriptClickCoordinates)
        {
            var corner = coordinate switch { "pageX" => scrolledX, "pageY" => scrolledY, _ => 0 };
            Define(realm, evt, coordinate, FromLabel(coordinate) is { IsNumber: true } value ? value : JsValue.Number(corner));
        }

        foreach (var modifier in ScriptClickModifiers)
            Define(realm, evt, modifier, FromLabel(modifier) is { IsBoolean: true } value ? value : JsValue.False);
        Define(realm, evt, "relatedTarget", JsValue.Null);
        realm.DefineMethod(evt, "getModifierState", 1, static (in _) => JsValue.False);

        Define(realm, evt, "pointerId", JsValue.Number(-1));
        Define(realm, evt, "pointerType", JsValue.String(string.Empty));
        Define(realm, evt, "isPrimary", JsValue.False);
        Define(realm, evt, "width", JsValue.Number(1));
        Define(realm, evt, "height", JsValue.Number(1));
        Define(realm, evt, "pressure", JsValue.Number(0));
        Define(realm, evt, "tangentialPressure", JsValue.Number(0));
        Define(realm, evt, "tiltX", JsValue.Number(0));
        Define(realm, evt, "tiltY", JsValue.Number(0));
        Define(realm, evt, "twist", JsValue.Number(0));
        Define(realm, evt, "altitudeAngle", JsValue.Number(Math.PI / 2));
        Define(realm, evt, "azimuthAngle", JsValue.Number(0));
        return evt;

        JsValue FromLabel(string name) => labelClick.IsObject ? realm.GetProperty(labelClick, name) : default;
    }

    private static readonly string[] ScriptClickCoordinates = ["screenX", "screenY", "clientX", "clientY", "x", "y", "pageX", "pageY"];

    private static readonly string[] ScriptClickZeroes = ["offsetX", "offsetY", "movementX", "movementY", "button", "buttons"];

    private static readonly string[] ScriptClickModifiers = ["ctrlKey", "shiftKey", "altKey", "metaKey"];

    private void ResetScriptActivation()
    {
        _clicksInProgress.Clear();
        _labelsActivating.Clear();
    }
}
