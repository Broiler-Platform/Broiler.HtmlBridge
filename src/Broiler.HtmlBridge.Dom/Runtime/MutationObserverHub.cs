using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Runtime;

/// <summary>
/// The single owner of a document's registered <c>MutationObserver</c>s: each observer's JS object,
/// its observed target and its options. One place to register,
/// unregister and enumerate observers when a mutation is delivered.
/// </summary>
/// <remarks>
/// <para>
/// The bridge still builds and delivers the JS mutation records (it needs the JS object model and
/// tree), reading the observer set from here via <see cref="Snapshot"/>. Instance-scoped to the
/// owning bridge/document; <see cref="Clear"/> runs on re-parse and disposal.
/// </para>
/// <para>
/// The observer is held as a <see cref="JsValue"/> handle rather than an engine object, and that
/// keeps identity: a handle carries the engine's own object, and the
/// <see cref="JsValue.Equals(JsValue)"/> this file's <see cref="List{T}.RemoveAll"/> predicates reach
/// is reference identity for two object handles.
/// </para>
/// <para>
/// The registrations belong to the node that is observed, as in the DOM standard, and go with it. So an element that
/// nobody else holds is not kept by an observer that nobody disconnects, whose callback knows the element more often than not.
/// </para>
/// </remarks>
internal sealed class MutationObserverHub
{
    private sealed record Registration(JsValue Observer, DomMutationObserverOptions Options, long Order);

    private readonly ConditionalWeakTable<DomNode, List<Registration>> _observers = [];
    private long _nextOrder;

    /// <summary>Whether no observer is registered (a fast pre-check before building a record).</summary>
    public bool IsEmpty { get; private set; } = true;

    /// <summary>The number of registrations.</summary>
    public int Count => _observers.Sum(static entry => entry.Value.Count);

    /// <summary>
    /// Registers <paramref name="observer"/> for <paramref name="target"/>. A repeat
    /// <c>observe()</c> for the same observer+target replaces the prior options (matching
    /// <c>MutationObserver.observe</c>).
    /// </summary>
    public void Register(JsValue observer, DomNode target, DomMutationObserverOptions options)
    {
        var registered = _observers.GetOrCreateValue(target);
        registered.RemoveAll(entry => entry.Observer.Equals(observer));
        registered.Add(new Registration(observer, options, _nextOrder++));
        IsEmpty = false;
    }

    /// <summary>Removes every registration for <paramref name="observer"/> (its <c>disconnect()</c>).</summary>
    public void Unregister(JsValue observer)
    {
        foreach (var (target, registered) in _observers.ToList())
        {
            registered.RemoveAll(entry => entry.Observer.Equals(observer));
            if (registered.Count == 0)
                _observers.Remove(target);
        }

        IsEmpty = !_observers.Any();
    }

    /// <summary>A snapshot of the registrations in the order they were made, safe to iterate while delivery mutates the set.</summary>
    public (JsValue Observer, DomNode Target, DomMutationObserverOptions Options)[] Snapshot() =>
    [
        .. _observers
            .SelectMany(static entry => entry.Value.Select(registration => (Target: entry.Key, Registration: registration)))
            .OrderBy(static entry => entry.Registration.Order)
            .Select(static entry => (entry.Registration.Observer, entry.Target, entry.Registration.Options)),
    ];

    /// <summary>Drops every registration.</summary>
    public void Clear()
    {
        _observers.Clear();
        IsEmpty = true;
    }
}
