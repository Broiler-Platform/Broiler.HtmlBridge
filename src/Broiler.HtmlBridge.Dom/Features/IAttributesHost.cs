using Broiler.JSeal;
using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow bridge services the <see cref="AttributesBinding"/> feature module needs. The
/// attribute write path
/// (<c>setAttribute</c>/<c>removeAttribute</c> and their <c>NS</c> variants) coordinates several
/// subsystems beyond the canonical attribute set: it re-applies the <c>style</c> attribute to the
/// element's inline style, compiles an <c>on*</c> inline event handler, and invalidates the style
/// scope. Those cross-cutting side effects stay owned by the bridge (CSSOM inline style, the Events
/// inline-handler compiler and the CSS invalidation route); the module reaches each through a named
/// seam here, implemented explicitly on <see cref="DomBridge"/> so the public surface is unchanged.
/// </summary>
internal interface IAttributesHost : IRealmHost, IStyleInvalidationHost
{
    /// <summary>Sets an attribute as a script does. A canvas is emptied by a size, and also by the one that it has: that changes
    /// nothing in the tree, and nobody would hear of it.</summary>
    void WriteAttribute(DomElement element, string name, string value);

    /// <summary>Applies a <c>style</c> attribute value to the element's inline style declaration
    /// (clearing and reparsing it). The caller invalidates the element's style scope.</summary>
    void ApplyStyleAttribute(DomElement element, string value);

    /// <summary>As <see cref="ApplyStyleAttribute"/>, and then has <paramref name="write"/> write the attribute and the
    /// styles follow it.</summary>
    void WriteStyleAttribute(DomElement element, string value, Action write);

    /// <summary>Compiles an <c>on*</c> inline event-handler attribute into a listener on the element. An empty one leaves
    /// none.</summary>
    void CompileInlineEventAttribute(DomElement element, string attributeName, string code);

    /// <summary>Takes the listener of an <c>on*</c> attribute away that the element does not have any more.</summary>
    void RemoveInlineEventAttribute(DomElement element, string attributeName);

    /// <summary>Points a wrapper at a named interface's prototype. Needed here because an attribute
    /// is not a <c>DomNode</c>, so its wrapper is not minted at the choke point that links every
    /// other one.</summary>
    void LinkToInterface(JsValue wrapper, string interfaceName);
}
