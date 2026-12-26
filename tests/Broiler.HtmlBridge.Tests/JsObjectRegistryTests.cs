using System.Runtime.CompilerServices;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Direct unit tests for the wrapper-identity authority (<see cref="JsObjectRegistry"/>). That a
/// node keeps one wrapper however page script reaches it is asserted from script by
/// <c>WrapperIdentityTests</c>; these pin the registry the bridge answers it from.
/// </summary>
public class JsObjectRegistryTests
{
    [Fact]
    public void AWrapperSetForANodeIsTheOneFoundForIt()
    {
        using var realm = TestRealm.Create();
        var node = new DomDocument().CreateElement("div");
        var wrapper = realm.NewObject();
        var registry = new JsObjectRegistry();

        registry.Set(node, wrapper);

        Assert.True(registry.TryGet(node, out var found));
        Assert.True(found == wrapper);
    }

    [Fact]
    public void WrappersAreKeyedByTheNodeNotByItsValue()
    {
        using var realm = TestRealm.Create();
        var document = new DomDocument();
        var a = document.CreateElement("div");
        var b = document.CreateElement("div"); // structurally identical, a distinct node
        var registry = new JsObjectRegistry();

        registry.Set(a, realm.NewObject());

        Assert.True(registry.TryGet(a, out _));
        Assert.False(registry.TryGet(b, out _));
    }

    /// <summary>A wrapper that no script holds is still the node's when it is asked for again: what the page has stored there is not lost.</summary>
    [Fact]
    public void AWrapperLivesAsLongAsItsNode()
    {
        using var realm = TestRealm.Create();
        var node = new DomDocument().CreateElement("div");
        var registry = new JsObjectRegistry();
        SetMarked(registry, realm, node);

        Collect();

        Assert.True(registry.TryGet(node, out var found));
        Assert.Equal("kept", realm.GetProperty(found, "mark").AsString);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void SetMarked(JsObjectRegistry registry, IJsRealm realm, DomNode node)
        {
            var wrapper = realm.NewObject();
            realm.SetProperty(wrapper, "mark", JsValue.String("kept"));
            registry.Set(node, wrapper);
        }
    }

    /// <summary>The two know each other, and that holds neither: when nobody else has one of them, both go.</summary>
    [Fact]
    public void ANodeAndItsWrapperGoTogether()
    {
        using var realm = TestRealm.Create();
        var registry = new JsObjectRegistry();
        var nodes = Enumerable.Range(0, 10).Select(_ => SetOne(registry, realm)).ToArray();

        Collect();

        Assert.InRange(nodes.Count(static node => node.IsAlive), 0, 1);
        Assert.InRange(registry.Entries.Count(), 0, 1);
        GC.KeepAlive(registry);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference SetOne(JsObjectRegistry registry, IJsRealm realm)
        {
            var node = new DomDocument().CreateElement("div");
            registry.Set(node, realm.NewObject());
            registry.SetDocument(node, realm.NewObject());
            return new WeakReference(node);
        }
    }

    private static void Collect()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    [Fact]
    public void ANodeIsFoundFromItsWrapper()
    {
        using var realm = TestRealm.Create();
        var node = new DomDocument().CreateElement("div");
        var wrapper = realm.NewObject();
        var registry = new JsObjectRegistry();
        registry.Set(node, wrapper);

        Assert.True(registry.TryGetNode(wrapper, out var found));
        Assert.Same(node, found);
        Assert.False(registry.TryGetNode(realm.NewObject(), out _));
        // A receiver that is not an object is simply not in the map.
        Assert.False(registry.TryGetNode(JsValue.Number(1), out _));
    }

    [Fact]
    public void AWrapperThatIsNotAnObjectIsRefused()
    {
        var node = new DomDocument().CreateElement("div");

        Assert.Throws<InvalidOperationException>(() => new JsObjectRegistry().Set(node, JsValue.Undefined));
    }

    [Fact]
    public void DocumentWrappersAreASeparateMap()
    {
        using var realm = TestRealm.Create();
        var root = new DomDocument().CreateElement("div");
        var documentWrapper = realm.NewObject();
        var registry = new JsObjectRegistry();

        registry.SetDocument(root, documentWrapper);

        Assert.True(registry.TryGetDocument(root, out var found));
        Assert.True(found == documentWrapper);
        Assert.False(registry.TryGet(root, out _)); // independent of the node map
    }

    [Fact]
    public void ClearDropsNodeAndDocumentWrappers()
    {
        using var realm = TestRealm.Create();
        var document = new DomDocument();
        var node = document.CreateElement("div");
        var root = document.CreateElement("div");
        var registry = new JsObjectRegistry();
        registry.Set(node, realm.NewObject());
        registry.SetDocument(root, realm.NewObject());

        registry.Clear();

        Assert.False(registry.TryGet(node, out _));
        Assert.False(registry.TryGetDocument(root, out _));
    }
}
