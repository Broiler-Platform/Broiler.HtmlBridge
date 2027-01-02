using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow host surface <see cref="ComputedStyleBinding"/> needs from the bridge: the realm the
/// computed-style object belongs to, the JS-wrapper reverse lookup (a JS element object → its canonical
/// <see cref="DomElement"/>), the computed-style object builder (resolving the element's used values,
/// optionally for a pseudo-element) and the computed value of a single property.
/// </summary>
/// <remarks>
/// <para>
/// The contract names no engine type. The wrapper lookup takes a <see cref="JsValue"/> and is named
/// for what it does rather than for the type it takes.
/// </para>
/// <para>
/// <see cref="Realm"/> is here because <see cref="ComputedStyleBinding.GetComputedStyle(IComputedStyleHost, in JsCall)"/>
/// answers a call without arguments with an empty object, and a realm is what mints one.
/// </para>
/// </remarks>
internal interface IComputedStyleHost : IRealmHost
{
    /// <summary>The canonical element behind a JS wrapper, or <see langword="null"/> for anything else.</summary>
    DomElement? FindElement(JsValue wrapper);

    /// <summary>
    /// The read-only <c>CSSStyleDeclaration</c> of <paramref name="element"/>'s used values, optionally
    /// for a pseudo-element. A <see langword="null"/> element answers an empty declaration, as it always
    /// has. It is live: each read answers with the style of that moment, which is empty while the element is not in
    /// the page.
    /// </summary>
    JsValue BuildComputedStyle(DomElement? element, string? pseudoElement);

    /// <summary>
    /// What <paramref name="element"/>, in the page or not, has for the CSS property <paramref name="property"/> now, or the
    /// empty string.
    /// </summary>
    string GetComputedValue(DomElement element, string property);
}
