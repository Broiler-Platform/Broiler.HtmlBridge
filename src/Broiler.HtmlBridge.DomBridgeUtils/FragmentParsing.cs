using System.Diagnostics.CodeAnalysis;
using Broiler.Dom;
using Broiler.Dom.Html;

namespace Broiler.HtmlBridge;

/// <summary>
/// What markup becomes in an element, for <c>innerHTML</c> and everything else that parses a piece of markup for one (HTML's
/// "HTML fragment parsing algorithm").
/// </summary>
/// <remarks>
/// In the standard that element is not open while the markup is parsed, and for most it does not matter which one it is. The
/// library's parser opens it. So a tag that closes such an element closed this one, and what came after that was lost: a
/// block in a <c>p</c>, an <c>li</c> in an <c>li</c>. What a table does not take, such as a text, was lost as well, as the parser
/// puts that beside the table.
/// </remarks>
public static partial class DomBridgeUtils
{
    // The elements that matter: a page, and those that hold text.
    private static readonly HashSet<string> ContextsWithRulesOfTheirOwn =
        ["html", "title", "textarea", "script", "style", "xmp", "iframe", "noembed", "noframes", "noscript", "plaintext"];

    /// <summary>
    /// Parses <paramref name="html"/> for <paramref name="context"/>. The nodes belong to a document of the parser's own. Answers
    /// <see langword="false"/> for an element that holds nothing, such as a <c>br</c>.
    /// </summary>
    internal static bool TryParseFragment(DomElement context, string html, [NotNullWhen(true)] out DomDocumentFragment? fragment)
    {
        if (!IsHtmlNamespace(context))
            return HtmlFragmentParsing.TryBuildFragment(context, html, out fragment);

        var name = HtmlFragmentParsing.NormalizeContextTag(context.TagName);
        if (!HtmlFragmentParsing.CanHostFragment(name) || ContextsWithRulesOfTheirOwn.Contains(name))
            return HtmlFragmentParsing.TryBuildFragment(name, html, out fragment);

        // Nothing closes the body, and with no table around it gets what stands in a row and in no cell.
        fragment = HtmlDocumentParser.ParseFragment(html, "body").Fragment;
        if (name is "table" or "tbody" or "thead" or "tfoot" or "tr" or "td" or "th" or "caption")
            fragment = new TableContent(name, fragment).Nodes;
        return true;
    }

    /// <summary>
    /// Puts what the parser has made for a <c>body</c> into a table or a part of one, <paramref name="context"/>, as HTML does with
    /// the tags. A row gets a <c>tbody</c> and a cell a <c>tr</c> where there is none, of a part that cannot be there only the
    /// content stays, and what is no part of a table goes after what is there so far.
    /// </summary>
    private sealed class TableContent
    {
        private readonly string _context;

        // The parts that the markup has no tags for, as long as they take what comes.
        private DomElement? _columns, _section, _row;

        internal TableContent(string context, DomDocumentFragment content)
        {
            _context = context;
            Nodes = content.OwnerDocument.CreateDocumentFragment();
            Add(content);
        }

        internal DomDocumentFragment Nodes { get; }

        private void Add(DomNode content)
        {
            foreach (var node in content.ChildNodes.ToArray())
                Place(node, node is DomElement element ? AsciiToLower(element.TagName) : null);
        }

        private void Place(DomNode node, string? name)
        {
            switch (name)
            {
                case "caption" or "colgroup" or "tbody" or "thead" or "tfoot" when _context == "table":
                    _columns = _section = _row = null;
                    Nodes.AppendChild(node);
                    break;

                case "col" when _context == "table":
                    _section = _row = null;
                    (_columns ??= Open("colgroup", Nodes)).AppendChild(node);
                    break;

                case "tr" when _context is "table" or "tbody" or "thead" or "tfoot":
                    _row = null;
                    Rows().AppendChild(node);
                    break;

                case "td" or "th" when _context is not ("td" or "th" or "caption"):
                    (_context == "tr" ? (DomNode)Nodes : _row ??= Open("tr", Rows())).AppendChild(node);
                    break;

                case "table" when _context is not ("td" or "th" or "caption"):
                case "caption" or "colgroup" or "col" or "tbody" or "thead" or "tfoot" or "tr" or "td" or "th":
                    Add(node);
                    break;

                // These stay where they are, also between the parts of a table.
                case "template":
                case null when node is DomComment || node is DomText text && !text.Data.AsSpan().ContainsAnyExcept(" \t\n\f\r"):
                    Append(_row ?? _section ?? _columns ?? (DomNode)Nodes, node);
                    break;

                case "script" or "style":
                case "input" when "hidden".Equals(((DomElement)node).GetAttribute("type"), StringComparison.OrdinalIgnoreCase):
                    _columns = null;
                    Append(_row ?? _section ?? (DomNode)Nodes, node);
                    break;

                default:
                    _columns = null;
                    Append(Nodes, node);
                    break;
            }
        }

        // Where a row goes.
        private DomNode Rows()
        {
            _columns = null;
            return _context == "table" ? _section ??= Open("tbody", Nodes) : Nodes;
        }

        private static DomElement Open(string name, DomNode parent)
        {
            var element = parent.OwnerDocument.CreateElement(name);
            parent.AppendChild(element);
            return element;
        }

        // Texts that come one after the other are one.
        private static void Append(DomNode parent, DomNode node)
        {
            if (node is DomText text && parent.LastChild is DomText last)
                last.AppendData(text.Data);
            else
                parent.AppendChild(node);
        }
    }
}
