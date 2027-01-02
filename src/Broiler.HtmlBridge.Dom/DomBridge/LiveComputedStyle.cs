using Broiler.CSS.Dom;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Features;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;

namespace Broiler.HtmlBridge;

/// <summary>What <c>getComputedStyle()</c> answers, which has the style of the moment whenever a script reads it.</summary>
public sealed partial class DomBridge
{
    // What a computed style is built with, taken from the realm before a script of the page can replace it.
    private ProxyBuiltIns? _proxyBuiltIns;

    // The StyleDeclarationBinding feature module builds the object, and asks here for its values each time. The name says
    // "object" because that is what it builds: the JSEAL handle is over the realm's own object, and both host contracts that
    // reach this (IComputedStyleHost, ISubWindowHost) name it that way.
    private JsValue BuildComputedStyleObject(DomElement? element, string? pseudoElement = null)
    {
        // getComputedStyle(e, null) asks for the style of the element itself, and comes here with the text "null".
        Func<ComputedStyleValues> read = element is null
            ? static () => ComputedStyleValues.OfNoElement
            : new LiveComputedStyle(this, element, CssStyleEngine.NormalizePseudoElement(pseudoElement)).Read;
        return StyleDeclarationBinding.BuildComputedDeclaration(Realm, _proxyBuiltIns!, read);
    }

    /// <summary>
    /// Everything that a computed style can depend on. <see cref="RenderVersion"/> covers the documents, and with them
    /// whether the element is in one, its attributes and the size of a frame. <see cref="BridgeRuntimeStateEpoch"/> covers
    /// what they do not record, such as an open dialog or the text of a linked sheet. The styles that the bridge keeps are
    /// forgotten for what only the engine is told, such as the element under the pointer or the size of the window.
    /// </summary>
    private readonly record struct ComputedStyleVersion(long Render, long RuntimeState, long KeptStyles);

    private ComputedStyleVersion CurrentComputedStyleVersion =>
        new(RenderVersion, BridgeRuntimeStateEpoch.Current, _styleContext.ComputedPropsGeneration);

    /// <summary>
    /// The computed style of <paramref name="element"/>, or of its <paramref name="pseudoElement"/>, at any time.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A script reads many properties in a row, so while nothing has changed (<see cref="ComputedStyleVersion"/>) a read
    /// only compares three numbers. Most changes are to something else in the page. The engine knows which elements a
    /// change can reach, and has the same style as before for any other one. The values stay then, too: only what the
    /// bridge adds to them is worked out again.
    /// </para>
    /// <para>
    /// The version is taken before the style. If something changes in between, be it by working out the style, as the
    /// text of a sheet is loaded when it is first needed, then the next read asks the engine once more.
    /// </para>
    /// </remarks>
    private sealed class LiveComputedStyle(DomBridge bridge, DomElement element, string? pseudoElement)
    {
        // One reference, so that a reader on another thread finds parts that belong together.
        private Answer? _last;

        internal ComputedStyleValues Read()
        {
            var version = bridge.CurrentComputedStyleVersion;
            if (_last is { } last && last.Version == version)
                return last.Values;

            var answer = Resolve(version, _last);
            _last = answer;
            return answer.Values;
        }

        private Answer Resolve(ComputedStyleVersion version, Answer? last)
        {
            // In the page's document, or in that of a frame which the page shows.
            if (!bridge.IsFrameInPage(element))
                return new Answer(version, ComputedStyleValues.OfElementNotInPage, null, null);

            var style = bridge.GetSyncedScopedEngine(element).GetComputedStyle(element, pseudoElement: pseudoElement);
            var added = pseudoElement is null ? bridge.ValuesBesideTheCascade(element, style) : null;
            if (last is not null && ReferenceEquals(last.Style, style) && IsSame(last.Added, added))
                return last with { Version = version };

            var properties = bridge.MapOf(style);
            foreach (var (property, value) in added ?? [])
                properties[property] = value;
            return new Answer(version, new ComputedStyleValues(properties), style, added);
        }

        private static bool IsSame(Dictionary<string, string>? some, Dictionary<string, string>? others) =>
            some is null || others is null
                ? ReferenceEquals(some, others)
                : some.Count == others.Count && some.All(pair => others.TryGetValue(pair.Key, out var value) && value == pair.Value);

        /// <param name="Style">What the engine said, or <c>null</c> for an element that the page does not have.</param>
        /// <param name="Added">What the bridge had for some properties instead, or <c>null</c> for a pseudo-element.</param>
        private sealed record Answer(
            ComputedStyleVersion Version, ComputedStyleValues Values, CssComputedStyle? Style, Dictionary<string, string>? Added);
    }
}
