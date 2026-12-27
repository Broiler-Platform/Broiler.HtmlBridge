using static Broiler.HtmlBridge.Tests.ComponentPage;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A user's click on something in a component: it hits what is there, is heard in the component and at it, and
/// does what a click does, there and in what is around the component.
/// </summary>
/// <remarks>
/// <b>Whatever of a component was clicked, its host was hit.</b> The hit test went by the children of each
/// element, and what is in a shadow tree is nobody's child: no button in a component could be clicked, no box
/// in one ticked and no field in one entered.
/// </remarks>
public class ComponentClickTests
{
    private static readonly string Button = $"<x-c id=\"h\">{Tree("<button id=\"b\"><i id=\"i\">x</i></button><u id=\"u\">x</u>")}</x-c>";

    private const string ButtonBoxes = "h 0,0,300,50 b 0,0,50,50 i 10,10,20,20 u 100,0,50,50";

    private const string Submits =
        "document.addEventListener('submit', function (e) { e.preventDefault(); note('submit ' + nameOf(e.target) + ' by ' + nameOf(e.submitter)); });";

    /// <summary>The whole gesture lands on what is under the pointer in the component. Outside, it is about the component.</summary>
    [Fact]
    public void AClickLandsOnWhatIsInTheComponent()
    {
        using var page = new ComponentPage(Button, ButtonBoxes,
            "listen('pointerdown mousedown pointerup mouseup click dblclick', 'b document'); listen('click', 'h h#');");

        Assert.Equal(
            "pointerdown b:i, pointerdown document:h, mousedown b:i, mousedown document:h, " +
            "pointerup b:i, pointerup document:h, mouseup b:i, mouseup document:h, click b:i, click h#:i, click h:h, click document:h",
            page.Click(20, 20).Notes());

        // Beside the button, in the box of the component.
        Assert.Equal(
            "pointerdown document:h, mousedown document:h, pointerup document:h, mouseup document:h, click h:h, click document:h",
            page.Click(200, 20).Notes());

        // A press on one part and a release on another is a click on what both are in, which is the component.
        Assert.Equal(
            "pointerdown b:i, pointerdown document:h, mousedown b:i, mousedown document:h, " +
            "pointerup document:h, mouseup document:h, click h:h, click document:h",
            page.Press(20, 20).Release(110, 20).Notes());
    }

    /// <summary>Components in a component are no other case, open or closed.</summary>
    [Fact]
    public void AComponentInAComponentIsClickedToo()
    {
        using var page = new ComponentPage("<x-c id=\"h\"></x-c>", "h 0,0,300,50 g 0,0,100,50 b 0,0,50,50 c 60,0,30,50",
            "var tree = $('h').attachShadow({ mode: 'closed' }); tree.innerHTML = '<x-d id=\"g\"></x-d>'; closedRoots.push(tree);" +
            "var inner = tree.querySelector('#g').attachShadow({ mode: 'open' }); inner.innerHTML = '<button id=\"b\">x</button><button id=\"c\">x</button>';" +
            "tree.addEventListener('click', function (e) { note('click h#:' + nameOf(e.target)); }); listen('click', 'b c g# g h document');");

        Assert.Equal("click b:b, click g#:b, click g:g, click h#:g, click h:h, click document:h", page.Click(20, 20).Notes());
        Assert.Equal("click c:c, click g#:c, click g:g, click h#:g, click h:h, click document:h", page.Click(70, 20).Notes());
    }

    /// <summary>A component in a button or in a label is a part of it: an icon is clicked and the button acts.</summary>
    [Theory]
    [InlineData("<form id=\"f\"><button id=\"b\">ICON</button></form>", "submit f by b")]
    [InlineData("<label id=\"b\">ICON<input type=\"checkbox\" id=\"c\"></label>", "change c")]
    [InlineData("<label id=\"b\" for=\"c\">ICON</label><input type=\"checkbox\" id=\"c\">", "change c")]
    [InlineData("<button id=\"b\" popovertarget=\"p\">ICON</button><div popover id=\"p\">x</div>", "toggle p")]
    public void WhatAComponentIsInActs(string body, string acted)
    {
        using var page = new ComponentPage(
            body.Replace("ICON", $"<x-i id=\"h\">{Tree("<b id=\"i\">x</b>")}</x-i>", StringComparison.Ordinal), "b 0,0,100,50 h 10,10,30,30 i 10,10,30,30",
            Submits + "['change', 'toggle'].forEach(function (type) { document.addEventListener(type, function (e) { note(type + ' ' + nameOf(e.target)); }, true); });");

        Assert.Equal(acted, page.Click(20, 20).Notes());
    }

    /// <summary>
    /// In the component a click does what it does in a page: a box is ticked, a label ticks its control, and of
    /// the radio buttons of a name one is chosen. Names and ids are those of the component's own tree. The
    /// <c>input</c> is heard outside and the <c>change</c> is not.
    /// </summary>
    [Fact]
    public void WhatIsInTheComponentActsInItsOwnTree()
    {
        using var page = new ComponentPage(
            "<input type=\"checkbox\" id=\"o\"><label for=\"c\" id=\"outside\">x</label><input type=\"radio\" name=\"n\" id=\"r0\" checked>" +
            $"<x-c id=\"h\">{Tree("<input type=\"checkbox\" id=\"c\"><label id=\"l\" for=\"c\">x</label><label id=\"m\" for=\"o\">x</label>" + "<input type=\"radio\" name=\"n\" id=\"r1\" checked><input type=\"radio\" name=\"n\" id=\"r2\">")}</x-c>",
            "h 0,0,400,50 c 0,0,20,20 l 30,0,20,20 m 60,0,20,20 r1 90,0,20,20 r2 120,0,20,20 outside 0,100,20,20",
            "listen('input change', 'h h#'); function checked() { return ['o', 'c', 'r0', 'r1', 'r2'].filter(function (id) { return $(id).checked; }).join(' '); }");

        Assert.Equal("input h#:c, input h:h, change h#:c, c r0 r1", page.Click(10, 10).Ask("checked()"));
        Assert.Equal("input h#:c, input h:h, change h#:c, r0 r1", page.Click(40, 10).Ask("checked()"));
        Assert.Equal("r0 r1", page.Click(70, 10).Ask("checked()"));
        Assert.Equal("input h#:r2, input h:h, change h#:r2, r0 r2", page.Click(130, 10).Ask("checked()"));

        // A click the page cancels leaves the button chosen that was.
        page.Do("$('r1').addEventListener('click', function (e) { e.preventDefault(); })");
        Assert.Equal("r0 r2", page.Click(100, 10).Ask("checked()"));

        // Nor does a label of the page know an id in the component.
        Assert.Equal("r0 r2", page.Click(10, 110).Ask("checked()"));
    }

    /// <summary>A form is submitted by a button in its own tree, and by none in a component that is in the form.</summary>
    [Fact]
    public void AFormIsSubmittedByTheButtonsOfItsTree()
    {
        using var page = new ComponentPage(
            $"<form id=\"f\"><x-c id=\"h\">{Tree("<button id=\"a\">x</button><form id=\"g\"><button id=\"b\">x</button></form><button id=\"c\" form=\"g\">x</button><button id=\"d\" form=\"f\">x</button>")}</x-c></form>",
            "h 0,0,400,50 a 0,0,20,20 b 30,0,20,20 c 60,0,20,20 d 90,0,20,20",
            Submits + "$('g').addEventListener('submit', function (e) { e.preventDefault(); note('submit g by ' + nameOf(e.submitter)); });");

        Assert.Equal(string.Empty, page.Click(10, 10).Notes());
        Assert.Equal("submit g by b", page.Click(40, 10).Notes());
        Assert.Equal("submit g by c", page.Click(70, 10).Notes());
        Assert.Equal(string.Empty, page.Click(100, 10).Notes());
    }

    /// <summary>
    /// What is written in a component and shown in its slot is clicked where it is shown: the button around the
    /// slot hears it. Text has no element of its own, so there the slot is what is clicked.
    /// </summary>
    [Fact]
    public void WhatIsInASlotClicksTheButtonAroundTheSlot()
    {
        const string script = "listen('click', 'b h# h document');";
        var button = Tree("<button id=\"b\"><slot id=\"s\"></slot></button>");

        using (var page = new ComponentPage($"<x-c id=\"h\">{button}<i id=\"i\">x</i></x-c>", "h 0,0,100,50 i 10,10,20,20", script))
            Assert.Equal("click b:i, click h#:i, click h:i, click document:i, h>b", page.Click(20, 20).Ask("focused()"));

        using (var page = new ComponentPage($"<x-c id=\"h\">{button}Text</x-c>", "h 0,0,40,20", script))
            Assert.Equal("click b:s, click h#:s, click h:h, click document:h, h>b", page.Click(10, 10).Ask("focused()"));
    }

    /// <summary>
    /// A component without a slot shows nothing of what is written in it, and that is not hit. What is hit is what is on
    /// top where the pointer is: neither what a box around it cuts off, nor what something else covers.
    /// </summary>
    [Fact]
    public void WhatIsNotSeenIsNotHit()
    {
        const string script = "listen('click', 'document'); document.addEventListener('click', function (e) { note(nameOf(e.composedPath()[0])); });";

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree("<b id=\"b\">x</b>")}<i id=\"i\">x</i></x-c>", "h 0,0,100,50 b 0,0,50,50 i 50,0,50,50", script))
            Assert.Equal("click document:h, h", page.Click(60, 10).Notes());

        using (var page = new ComponentPage(
            $"<p id=\"p\">x</p><x-c id=\"h\" style=\"display: block; position: absolute; overflow: hidden\">{Tree("<b id=\"b\" style=\"position: absolute\">x</b>")}</x-c>",
            "p 0,0,200,200 h 0,0,100,50 b 0,0,100,100", script))
        {
            Assert.Equal("click document:h, b", page.Click(10, 10).Notes());
            Assert.Equal("click document:p, p", page.Click(10, 80).Notes());
        }

        using (var page = new ComponentPage(
            $"<x-c id=\"h\" style=\"z-index: 1\">{Tree("<b id=\"b\" style=\"z-index: 5\">x</b><b id=\"c\" style=\"z-index: 4\">x</b>")}</x-c>" +
            "<p id=\"p\" style=\"z-index: 2\">x</p>",
            "h 0,0,100,50 b 0,0,50,50 c 25,0,50,50 p 0,0,10,50", script))
        {
            Assert.Equal("click document:p, p", page.Click(5, 5).Notes());
            Assert.Equal("click document:h, b", page.Click(30, 5).Notes());
            Assert.Equal("click document:h, c", page.Click(60, 5).Notes());
        }

        using (var page = new ComponentPage($"<p id=\"p\">x</p><x-c id=\"h\" inert>{Tree("<b id=\"b\">x</b>")}</x-c>", "p 0,0,200,200 h 0,0,100,50 b 0,0,50,50", script))
            Assert.Equal("click document:p, p", page.Click(10, 10).Notes());
    }

    /// <summary>A component that is moved takes what is in it along: that is hit where it is drawn, and says it is there.</summary>
    [Fact]
    public void WhatIsInATransformedComponentIsHitWhereItIsDrawn()
    {
        using var page = new ComponentPage(
            $"<x-c id=\"h\" style=\"display: block; transform: translate(200px, 100px)\">{Tree("<div id=\"d\" style=\"transform: translate(0, 50px)\"><button id=\"b\">x</button></div>")}</x-c>",
            "h 0,0,100,50 d 0,0,100,50 b 0,0,50,50",
            "document.addEventListener('click', function (e) { note(nameOf(e.composedPath()[0])); });" +
            "function where(id) { var r = $(id).getBoundingClientRect(); return [r.left, r.top, r.width, r.height].join(' '); }");

        Assert.Equal("200 100 100 50, 200 150 50 50", page.Do("note(where('h'))").Ask("where('b')"));
        Assert.Equal("b", page.Click(210, 160).Notes());
        Assert.Equal("h", page.Click(210, 110).Notes());
        Assert.Equal("html", page.Click(10, 10).Notes());
    }

    /// <summary>In a component that is zoomed a part measures what it does in anything else that is.</summary>
    [Fact]
    public void WhatIsInAZoomedComponentMeasuresTheSame()
    {
        const string zoom = "style=\"display: block; zoom: 2\"";
        using var page = new ComponentPage(
            $"<x-c id=\"h\" {zoom}>{Tree("<b id=\"b\" style=\"display: block\">x</b>")}</x-c><div id=\"d\" {zoom}><b id=\"p\" style=\"display: block\">x</b></div>",
            "h 0,0,200,100 b 0,0,100,50 d 0,200,200,100 p 0,200,100,50",
            "function size(id) { return [$(id).offsetWidth, $(id).offsetHeight, $(id).getBoundingClientRect().width].join(' '); }");

        Assert.Equal(page.Ask("size('p')"), page.Ask("size('b')"));
        Assert.NotEqual("100 50 100", page.Ask("size('b')"));
    }

    /// <summary><c>elementFromPoint</c> of the document tells the component, and that of a shadow root what is in it.</summary>
    [Fact]
    public void ElementsFromPointAreThoseTheAskerKnows()
    {
        using var page = new ComponentPage(
            $"<x-c id=\"h\">{Tree($"<x-d id=\"g\">{Tree("<button id=\"b\">x</button>")}</x-d>")}</x-c><p id=\"p\">x</p>",
            "h 0,0,300,50 g 0,0,100,50 b 0,0,50,50 p 0,0,20,20",
            "function at(x, y) { return [document, $('h').shadowRoot, $('g').shadowRoot].map(function (root) {" +
            " return nameOf(root.elementFromPoint(x, y)) + '=' + root.elementsFromPoint(x, y).map(nameOf).join('<'); }).join(' '); }");

        Assert.Equal("h=h<html g=g<h<html b=b<g<h<html", page.Ask("at(30, 10)"));
        Assert.Equal("p=p<h<html p=p<g<h<html p=p<b<g<h<html", page.Ask("at(10, 10)"));
        Assert.Equal("h=h<html h=h<html h=h<html", page.Ask("at(200, 10)"));
        Assert.Equal("nothing= nothing= nothing=", page.Ask("at(-5, 10)"));
    }

    /// <summary>
    /// A modal dialog in a component blocks the page, and what is in it can be used. So can what is shown in a
    /// slot of the dialog, which is written in the component and not in the dialog.
    /// </summary>
    [Fact]
    public void AModalDialogInAComponentCanBeUsed()
    {
        const string script = "listen('click', 'document'); document.addEventListener('click', function (e) { note(nameOf(e.composedPath()[0])); });";

        using (var page = new ComponentPage($"<button id=\"p\">x</button><x-c id=\"h\">{Tree("<dialog id=\"d\"><button id=\"b\">x</button></dialog>")}</x-c>",
            "p 0,200,100,50 h 0,0,300,50 d 100,100,100,100 b 100,100,50,50", script))
        {
            page.Do("$('d').showModal()");
            Assert.Equal("click document:h, b", page.Click(110, 110).Notes());
            Assert.Equal("click document:h, d", page.Click(10, 210).Notes());
            page.Do("$('d').close()");
            Assert.Equal("click document:p, p", page.Click(10, 210).Notes());
        }

        using (var page = new ComponentPage($"<button id=\"p\">x</button><x-c id=\"h\">{Tree("<dialog id=\"d\"><slot></slot></dialog>")}<button id=\"b\">x</button></x-c>",
            "p 0,200,100,50 h 0,0,300,50 b 100,100,50,50", script))
        {
            page.Do("$('d').showModal()");
            Assert.Equal("click document:b, b", page.Click(110, 110).Notes());
            Assert.Equal("click document:h, d", page.Click(10, 210).Notes());
            Assert.Equal("h", page.Ask("nameOf(document.elementFromPoint(10, 210))"));
        }
    }

    /// <summary>
    /// A slot that comes later changes what of a component is shown, and so what is clicked, and so does one that
    /// goes. A modal dialog that is shown in the slot stays one while the slot is gone: it is still in the page.
    /// </summary>
    [Fact]
    public void SlotsComeAndGo()
    {
        const string script = "document.addEventListener('click', function (e) { note(nameOf(e.composedPath()[0])); });" +
            "function slot() { var s = document.createElement('slot'); s.id = 's'; $('h').shadowRoot.append(s); }";

        using (var page = new ComponentPage($"<x-c id=\"h\">{Tree("<button id=\"b\">x</button>")}<button id=\"i\">x</button></x-c>", "h 0,0,100,50 b 0,0,100,50 i 0,0,50,50", script))
        {
            Assert.Equal("b", page.Click(10, 10).Notes());
            Assert.Equal("i", page.Do("slot()").Click(10, 10).Notes());
            Assert.Equal("b", page.Do("$('s').remove()").Click(10, 10).Notes());
        }

        using (var page = new ComponentPage(
            "<button id=\"o\">x</button><x-c id=\"h\"><dialog id=\"d\"><button id=\"i\">x</button></dialog></x-c>",
            "o 0,200,100,50 d 100,100,100,100 i 100,100,50,50",
            script + "$('h').attachShadow({ mode: 'open' }).innerHTML = '<div id=\"w\"><slot></slot></div>';"))
        {
            Assert.Equal("d", page.Do("$('d').showModal()").Click(10, 210).Notes());
            Assert.Equal("true", page.Do("$('w').remove()").Ask("$('d').matches(':modal')"));
            Assert.Equal("d, i", page.Do("slot()").Click(10, 210).Click(110, 110).Notes());
            Assert.Equal("o", page.Do("$('h').remove()").Click(10, 210).Notes());
        }
    }

    /// <summary>What is fullscreen in a component is above the page, whatever the page has there.</summary>
    [Fact]
    public void AFullscreenPartOfAComponentIsOnTop()
    {
        using var page = new ComponentPage(
            $"<x-c id=\"h\">{Tree("<button id=\"b\">x</button>")}</x-c><p id=\"p\" style=\"z-index: 9\">x</p>", "h 0,0,100,50 b 0,0,100,50 p 0,0,50,50",
            "document.addEventListener('click', function (e) { note(nameOf(e.composedPath()[0])); });" +
            "$('b').addEventListener('click', function () { $('b').requestFullscreen(); });");

        Assert.Equal("p, b, b", page.Click(10, 10).Click(70, 10).Click(10, 10).Notes());
    }

    /// <summary>
    /// A press in a component that is in an open popover does not close it, and one outside does. A button opens
    /// the popover with the id in its own tree.
    /// </summary>
    [Fact]
    public void PopoversKnowTheirComponents()
    {
        const string script = "function open(id) { return $(id).matches(':popover-open'); }";

        using (var page = new ComponentPage(
            $"<p id=\"o\">x</p><div popover id=\"p\"><x-c id=\"h\">{Tree("<b id=\"b\">x</b>")}</x-c></div>", "o 0,200,100,50 p 0,0,300,100 h 0,0,300,50 b 0,0,50,50", script))
        {
            Assert.Equal("true", page.Do("$('p').showPopover()").Click(10, 10).Ask("open('p')"));
            Assert.Equal("false", page.Click(10, 210).Ask("open('p')"));
        }

        // Pressed on an icon in it, the button that opened the popover closes it, and does not open it again.
        using (var page = new ComponentPage(
            $"<button id=\"b\" popovertarget=\"p\"><x-i id=\"h\">{Tree("<b id=\"i\">x</b>")}</x-i></button><div popover id=\"p\">x</div>",
            "b 0,0,50,50 h 0,0,30,30 i 0,0,30,30 p 100,100,50,50", script))
        {
            Assert.Equal("true", page.Click(10, 10).Ask("open('p')"));
            Assert.Equal("false", page.Click(10, 10).Ask("open('p')"));
        }

        using (var page = new ComponentPage(
            $"<div popover id=\"p\">x</div><x-c id=\"h\">{Tree("<button id=\"b\" popovertarget=\"q\"><i id=\"i\">x</i></button><button id=\"c\" popovertarget=\"p\">x</button><div popover id=\"q\">x</div>")}</x-c>",
            "h 0,0,300,50 b 0,0,50,50 i 0,0,20,20 c 60,0,50,50 q 100,100,50,50", script))
        {
            Assert.Equal("true", page.Click(10, 10).Ask("open('q')"));
            Assert.Equal("false", page.Click(10, 10).Ask("open('q')"));
            Assert.Equal("false", page.Click(70, 10).Ask("open('p')"));
        }
    }

    /// <summary>
    /// A script's click activates what it comes by: from an icon in a button the button, when it is composed, and
    /// nothing outside of the component when it is not. One that does not bubble activates its target alone.
    /// </summary>
    [Fact]
    public void AScriptsClickActivatesWhatItComesBy()
    {
        using var page = new ComponentPage(
            $"<form id=\"f\"><button id=\"b\"><x-i id=\"h\">{Tree("<i id=\"i\">x</i>")}</x-i><u id=\"u\">x</u></button></form>",
            script: Submits + "function send(id, options) { $(id).dispatchEvent(new MouseEvent('click', options)); }");

        Assert.Equal("submit f by b", page.Do("$('i').click()").Notes());
        Assert.Equal("submit f by b", page.Do("send('i', { bubbles: true, composed: true })").Notes());
        Assert.Equal(string.Empty, page.Do("send('i', { bubbles: true })").Notes());
        Assert.Equal(string.Empty, page.Do("send('u', { composed: true })").Notes());
        Assert.Equal("submit f by b", page.Do("send('u', { bubbles: true })").Notes());
        Assert.Equal("submit f by b", page.Do("send('b', {})").Notes());
    }

    /// <summary>A part of a component that captures the pointer gets what follows wherever it goes, and the page hears of it at the component.</summary>
    [Fact]
    public void APartOfAComponentCapturesThePointer()
    {
        using var page = new ComponentPage(Button + "<p id=\"p\">x</p>", ButtonBoxes + " p 0,200,100,50",
            "$('b').addEventListener('pointerdown', function (e) { $('b').setPointerCapture(e.pointerId); });" +
            "listen('gotpointercapture pointermove lostpointercapture click', 'b document');" +
            "document.addEventListener('gotpointercapture', function (e) { note(e.composed); });");

        page.Move(20, 20).Press(20, 20).Notes();
        Assert.Equal(
            "gotpointercapture b:b, gotpointercapture document:h, true, pointermove b:b, pointermove document:h, " +
            "lostpointercapture b:b, lostpointercapture document:h, click b:b, click document:h",
            page.Move(10, 210).Release(10, 210).Notes());
    }
}
