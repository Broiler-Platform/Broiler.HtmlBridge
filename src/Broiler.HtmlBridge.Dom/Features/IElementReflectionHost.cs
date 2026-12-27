using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow host surface <see cref="ElementReflectionBinding"/> needs from the bridge: the base URL of
/// an element's document, read at call time so a URL-typed IDL getter (<c>&lt;object&gt;.data</c>,
/// <c>&lt;a&gt;/&lt;area&gt;/&lt;base&gt;/&lt;link&gt;.href</c>) resolves its relative content attribute
/// against what that document's is now. The content-attribute reads/writes themselves go through the bridge's
/// neutral <c>internal static</c> <c>TryGetAttribute</c>/<c>SetAttr</c> helpers, called directly.
/// </summary>
internal interface IElementReflectionHost
{
    /// <summary>
    /// The base URL now of the document <paramref name="element"/> is in -- the page's or a frame's: its
    /// <c>&lt;base href&gt;</c>, or its URL -- which pushState and a fragment navigation move -- when it has none.
    /// </summary>
    string BaseUrlOf(DomElement element);

    /// <summary>
    /// What the base URL of <paramref name="element"/>'s document is without a <c>&lt;base&gt;</c>, which a
    /// <c>&lt;base&gt;</c>'s own <c>href</c> resolves against.
    /// </summary>
    string FallbackBaseUrlOf(DomElement element);
}
