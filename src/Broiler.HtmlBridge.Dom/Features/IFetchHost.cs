using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>
/// The narrow bridge service the <see cref="FetchBinding"/> feature module needs.
/// Networking is otherwise self-contained — host I/O
/// goes through the injected <see cref="Broiler.HtmlBridge.Dom.Runtime.ResourceLoader"/> — so the
/// bridge couplings are the current page URL (the base for a relative <c>Response.redirect</c>
/// target), the realm the surface is installed into, and the three objects a fetch body is made of
/// that other modules own. Exposed as named members implemented explicitly on <see cref="DomBridge"/>
/// so the public surface is unchanged.
/// </summary>
/// <remarks>
/// The contract names no engine type: every JavaScript value it carries is a <see cref="JsValue"/>
/// and the realm is an <see cref="IJsRealm"/>. No member of the bridge side, <c>DomBridge/Hosts.Window.cs</c>,
/// converts: the streams module is typed in <see cref="JsValue"/> wherever it carries a JavaScript value,
/// and the wrapper-to-node lookup takes a handle.
/// <para>
/// The realm is read through the host rather than captured at construction because the bridge builds
/// this module in its constructor and adopts its realm only when a document is attached.
/// </para>
/// </remarks>
internal interface IFetchHost : IRealmHost
{
    /// <summary>
    /// The document a script's <c>fetch()</c>, <c>XMLHttpRequest</c> or <c>sendBeacon</c> is sent
    /// for: the request's client, whose origin, site and cookies the transport uses. It is the frame
    /// document whose script is running when the bridge can tell — a frame's scripts, timers and
    /// message handlers run under that frame's window context — and the top document otherwise.
    /// </summary>
    /// <remarks>
    /// Read from trusted bridge state at the moment of the call, never from anything the page can
    /// set: every document shares one realm, so the window-context switch is the only witness to
    /// which document is asking. Completions restore that context through
    /// <see cref="CaptureFetchCompletion"/>; frame promise jobs retain their window's context.
    /// </remarks>
    Broiler.Net.Http.DocumentRequestContext FetchClient { get; }

    /// <summary>Captures the caller's window and document identity for a later completion.
    /// Invoke only on the realm's owning thread.</summary>
    Action<Action> CaptureFetchCompletion();

    /// <summary>
    /// Where the records of the fetches this binding sends go: the Resource Timing of the document each
    /// was sent for (<see cref="FetchClient"/> at the time of the call).
    /// </summary>
    IResourceTimingSink ResourceTimings { get; }

    /// <summary>
    /// The base URL a relative request URL, and that of <c>Response.redirect()</c>, resolves against, for the
    /// same document as <see cref="FetchClient"/>: the frame's base URL for a frame's script, the page's otherwise.
    /// </summary>
    string FetchBaseUrl { get; }

    /// <summary>
    /// The bytes and type of a <c>Blob</c>, or <see langword="null"/> when <paramref name="candidate"/>
    /// is not one — what a <c>sendBeacon</c> body and its <c>Content-Type</c> are extracted from.
    /// </summary>
    (byte[] Bytes, string Type)? BlobContentOf(JsValue candidate);

    /// <summary>
    /// A real <c>Blob</c> over <paramref name="bytes"/>, for <c>response.blob()</c>. The interface
    /// belongs to <c>BlobBinding</c>, not here — this seam exists so the fetch path hands back the
    /// same object a page's own <c>new Blob(...)</c> produces rather than a look-alike.
    /// </summary>
    JsValue CreateBlob(byte[] bytes, string contentType);

    /// <summary>
    /// <c>new FormData(form, submitter)</c> for a <c>&lt;form&gt;</c> wrapper (HTML "constructing the entry
    /// list"): the form's entries, with the submitter's when one is given, in a <c>FormData</c> the
    /// form's <c>formdata</c> listeners have seen and may have changed; <see cref="JsValue.Missing"/>
    /// when <paramref name="candidate"/> is not a form. <c>new FormData(form)</c> is the shape a page
    /// collects a form's values with, and enumerating the wrapper's own properties — which is what it
    /// did — produced the element's members rather than the form's fields.
    /// </summary>
    JsValue FormDataForForm(JsValue candidate, JsValue submitter);

    /// <summary>
    /// <paramref name="value"/> as a <c>FormData</c> entry's value: a blob as its file, renamed
    /// <paramref name="filename"/> when one is given, anything else as a string.
    /// </summary>
    JsValue FormDataEntryValue(IJsRealm realm, JsValue value, string? filename);

    /// <summary>The empty, nameless <c>application/octet-stream</c> file of a file input with nothing chosen.</summary>
    JsValue EmptyEntryFile(IJsRealm realm);

    /// <summary>The name of <paramref name="value"/>, a file, or <see langword="null"/>.</summary>
    string? FileNameOf(JsValue value);

    /// <summary>
    /// A real <c>ReadableStream</c> over a body's text, for <c>response.body</c> and
    /// <c>request.body</c>. The interface belongs to the streams asset, not here — this seam exists
    /// so a fetch body is the same object <c>blob.stream()</c> and a page's own
    /// <c>new ReadableStream</c> produce, rather than a look-alike.
    /// </summary>
    JsValue StreamOverText(string text);

    /// <summary>
    /// The document that <paramref name="text"/> is as XML, for <c>responseXML</c>, or null for text that is not
    /// well-formed.
    /// </summary>
    JsValue ParseXml(string text);

    /// <summary>
    /// A stream over a body's bytes, reporting the first read or cancel through
    /// <paramref name="onDisturbed"/> — the Body mixin's <c>bodyUsed</c>, which is what makes
    /// <c>text()</c>, <c>json()</c> and <c>clone()</c> refuse a body something has already consumed.
    /// </summary>
    JsValue StreamOverBytesObserved(byte[] bytes, Action onDisturbed);

    /// <summary>Whether a reader holds the given body stream — the Body mixin's "locked" half.</summary>
    bool IsStreamLocked(JsValue stream);

    /// <summary>
    /// A <c>ReadableStream</c> that pulls chunks asynchronously from the network response stream
    /// and reports the first read or cancellation.
    /// </summary>
    JsValue StreamOverNetwork(Func<CancellationToken, Task<byte[]?>> readChunk, Action cancel, Action onDisturbed, Dom.Runtime.BrowserEventLoop eventLoop, Action<Action> inDocument);

    /// <summary>
    /// Reads all chunks from <paramref name="stream"/> to completion and returns a promise for a <c>Uint8Array</c>.
    /// </summary>
    JsValue ReadStreamToBytes(JsValue stream);
}

