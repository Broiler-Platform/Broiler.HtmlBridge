namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// The custom elements in a copy that <c>cloneNode</c> or <c>importNode</c> makes. Both are upgraded before the
/// call returns (DOM §4.4 "clone a node" creates each with an upgrade reaction pending, and both methods run
/// reactions), so script can use a component's own members on a copy that is in no document yet.
/// </summary>
public class ClonedCustomElementTests
{
    private const string Page = """
        <!DOCTYPE html><html><body><div id="out"></div><div id="host"></div>
        <template id="t"><section><x-cloned a="1"><x-cloned></x-cloned></x-cloned></section></template>
        </body></html>
        """;

    /// <summary>Defines <c>x-cloned</c>, whose reactions go to <c>log</c>, and runs <paramref name="action"/>.</summary>
    private static string Run(string action) => PageProbe.OutOf(PageProbe.Render([PageProbe.Probe($$"""
        (function () {
          var log = [];
          customElements.define('x-cloned', class extends HTMLElement {
            static get observedAttributes() { return ['a']; }
            constructor() { super(); this.made = true; log.push('ctor'); }
            hello() { return 'hello'; }
            attributeChangedCallback(name, before, after) { log.push(name + '=' + after); }
            connectedCallback() { log.push('connected'); }
            disconnectedCallback() { log.push('disconnected'); }
          });
          var template = document.getElementById('t');
          var host = document.getElementById('host');
          {{action}}
        })()
        """)], Page, "https://example.com/index.html"));

    [Fact]
    public void ImportedTemplateContentHasTheMembersOfItsComponentsAtOnce()
    {
        Assert.Equal("hello,true,hello,true", Run("""
            var copy = document.importNode(template.content, true);
            return Array.from(copy.querySelectorAll('x-cloned'), function (e) { return e.hello() + ',' + e.made; }).join(',');
            """));
    }

    [Theory]
    [InlineData("template.content.querySelector('x-cloned').cloneNode(true)")]
    [InlineData("template.content.querySelector('x-cloned').cloneNode(false)")]
    [InlineData("document.importNode(template.content.querySelector('x-cloned'), true)")]
    [InlineData("document.importNode(template.content.querySelector('x-cloned'), false)")]
    public void TheCopiedElementItselfIsUpgradedToo(string copy)
    {
        Assert.Equal("hello", Run($"return {copy}.hello();"));
    }

    [Fact]
    public void ACopyIsUpgradedOnceAndConnectedOnlyWhenItIsInserted()
    {
        Assert.Equal("a=1,ctor,ctor|a=1,connected,connected,ctor,ctor", Run("""
            var copy = document.importNode(template.content, true);
            var before = log.slice().sort().join(',');
            host.appendChild(copy);
            return before + '|' + log.slice().sort().join(',');
            """));
    }

    [Fact]
    public void CopyingAComponentTellsTheOriginalNothing()
    {
        Assert.Equal("ctor", Run("""
            var original = document.createElement('x-cloned');
            host.appendChild(original);
            log.length = 0;
            original.cloneNode(true);
            return log.join(',');
            """));
    }
}
