using System.Runtime.CompilerServices;
using Broiler.CSS;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The write side of one style sheet's rule model for <c>CSSStyleRule.style</c>: finds the style rule a
/// declaration was built over in the sheet's live rule list, replaces it with a rule carrying the edited
/// declaration block, and reports the edit through the same mutation signal <c>insertRule</c> and
/// <c>deleteRule</c> use.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a declaration needs this at all.</b> A detached property map built from the rule's
/// serialized block would answer back through <c>rule.style</c> and
/// <c>rule.cssText</c> and reach nothing else: the list the <c>getComputedStyle</c> engine and the
/// renderer read would still hold the rule as parsed, so a page that restyled a component with
/// <c>rule.style.display = 'none'</c> would keep it showing.
/// </para>
/// <para>
/// <b>Why the rule is replaced, not changed.</b> Nothing in the consumed <c>Broiler.CSS</c> model can be
/// changed in place — <see cref="CssStyleRule"/>, <see cref="CssDeclarationBlock"/> and
/// <see cref="CssAtRule.Rules"/> are all get-only over private copies — and it would be wrong even if it
/// could: <c>StyleSheetRuntimeState.CopyTo</c> copies the <em>list</em>, so a <c>cloneNode</c> copy of the
/// <c>&lt;style&gt;</c> and the render projection share the rule objects with the live sheet, and an
/// in-place edit would leak into both. Swapping one list entry touches only this sheet's list. A style rule
/// inside a grouping rule (<c>@media</c>, <c>@supports</c>, <c>@layer</c>, <c>@container</c> …) is reached
/// by rebuilding each ancestor at-rule around the replaced child, for the same reason. A new version has the
/// <see cref="CssRule.ParentRule"/> of the old one. Without it a rule nested in a style rule would be one of the
/// sheet from then on, to the page, and stay there when the rule around it is deleted.
/// </para>
/// <para>
/// <b>Why the rule is found by reference, not by index.</b> <c>insertRule</c> and <c>deleteRule</c> move a
/// rule's index after a page took its declaration, and the list also holds rules the CSSOM hides
/// (<c>StyleSheetBinding.IsCssomVisible</c>), so a CSSOM index is not a list position either. The model
/// rule object itself is the identity both lists agree on.
/// </para>
/// <para>
/// <b>Why a rule has one object.</b> A page gets the same one each time it reads a rule of the sheet
/// (<see cref="ObjectFor"/>), as in Chromium, and a new version of a rule takes over that of the old one. Every
/// read of <c>cssRules</c> and every insert used to build one for each rule of the sheet, so a library that
/// inserts its styles one by one took a time that grew with the square of their number: half a minute for a
/// thousand. Nor would two declarations of one rule agree: the second would still have the version that the first
/// has replaced, and what is written through it would not be found in the sheet. The table is per sheet rather
/// than static because a cloned <c>&lt;style&gt;</c> shares rule objects with its source but has its own list and
/// its own edits.
/// </para>
/// <para>
/// <b>When the rule is not found</b> — it was deleted, the sheet's text was replaced and reparsed, or it was
/// inserted through a grouping rule's own <c>cssRules</c>, which never reaches the model
/// (<c>CssRuleObjectTests.Characterization_ANestedInsertLivesOnlyOnTheRuleObjectItWasMadeThrough</c>) — the
/// declaration keeps the edit, so it reads its own writes, and nothing is marked: a rule that is not in the
/// sheet cannot move the cascade.
/// </para>
/// </remarks>
internal sealed class StyleSheetRuleModel(Func<List<CssRule>> currentRules, Action markRulesMutated)
{
    // The object of each rule of the sheet's list that a page has read. Those of the rules in it are made with it.
    private readonly ConditionalWeakTable<CssRule, StrongBox<JsValue>> _objects = [];

    /// <summary>
    /// The object a page has for <paramref name="rule"/>, one of the sheet's list. <paramref name="build"/> makes it when it
    /// is first asked for.
    /// </summary>
    public JsValue ObjectFor(StyleSheetBinding.CssomRule rule, Func<StyleSheetBinding.CssomRule, JsValue> build) =>
        _objects.GetValue(rule.Rule, _ => new StrongBox<JsValue>(build(rule))).Value;

    /// <summary>
    /// Replaces <paramref name="old"/> with a rule carrying <paramref name="declarations"/>, in the sheet's list when it
    /// is still there, and reports the edit when it was. Answers the new rule.
    /// </summary>
    public CssStyleRule Commit(CssStyleRule old, CssDeclarationBlock declarations)
    {
        var replacement = new CssStyleRule(old.Selectors, declarations, old.Range) { ParentRule = old.ParentRule };
        StyleSheetBinding.KeepSource(old, replacement);

        // currentRules() reparses a pending textContent change first, so a rule from the old text is not
        // found — the CSSOM outcome for a rule no longer in the sheet.
        //
        // Only after the list holds the replacement: the signal invalidates computed style, and a
        // re-resolution it lets through must read the edited rule.
        if (TryReplace(currentRules(), old, replacement))
            markRulesMutated();

        return replacement;
    }

    private bool TryReplace(IList<CssRule> rules, CssStyleRule old, CssStyleRule replacement)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            if (ReferenceEquals(rules[i], old))
            {
                PutNewVersion(rules, i, replacement);
                return true;
            }

            if (rules[i] is CssAtRule { Rules.Count: > 0 } atRule &&
                !IsKeyframes(atRule) &&
                TryRebuild(atRule, old, replacement) is { } rebuilt)
            {
                PutNewVersion(rules, i, rebuilt);
                return true;
            }
        }

        return false;
    }

    /// <summary>Puts <paramref name="version"/> in the place of the rule at <paramref name="index"/>, whose object it takes over.</summary>
    private void PutNewVersion(IList<CssRule> rules, int index, CssRule version)
    {
        if (_objects.TryGetValue(rules[index], out var known))
            _objects.AddOrUpdate(version, known);

        rules[index] = version;
    }

    /// <summary>
    /// <paramref name="atRule"/> rebuilt around its children with <paramref name="old"/> replaced at whatever
    /// depth it sits, or <see langword="null"/> when it is not among them. Everything but the children is
    /// carried over; the serializer writes an at-rule's children rather than its <c>BlockText</c> whenever it
    /// has any, so the stale block text is never read for a rule rebuilt here.
    /// </summary>
    private CssAtRule? TryRebuild(CssAtRule atRule, CssStyleRule old, CssStyleRule replacement)
    {
        var children = atRule.Rules.ToList();
        if (!TryReplace(children, old, replacement))
            return null;

        var rebuilt = new CssAtRule(atRule.Name, atRule.Prelude, atRule.BlockText, atRule.Declarations, children, atRule.Range)
        {
            ParentRule = atRule.ParentRule,
        };
        StyleSheetBinding.KeepSource(atRule, rebuilt);
        return rebuilt;
    }

    /// <summary>
    /// A keyframe's declaration block feeds animation sampling rather than the cascade, and its declaration is
    /// never built over this model (<c>StyleSheetBinding.BuildCssKeyframeRuleObject</c>), so no rule is ever
    /// looked for inside one.
    /// </summary>
    private static bool IsKeyframes(CssAtRule atRule) =>
        atRule.Name.Equals("keyframes", StringComparison.OrdinalIgnoreCase) ||
        atRule.Name.Equals("-webkit-keyframes", StringComparison.OrdinalIgnoreCase);
}
