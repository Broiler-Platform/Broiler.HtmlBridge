using System.Diagnostics.CodeAnalysis;
using Broiler.Dom;
using Broiler.Dom.Html;

namespace Broiler.HtmlBridge;

/// <summary>
/// What markup becomes in an element, for <c>innerHTML</c> and everything else that parses a piece of markup for one (HTML's
/// "HTML fragment parsing algorithm").
/// </summary>
/// <remarks>
/// The library's parser knows the element that it parses for, so what would end that element in a page does not end it here, and
/// a table gets its parts. Two answers are not a browser's yet, and go by way of the <c>body</c>.
/// </remarks>
public static partial class DomBridgeUtils
{
    // A head loses what a page has in its body, and an HTML element that is only called svg or math holds a drawing.
    private static readonly HashSet<string> ContextsParsedAsBody = ["head", "svg", "math"];

    /// <summary>
    /// Parses <paramref name="html"/> for <paramref name="context"/>. The nodes belong to a document of the parser's own. Answers
    /// <see langword="false"/> for an element that holds nothing, such as a <c>br</c>.
    /// </summary>
    internal static bool TryParseFragment(DomElement context, string html, [NotNullWhen(true)] out DomDocumentFragment? fragment)
    {
        if (!IsHtmlNamespace(context) || !ContextsParsedAsBody.Contains(HtmlFragmentParsing.NormalizeContextTag(context.TagName)))
            return HtmlFragmentParsing.TryBuildFragment(context, html, out fragment);

        fragment = HtmlDocumentParser.ParseFragment(html, "body").Fragment;
        return true;
    }
}
