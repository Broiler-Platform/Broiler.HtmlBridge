using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.JSeal;
using static Broiler.HtmlBridge.DomBridgeUtils;

namespace Broiler.HtmlBridge;

/// <summary>
/// User activation (HTML §6.4.3): when the user last pressed something in each document of the page,
/// which is what lets a frame of another origin navigate the whole tab, and a script open a file picker.
/// </summary>
/// <remarks>
/// <para>
/// A press of a pointer button, or of a key other than a modifier or Escape, activates the document
/// it reached and every document around it, the frames that hold it up to the page. The activation is
/// transient: it lasts <see cref="TransientActivationMilliseconds"/>, Chromium's five seconds.
/// </para>
/// <para>
/// Navigation of the top window asks (<c>SubWindowBinding.NavigateTop</c>), and so does
/// <c>navigator.userActivation</c>, for the document whose script reads it: <c>isActive</c> is the
/// transient activation, <c>hasBeenActive</c> the sticky one -- whether the user has ever activated the
/// document.
/// </para>
/// <para>
/// A file input's picker consumes it (<see cref="ConsumeUserActivation"/>), so one press opens one picker; a
/// navigation does not.
/// </para>
/// </remarks>
public sealed partial class DomBridge
{
    /// <summary>How long a document stays activated after the user's press: Chromium's activation lifespan.</summary>
    private const long TransientActivationMilliseconds = 5000;

    // HTML's "last activation timestamp" of each document the user has activated: negative infinity for one whose
    // activation was consumed, which has been active and is not. An entry goes with its document.
    private readonly ConditionalWeakTable<DomDocument, StrongBox<double>> _lastActivations = [];

    /// <summary>Records that the user has just activated <paramref name="document"/>, and so every document around it.</summary>
    private void NotifyUserActivation(DomDocument document)
    {
        FollowStylesAfterInput();
        var now = Environment.TickCount64;
        for (DomDocument? current = document; current is not null;)
        {
            _lastActivations.AddOrUpdate(current, new StrongBox<double>(now));
            var container = GetFrameForContentDocument(current);
            var outer = container is null ? null : GetOwningDocument(container);
            current = ReferenceEquals(outer, current) ? null : outer;
        }
    }

    /// <summary>Whether the user activated <paramref name="document"/> within the last <see cref="TransientActivationMilliseconds"/>.</summary>
    private bool HasTransientActivation(DomDocument document) =>
        _lastActivations.TryGetValue(document, out var at) &&
        Environment.TickCount64 - at.Value <= TransientActivationMilliseconds;

    /// <summary>
    /// Uses up the user's activation (HTML "consume user activation"): no document of the page, nor any frame's in
    /// it, is activated again until the user next presses something.
    /// </summary>
    private void ConsumeUserActivation()
    {
        foreach (var (_, at) in _lastActivations)
            at.Value = double.NegativeInfinity;
    }

    /// <summary>
    /// Installs <c>navigator.userActivation</c> on <paramref name="navigator"/>. reCAPTCHA's script reads
    /// both of its members; they read <see langword="undefined"/>, and a value missing there sent the
    /// checkbox frame a value it could not decode.
    /// </summary>
    private void InstallUserActivation(JsValue navigator)
    {
        var realm = Realm;
        var hooks = realm.NewObject();
        realm.DefineValue(hooks, "navigator", navigator);
        realm.DefineMethod(hooks, "isActive", 0, (in _) =>
            JsValue.Boolean(HasTransientActivation(CurrentScriptDomDocument())));
        realm.DefineMethod(hooks, "hasBeenActive", 0, (in call) =>
            JsValue.Boolean(_lastActivations.TryGetValue(CurrentScriptDomDocument(), out _)));
        realm.SetProperty(realm.Global, "__broilerUserActivation", hooks);
        realm.EvaluateHostScript(PolyfillAssets.UserActivation, "polyfill:user-activation");
    }
}
