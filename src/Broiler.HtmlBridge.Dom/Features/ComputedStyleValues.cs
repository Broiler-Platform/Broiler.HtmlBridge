using Broiler.CSS.Dom;
using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// What a computed style says at one time: the value of each property by its CSS name. It never changes. Who asks for a
/// style again gets the same one as long as nothing has changed, and can keep with it what it has made of it.
/// </summary>
internal sealed class ComputedStyleValues(Dictionary<string, string> properties, IReadOnlyList<string>? names = null)
{
    private static readonly Lazy<ComputedStyleValues> NotInPage = new(static () =>
    {
        // The engine has an initial value for nearly every property, and so the style of any element has their names.
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (property, _) in new CssStyleEngine().GetComputedStyle(new DomDocument().CreateElement("div")).Properties)
            properties[property] = string.Empty;
        return new ComputedStyleValues(properties, names: []);
    });

    private IReadOnlyList<string>? _names = names;

    /// <summary>The style that a call without an element is answered with.</summary>
    internal static ComputedStyleValues OfNoElement { get; } = new(new(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The style of an element that the page does not have: every property is empty, and there is none at an index
    /// (Chromium, measured).
    /// </summary>
    internal static ComputedStyleValues OfElementNotInPage => NotInPage.Value;

    /// <summary>The value of each property by its CSS name, whose case does not matter.</summary>
    internal Dictionary<string, string> Properties => properties;

    /// <summary>The properties that the style counts, in the order of their indexes.</summary>
    internal IReadOnlyList<string> Names => _names ??= [.. properties.Keys];
}
