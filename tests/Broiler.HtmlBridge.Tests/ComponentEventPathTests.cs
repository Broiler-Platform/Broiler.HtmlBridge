using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// Where an event goes that starts in a component, or in one of its slots, and what it says it is about there
/// (DOM §2.9): through the shadow tree to its root and to its host, which stands for what is in the component
/// from there on.
/// </summary>
/// <remarks>
/// <b>It went from the elements of a shadow tree straight to the document.</b> A component that listens at its
/// shadow root heard nothing, and neither did a page that listens at the component, while its document was told
/// of an element it should not know. What was in a slot was not heard in the component at all.
/// </remarks>
public class ComponentEventPathTests
{
    private const string Send = "function send(id, options, type) { return $(id).dispatchEvent(new (type || MouseEvent)('x', options)); }";

    private static readonly string Component =
        $"<div id=\"w\"><x-c id=\"h\">{Tree("<div id=\"d\"><button id=\"b\">x</button><i id=\"i\">x</i></div>")}</x-c></div>";

    /// <summary>
    /// A composed event comes by every node on the way, in and out again. Outside of the component it is about
    /// the host, and it is at its target there as well.
    /// </summary>
    [Fact]
    public void AComposedEventComesByTheShadowRootAndTheHost()
    {
        using var page = new ComponentPage(Component, script: Send +
            "listen('x', 'window document w h h# d b', true); listen('x', 'window document w h h# d b');" +
            "['w', 'h', 'd', 'b'].forEach(function (id) { $(id).addEventListener('x', function (e) { note(id + ' phase ' + e.eventPhase); }); });");

        Assert.Equal(
            "x window:h, x document:h, x w:h, x h:h, x h#:b, x d:b, x b:b, " +
            "x b:b, b phase 2, x d:b, d phase 3, x h#:b, x h:h, h phase 2, x w:h, w phase 3, x document:h, x window:h",
            page.Do("send('b', { bubbles: true, composed: true })").Notes());

        // One that does not bubble is heard at the host all the same: it is at its target there.
        Assert.Equal(
            "x window:h, x document:h, x w:h, x h:h, x h#:b, x d:b, x b:b, x b:b, b phase 2, x h:h, h phase 2",
            page.Do("send('b', { composed: true })").Notes());
    }

    /// <summary>One that is not composed stays in the shadow tree it starts in, and one at the host is not heard in there.</summary>
    [Fact]
    public void AnEventThatIsNotComposedStaysInItsTree()
    {
        using var page = new ComponentPage(Component, script: Send + "listen('x', 'window document w h h# d b');");

        Assert.Equal("x b:b, x d:b, x h#:b", page.Do("send('b', { bubbles: true })").Notes());
        Assert.Equal("x h:h, x w:h, x document:h, x window:h", page.Do("send('h', { bubbles: true, composed: true })").Notes());
    }

    /// <summary>
    /// From what is in a slot it goes by the slot and what is around that in the component, about the same
    /// element all the way, whether it is composed or not: it starts in the page's tree.
    /// </summary>
    [Fact]
    public void FromASlotItGoesThroughTheComponentAroundIt()
    {
        using var page = new ComponentPage(
            $"<x-c id=\"h\">{Tree("<button id=\"b\"><slot id=\"s\"></slot></button><slot id=\"s2\" name=\"other\"></slot>")}<i id=\"i\">x</i><u id=\"u\" slot=\"other\">x</u><a id=\"a\" slot=\"none\">x</a></x-c>",
            script: Send + "listen('x', 'document h h# b s s2 i u a');");

        Assert.Equal("x i:i, x s:i, x b:i, x h#:i, x h:i, x document:i", page.Do("send('i', { bubbles: true })").Notes());
        Assert.Equal("x u:u, x s2:u, x h#:u, x h:u, x document:u", page.Do("send('u', { bubbles: true, composed: true })").Notes());

        // There is no slot for this one: it is in no place in the component.
        Assert.Equal("x a:a, x h:a, x document:a", page.Do("send('a', { bubbles: true, composed: true })").Notes());
    }

    /// <summary>
    /// The related target is told the way the target is, and where it would be the same as the target the event
    /// goes no further: a move between two parts of a component is not heard outside.
    /// </summary>
    [Fact]
    public void TheRelatedTargetIsToldTheSameWay()
    {
        using var page = new ComponentPage(
            Component + $"<x-c id=\"g\">{Tree("<b id=\"o\">x</b>")}</x-c>",
            script: Send + "listen('x', 'document h h# d b i g g# o');" +
                "function move(to, from) { send(to, { bubbles: true, composed: true, relatedTarget: $(from) }); }");

        Assert.Equal("x b:b<i, x d:b<i, x h#:b<i", page.Do("move('b', 'i')").Notes());
        Assert.Equal("x b:b<g, x d:b<g, x h#:b<g, x h:h<g, x document:h<g", page.Do("move('b', 'o')").Notes());
        Assert.Equal("x b:b<w, x d:b<w, x h#:b<w, x h:h<w, x document:h<w", page.Do("move('b', 'w')").Notes());

        // From something in it to the host itself is no move either, as far as anyone outside can tell.
        Assert.Equal(string.Empty, page.Do("move('h', 'b')").Notes());
    }

    /// <summary><c>composedPath()</c> has all of it, except what is in a closed tree, which only that tree's own listeners are told.</summary>
    [Fact]
    public void TheComposedPathDoesNotGiveAwayAClosedTree()
    {
        const string path = "function (e) { note(nameOf(e.currentTarget) + ' knows ' + e.composedPath().map(nameOf).join(' ')); }";
        using var page = new ComponentPage(
            "<x-c id=\"h\"><i id=\"i\">x</i></x-c>",
            script: Send +
                "var tree = $('h').attachShadow({ mode: 'closed' }); tree.innerHTML = '<x-d id=\"g\"></x-d><b id=\"p\"><slot id=\"s\"></slot></b>'; closedRoots.push(tree);" +
                "var inner = tree.querySelector('#g').attachShadow({ mode: 'open' }); inner.innerHTML = '<button id=\"b\">x</button>';" +
                $"[document, $('h'), tree, $('g'), $('b')].forEach(function (at) {{ at.addEventListener('x', {path}); }});");

        Assert.Equal(
            "b knows b g# g h# h body html document window, g knows b g# g h# h body html document window, " +
            "h# knows b g# g h# h body html document window, h knows h body html document window, document knows h body html document window",
            page.Do("send('b', { bubbles: true, composed: true })").Notes());

        // From a slot in the closed tree: outside, the way through it is not told.
        Assert.Equal(
            "h# knows i s p h# h body html document window, h knows i h body html document window, document knows i h body html document window",
            page.Do("send('i', { bubbles: true })").Notes());
    }

    /// <summary>Who keeps the event sees the host on it afterwards, or nothing when it stayed in the component, and no path.</summary>
    [Fact]
    public void AfterwardsTheEventNamesWhatIsSeenOutside()
    {
        using var page = new ComponentPage(Component, script: Send +
            "function kept(options) { var e = new MouseEvent('x', options), during; $('b').addEventListener('x', function () { during = nameOf(e.target); }, { once: true });" +
            " $('b').dispatchEvent(e); return [during, nameOf(e.target), nameOf(e.srcElement), nameOf(e.currentTarget), e.composedPath().length].join(' '); }");

        Assert.Equal("b h h nothing 0", page.Ask("kept({ bubbles: true, composed: true })"));
        Assert.Equal("b nothing nothing nothing 0", page.Ask("kept({ bubbles: true })"));
    }

    /// <summary>
    /// What is stopped on its way in goes no further, and that is so between the capture listeners of the target
    /// and its others: those ran all the same. The component's own listener can keep an event from the page.
    /// </summary>
    [Fact]
    public void AStoppedEventGoesNoFurther()
    {
        using var page = new ComponentPage(Component, script: Send + "listen('x', 'document h h# d b');" +
            "function stop(at, capture) { node(at).addEventListener('x', function (e) { e.stopPropagation(); }, { capture: capture, once: true }); send('b', { bubbles: true, composed: true }); }");

        Assert.Equal("x b:b, x d:b, x h#:b", page.Do("stop('h#', false)").Notes());
        Assert.Equal(string.Empty, page.Do("stop('b', true)").Notes());
        Assert.Equal(string.Empty, page.Do("stop('h', true)").Notes());
    }

    /// <summary>Every kind of event says whether it is composed as it was made, and is not when nothing was said.</summary>
    [Theory]
    [InlineData("Event")]
    [InlineData("CustomEvent")]
    [InlineData("UIEvent")]
    [InlineData("MouseEvent")]
    [InlineData("PointerEvent")]
    [InlineData("WheelEvent")]
    [InlineData("KeyboardEvent")]
    [InlineData("FocusEvent")]
    [InlineData("InputEvent")]
    [InlineData("CompositionEvent")]
    [InlineData("SubmitEvent")]
    [InlineData("ToggleEvent")]
    public void AScriptSaysWhetherItsEventIsComposed(string type)
    {
        using var page = new ComponentPage(Component, script: Send + "listen('x', 'h');");

        Assert.Equal("true false false", page.Ask(
            $"[new {type}('x', {{ composed: true }}).composed, new {type}('x', {{}}).composed, new {type}('x').composed].join(' ')"));
        Assert.Equal("x h:h", page.Do($"send('b', {{ bubbles: true, composed: true }}, {type}); send('b', {{ bubbles: true }}, {type})").Notes());
    }
}
