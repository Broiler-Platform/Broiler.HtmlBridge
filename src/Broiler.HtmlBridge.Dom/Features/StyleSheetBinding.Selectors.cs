using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.CSS.Cssom;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The selector half of <see cref="StyleSheetBinding"/>. The consumed parser resolves the selectors of CSS Nesting
/// and of <c>@scope</c>: a <c>.b</c> in a rule for <c>.a</c> is <c>.a .b</c> in the model, as the cascade needs it.
/// A page reads the selector as it is written, <c>&amp; .b</c>. The model does not have that, so it is read from
/// the source again.
/// </summary>
internal static partial class StyleSheetBinding
{
    /// <summary>Where a rule is written whose selectors the parser has resolved.</summary>
    /// <param name="Source">The text its source range is in.</param>
    /// <param name="IsNested">
    /// Whether its selectors are relative to a style rule. A browser then puts the <c>&amp;</c> in front that they
    /// may leave out. In an <c>@scope</c> they are relative to the scoping root, and it gives them back as they are.
    /// </param>
    private sealed record Written(string Source, bool IsNested);

    /// <summary>The style rules in a style rule or an <c>@scope</c>, and the <c>@scope</c> rules themselves.</summary>
    /// <remarks>
    /// Keyed on the rule for all sheets, not per sheet: a <c>cloneNode</c> copy of a <c>&lt;style&gt;</c> has
    /// a list of its own with the same rule objects in it.
    /// </remarks>
    private static readonly ConditionalWeakTable<CssRule, Written> WrittenRules = [];

    /// <summary>
    /// Parses <paramref name="text"/>, a sheet's or that of a rule a page inserts, and notes where its rules are
    /// written. The rules of every sheet come from here, or a page would read the selectors the parser made.
    /// </summary>
    internal static CssStyleSheet ParseSheet(string text)
    {
        var sheet = new CssParser().ParseStyleSheet(text);
        Note(sheet.Rules, inScope: false);
        return sheet;

        void Note(IReadOnlyList<CssRule> rules, bool inScope)
        {
            foreach (var rule in rules)
            {
                // Directly in the @scope, and not in a style rule that is in it: that has another parent rule.
                var isInScope = inScope && ReferenceEquals(rule.ParentRule, rules[0].ParentRule);
                var isScope = rule is CssAtRule { Name: "scope" };
                if (isScope || (rule is CssStyleRule && (isInScope || rule.ParentRule is not null)))
                    WrittenRules.Add(rule, new Written(text, IsNested: rule.ParentRule is not null && !isInScope));

                if (rule is CssAtRule atRule)
                    Note(atRule.Rules, isInScope || isScope);
            }
        }
    }

    /// <summary>Notes that <paramref name="replacement"/>, a new version of <paramref name="rule"/>, is written where that is.</summary>
    internal static void KeepSource(CssRule rule, CssRule replacement)
    {
        if (WrittenRules.TryGetValue(rule, out var written))
            WrittenRules.Add(replacement, written);
    }

    /// <summary>
    /// The <c>selectorText</c> of <paramref name="rule"/>, or <see langword="null"/> when it is no style rule to a
    /// page but a <c>CSSNestedDeclarations</c>: declarations behind a nested rule, or directly in an
    /// <c>@media</c> or an <c>@scope</c>, that the parser has made a rule of their own.
    /// </summary>
    /// <remarks>
    /// The source is parsed in a rule for <c>&amp;</c>. Declarations add no rule to that one. The selector of a
    /// rule comes back as it is written, with the <c>&amp;</c> in front that it may leave out, because what the
    /// parser puts in the place of each <c>&amp;</c> is an <c>&amp;</c> again.
    /// </remarks>
    private static string? SelectorTextOf(CssStyleRule rule)
    {
        if (!WrittenRules.TryGetValue(rule, out var written))
            return CssomRuleMetadata.GetSelectorText(rule);

        var source = written.Source.Substring(rule.Range.Start, rule.Range.Length);
        if (new CssParser().ParseStyleSheet("&{" + source + "}").Rules is not [_, CssStyleRule nested, ..])
            return null;

        return CssomRuleMetadata.GetSelectorText(
            !written.IsNested && new CssParser().ParseStyleSheet(source).Rules is [CssStyleRule asItIs, ..] ? asItIs : nested);
    }

    /// <summary>
    /// The prelude of <paramref name="rule"/> as a page reads it, which for an <c>@scope</c> is the one that is
    /// written. With the model's, the <c>cssText</c> of the style rule around it would have the selector of that
    /// rule in it, and resolve to another scope when it is parsed.
    /// </summary>
    private static string PreludeOf(CssAtRule rule)
    {
        if (!WrittenRules.TryGetValue(rule, out var written))
            return rule.Prelude;

        // Under a name it does not know the parser leaves the prelude alone.
        var source = written.Source.Substring(rule.Range.Start, rule.Range.Length);
        var prelude = new CssParser().ParseStyleSheet("@-" + source[1..]).Rules is [CssAtRule asItIs] ? asItIs.Prelude : rule.Prelude;

        // Of the two selectors only the first is relative to the style rule. The other is in the scope.
        if (!written.IsNested || !CssomRuleMetadata.TryParseScopePrelude(prelude, out var scope) || scope.Start is null ||
            new CssParser().ParseStyleSheet("&{" + scope.Start + "{}}").Rules is not [_, CssStyleRule start])
            return prelude;

        return $"({CssomRuleMetadata.GetSelectorText(start)}){(scope.End is null ? string.Empty : $" to ({scope.End})")}";
    }
}
