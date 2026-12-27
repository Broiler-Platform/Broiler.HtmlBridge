using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Broiler.HtmlBridge.Logging;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// What the scripts of a frame's document declared although a document of another origin, the page mostly, had declared
/// it already: an <c>init()</c>, a <c>config</c>, the state of a script that both of them load.
/// </summary>
/// <remarks>
/// <para>
/// Every document shares one global object, so whoever declared a name last had it for all: a page went on with what an
/// advertisement in it had put in the place of its own, and called a function of that as its own script. They have the
/// name by turns now: the frame's value is in the global object while a script of the frame runs
/// (<see cref="WindowContextManager.RunWithWindowContext"/>), and the other's at any other time.
/// </para>
/// <para>
/// <b>Only across origins.</b> What has another value after the frame's scripts is theirs, as no function of the other
/// document can have run meanwhile. One of the same origin can: a frame that calls <c>parent.loaded()</c> runs that as its
/// own script here, and what it counts is the page's. Such documents go on sharing what they declare.
/// </para>
/// </remarks>
internal sealed partial class RedeclaredGlobals
{
    // The values that are not in the global object now: the frame's, or the others' while a script of the frame runs.
    private readonly Dictionary<string, JsValue> _aside = new(StringComparer.Ordinal);

    // What the others had declared before the document's scripts, while those run.
    private readonly Dictionary<string, JsValue> _before = new(StringComparer.Ordinal);

    /// <summary>The frame's values, when none of its scripts runs.</summary>
    public IReadOnlyDictionary<string, JsValue> Values => _aside;

    /// <summary>The document's scripts are about to run, and <paramref name="names"/> are what documents of other origins have declared.</summary>
    public void BeginDeclaring(IJsRealm realm, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (TryRead(realm, name, out var value))
                _before[name] = value;
        }
    }

    /// <summary>
    /// The document's scripts, <paramref name="sources"/>, have run. A name in them with the plain value that it had before,
    /// a <c>submitted = false</c> in both, is the frame's as well from now on.
    /// </summary>
    public void EndDeclaring(IEnumerable<string> sources)
    {
        var plain = _before.Where(before => !before.Value.IsObject && !_aside.ContainsKey(before.Key)).ToDictionary(StringComparer.Ordinal);
        _before.Clear();
        if (plain.Count == 0)
            return;

        var lookup = plain.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var source in sources)
        {
            foreach (var identifier in Identifier().EnumerateMatches(source))
            {
                if (lookup.TryGetValue(source.AsSpan(identifier.Index, identifier.Length), out var name, out var value))
                    _aside[name] = value;
            }
        }
    }

    /// <summary>Puts the frame's values into the global object, for a script of the frame.</summary>
    public void Enter(IJsRealm realm) => Exchange(realm);

    /// <summary>Takes them out again.</summary>
    public void Leave(IJsRealm realm)
    {
        foreach (var (name, value) in _before)
        {
            if (!_aside.ContainsKey(name) && TryRead(realm, name, out var current) && current != value)
                _aside.Add(name, value);
        }

        Exchange(realm);
    }

    private void Exchange(IJsRealm realm)
    {
        if (_aside.Count == 0)
            return;

        foreach (var name in _aside.Keys.ToArray())
        {
            if (TryRead(realm, name, out var current) && TryWrite(realm, name, _aside[name]))
                _aside[name] = current;
            else
                _aside.Remove(name);
        }
    }

    // A script can have put a getter or a setter of its own under a name, and that can throw: the name stays shared then.
    private static bool TryRead(IJsRealm realm, string name, [MaybeNullWhen(false)] out JsValue value)
    {
        try
        {
            value = realm.GetProperty(realm.Global, name);
            return true;
        }
        catch (Exception ex)
        {
            Warn(name, ex);
            value = default;
            return false;
        }
    }

    private static bool TryWrite(IJsRealm realm, string name, JsValue value)
    {
        try
        {
            realm.SetProperty(realm.Global, name, value.IsMissing ? JsValue.Undefined : value);
            return true;
        }
        catch (Exception ex)
        {
            Warn(name, ex);
            return false;
        }
    }

    private static void Warn(string name, Exception ex) =>
        RenderLogger.LogWarning(LogCategory.JavaScript, "RedeclaredGlobals", $"Documents share the global '{name}': {ex.Message}", ex);

    [GeneratedRegex(@"[$_\p{L}\p{Nl}][$\w]*", RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Identifier();
}
