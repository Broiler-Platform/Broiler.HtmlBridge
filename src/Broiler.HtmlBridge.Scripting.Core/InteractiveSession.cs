using Broiler.HtmlBridge.Dom;
using Broiler.HtmlBridge.Scripting;

namespace Broiler.HtmlBridge;

/// <summary>
/// Holds a live JavaScript realm and DOM bridge, allowing the caller to
/// step through pending timer and <c>requestAnimationFrame</c> callbacks
/// one batch at a time.  This enables interactive/animated rendering where
/// intermediate visual states are displayed instead of jumping straight to
/// the final frame.
/// </summary>
public sealed class InteractiveSession : IDisposable
{
    private readonly PageRealm _page;
    private readonly IDomBridgeRuntime _bridge;
    private bool _disposed;

    /// <summary>
    /// How far onto the virtual clock queued work counts as due: the load window, and the same span
    /// after the last input the user gave the page (<see cref="DispatchPointer"/>).
    /// </summary>
    private double _horizonMs = DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs;

    /// <param name="page">The page's realm, which this session disposes of.</param>
    internal InteractiveSession(PageRealm page, IDomBridgeRuntime bridge)
    {
        _page = page ?? throw new ArgumentNullException(nameof(page));
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    }

    /// <summary>
    /// The page has got something to do from outside, which no step and no input has led to: a graphics card can be used again, for
    /// example. A host that has stopped to step a page with nothing to do goes on with it. This comes on a thread of its own.
    /// </summary>
    public event Action? WorkArrived
    {
        add
        {
            if (_bridge is DomBridge bridge)
                bridge.WorkArrived += value;
        }
        remove
        {
            if (_bridge is DomBridge bridge)
                bridge.WorkArrived -= value;
        }
    }

    /// <summary>
    /// Returns <c>true</c> when there are queued <c>setTimeout</c>,
    /// <c>setInterval</c>, or <c>requestAnimationFrame</c> callbacks
    /// waiting to execute, or network/worker work still in flight.
    /// </summary>
    public bool HasPendingWork => !_disposed && (_bridge.HasPendingTimers ||
        _bridge is Dom.Runtime.IWorkInFlight { HasWorkInFlight: true });

    /// <summary>
    /// Whether the page's scripts have been stopped for good, because one of them did not come to an end. Broiler.VM gives
    /// each task of a page so many instructions; Broiler.JS counts none, and is never stopped.
    /// </summary>
    /// <remarks>
    /// The document stays as it was then, and can be read. Nothing that the user does reaches it any more: every input here answers as
    /// it does where there is nobody to hear it. A host may want to say so, and to offer to load the page again.
    /// </remarks>
    public bool ScriptsStopped => _page.HasEnded;

    /// <summary>
    /// Whether the last <see cref="SettleLoadWindow(Action{Func{string}}?, CancellationToken)"/>
    /// exhausted its iteration budget before settling.
    /// </summary>
    public bool AsyncDrainLimitExhausted { get; private set; }

    /// <summary>
    /// Whether queued work is due within the load window — the same bounded question the
    /// non-interactive drains ask (<c>ScriptEngine.DrainAsyncWork</c>,
    /// <c>CaptureService.DrainAsyncWork</c>), against the same
    /// <see cref="DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs"/> horizon -- or within that
    /// span after the last input the page was given, which opens a window of its own: a click's
    /// handler that animates a spinner or waits on a request schedules its work after the load
    /// window has long closed.
    /// </summary>
    /// <remarks>
    /// This is the predicate a render pump must drive itself on. <see cref="HasPendingWork"/>
    /// answers "are any callbacks queued at all", which on a page holding a <c>setInterval</c> —
    /// google.com among them — is <c>true</c> forever by design: an interval always has a next
    /// tick. A pump that steps while that is true never stops, and since each step runs a callback
    /// batch and re-serialises the document, it does so at whatever a batch happens to cost.
    /// Work scheduled past the horizon is later, not stuck, and the page is loaded without it.
    /// </remarks>
    public bool HasWorkDueInLoadWindow =>
        !_disposed &&
        (_bridge.HasPendingTimersDueBy(_horizonMs) ||
         _bridge is Dom.Runtime.IWorkInFlight { HasWorkInFlight: true });

    /// <summary>
    /// Whether the page has nothing to do now but to draw the next frame of an animation that the host shows
    /// (<see cref="DomBridgeSessionOptions.AnimatesInRealTime"/>). There will always be another one, so to its user such a page is
    /// finished, though the host goes on to step it.
    /// </summary>
    public bool IsOnlyAnimating =>
        !_disposed && _bridge is Dom.Runtime.IWorkInFlight { HasOnlyLiveFrames: true, HasWorkInFlight: false };

    /// <summary>
    /// Delivers a user's pointer input to the page's scripts, as the trusted events a browser fires
    /// for it, and runs the microtasks they queue. Answers whether the scripts were given it and
    /// whether they cancelled what it does by default.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The input is hit-tested against the document's own layout, at the viewport the bridge was
    /// given (<see cref="SetViewport"/>), and followed into a frame. A press is <c>pointerdown</c> and
    /// <c>mousedown</c>, and moves focus; a release is <c>pointerup</c>, <c>mouseup</c> and then
    /// <c>click</c> (with a checkbox's, a radio button's or a label's activation), <c>dblclick</c> after
    /// a double click's second, or <c>auxclick</c> for another button. A link is the host's to follow, by
    /// its box, but for one in an image map, which has none: the page follows that itself, and says so
    /// (<see cref="PointerInputResult.Handled"/>). A move is the boundary events of
    /// what the pointer left and reached, then <c>pointermove</c> and <c>mousemove</c>; a leave, the
    /// boundary events alone. Every one has <c>isTrusted</c> true.
    /// </para>
    /// <para>
    /// What the scripts then schedule is due within <see cref="DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs"/>
    /// of now on the virtual clock, so <see cref="HasWorkDueInLoadWindow"/> answers for it and a host
    /// steps it as it steps the load window. Read the document with <see cref="CurrentHtml"/> after --
    /// for a move, only when <see cref="RenderVersion"/> says it changed -- and the navigation and the file
    /// picker it may have asked for with <see cref="TakePendingNavigation"/> and <see cref="TakePendingFilePick"/>.
    /// </para>
    /// </remarks>
    public PointerInputResult DispatchPointer(PointerInput input) =>
        DispatchToBridge(bridge => bridge.DispatchPointerInput(input));

    /// <summary>
    /// Delivers a user's turn of the mouse wheel over the page: to its scripts, as a trusted <c>wheel</c> event that they
    /// can cancel, and then to the box or the frame under the pointer that has some way left to go, and to what is around
    /// that once it has none. Answers how far the host is to scroll the page itself, when the turn is for that.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The page's own viewport stays the host's to scroll, by <see cref="WheelInputResult.PageDeltaX"/> and
    /// <see cref="WheelInputResult.PageDeltaY"/> and with <see cref="ScrollViewportTo"/> as ever. Both are 0 when it is not
    /// to scroll. Where there is no page to give the turn to, all of it is left to the host.
    /// </para>
    /// <para>
    /// A box or a frame that has scrolled is drawn from a new document: read it with <see cref="CurrentHtml"/> when
    /// <see cref="RenderVersion"/> says so. When all that changed is that what is in it moved,
    /// <see cref="WheelInputResult.Scrolled"/> says by how much, and a host can move that on the screen instead.
    /// </para>
    /// <para>
    /// Its scripts hear <c>scroll</c> and <c>scrollend</c> in a task the host's next steps run, and what the listeners of
    /// <c>wheel</c> scheduled is due then, as after <see cref="DispatchPointer"/>. A page that listens for none of these is
    /// given no task, and so no step.
    /// </para>
    /// </remarks>
    public WheelInputResult DispatchWheel(WheelInput input)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Where nobody hears of it, it is the host's to scroll the page by.
        var unheard = new WheelInputResult(false, false) { PageDeltaX = input.DeltaX, PageDeltaY = input.DeltaY };
        return _bridge is DomBridge bridge ? _page.Do(() => DispatchWheel(bridge, input), unheard) : unheard;
    }

    private WheelInputResult DispatchWheel(DomBridge bridge, WheelInput input)
    {
        WheelInputResult result;
        bool isHeard;
        PageScriptEngine.StartTask(bridge);
        try
        {
            result = bridge.DispatchWheelInput(input, out isHeard);
            var version = bridge.RenderVersion;
            _page.Drain();
            if (bridge.RenderVersion != version)
                result = result with { Scrolled = null };
        }
        finally
        {
            PageScriptEngine.EndTask(bridge);
        }

        if (isHeard)
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
        return result;
    }

    /// <summary>
    /// Delivers a user's press or release of a key to the page's scripts, as a browser delivers it.
    /// Answers whether they were given it, whether they cancelled what it does by default, and whether
    /// the page acted on it itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The key goes to the focused element -- or the focused document's body -- as <c>keydown</c> or
    /// <c>keyup</c>, and the page does what the key does by default: Tab and Shift+Tab move focus
    /// through the page and its frames, Enter follows a focused link, clicks a focused button and
    /// submits a text field's form, Space clicks a focused button, checkbox or radio button when it
    /// comes up. A host performs its own default actions -- scrolling, its shortcuts -- only for a key
    /// that was neither cancelled nor <see cref="KeyboardInputResult.Handled"/>.
    /// </para>
    /// <para>
    /// The characters a press types follow it with <see cref="DispatchText"/>; a host's editor's other
    /// changes to a field with <see cref="DispatchEdit"/>. Read the document after, as for
    /// <see cref="DispatchPointer"/>, and the navigation or the file picker the key may have asked for.
    /// </para>
    /// </remarks>
    public KeyboardInputResult DispatchKey(KeyboardInput input) =>
        DispatchToBridge(bridge => bridge.DispatchKeyboardInput(input));

    /// <summary>
    /// Delivers the characters a key press typed: a <c>keypress</c> for each, and in a focused text
    /// field the edit, with <c>beforeinput</c> and <c>input</c>. A host whose editor has taken the text
    /// in says what the field now holds (<see cref="TextInput.EditedValue"/>), and undoes it when the
    /// page cancelled it.
    /// </summary>
    public KeyboardInputResult DispatchText(TextInput input) =>
        DispatchToBridge(bridge => bridge.DispatchTextInput(input));

    /// <summary>
    /// Delivers a change the host's editor made to the focused text field -- a deletion, a paste --
    /// as <c>beforeinput</c> and <c>input</c>, after which the page holds the value the field shows.
    /// The host undoes it when the page cancelled it.
    /// </summary>
    public KeyboardInputResult DispatchEdit(FieldEdit edit) =>
        DispatchToBridge(bridge => bridge.DispatchFieldEdit(edit));

    /// <summary>
    /// The text field that has focus, where it is and what it holds, for a host that edits it with an
    /// editor of its own; <see langword="null"/> when focus is on anything else.
    /// </summary>
    public FocusedTextField? FocusedTextField =>
        _disposed || _bridge is not DomBridge bridge ? null : _page.Do(bridge.GetFocusedTextField, null);

    /// <summary>
    /// A number that changes whenever the page's focus moves, so that a host following focus with an
    /// editor of its own asks for <see cref="FocusedTextField"/>, which lays the page out, only then.
    /// </summary>
    public long FocusVersion => _disposed || _bridge is not DomBridge bridge ? 0 : bridge.FocusVersion;

    /// <summary>
    /// Delivers the selection the host's editor holds in the focused text field after the user changed
    /// it: the page's <c>selectionStart</c>, <c>selectionEnd</c> and <c>selectionDirection</c> follow, a
    /// trusted <c>select</c> fires when it selects something new, and a <c>selectionchange</c> follows.
    /// </summary>
    public KeyboardInputResult DispatchSelection(FieldSelectionInput input) =>
        DispatchToBridge(bridge => bridge.DispatchFieldSelection(input));

    /// <summary>
    /// Delivers a step of an input method's composition in the focused text field: <c>compositionstart</c>,
    /// <c>compositionupdate</c> and <c>compositionend</c>, with the field holding the text being composed
    /// through <c>beforeinput</c> and <c>input</c> of type <c>insertCompositionText</c>. Keys pressed while
    /// composing have <c>isComposing</c>.
    /// </summary>
    public KeyboardInputResult DispatchComposition(CompositionInput input) =>
        DispatchToBridge(bridge => bridge.DispatchComposition(input));

    /// <summary>
    /// A number that changes whenever a script changes a text field's value or selection, so that a host
    /// editing the focused field with an editor of its own reads <see cref="FocusedTextField"/> again and
    /// follows what the page did to it -- a mask that reformatted the value, a caret put back.
    /// </summary>
    public long FieldVersion => _disposed || _bridge is not DomBridge bridge ? 0 : bridge.FieldVersion;

    /// <summary>
    /// Moves the page to a fragment of itself, as following a link into the page does: the page's
    /// <c>location</c> moves to <paramref name="url"/>, the element its fragment names becomes the page's
    /// <c>:target</c>, and when the fragment changed <c>popstate</c> fires at once and <c>hashchange</c> as
    /// a task the host's next steps run. A host calls it for a link
    /// into the page the user followed, and for going back or forward between two such places. Answers
    /// <see langword="false"/>, doing nothing, for a URL that is not the page's own with a fragment.
    /// </summary>
    public bool NavigateToFragment(string url)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var moved = bridge.NavigateToFragment(url);
            _page.Drain();
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return moved;
        }, false);
    }

    /// <summary>
    /// Where the page's viewport is scrolled to, as its <c>window.scrollX</c> and <c>scrollY</c> say. A host
    /// compares it with what it last saw, and follows the page when it scrolled itself -- <c>scrollTo</c>,
    /// <c>scrollIntoView</c>, a fragment navigation, or what got the focus, by a key or a press the host delivered too.
    /// It is in the pixels of the host's view, however the page zooms itself, and below zero across on a page that
    /// runs from right to left, which starts at its right end.
    /// </summary>
    public (double X, double Y) ViewportScroll => _disposed || _bridge is not DomBridge bridge ? (0, 0) : bridge.ViewportScroll;

    /// <summary>
    /// The user scrolled the host's view of the page: the page's viewport goes where the host shows it, and
    /// the page hears <c>scroll</c> as a task the host's next steps run -- nothing of the page's runs in the
    /// call, so a host may make it as it draws. Read <see cref="ViewportScroll"/> back for where it went.
    /// </summary>
    /// <remarks>
    /// The host keeps its view inside what the page can scroll: the position is not clamped again, which
    /// took a layout of the page. A page that listens for neither <c>scroll</c> nor <c>scrollend</c> is given
    /// no task, and so no step: <see cref="HasWorkDueInLoadWindow"/> stays as it was.
    /// </remarks>
    public void ScrollViewportTo(double x, double y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return;

        if (_page.Do(() => bridge.ScrollViewportTo(x, y), false))
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
    }

    /// <summary>
    /// What the page's session history did since the host last asked, oldest first: the entries its
    /// <c>pushState</c>, <c>replaceState</c> and fragment navigations added or replaced, its traversals
    /// among them, and a traversal to another document's entry the host is to make. A host keeping the
    /// window's history applies them to it, so its back and forward go through the page's entries.
    /// </summary>
    public IReadOnlyList<HistoryChange> TakeHistoryChanges() =>
        _disposed || _bridge is not DomBridge bridge ? [] : bridge.TakeHistoryChanges();

    /// <summary>
    /// Tells the page how many entries of the window's history come before and after its own, which
    /// <c>history.length</c> counts and <c>history.back()</c> and <c>forward()</c> may reach.
    /// </summary>
    public void SetSessionHistory(int before, int after)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is DomBridge bridge)
            bridge.SetSessionHistory(before, after);
    }

    /// <summary>
    /// The host's back or forward by <paramref name="delta"/> entries, to one of the page's own: the page
    /// moves to it -- its URL and state -- and hears <c>popstate</c>, and <c>hashchange</c> as a task when
    /// the fragment changed. Answers <see langword="false"/>, doing nothing, for another document's entry,
    /// which the host loads.
    /// </summary>
    public bool TraverseHistory(int delta)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var moved = bridge.TraverseHistory(delta);
            _page.Drain();
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return moved;
        }, false);
    }

    /// <summary>
    /// A link to a <c>javascript:</c> URL the user followed: its script runs in the page, as a task the
    /// host's next steps run, if the page's Content-Security-Policy allows inline script. Answers whether
    /// <paramref name="url"/> was one.
    /// </summary>
    public bool RunJavaScriptUrl(string url)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var queued = bridge.RunJavaScriptUrl(url, frame: null, initiator: null);
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return queued;
        }, false);
    }

    /// <summary>
    /// The user chose the option <paramref name="optionIndex"/> of the page's select
    /// <paramref name="selectIndex"/> -- both counted in tree order -- in a control the host draws for it:
    /// the page's select takes the choice and hears <c>input</c> and <c>change</c>, as a user's. Answers
    /// whether the selection changed.
    /// </summary>
    public bool SelectOptionByUser(int selectIndex, int optionIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var changed = bridge.SelectOptionByUser(selectIndex, optionIndex);
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return changed;
        }, false);
    }

    /// <summary>
    /// The user chose exactly the options <paramref name="optionIndexes"/> of the page's select
    /// <paramref name="selectIndex"/> -- a multiple select's whole selection, counted in tree order -- in a
    /// control the host draws for it: the page's select takes them and hears <c>input</c> and <c>change</c>,
    /// as a user's. Answers whether the selection changed.
    /// </summary>
    public bool SelectOptionsByUser(int selectIndex, IReadOnlyCollection<int> optionIndexes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(optionIndexes);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var changed = bridge.SelectOptionsByUser(selectIndex, optionIndexes);
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return changed;
        }, false);
    }

    /// <summary>
    /// Takes the page's request to show the host's file picker, clearing it, or returns <c>null</c> if it made
    /// none: a click of the user's or a script's reached a file input -- the user's on its label, a script's
    /// <c>click()</c> on one that is not displayed -- or a script called <c>showPicker()</c> on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Ask after every input delivered and every step, as for <see cref="TakePendingNavigation"/>. The request
    /// comes once for a press of the user's, whatever the page's scripts do with it, and never without one, as
    /// Chromium has it. A host answers it with <see cref="SetFilesByUser"/>, or with
    /// <see cref="CancelFilePickByUser"/> when the user chose nothing, by the number the request gives. The page
    /// runs on in between.
    /// </para>
    /// <para>
    /// The click on an input the host draws a control of its own for asks too, unless the page cancelled it, and
    /// so do Enter and Space there. A host that takes the requests shows no picker of its own accord for them.
    /// </para>
    /// </remarks>
    public FilePickRequest? TakePendingFilePick() =>
        _disposed || _bridge is not DomBridge bridge ? null : bridge.TakePendingFilePick();

    /// <summary>
    /// The user chose <paramref name="files"/> in the host's picker for the page's file input
    /// <paramref name="fileInputIndex"/>, counted in tree order among the page's file inputs, or for the one whose
    /// request the host took last, when it gave that number (<see cref="FilePickRequest.FileInputIndex"/>):
    /// <c>input.files</c> lists them, a <c>FormData</c> and the bridge's own submissions carry them, and the input
    /// hears <c>input</c> and <c>change</c>. Answers whether the choice changed what the input held.
    /// </summary>
    public bool SetFilesByUser(int fileInputIndex, IReadOnlyList<ChosenFile> files)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(files);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var changed = bridge.SetFilesByUser(fileInputIndex, files);
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return changed;
        }, false);
    }

    /// <summary>
    /// The user closed the host's picker for the page's file input <paramref name="fileInputIndex"/>, numbered as
    /// for <see cref="SetFilesByUser"/>, without choosing: the input hears <c>cancel</c>. Answers whether there was
    /// such an input to hear it.
    /// </summary>
    public bool CancelFilePickByUser(int fileInputIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return false;

        return _page.Do(() =>
        {
            var heard = bridge.CancelFilePickByUser(fileInputIndex);
            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return heard;
        }, false);
    }

    private T? DispatchToBridge<T>(Func<DomBridge, T> dispatch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is not DomBridge bridge)
            return default;

        return _page.Do(() =>
        {
            // The input and the checkpoint after it are one of the page's tasks.
            T? result;
            PageScriptEngine.StartTask(bridge);
            try
            {
                result = dispatch(bridge);
                _page.Drain();
            }
            finally
            {
                PageScriptEngine.EndTask(bridge);
            }

            _horizonMs = Math.Max(_horizonMs, bridge.VirtualNowMs + DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs);
            return result;
        }, default);
    }

    /// <summary>
    /// A number that changes whenever what the page renders may have: its document or one of its
    /// frames' changed, or the bridge's own state the renderer is handed -- inline styles, form values,
    /// style sheets, what a box or a frame is scrolled to. A host compares it across the input it delivers,
    /// a move above all, to serialize and render the page again only when there is something new to show. The
    /// page's own viewport, which the host scrolls (<see cref="ViewportScroll"/>), does not count.
    /// </summary>
    public long RenderVersion => _disposed || _bridge is not DomBridge bridge ? 0 : bridge.RenderVersion;

    /// <summary>The render version without transient hover, active and focus styling changes.</summary>
    public long RenderContentVersion => _disposed || _bridge is not DomBridge bridge ? 0 : bridge.RenderContentVersion;

    /// <summary>
    /// What the canvases show in the document that this session has given last. The document names them by these numbers, and whoever
    /// draws it needs them as well. To draw on a canvas does not move <see cref="RenderVersion"/>: the document stays as it is, and
    /// the surface has another <see cref="Broiler.Graphics.Rendering.ILiveSurface.ContentVersion"/>.
    /// </summary>
    /// <remarks>
    /// A host that draws the document when the page is gone takes <see cref="CopyCanvasPictures"/> while it is still there.
    /// </remarks>
    public IReadOnlyDictionary<ulong, Broiler.Graphics.Rendering.ILiveSurface> CanvasSurfaces =>
        _bridge is DomBridge bridge ? bridge.CanvasSurfaces : System.Collections.ObjectModel.ReadOnlyDictionary<ulong, Broiler.Graphics.Rendering.ILiveSurface>.Empty;

    /// <summary>The same with the pictures of now, which stay when the page goes on or is closed.</summary>
    public IReadOnlyDictionary<ulong, Broiler.Graphics.Rendering.ILiveSurface> CopyCanvasPictures() =>
        _bridge is DomBridge bridge ? bridge.CopyCanvasPictures() : CanvasSurfaces;

    /// <summary>
    /// Sets the size, in CSS pixels, the page is shown at: what its scripts read as
    /// <c>innerWidth</c> and <c>innerHeight</c>, and what its layout -- and so the hit test of the
    /// next <see cref="DispatchPointer"/> -- is made at. A host calls it when its window is resized.
    /// </summary>
    public void SetViewport(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_bridge is DomBridge bridge && width > 0 && height > 0)
        {
            _page.Do(() =>
            {
                bridge.ViewportWidth = width;
                bridge.ViewportHeight = height;
                return true;
            }, false);
        }
    }

    /// <summary>
    /// Takes the cross-document navigation the page asked for, clearing it, or returns <c>null</c>
    /// if it asked for none.
    /// </summary>
    /// <remarks>
    /// Call this after the load window has settled, not before: a page's decision to leave is often
    /// made by a script that runs on a timer, so asking straight after the synchronous scripts would
    /// miss it. Call it before disposing the session, too — the request lives on the bridge, and
    /// disposal takes the bridge with it.
    /// <para>
    /// It consumes rather than reports, so a caller that asks again later sees only what the page
    /// asked for since — see <c>IDomBridgeRuntime.TakePendingNavigation</c> for the bug that shape
    /// prevents.
    /// </para>
    /// </remarks>
    public NavigationRequest? TakePendingNavigation() => _disposed ? null : _bridge.TakePendingNavigation();

    /// <summary>
    /// Executes one batch of pending timer and animation-frame callbacks,
    /// drains micro-tasks, and returns the serialised DOM HTML reflecting
    /// the current state.  Returns <c>null</c> if no callbacks were
    /// pending (nothing to do).
    /// </summary>
    public string? Step() => RunStep() ? _bridge.SerializeToHtml() : null;

    /// <summary>
    /// As <see cref="Step"/>, without a document. Answers whether there was something to run.
    /// </summary>
    /// <remarks>
    /// For a window that shows an animation: most steps of one that draws on a canvas change nothing in the document. The host makes
    /// one (<see cref="CurrentHtml"/>) if <see cref="RenderVersion"/> has moved, or <see cref="ViewportScroll"/>, which boxes placed by an
    /// anchor follow. Otherwise it paints again what it has, if one of the <see cref="CanvasSurfaces"/> has another picture.
    /// </remarks>
    public bool RunStep()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // A worker is answering the page and nothing is due before the clock would move on: the step
        // waits for the answer rather than run a later timer first, without blocking the caller --
        // the work in flight counts as pending work (HasWorkDueInLoadWindow), so a host keeps asking.
        return _bridge is not Dom.Runtime.IWorkInFlight { HasWorkInFlight: true, HasWorkDueNow: false } && RunTasks();
    }

    /// <summary>
    /// Runs the load window to a fixed point and returns the resulting document, leaving only
    /// work that is genuinely later — the settled page a caller can render once.
    /// </summary>
    /// <remarks>
    /// The same loop as <c>ScriptEngine.DrainAsyncWork</c> and <c>CaptureService.DrainAsyncWork</c>:
    /// microtasks first, then one timer batch, bounded by
    /// <see cref="DomBridgeRuntimeLimits.AsyncDrainVirtualTimeBudgetMs"/> on the virtual clock and
    /// <see cref="DomBridgeRuntimeLimits.AsyncDrainIterationLimit"/> on the iteration count — the
    /// backstop for work that regenerates at the current instant and never lets the clock move.
    /// <para>
    /// It exists so a host can settle a page off the thread it paints on.
    /// <see cref="PageScriptEngine.ExecuteInteractive(IReadOnlyList{string}, IReadOnlyList{string}, string, string?)"/>
    /// drains only microtasks, so every timer a page schedules during load is left for the caller to
    /// step; a host stepping them from its UI thread pays each callback batch there, and one batch of
    /// a heavy page is measured in seconds.
    /// </para>
    /// </remarks>
    public string SettleLoadWindow(CancellationToken cancellationToken = default) =>
        SettleLoadWindow(onIntermediateDocument: null, cancellationToken);

    /// <summary>
    /// As <see cref="SettleLoadWindow(CancellationToken)"/>, reporting the document after every
    /// batch so a host can paint the load window as it runs instead of only its final state.
    /// </summary>
    /// <param name="onIntermediateDocument">
    /// Called after each batch with a thunk that serialises the current document. A settle that
    /// reports nothing is the whole reason a page which animates while loading — Acid3 counting its
    /// score up, one test per <c>setTimeout</c> — arrives on screen already finished: the batches
    /// all ran before the first paint. The document is passed as a thunk rather than a string
    /// because serialising is not free and a host that is still painting the previous frame wants
    /// to skip this one; it pays only for the frames it actually shows.
    /// </param>
    /// <param name="cancellationToken">Stops the settle; the caller's Stop, in a browser.</param>
    /// <remarks>
    /// The callback runs on the settling thread, between batches, so it must not run the page's
    /// script or touch the DOM — read the document it is handed and return.
    /// <para>
    /// A page that animates is never done. If the host goes on with its animation
    /// (<see cref="DomBridgeSessionOptions.AnimatesInRealTime"/>), the page is settled when nothing but that is left.
    /// </para>
    /// </remarks>
    public string SettleLoadWindow(Action<Func<string>>? onIntermediateDocument, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Action? batchAction = onIntermediateDocument != null
            ? () => onIntermediateDocument(_bridge.SerializeToHtml)
            : null;

        AsyncDrainLimitExhausted = _page.Do(
            () => AsyncDrainOperations.DrainUntilSettled(
                _page,
                _bridge,
                batchAction,
                cancellationToken,
                callerName: "InteractiveSession.SettleLoadWindow"),
            AsyncDrainStatus.Settled) == AsyncDrainStatus.Exhausted;

        return _bridge.SerializeToHtml();
    }

    /// <summary>
    /// Executes one pending callback batch and returns the live canonical
    /// document for direct rendering.
    /// </summary>
    public Broiler.Dom.DomDocument? StepDocument()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        return RunTasks() ? _bridge.GetRenderDocument() : null;
    }

    // Runs the tasks that are due next, and the checkpoint after them. Answers whether there were any: they may have ended the
    // page's scripts, and changed the document before that.
    private bool RunTasks() => _page.Do(() =>
    {
        if (!_bridge.FlushTimerStep())
            return false;

        _page.Drain();
        return true;
    }, otherwise: !_page.HasEnded);

    /// <summary>
    /// Serialises the current DOM state without executing any callbacks. Where boxes and frames are scrolled
    /// to is in it, for the renderer to draw them so; the page's own viewport is the host's to scroll
    /// (<see cref="ViewportScroll"/>).
    /// </summary>
    public string CurrentHtml()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _bridge.SerializeToHtml();
    }

    public Broiler.Dom.DomDocument CurrentDocument()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _bridge.GetRenderDocument();
    }

    /// <summary>
    /// Flushes all remaining timers (like the non-interactive path) and
    /// returns the final serialised HTML.
    /// </summary>
    public string Complete()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AsyncDrainLimitExhausted = _page.Do(
            () => AsyncDrainOperations.DrainUntilSettled(
                _page, _bridge, callerName: "InteractiveSession.Complete",
                virtualTimeBudgetMs: double.PositiveInfinity),
            AsyncDrainStatus.Settled) == AsyncDrainStatus.Exhausted;
        return _bridge.SerializeToHtml();
    }

    /// <summary>
    /// Disposes the session's private event-loop/realm lifetime: the DOM bridge
    /// (its timers, listeners, observers and layout view) is torn down first, then the
    /// page's realm. Deterministic and idempotent — a second call is a no-op.
    /// </summary>
    /// <remarks>
    /// The bridge owns the browser event loop; <see cref="DomBridge.Dispose"/> only drops its
    /// borrowed reference to the realm, so the session must dispose the realm itself. Tear the
    /// bridge down before it so any re-entrant teardown still sees a live realm.
    /// <see cref="IDomBridgeRuntime"/> is not itself <see cref="IDisposable"/>, so the concrete
    /// bridge is disposed through a cast (a null-safe no-op for a hypothetical non-disposable runtime).
    /// </remarks>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        (_bridge as IDisposable)?.Dispose();
        _page.Dispose();
    }
}
