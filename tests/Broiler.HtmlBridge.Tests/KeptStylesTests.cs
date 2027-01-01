using Broiler.CSS;
using Broiler.CSS.Dom;
using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;

namespace Broiler.HtmlBridge.Tests;

/// <summary>Which of its styles the bridge forgets when a style engine says that it has cleared some.</summary>
public class KeptStylesTests
{
    private readonly DocumentStyleContext _context = new();
    private readonly CssStyleEngine _engine = new();
    private readonly DomDocument _document = new();

    [Fact]
    public void OnlyThoseThatTheEngineHasCleared()
    {
        var (a, b) = (Keep(_engine), Keep(_engine));
        _context.OnStylesCleared(_engine, [a]);
        Assert.Equal((false, true), (IsKept(a), IsKept(b)));

        _context.OnStylesCleared(_engine, null);
        Assert.False(IsKept(b));
    }

    [Fact]
    public void NoneForAnEngineThatNoneAreFrom()
    {
        var a = Keep(_engine);
        _context.OnStylesCleared(new CssStyleEngine(), null);
        Assert.True(IsKept(a));
    }

    [Fact]
    public void AllOnceTheEnginesAreGone()
    {
        var a = Keep(_engine);
        _context.ResetEngines();
        Assert.False(IsKept(a));
    }

    [Fact]
    public void AStyleThatAChangeOvertookIsNotKept()
    {
        Action[] changes =
        [
            () => _context.OnStylesCleared(_engine, [_document.CreateElement("p")]),
            () => _context.OnStylesCleared(_engine, null),
            () => _context.InvalidateComputedStyle(),
            () => _context.InvalidateComputedStyle(new HashSet<DomElement>()),
        ];
        foreach (var change in changes)
        {
            var element = _document.CreateElement("p");
            var generation = _context.ComputedPropsGeneration;
            change();
            _context.SetComputedProps(element, [], _engine, generation);
            Assert.False(IsKept(element));
        }
    }

    private bool IsKept(DomElement element) => _context.TryGetComputedProps(element, out _);

    private DomElement Keep(CssStyleEngine engine)
    {
        var element = _document.CreateElement("p");
        _context.SetComputedProps(element, [], engine, _context.ComputedPropsGeneration);
        return element;
    }
}
