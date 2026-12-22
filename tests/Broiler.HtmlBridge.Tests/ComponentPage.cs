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
/// layout says so (<see cref="DeclaredFrameLayoutView"/>).
/// </para>
/// <para>
/// The page's script finds an element in whichever open tree it is in with <c>$('id')</c>, notes something with
/// <c>note(…)</c>, and has <c>listen('types', 'where')</c> note each event as <c>type where:target</c>, with
/// <c>&lt;related</c> when it has a related target. A shadow root is called by the id of its host and <c>#</c>.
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
        "var notes = [], closedRoots = [];" +
        "function trees(root) { var found = [root]; root.querySelectorAll('*').forEach(function (e) { if (e.shadowRoot) found = found.concat(trees(e.shadowRoot)); }); return found; }" +
        "function $(id) { var all = closedRoots.reduce(function (list, root) { return list.concat(trees(root)); }, trees(document));" +
        " for (var i = 0; i < all.length; i++) { var e = all[i].querySelector('[id=\"' + id + '\"]'); if (e) return e; } return null; }" +
        "function nameOf(n) { return n === window ? 'window' : n === document ? 'document' : !n ? 'nothing' : n.host ? n.host.id + '#' : n.id || n.nodeName.toLowerCase(); }" +
        "function node(name) { return name === 'window' ? window : name === 'document' ? document : name.slice(-1) === '#' ? $(name.slice(0, -1)).shadowRoot : $(name); }" +
        "function note(text) { notes.push(String(text)); document.getElementById('out').textContent = notes.join('\\n'); }" +
        "function listen(types, where, capture) { types.split(' ').forEach(function (type) { where.split(' ').forEach(function (name) {" +
        " node(name).addEventListener(type, function (e) { note(type + ' ' + name + ':' + nameOf(e.target) + (e.relatedTarget ? '<' + nameOf(e.relatedTarget) : '')); }, capture === true); }); }); }" +
        "function place(boxes) { boxes.forEach(function (box) { var e = $(box[0]); if (e) e.setAttribute('style'," +
        " 'position: fixed; left: ' + box[1] + 'px; top: ' + box[2] + 'px; width: ' + box[3] + 'px; height: ' + box[4] + 'px; margin: 0; padding: 0; border: 0; box-sizing: border-box; ' + (e.getAttribute('style') || '')); }); }" +
        "function focused() { var e = document.activeElement, path = nameOf(e); while (e && e.shadowRoot && e.shadowRoot.activeElement) { e = e.shadowRoot.activeElement; path += '>' + nameOf(e); } return path; }";

    private readonly InteractiveSession _session;
    private int _read;
    private int _buttons;

    /// <param name="body">The page's body.</param>
    /// <param name="boxes">Where its elements are: <c>id left,top,width,height</c>, separated by spaces.</param>
    /// <param name="script">The page's script.</param>
    /// <param name="head">What is in its head.</param>
    internal ComponentPage(string body, string boxes = "", string script = "", string head = "")
    {
        var declared = Boxes(boxes);
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions
        {
            LayoutViewFactory = () => new DeclaredFrameLayoutView(declared),
        }));

        var place = string.Join(",", declared.Select(static box =>
            FormattableString.Invariant($"['{box.Key}',{box.Value.X},{box.Value.Y},{box.Value.Width},{box.Value.Height}]")));
        var session = engine.ExecuteInteractive(
            [Helpers, script, $"place([{place}]);"], [],
            $"<!DOCTYPE html><html><head>{head}</head><body style=\"margin:0\">{body}<div id=\"out\"></div></body></html>",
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

    internal ComponentPage Move(double x, double y) =>
        Point(new PointerInput(PointerInputKind.Move, x, y) { Buttons = _buttons });

    internal ComponentPage Press(double x, double y, int clicks = 1) =>
        Point(new PointerInput(PointerInputKind.Down, x, y) { Buttons = _buttons = 1, ClickCount = clicks });

    internal ComponentPage Release(double x, double y, int clicks = 1) =>
        Point(new PointerInput(PointerInputKind.Up, x, y) { Buttons = _buttons = 0, ClickCount = clicks });

    internal ComponentPage Click(double x, double y) => Press(x, y).Release(x, y);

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

    /// <summary>Takes the file picker the page asked for, if it asked for one.</summary>
    internal FilePickRequest? TakePicker() => _session.TakePendingFilePick();

    /// <summary>Answers the picker of a file input: the user chose files with these names in it, or closed it.</summary>
    internal ComponentPage AnswerPicker(int fileInputIndex, params string[] names)
    {
        if (names.Length == 0)
            _session.CancelFilePickByUser(fileInputIndex);
        else
            _session.SetFilesByUser(fileInputIndex, [.. names.Select(static name => new ChosenFile(name, "text/plain", DateTimeOffset.UnixEpoch, [1]))]);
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
        _session.DispatchPointer(input);
        Settle();
        return this;
    }

    // What the input left to do -- a toggle event, a script to run -- is done before the user does the next thing.
    private void Settle()
    {
        for (var i = 0; i < 100 && _session.HasWorkDueInLoadWindow; i++)
            _session.Step();
    }

    private static Dictionary<string, RectangleF> Boxes(string declared)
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
