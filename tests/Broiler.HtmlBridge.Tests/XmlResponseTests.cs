using System.Net;
using System.Text;

using Broiler.HtmlBridge;
using Broiler.Net.Http;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The <c>responseXML</c> of an <c>XMLHttpRequest</c> is the document that an XML response is.
/// </summary>
/// <remarks>
/// It was the body of an HTML document, and the HTML parser read what is in it. That had XML's answer for most up to
/// Broiler.Dom.Html 0.1.0-preview.17. The later ones go by HTML in more: an <c>&lt;item/&gt;</c> takes the next ones in, an
/// <c>image</c> is an <c>img</c>, and a <c>td</c> without a table is none. What is expected here was measured in Chromium,
/// but for what is not well-formed.
/// </remarks>
public class XmlResponseTests
{
    private const string Feed =
        "<?xml version=\"1.0\"?>\n<rss xmlns:m=\"urn:m\"><!-- a feed --><item n=\"1\"/><item n=\"2\"/>" +
        "<image><url>/a.png</url></image><row><td>cell</td></row><m:thumb url=\"/t.png\"/><p>x &amp; <![CDATA[<b>]]><p>y</p></p></rss>";

    private sealed class Site(string body, string type) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent(body, Encoding.UTF8, type) });
    }

    /// <summary>Requests <paramref name="body"/> and answers <paramref name="expression"/>, in which <c>d</c> is the document and <c>all(name)</c> its elements of a name.</summary>
    private static string Ask(string body, string type, string expression, string responseType = "")
    {
        using var network = new BrowserNetworkSession(new() { Handler = new Site(body, type) });
        var engine = new ScriptEngine(new DomBridgeFactory(new DomBridgeSessionOptions { Network = network, Cookies = network }));
        var html = engine.Execute(
            [$"var r = new XMLHttpRequest(); r.open('GET', '/feed'); r.responseType = '{responseType}'; r.onload = function () {{" +
             " var d = r.responseXML; function all(name) { return [].slice.call(d.getElementsByTagName(name)); }" +
             $" document.getElementById('out').textContent = {expression}; }}; r.send();"],
            "<!DOCTYPE html><html><body><div id=\"out\"></div></body></html>", "https://example.test/");
        Assert.NotNull(html);
        return PageProbe.OutOf(html!, decode: true);
    }

    [Theory]
    [InlineData("all('item').map(function (e) { return e.getAttribute('n') + ':' + e.childNodes.length; }).join()", "1:0,2:0")]
    [InlineData("all('item')[0].nextSibling === all('item')[1]", "true")]
    [InlineData("all('image')[0].firstChild.textContent", "/a.png")]
    [InlineData("all('td')[0].parentNode === all('row')[0]", "true")]
    [InlineData("all('m:thumb')[0].getAttribute('url') + all('m:thumb')[0].childNodes.length", "/t.png0")]
    [InlineData("all('p').map(function (e) { return e.textContent; }).join('|')", "x & <b>y|y")]
    [InlineData("all('rss')[0].firstChild.nodeType + ' ' + all('rss')[0].childNodes.length", "8 7")]
    [InlineData("d.documentElement === all('rss')[0] && d.childNodes.length + ' ' + d.body", "1 null")]
    public void TheElementsAreThoseOfTheXml(string expression, string expected)
    {
        Assert.Equal(expected, Ask(Feed, "application/rss+xml", expression));
        Assert.Equal(expected, Ask(Feed, "text/xml", expression, responseType: "document"));
    }

    /// <summary>An XHTML document has its own head and body.</summary>
    [Fact]
    public void AnXhtmlDocumentHasItsBody() =>
        Assert.Equal("html, T, a b", Ask(
            "<!-- x -->\n<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>T</title></head><body><p id=\"a\"/><p id=\"b\">y</p></body></html>",
            "application/xhtml+xml",
            "[d.documentElement.localName, d.title, [].map.call(d.body.children, function (e) { return e.id; }).join(' ')].join(', ')"));

    /// <summary>The response to a request for a document is that document.</summary>
    [Fact]
    public void TheResponseIsTheDocument() =>
        Assert.Equal("true", Ask(Feed, "text/xml", "r.response === d", responseType: "document"));

    /// <summary>HTML is read as HTML, and so is what says that it is XML and is not well-formed. A browser gives no document for that.</summary>
    [Theory]
    [InlineData("<item/><item/>x", "text/html")]
    [InlineData("<item><item>x", "text/xml")]
    public void WhatIsNoXmlIsReadAsHtml(string body, string type) =>
        Assert.Equal("<item><item>x</item></item>", Ask(body, type, "d.body.innerHTML"));
}
