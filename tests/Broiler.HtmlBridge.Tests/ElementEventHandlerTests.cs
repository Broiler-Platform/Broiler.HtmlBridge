using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Dom;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The <c>on…</c> handlers of an element: for each event the bridge fires at one, the handler its markup sets
/// (<c>&lt;dialog onclose="…"&gt;</c>) and the one a script sets (<c>dialog.onclose = …</c>) are called, and
/// <c>'onclose' in element</c> answers as Chromium does. The document has the same ones.
/// </summary>
/// <remarks>
/// <para>
/// <b>Fifteen of these events reached no handler.</b> <c>close</c>, <c>beforetoggle</c>, <c>reset</c>,
/// <c>contextmenu</c> and the others were not among the names an element has a handler for, so the markup's
/// was never compiled and the property was a plain one that nothing reads. Only <c>addEventListener</c> heard them.
/// </para>
/// <para>
/// Measured in Chromium 159 on the same elements, with its own events and a real mouse and keyboard. One
/// answer differs on purpose: <c>&lt;div onfullscreenchange="…"&gt;</c> runs here, where Chromium runs the
/// property alone.
/// </para>
/// </remarks>
public class ElementEventHandlerTests
{
    private const string PageUrl = "https://example.test/handlers";

    private static readonly Dictionary<string, System.Drawing.RectangleF> PageBoxes = new()
    {
        ["root"] = new(0, 0, 1024, 768),
        ["t"] = new(10, 10, 100, 50),
        ["tall"] = new(10, 10, 100, 500),
    };

    /// <summary>
    /// What has the bridge fire an event at the element <c>#t</c>, once: its markup, with <c>@</c> where the
    /// handler's attribute goes, and a script or the user's input.
    /// </summary>
    private sealed record Firing(string Markup, string Script = "", Action<InteractiveSession>? Input = null);

    private const string Div = "<div id=\"t\" @>t</div>";
    private const string Dialog = "<dialog id=\"t\" @>t</dialog>";
    private const string Popover = "<div id=\"t\" popover @>t</div>";
    private const string Form = "<form id=\"t\" @></form>";
    private const string Field = "<input id=\"t\" value=\"hello\" @>";
    private const string Scroller = "<div id=\"t\" style=\"overflow: auto; height: 50px\" @><div id=\"tall\">t</div></div>";

    private const string CaptureOnPress = "t.addEventListener('pointerdown', function (e) { t.setPointerCapture(e.pointerId); });";

    /// <summary>Every event the bridge fires at an element, but for those without a property (<see cref="AnEventWithoutAPropertyInChromiumHasNoneHere"/>).</summary>
    private static readonly Dictionary<string, Firing> Events = new()
    {
        ["beforetoggle"] = new(Popover, "t.showPopover();"),
        ["toggle"] = new(Popover, "t.showPopover();"),
        ["cancel"] = new(Dialog, "t.showModal(); t.requestClose();"),
        ["close"] = new(Dialog, "t.show(); t.close();"),
        ["fullscreenchange"] = new(Div, "t.requestFullscreen();"),

        ["submit"] = new(Form, "t.requestSubmit();"),
        ["formdata"] = new(Form, "new FormData(t);"),
        ["reset"] = new(Form, "t.reset();"),
        ["invalid"] = new("<input id=\"t\" required @>", "t.checkValidity();"),
        ["change"] = new("<input id=\"t\" type=\"checkbox\" @>", "t.click();"),

        ["focus"] = new(Field, "t.focus();"),
        ["blur"] = new(Field, "t.focus(); t.blur();"),
        ["selectionchange"] = new(Field, "t.setSelectionRange(1, 3);"),
        ["select"] = new(Field, "t.focus();", static session => session.DispatchSelection(new FieldSelectionInput(1, 4))),
        ["keydown"] = new(Field, "t.focus();", TypeA),
        ["keypress"] = new(Field, "t.focus();", TypeA),
        ["beforeinput"] = new(Field, "t.focus();", TypeA),
        ["input"] = new(Field, "t.focus();", TypeA),
        ["keyup"] = new(Field, "t.focus();", TypeA),

        ["pointerover"] = new(Div, Input: MoveOverAndOff),
        ["pointerenter"] = new(Div, Input: MoveOverAndOff),
        ["pointermove"] = new(Div, Input: MoveOverAndOff),
        ["pointerout"] = new(Div, Input: MoveOverAndOff),
        ["pointerleave"] = new(Div, Input: MoveOverAndOff),
        ["mouseover"] = new(Div, Input: MoveOverAndOff),
        ["mouseenter"] = new(Div, Input: MoveOverAndOff),
        ["mousemove"] = new(Div, Input: MoveOverAndOff),
        ["mouseout"] = new(Div, Input: MoveOverAndOff),
        ["mouseleave"] = new(Div, Input: MoveOverAndOff),
        ["pointerdown"] = new(Div, Input: static session => Click(session)),
        ["mousedown"] = new(Div, Input: static session => Click(session)),
        ["pointerup"] = new(Div, Input: static session => Click(session)),
        ["mouseup"] = new(Div, Input: static session => Click(session)),
        ["click"] = new(Div, Input: static session => Click(session)),
        ["dblclick"] = new(Div, Input: static session => Click(session, clickCount: 2)),
        ["auxclick"] = new(Div, Input: static session => Click(session, button: 1)),
        ["contextmenu"] = new(Div, Input: static session => Click(session, button: 2)),
        ["gotpointercapture"] = new(Div, CaptureOnPress, static session => Click(session)),
        ["lostpointercapture"] = new(Div, CaptureOnPress, static session => Click(session)),
        ["wheel"] = new(Div, Input: static session => session.DispatchWheel(new WheelInput(20, 20, 0, 60))),
        ["mousewheel"] = new(Div, Input: static session => session.DispatchWheel(new WheelInput(20, 20, 0, 60))),

        ["scroll"] = new(Scroller, "t.scrollTop = 20;"),
        ["scrollend"] = new(Scroller, "t.scrollTop = 20;"),
        ["load"] = new("<iframe id=\"t\" srcdoc=\"t\" @></iframe>"),
        ["error"] = new("<img id=\"t\" src=\"\" @>"),
    };

    public static TheoryData<string> EventTypes => [.. Events.Keys];

    private static void TypeA(InteractiveSession session)
    {
        session.DispatchKey(new KeyboardInput(KeyboardInputKind.Down, "a", "KeyA") { KeyCode = 65 });
        session.DispatchText(new TextInput("a"));
        session.DispatchKey(new KeyboardInput(KeyboardInputKind.Up, "a", "KeyA") { KeyCode = 65 });
    }

    private static void ComposeA(InteractiveSession session)
    {
        session.DispatchComposition(new CompositionInput(CompositionInputKind.Update, "a"));
        session.DispatchComposition(new CompositionInput(CompositionInputKind.Commit, "a"));
    }

    private static void MoveOverAndOff(InteractiveSession session)
    {
        session.DispatchPointer(new PointerInput(PointerInputKind.Move, 20, 20));
        session.DispatchPointer(new PointerInput(PointerInputKind.Move, 500, 500));
    }

    private static PointerInputResult Click(InteractiveSession session, int button = 0, int clickCount = 1)
    {
        var buttons = button switch { 1 => 4, 2 => 2, _ => 1 };
        session.DispatchPointer(new PointerInput(PointerInputKind.Down, 20, 20) { Button = button, Buttons = buttons, ClickCount = clickCount });
        return session.DispatchPointer(new PointerInput(PointerInputKind.Up, 20, 20) { Button = button, ClickCount = clickCount });
    }

    private static InteractiveSession Start(string body, string script)
    {
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredFrameLayoutView(PageBoxes),
        }));
        var session = engine.ExecuteInteractive(
            ["var t = document.getElementById('t'), out = document.getElementById('out'), log = [];" +
             "function note(entry) { log.push(entry); out.textContent = log.join('|'); }" + script],
            [], $"<html id=\"root\"><body style=\"margin:0\">{body}<div id=\"out\"></div></body></html>", PageUrl);
        Assert.NotNull(session);
        session!.SettleLoadWindow();
        return session;
    }

    private static string Out(InteractiveSession session) => PageProbe.OutOf(session.SettleLoadWindow(), decode: true);

    /// <summary>
    /// What <paramref name="heardBy"/> notes when the bridge fires <paramref name="type"/>: <c>#t</c>'s
    /// <c>attribute</c>, its <c>property</c> or a <c>listener</c> on it, or the <c>document</c>'s property.
    /// </summary>
    private static string Fire(string type, Firing firing, string heardBy)
    {
        var note = $"note('{heardBy} ' + event.type + ' ' + (this === document ? 'document' : this.id));";
        using var session = Start(
            firing.Markup.Replace("@", heardBy == "attribute" ? $"on{type}=\"{note}\"" : string.Empty),
            heardBy switch
            {
                "property" => $"t.on{type} = function (event) {{ {note} }};",
                "listener" => $"t.addEventListener('{type}', function (event) {{ {note} }});",
                "document" => $"document.on{type} = function (event) {{ {note} }};",
                _ => string.Empty,
            } + firing.Script);
        firing.Input?.Invoke(session);
        return Out(session);
    }

    /// <summary>The handler in an element's markup is called, once, for an event the bridge fires at it.</summary>
    [Theory]
    [MemberData(nameof(EventTypes))]
    public void AnEventCallsTheHandlerInTheMarkup(string type) =>
        Assert.Equal($"attribute {type} t", Fire(type, Events[type], "attribute"));

    /// <summary>So is the one a script gives the element's property.</summary>
    [Theory]
    [MemberData(nameof(EventTypes))]
    public void AnEventCallsTheHandlerAScriptSets(string type) =>
        Assert.Equal($"property {type} t", Fire(type, Events[type], "property"));

    /// <summary>
    /// An SVG element's are called too: <c>onclick</c>, which its wrapper carries, and the others, which it
    /// inherits from <c>SVGElement.prototype</c> and <c>Element.prototype</c>.
    /// </summary>
    [Theory]
    [InlineData("click")]
    [InlineData("contextmenu")]
    [InlineData("fullscreenchange")]
    [InlineData("gotpointercapture")]
    [InlineData("lostpointercapture")]
    [InlineData("mousewheel")]
    [InlineData("wheel")]
    public void AnEventCallsAnSvgElementsHandler(string type)
    {
        var firing = Events[type] with { Markup = "<svg id=\"t\" @></svg>" };

        Assert.Equal($"attribute {type} t", Fire(type, firing, "attribute"));
        Assert.Equal($"property {type} t", Fire(type, firing, "property"));
    }

    /// <summary>
    /// <c>focusin</c> and <c>focusout</c> have an attribute and no property, and a composition's events have
    /// neither, so a script that sets <c>oncompositionend</c> sets a property of its own and hears nothing.
    /// </summary>
    [Theory]
    [InlineData("focusin", true)]
    [InlineData("focusout", true)]
    [InlineData("compositionstart", false)]
    [InlineData("compositionupdate", false)]
    [InlineData("compositionend", false)]
    public void AnEventWithoutAPropertyInChromiumHasNoneHere(string type, bool hasAttribute)
    {
        var firing = type.StartsWith("focus", StringComparison.Ordinal)
            ? new Firing(Field, "t.focus(); t.blur();")
            : new Firing(Field, "t.focus();", ComposeA);

        Assert.Equal($"listener {type} t", Fire(type, firing, "listener"));
        Assert.Equal(hasAttribute ? $"attribute {type} t" : string.Empty, Fire(type, firing, "attribute"));
        Assert.Equal(string.Empty, Fire(type, firing, "property"));
    }

    /// <summary>The document's handler hears the event when it bubbles, with the document as <c>this</c>.</summary>
    [Theory]
    [InlineData("beforeinput")]
    [InlineData("contextmenu")]
    [InlineData("formdata")]
    [InlineData("fullscreenchange")]
    [InlineData("gotpointercapture")]
    [InlineData("lostpointercapture")]
    [InlineData("reset")]
    [InlineData("select")]
    [InlineData("selectionchange")]
    [InlineData("mousewheel")]
    [InlineData("wheel")]
    public void AnEventThatBubblesCallsTheDocumentsHandler(string type) =>
        Assert.Equal($"document {type} document", Fire(type, Events[type], "document"));

    /// <summary>
    /// <c>'onclose' in …</c> for an HTML, an SVG and a MathML element, a document, a frame's, the window and the
    /// interfaces' prototypes, as Chromium answers this same script.
    /// </summary>
    [Fact]
    public void AHandlersNameIsWhereChromiumHasIt()
    {
        using var session = Start("<iframe id=\"f\" srcdoc=\"f\"></iframe>",
            "var places = { div: document.createElement('div'), rect: document.createElementNS('http://www.w3.org/2000/svg', 'rect')," +
            "  mi: document.createElementNS('http://www.w3.org/1998/Math/MathML', 'mi')," +
            "  document: document, frame: document.getElementById('f').contentWindow.document, window: window," +
            "  HTMLElement: HTMLElement.prototype, SVGElement: SVGElement.prototype, Element: Element.prototype }, answers = {};" +
            "'beforeinput beforetoggle cancel close contextmenu formdata gotpointercapture invalid lostpointercapture mousewheel reset select selectionchange wheel '" +
            ".concat('fullscreenchange focusin focusout compositionstart compositionupdate compositionend DOMContentLoaded').split(' ').forEach(function (name) {" +
            "  var where = Object.keys(places).filter(function (place) { return ('on' + name) in places[place]; }).join(' ') || 'nowhere';" +
            "  answers[where] = (answers[where] || where + ':') + ' ' + name; });" +
            "Object.keys(answers).forEach(function (where) { note(answers[where]); });");

        Assert.Equal(
            "div rect mi document frame window HTMLElement SVGElement: beforeinput beforetoggle cancel close contextmenu formdata " +
            "gotpointercapture invalid lostpointercapture mousewheel reset select selectionchange wheel|" +
            "div rect mi document frame HTMLElement SVGElement Element: fullscreenchange|" +
            "nowhere: focusin focusout compositionstart compositionupdate compositionend DOMContentLoaded", Out(session));
    }

    /// <summary>A handler's property is <c>null</c> until it is set, and again once it is set to <c>null</c> or to no function.</summary>
    [Fact]
    public void AHandlersPropertyIsNullUntilItIsSet()
    {
        using var session = Start(string.Empty,
            "'beforeinput beforetoggle cancel close contextmenu formdata fullscreenchange gotpointercapture invalid lostpointercapture mousewheel reset select selectionchange toggle wheel'" +
            ".split(' ').forEach(function (name) {" +
            "  [document.createElement('div'), document.createElementNS('http://www.w3.org/2000/svg', 'rect'), document].forEach(function (target) {" +
            "    var member = 'on' + name, handler = function () {}, seen = [target[member] === null];" +
            "    target[member] = handler; seen.push(target[member] === handler);" +
            "    target[member] = 'text'; seen.push(target[member] === null);" +
            "    target[member] = handler; target[member] = null; seen.push(target[member] === null);" +
            "    if (seen.join() !== 'true,true,true,true') note(name + ' ' + seen.join()); }); }); note('done');");

        Assert.Equal("done", Out(session));
    }

    /// <summary>
    /// A handler that returns <c>false</c> cancels its event, as Chromium has it: the popover stays closed, the
    /// dialog open, the form as it is, and the invalid control without focus.
    /// </summary>
    [Theory]
    [InlineData("beforetoggle", Popover, "t.showPopover(); note('open ' + t.matches(':popover-open'));", "open false", "open true")]
    [InlineData("cancel", Dialog, "t.showModal(); t.requestClose(); note('open ' + t.open);", "open true", "open false")]
    [InlineData("reset", "<form id=\"t\" @><input value=\"a\"></form>",
        "t.elements[0].value = 'b'; t.reset(); note(t.elements[0].value);", "b", "a")]
    [InlineData("invalid", "<form><input id=\"t\" required @></form>",
        "t.form.reportValidity(); note('focused ' + (document.activeElement === t));", "focused false", "focused true")]
    public void AHandlerThatReturnsFalseCancels(string type, string markup, string script, string cancelled, string otherwise)
    {
        using var returnsFalse = Start(markup.Replace("@", $"on{type}=\"return false\""), script);
        using var returnsNothing = Start(markup.Replace("@", $"on{type}=\"void 0\""), script);

        Assert.Equal(cancelled, Out(returnsFalse));
        Assert.Equal(otherwise, Out(returnsNothing));
    }

    /// <summary>
    /// The host learns of it too: a <c>contextmenu</c> handler that returns <c>false</c> -- the element's, or
    /// the document's -- keeps the host's menu away, and a <c>beforeinput</c> one keeps the field as it is.
    /// </summary>
    [Fact]
    public void AHandlerThatReturnsFalseStopsTheHost()
    {
        using var plain = Start(Div.Replace("@", string.Empty), string.Empty);
        using var element = Start(Div.Replace("@", "oncontextmenu=\"return false\""), string.Empty);
        using var document = Start(Div.Replace("@", string.Empty), "document.oncontextmenu = function () { return false; };");
        Assert.False(Click(plain, button: 2).ContextMenuPrevented);
        Assert.True(Click(element, button: 2).ContextMenuPrevented);
        Assert.True(Click(document, button: 2).ContextMenuPrevented);

        using var field = Start(Field.Replace("@", "onbeforeinput=\"return false\""), "t.focus();");
        Assert.True(field.DispatchText(new TextInput("a")).DefaultPrevented);
        Assert.Equal("hello", field.FocusedTextField?.Value);
    }
}
