using System.Drawing;
using System.Globalization;

using Broiler.HtmlBridge;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page with components on it, a user in front of it, and a note of what its listeners hear.
/// </summary>
/// <remarks>
/// <para>
/// The components are written in the page, with a <c>&lt;template shadowrootmode&gt;</c>
/// (<see cref="Tree"/>), or made by its script. Where an element is, in a shadow tree or not, is declared by its
/// id: it is laid out there with a <c>position: fixed</c>, unless it has a <c>position</c> of its own, and the
/// layout says so (<see cref="DeclaredFrameLayoutView"/>). On a page that is given a size, and so scrolls in its
/// window of 1024 by 768 pixels, it is an <c>absolute</c> one.
/// </para>
/// <para>
/// The page's script finds an element in whichever open tree it is in with <c>$('id')</c>, notes something with
/// <c>note(…)</c>, and has <c>listen('types', 'where')</c> note each event as <c>type where:target</c>, with
/// <c>&lt;related</c> when it has a related target. A shadow root is called by the id of its host and <c>#</c>.
/// <c>at()</c> is where the page is scrolled to, as <c>down</c> or <c>down,across</c>, and <c>at('b')</c> where the
/// box or the frame b is as well, after a slash; <c>hear('types', 'where')</c> notes that with each event.
/// </para>
/// <para>
/// What the tests with these pages expect was measured in Chromium, with a real mouse and real keys over the
/// same page.
/// </para>
/// </remarks>
internal sealed class ComponentPage : IDisposable
{
    private const string PageUrl = "https://example.test/components";

    private const string Helpers =
        // In a listener in a frame, document is that of the frame.
        "var notes = [], closedRoots = [], notedIn = document;" +
        "function trees(root) { var found = [root]; root.querySelectorAll('*').forEach(function (e) { if (e.shadowRoot) found = found.concat(trees(e.shadowRoot)); }); return found; }" +
        "function $(id) { var all = closedRoots.reduce(function (list, root) { return list.concat(trees(root)); }, trees(document));" +
        " for (var i = 0; i < all.length; i++) { var e = all[i].querySelector('[id=\"' + id + '\"]'); if (e) return e; } return null; }" +
        "function nameOf(n) { return n === window ? 'window' : n === document ? 'document' : !n ? 'nothing' : n.nodeType === 11 ? n.host.id + '#' : n.id || n.nodeName.toLowerCase(); }" +
        "function node(name) { return name === 'window' ? window : name === 'document' ? document : name.slice(-1) === '#' ? $(name.slice(0, -1)).shadowRoot : $(name); }" +
        "function note(text) { notes.push(String(text)); notedIn.getElementById('out').textContent = notes.join('\\n'); }" +
        "function listen(types, where, capture) { types.split(' ').forEach(function (type) { where.split(' ').forEach(function (name) {" +
        " node(name).addEventListener(type, function (e) { note(type + ' ' + name + ':' + nameOf(e.target) + (e.relatedTarget ? '<' + nameOf(e.relatedTarget) : '')); }, capture === true); }); }); }" +
        "function at() { return [[scrollX, scrollY]].concat([].map.call(arguments, function (id) { var e = $(id), w = e.contentWindow;" +
        " return w ? [w.scrollX, w.scrollY] : [e.scrollLeft, e.scrollTop]; })).map(function (p) { return p[1] + (p[0] ? ',' + p[0] : ''); }).join('/'); }" +
        "function hear(types, where) { types.split(' ').forEach(function (type) { where.split(' ').forEach(function (name) {" +
        " node(name).addEventListener(type, function () { note(type + ' ' + name + ' ' + at()); }); }); }); }" +
        "function place(boxes, position) { function inside(id) { return boxes.filter(function (box) { return box[0] === id || box[0] === id + ':inside'; }).pop(); }" +
        " boxes.forEach(function (box) { var e = $(box[0]); if (!e) return; e.setAttribute('style'," +
        " 'position: ' + position + '; left: ' + box[1] + 'px; top: ' + box[2] + 'px; width: ' + box[3] + 'px; height: ' + box[4] + 'px; margin: 0; padding: 0; border: ' + (inside(box[0])[1] - box[1]) + 'px solid; box-sizing: border-box; ' + (e.getAttribute('style') || ''));" +
        // An absolute box is declared from the page, and placed from the one it is in.
        " var around = position === 'absolute' && e.offsetParent && inside(e.offsetParent.id); if (around) { e.style.left = box[1] - around[1] + 'px'; e.style.top = box[2] - around[2] + 'px'; } }); }" +
        "function focused() { var e = document.activeElement, path = nameOf(e); while (e && e.shadowRoot && e.shadowRoot.activeElement) { e = e.shadowRoot.activeElement; path += '>' + nameOf(e); } return path; }";

    private readonly InteractiveSession _session;
    private int _read;
    private int _buttons;

    /// <param name="body">The page's body.</param>
    /// <param name="boxes">Where its elements are: <c>id left,top,width,height</c>, separated by spaces.</param>
    /// <param name="script">The page's script.</param>
    /// <param name="head">What is in its head.</param>
    /// <param name="size">How big the page is, when it is bigger than its window: <c>width,height</c>.</param>
    /// <param name="laidOut">Called with each document that is laid out.</param>
    /// <param name="says">What the layout says of a box besides (<see cref="DeclaredFrameLayoutView.Says"/>).</param>
    /// <param name="doctype">Its doctype. Without one it is in quirks mode.</param>
    /// <param name="byInsets">Whether what is out of the flow is laid out where the markup has its insets (<see cref="InsetLayoutView"/>).</param>
    internal ComponentPage(string body, string boxes = "", string script = "", string head = "", string? size = null,
        Action<Broiler.Dom.DomDocument>? laidOut = null, Func<string, Broiler.Layout.BoxGeometry, Broiler.Layout.BoxGeometry>? says = null,
        string doctype = "<!DOCTYPE html>", bool byInsets = false)
    {
        var declared = Boxes(size is null ? boxes : $"{boxes} root 0,0,{size}");
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () =>
            {
                var asDeclared = new DeclaredFrameLayoutView(declared)
                {
                    LaidOut = document =>
                    {
                        Layouts++;
                        laidOut?.Invoke(document);
                    },
                    Says = says,
                };
                return byInsets ? new InsetLayoutView(asDeclared) : asDeclared;
            },
        }));

        var place = string.Join(",", declared.Where(static box => box.Key != "root").Select(static box =>
            FormattableString.Invariant($"['{box.Key}',{box.Value.X},{box.Value.Y},{box.Value.Width},{box.Value.Height}]")));
        var session = engine.ExecuteInteractive(
            [Helpers, script, $"place([{place}], '{(size is null ? "fixed" : "absolute")}');"], [],
            $"{doctype}<html{(size is null ? "" : " id=\"root\"")}><head>{head}</head><body style=\"margin:0\">{body}<div id=\"out\"></div></body></html>",
            PageUrl);
        Assert.NotNull(session);
        _session = session!;
        _session.SettleLoadWindow();
    }

    /// <summary>A shadow tree, written in the page as the first child of its host.</summary>
    internal static string Tree(string inner, string attributes = "") =>
        $"<template shadowrootmode=\"open\" {attributes}>{inner}</template>";

    /// <summary>What a host asks to know whether to draw the page again.</summary>
    internal long RenderVersion => _session.RenderVersion;

    /// <summary>The page as the renderer is handed it.</summary>
    internal string Rendered => _session.CurrentHtml();

    /// <summary>How often the page has been laid out.</summary>
    internal int Layouts { get; private set; }

    /// <summary>Where the host shows the page, as the page has scrolled itself.</summary>
    internal (double X, double Y) Scrolled => _session.ViewportScroll;

    /// <summary>The text field with the focus, as a host is told of it.</summary>
    internal FocusedTextField? Field => _session.FocusedTextField;

    /// <summary>Gives the page's window another size.</summary>
    internal ComponentPage Resize(int width, int height)
    {
        _session.SetViewport(width, height);
        return this;
    }

    /// <summary>The user scrolls the page, and its host tells it with the next picture. Nothing else is done.</summary>
    internal ComponentPage ScrollByUser(double x, double y)
    {
        _session.ScrollViewportTo(x, y);
        return this;
    }

    /// <summary>What the host was told of the last press, release or move.</summary>
    internal PointerInputResult Result { get; private set; }

    /// <summary>Where the page asked its host to go since this was last asked, or null.</summary>
    internal string? Navigation() => _session.TakePendingNavigation()?.Url;

    internal ComponentPage Move(double x, double y) =>
        Point(new PointerInput(PointerInputKind.Move, x, y) { Buttons = _buttons });

    internal ComponentPage Press(double x, double y, int clicks = 1) =>
        Point(new PointerInput(PointerInputKind.Down, x, y) { Buttons = _buttons = 1, ClickCount = clicks });

    internal ComponentPage Release(double x, double y, int clicks = 1) =>
        Point(new PointerInput(PointerInputKind.Up, x, y) { Buttons = _buttons = 0, ClickCount = clicks });

    internal ComponentPage Click(double x, double y) => Press(x, y).Release(x, y);

    /// <summary>Moves the pointer off the page.</summary>
    internal ComponentPage Leave() => Point(new PointerInput(PointerInputKind.Leave, 0, 0));

    /// <summary>Tells the page that something else may be under the pointer by now, which has not moved.</summary>
    internal ComponentPage Rest(double x, double y) => Point(new PointerInput(PointerInputKind.ContentMoved, x, y));

    /// <summary>Presses a key, with a letter's text.</summary>
    internal ComponentPage Key(string key, bool shift = false)
    {
        var (code, keyCode) = key switch
        {
            "Tab" => ("Tab", 9),
            "Enter" => ("Enter", 13),
            "Escape" => ("Escape", 27),
            " " => ("Space", 32),
            _ => ("Key" + key.ToUpperInvariant(), char.ToUpperInvariant(key[0])),
        };
        _session.DispatchKey(new KeyboardInput(KeyboardInputKind.Down, key, code) { KeyCode = keyCode, ShiftKey = shift });
        if (key.Length == 1 && key != " ")
            _session.DispatchText(new TextInput(key));
        _session.DispatchKey(new KeyboardInput(KeyboardInputKind.Up, key, code) { KeyCode = keyCode, ShiftKey = shift });
        Settle();
        return this;
    }

    /// <summary>What the host was told of the last turn of the wheel.</summary>
    internal WheelInputResult Turned { get; private set; }

    /// <summary>Whether that left the page something to do.</summary>
    internal bool TurnLeftWork { get; private set; }

    /// <summary>
    /// Turns the wheel over a point of the window, by so many pixels across and down, and scrolls the page as its host
    /// does, by what is left to that.
    /// </summary>
    /// <param name="key">The key that is held: <c>Control</c>, <c>Shift</c>, <c>Alt</c> or <c>Meta</c>.</param>
    /// <param name="goesOn">Whether it goes on with the turn before, as one run of the wheel.</param>
    internal ComponentPage Wheel(double x, double y, double deltaX, double deltaY, string key = "", bool goesOn = false)
    {
        var (scrollX, scrollY) = Scrolled;
        Turned = _session.DispatchWheel(new WheelInput(x + scrollX, y + scrollY, deltaX, deltaY)
        {
            ScrollX = scrollX,
            ScrollY = scrollY,
            Continues = goesOn,
            CtrlKey = key == "Control",
            ShiftKey = key == "Shift",
            AltKey = key == "Alt",
            MetaKey = key == "Meta",
        });
        TurnLeftWork = _session.HasWorkDueInLoadWindow;
        if (Turned is not { PageDeltaX: 0, PageDeltaY: 0 })
            _session.ScrollViewportTo(Math.Max(0, scrollX + Turned.PageDeltaX), Math.Max(0, scrollY + Turned.PageDeltaY));
        Settle();
        return this;
    }

    /// <summary>Runs a script in the page.</summary>
    internal ComponentPage Do(string script)
    {
        _session.RunJavaScriptUrl("javascript:void((function () { " + Uri.EscapeDataString(script) + " })())");
        Settle();
        return this;
    }

    /// <summary>What the page noted since this was last asked, separated by commas.</summary>
    internal string Notes()
    {
        var all = PageProbe.OutOf(_session.CurrentHtml(), decode: true).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var next = string.Join(", ", all.Skip(_read));
        _read = all.Length;
        return next;
    }

    /// <summary>Has the page note <paramref name="expression"/>, and answers what it noted since it was last asked.</summary>
    internal string Ask(string expression) => Do($"note({expression});").Notes();

    public void Dispose() => _session.Dispose();

    private ComponentPage Point(PointerInput input)
    {
        Result = _session.DispatchPointer(input with { ScrollX = Scrolled.X, ScrollY = Scrolled.Y });
        Settle();
        return this;
    }

    // What the input left to do -- a toggle event, a script to run -- is done before the user does the next thing.
    private void Settle()
    {
        for (var i = 0; i < 100 && _session.HasWorkDueInLoadWindow; i++)
            _session.Step();
    }

    /// <summary>The boxes <paramref name="declared"/> as <c>id left,top,width,height</c>, separated by spaces.</summary>
    internal static Dictionary<string, RectangleF> Boxes(string declared)
    {
        var parts = declared.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var boxes = new Dictionary<string, RectangleF>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var box = Array.ConvertAll(parts[i + 1].Split(','), static number => float.Parse(number, CultureInfo.InvariantCulture));
            boxes[parts[i]] = new RectangleF(box[0], box[1], box[2], box[3]);
        }

        return boxes;
    }
}
