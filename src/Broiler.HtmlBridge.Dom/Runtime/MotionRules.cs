using Broiler.CSS;
using Broiler.Dom;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// Which elements a style sheet can give an animation or a transition, and the <c>@keyframes</c> that it has. Of a large page these are
/// some of its elements, and only for them a style has to be worked out after a change.
/// </summary>
/// <remarks>
/// An element is taken by a class, an id or the name that the subject of a selector asks for. It is then one that the rule may match, and
/// what its style says decides. A subject that asks for none of these, such as <c>*</c> or <c>[open]</c>, takes every element.
/// </remarks>
internal sealed class MotionRules
{
    public static MotionRules None { get; } = new();

    public Subjects Elements { get; } = new();

    public Subjects Before { get; } = new();

    public Subjects After { get; } = new();

    private readonly HashSet<string> _keyframes = new(StringComparer.Ordinal);
    private bool _hasImport;

    /// <summary>Whether there are <c>@keyframes</c> of this name. What an imported sheet has is not known here.</summary>
    public bool HasKeyframes(string name) => _hasImport || _keyframes.Contains(name);

    /// <summary>Reads the sheet with <paramref name="text"/>. Most have none of these, and are seen to without being parsed.</summary>
    public static MotionRules Read(string text)
    {
        if (!text.Contains("animation", StringComparison.OrdinalIgnoreCase) && !text.Contains("transition", StringComparison.OrdinalIgnoreCase) &&
            !text.Contains("keyframes", StringComparison.OrdinalIgnoreCase) && !text.Contains("@import", StringComparison.OrdinalIgnoreCase))
        {
            return None;
        }

        var rules = new MotionRules();
        rules.Add(new CssParser().ParseStyleSheet(text).Rules);
        return rules;
    }

    /// <summary>The rules of several sheets as one.</summary>
    public static MotionRules Of(IReadOnlyList<MotionRules> sheets)
    {
        if (sheets.Count == 0)
            return None;

        var rules = new MotionRules();
        foreach (var sheet in sheets)
        {
            rules._keyframes.UnionWith(sheet._keyframes);
            rules._hasImport |= sheet._hasImport;
            rules.Elements.Add(sheet.Elements);
            rules.Before.Add(sheet.Before);
            rules.After.Add(sheet.After);
        }

        return rules;
    }

    private void Add(IEnumerable<CssRule> rules)
    {
        foreach (var rule in rules)
        {
            switch (rule)
            {
                case CssAtRule { Name: var name } keyframes when name.EndsWith("keyframes", StringComparison.OrdinalIgnoreCase):
                    _keyframes.Add(keyframes.Prelude.Trim().Trim('"', '\''));
                    break;
                case CssAtRule { Name: var name } when name.Equals("import", StringComparison.OrdinalIgnoreCase):
                    _hasImport = true;
                    Elements.AddAll();
                    break;
                case CssAtRule group:
                    // Declarations of its own are those of the rule around it, whose subject it does not say.
                    if (group.Declarations?.Declarations.Any(static declaration => IsMotion(declaration.Name)) == true)
                        Elements.AddAll();
                    Add(group.Rules);
                    break;
                case CssStyleRule style when style.Declarations.Declarations.Any(static declaration => IsMotion(declaration.Name)):
                    foreach (var selector in style.Selectors.Selectors)
                        Add(selector);
                    break;
            }
        }
    }

    private static bool IsMotion(string name)
    {
        var plain = name.StartsWith("-webkit-", StringComparison.OrdinalIgnoreCase) ? name.AsSpan(8) : name;
        return plain.StartsWith("animation", StringComparison.OrdinalIgnoreCase) || plain.StartsWith("transition", StringComparison.OrdinalIgnoreCase);
    }

    private void Add(CssSelector selector)
    {
        if (selector.Subject is not { } subject)
            return;

        var text = selector.Text.AsSpan(subject.Start, subject.Length);
        var subjects = text.Contains(":before", StringComparison.OrdinalIgnoreCase) ? Before
            : text.Contains(":after", StringComparison.OrdinalIgnoreCase) ? After
            : Elements;
        subjects.Add(text, subject.TypeSelectorEnd - subject.Start);
    }

    /// <summary>The elements that the subjects of some selectors can be.</summary>
    internal sealed class Subjects
    {
        private readonly HashSet<string> _classes = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _ids = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private bool _isAll;

        public void AddAll() => _isAll = true;

        public void Add(Subjects others)
        {
            _isAll |= others._isAll;
            _classes.UnionWith(others._classes);
            _ids.UnionWith(others._ids);
            _names.UnionWith(others._names);
        }

        public void Add(ReadOnlySpan<char> compound, int typeLength)
        {
            // An escape is left to the style, and so is what an & stands for.
            if (compound.IndexOfAny('\\', '&') >= 0)
            {
                _isAll = true;
                return;
            }

            var depth = 0;
            for (var i = 0; i < compound.Length; i++)
            {
                switch (compound[i])
                {
                    case '(' or '[':
                        depth++;
                        break;
                    case ')' or ']':
                        depth--;
                        break;
                    case '.' or '#' when depth == 0:
                        var end = i + 1;
                        while (end < compound.Length && (char.IsLetterOrDigit(compound[end]) || compound[end] is '-' or '_' || compound[end] > 127))
                            end++;
                        (compound[i] == '.' ? _classes : _ids).Add(compound[(i + 1)..end].ToString());
                        return;
                }
            }

            var type = compound[..typeLength];
            type = type[(type.IndexOf('|') + 1)..].Trim();
            if (type.Length == 0 || type is "*")
                _isAll = true;
            else
                _names.Add(type.ToString());
        }

        public bool CanBe(DomElement element)
        {
            if (_isAll)
                return true;
            if (_names.Count > 0 && _names.Contains(element.LocalName) || _ids.Count > 0 && element.Id is { Length: > 0 } id && _ids.Contains(id))
                return true;
            if (_classes.Count == 0 || element.GetAttribute("class") is not { Length: > 0 } names)
                return false;

            var classes = _classes.GetAlternateLookup<ReadOnlySpan<char>>();
            foreach (var part in names.AsSpan().SplitAny(' ', '\t', '\n', '\f', '\r'))
            {
                if (classes.Contains(names.AsSpan()[part]))
                    return true;
            }

            return false;
        }
    }
}
