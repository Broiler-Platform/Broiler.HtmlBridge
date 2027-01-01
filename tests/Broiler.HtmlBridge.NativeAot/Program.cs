using System.Net;
using System.Runtime.CompilerServices;
using Broiler.HtmlBridge;
using Broiler.HtmlBridge.Logging;
using Broiler.HtmlBridge.Scripting;

// Runs a page that has a bit of everything, and answers 0 when it did what it should.
const string Url = "https://example.test/";
const string Page = """
    <!DOCTYPE html><html><head><style>p { color: red }</style></head><body>
    <p id="p">x</p><iframe id="f" srcdoc="<b>a frame</b>"></iframe><div id="out"></div>
    <script type="module">
    import { answer } from 'data:text/javascript,export const answer = 42;';
    note('module ' + answer + ' of ' + import.meta.url);
    import('data:text/javascript,export default 7;').then(m => note('import() ' + m.default));
    </script></body></html>
    """;
const string Script = """
    var notes = [];
    function note(text) { notes.push(text); document.getElementById('out').textContent = notes.sort().join('\n'); }

    class Store extends EventTarget { set(value) { this.dispatchEvent(new CustomEvent('change', { detail: value })); } }
    var store = new Store();
    store.addEventListener('change', e => note('event ' + e.detail));
    store.set(1);

    note('style ' + getComputedStyle(document.getElementById('p')).color);
    note('frame ' + document.getElementById('f').contentDocument.body.textContent);
    note('text ' + new Intl.NumberFormat('de-DE').format(1234.5) + ' ' + /(?<year>\d+)/.exec('in 2027').groups.year);
    note('eval ' + new Function('a', 'return a * 2')(4));
    (async () => { await null; note('await'); await new Promise(done => setTimeout(done, 5)); note('timer'); })();

    var worker = new Worker('data:text/javascript,' + encodeURIComponent('onmessage = e => postMessage(e.data * 2);'));
    worker.onmessage = e => { note('worker ' + e.data); worker.terminate(); };
    worker.postMessage(21);

    document.getElementById('p').onclick = () => { for (;;); };
    """;
string[] expected =
[
    "await", "eval 8", "event 1", "frame a frame", "import() 7", $"module 42 of {Url}", "style red", "text 1.234,5 2027",
    "timer", "worker 42",
];

RenderLogger.EntryLogged += static entry =>
{
    if (entry.Level >= LogLevel.Warning)
        Console.WriteLine($"[{entry.Level}] {entry.Context}: {entry.Message}");
};

using var session = new VmScriptEngine().ExecuteInteractive([Script], [], Page, Url, ScriptExtractionService.ExtractAll(Page, Url).ModuleRoots)!;
var html = session.SettleLoadWindow();
var start = html.IndexOf("<div id=\"out\">", StringComparison.Ordinal) + "<div id=\"out\">".Length;
var notes = WebUtility.HtmlDecode(html[start..html.IndexOf("</div>", start, StringComparison.Ordinal)]);
Console.WriteLine(notes);

// A script that does not end is the page's trouble and not the application's.
session.RunJavaScriptUrl("javascript:void document.getElementById('p').click()");
session.SettleLoadWindow();
Console.WriteLine($"an endless script stops the page's scripts: {session.ScriptsStopped}");

var isNative = !RuntimeFeature.IsDynamicCodeSupported;
Console.WriteLine($"compiled by Native AOT: {isNative}");
return string.Join('\n', expected) == notes && session.ScriptsStopped && session.CurrentHtml().Contains("a frame", StringComparison.Ordinal) ? 0 : 1;
