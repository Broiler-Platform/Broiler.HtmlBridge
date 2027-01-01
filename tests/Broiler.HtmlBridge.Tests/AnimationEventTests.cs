using Broiler.Dom;
using Broiler.HtmlBridge.Dom.Runtime;

namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// A page hears when an animation or a transition starts and when it is over: by its events, and by the promise and the events of its
/// <c>Animation</c>.
/// </summary>
/// <remarks>
/// <para>
/// Every row is a page that Chromium 159 was given too, and that said the same there. Only what is cut short at a time of its own, such as
/// <c>animationcancel k 0.1</c>, came some milliseconds later in a real clock.
/// </para>
/// <para>
/// The page notes what it hears: the type of the event, the name or the property, a pseudo-element if it has one, and the elapsed time. What a
/// script does in between it notes in brackets.
/// </para>
/// </remarks>
public class AnimationEventTests
{
    private const string Keyframes = "@keyframes k { from { opacity: 0 } } @keyframes m { from { color: red } }";

    [Theory]
    [InlineData("#e { animation: k .2s }", "listen(document)", "animationstart k 0, animationend k 0.2")]
    [InlineData("#e { animation: k .1s .05s 2 }", "listen(e)", "animationstart k 0, animationiteration k 0.1, animationend k 0.2")]
    [InlineData("#e { animation: k .2s -.15s }", "listen(e)", "animationstart k 0.15, animationend k 0.2")]
    [InlineData("#e { animation: k .1s -.3s }", "listen(e)", "animationstart k 0.1, animationend k 0.1")]
    [InlineData("#e { animation: k 0s }", "listen(e)", "animationstart k 0, animationend k 0")]
    [InlineData("#e { animation: k .2s .5 }", "listen(e)", "animationstart k 0, animationend k 0.1")]
    [InlineData("#e { animation: k .1s paused }", "listen(e)", "animationstart k 0")]
    [InlineData("#e { animation: k .1s, m .2s }", "listen(e)", "animationstart k 0, animationstart m 0, animationend k 0.1, animationend m 0.2")]
    [InlineData("#e { animation: nowhere .1s }", "listen(e)", "")]
    [InlineData("#e { animation: k .1s; display: none }", "listen(e)", "")]
    [InlineData("#p { display: none } #e { animation: k .1s }", "listen(e); later(100, 'show', () => p.style.display = 'block')",
        "[show], animationstart k 0, animationend k 0.1")]
    [InlineData("#e { animation: k .3s }", "listen(e); later(100, 'hide', () => e.style.display = 'none')",
        "animationstart k 0, [hide], animationcancel k 0.1")]
    [InlineData("#e { animation: k .3s }", "listen(e); later(100, 'remove', () => e.remove())", "animationstart k 0, [remove], animationcancel k 0.1")]
    [InlineData("#e { animation: k .3s } #e.b { animation-name: m }", "listen(e); later(100, 'b', () => e.className = 'b')",
        "animationstart k 0, [b], animationcancel k 0.1, animationstart m 0, animationend m 0.3")]
    [InlineData("#e { animation: k .2s }", "listen(e); later(100, 'longer', () => e.style.animationDuration = '.4s')",
        "animationstart k 0, [longer], animationend k 0.4")]
    [InlineData("#e.a { animation: k .1s }", "listen(e); e.className = 'a'; later(200, 'again', () => { e.className = ''; e.offsetWidth; e.className = 'a' })",
        "animationstart k 0, animationend k 0.1, [again], animationstart k 0, animationend k 0.1")]
    [InlineData("#e.a { animation: k .1s }", "listen(e); e.className = 'a'; later(200, 'same', () => { e.className = ''; e.className = 'a' })",
        "animationstart k 0, animationend k 0.1, [same]")]
    [InlineData("#e.a { animation: k .1s }", "later(100, 'a', () => { e.className = 'a'; listen(e) })", "[a], animationstart k 0, animationend k 0.1")]
    [InlineData("#e { animation: k .1s }", "later(250, 'late', () => listen(e))", "[late]")]
    [InlineData("#e::before { content: 'x'; animation: k .1s }", "listen(e)", "animationstart k::before 0, animationend k::before 0.1")]
    [InlineData("b { animation: k .1s }", "listen(document); later(100, 'html', () => e.innerHTML = '<b>1</b><b>2</b>')",
        "[html], animationstart k 0, animationstart k 0, animationend k 0.1, animationend k 0.1")]
    [InlineData("@media (min-width: 1px) { #e { animation: k .1s } } @media (max-width: 1px) { #e { animation: m .1s } }", "listen(e)",
        "animationstart k 0, animationend k 0.1")]
    [InlineData("#e { --n: k; animation: var(--n) .1s }", "listen(e)", "animationstart k 0, animationend k 0.1")]
    [InlineData("", "listen(e); later(100, 'rule', () => document.styleSheets[0].insertRule('#e { animation: k .1s }', 0))",
        "[rule], animationstart k 0, animationend k 0.1")]
    [InlineData("#e { animation: k .1s }", "listen(document); later(200, 'move', () => document.body.append(e))",
        "animationstart k 0, animationend k 0.1, [move], animationstart k 0, animationend k 0.1")]
    [InlineData("b { animation: k .2s }", "listen(document); e.innerHTML = '<b>1</b>'; later(100, 'another', () => e.innerHTML = '<b>2</b>')",
        "animationstart k 0, [another], animationstart k 0, animationend k 0.2")]
    public void OfAnAnimation(string style, string script, string expected) => Assert.Equal(expected, NotesOf(style, script));

    [Theory]
    [InlineData("#e { transition: opacity .1s } #e.a { opacity: 0 }", "listen(e); later(100, 'a', () => e.className = 'a')",
        "[a], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: opacity .1s } #e.a { opacity: 0 }", "later(100, 'a', () => { e.className = 'a'; listen(e) })",
        "[a], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: opacity .1s .05s }", "listen(e); later(100, '0', () => e.style.opacity = 0)",
        "[0], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: opacity .2s -.1s }", "listen(e); later(100, '0', () => e.style.opacity = 0)",
        "[0], transitionrun opacity 0.1, transitionstart opacity 0.1, transitionend opacity 0.2")]
    [InlineData("#e { transition-property: color, opacity; transition-duration: .1s, .2s }", "listen(e); later(100, '0', () => e.style.opacity = 0)",
        "[0], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.2")]
    [InlineData("#e { transition: all .1s; color: red } #e.a { opacity: 0; color: blue }", "listen(e); later(100, 'a', () => e.className = 'a')",
        "[a], transitionrun color 0, transitionstart color 0, transitionrun opacity 0, transitionstart opacity 0, transitionend color 0.1, transitionend opacity 0.1")]
    [InlineData("#e { transition: background .1s; background: red } #e.a { background: blue }", "listen(e); later(100, 'a', () => e.className = 'a')",
        "[a], transitionrun background-color 0, transitionstart background-color 0, transitionend background-color 0.1")]
    [InlineData("#e { transition: visibility .1s } #e.a { visibility: hidden }", "listen(e); later(100, 'a', () => e.className = 'a')",
        "[a], transitionrun visibility 0, transitionstart visibility 0, transitionend visibility 0.1")]
    [InlineData("#e { transition: transform .1s } #e.a { transform: translateX(9px) }", "listen(e); later(100, 'a', () => e.className = 'a')",
        "[a], transitionrun transform 0, transitionstart transform 0, transitionend transform 0.1")]
    [InlineData("#e { transition: opacity .1s } .open #e { opacity: 0 }", "listen(document); later(100, 'open', () => p.className = 'open')",
        "[open], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: color .1s }", "listen(document); later(100, 'parent', () => p.style.color = 'red')",
        "[parent], transitionrun color 0, transitionstart color 0, transitionend color 0.1")]
    [InlineData("#e { --o: 1; opacity: var(--o); transition: opacity .1s }", "listen(e); later(100, '0', () => e.style.setProperty('--o', '0'))",
        "[0], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e::after { content: 'x'; transition: opacity .1s } #e.a::after { opacity: 0 }", "listen(e); later(100, 'a', () => e.className = 'a')",
        "[a], transitionrun opacity::after 0, transitionstart opacity::after 0, transitionend opacity::after 0.1")]
    [InlineData("#e { transition: opacity .1s }", "listen(e); e.offsetWidth; e.style.opacity = 0",
        "transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: opacity .1s }", "listen(e); getComputedStyle(e).opacity; e.style.opacity = 0",
        "transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: opacity .1s; opacity: 0; display: none }",
        "listen(e); later(100, 'show', () => { e.style.display = 'block'; e.offsetHeight; e.style.opacity = 1 })",
        "[show], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: opacity .1s, display .1s allow-discrete } #e.off { display: none; opacity: 0 }",
        "listen(e); later(100, 'off', () => e.className = 'off')",
        "[off], transitionrun display 0, transitionstart display 0, transitionrun opacity 0, transitionstart opacity 0, transitionend display 0.1, transitionend opacity 0.1")]
    public void OfATransition(string style, string script, string expected) => Assert.Equal(expected, NotesOf(style, script));

    /// <summary>The style of an element can follow from what happens beside it, or from another sheet.</summary>
    [Theory]
    [InlineData("#s.x ~ #p #e { opacity: 0 }", "s.className = 'x'")]
    [InlineData("body:has(.x) #e { opacity: 0 }", "s.className = 'x'")]
    [InlineData("#s:checked ~ #p #e { opacity: 0 }", "s.checked = true")]
    [InlineData("", "document.styleSheets[0].insertRule('#e { opacity: 0 }', document.styleSheets[0].cssRules.length)")]
    [InlineData("", "s.insertAdjacentHTML('afterend', '<style>#e { opacity: 0 }</style>')")]
    public void OfATransitionFromElsewhere(string style, string change) => Assert.Equal(
        "[change], transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1",
        NotesOf($"#e {{ transition: opacity .1s }} {style}", "p.insertAdjacentHTML('beforebegin', '<input type=\"checkbox\" id=\"s\">');" +
            $" var s = document.getElementById('s'); listen(e); later(100, 'change', () => {{ {change} }})"));

    /// <summary>Half-way a transition is cut short, and back to where it came from takes as long as it was on its way.</summary>
    [Theory]
    [InlineData("#e { transition: opacity .2s linear }", "later(100, '0', () => e.style.opacity = 0); later(200, '1', () => e.style.opacity = 1)",
        "[0], transitionrun opacity 0, transitionstart opacity 0, [1], transitioncancel opacity 0.1, transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1")]
    [InlineData("#e { transition: width .2s linear; width: 100px }", "later(100, '200', () => e.style.width = '200px'); later(200, '300', () => e.style.width = '300px')",
        "[200], transitionrun width 0, transitionstart width 0, [300], transitioncancel width 0.1, transitionrun width 0, transitionstart width 0, transitionend width 0.2")]
    [InlineData("#e { transition: opacity .2s }", "later(100, '0', () => e.style.opacity = 0); later(200, 'hide', () => e.style.display = 'none')",
        "[0], transitionrun opacity 0, transitionstart opacity 0, [hide], transitioncancel opacity 0.1")]
    [InlineData("#e { transition: opacity .2s }", "later(100, '0', () => e.style.opacity = 0); later(200, 'remove', () => e.remove())",
        "[0], transitionrun opacity 0, transitionstart opacity 0, [remove], transitioncancel opacity 0.1")]
    public void OfATransitionThatIsCutShort(string style, string script, string expected) => Assert.Equal(expected, NotesOf(style, "listen(e); " + script));

    /// <summary>Where a browser has no transition either: with nothing to see of it, nothing to go through, or nothing to come from.</summary>
    [Theory]
    [InlineData("#e { transition: opacity .1s }", "e.style.opacity = 1")]
    [InlineData("#e { transition: opacity 0s }", "e.style.opacity = 0")]
    [InlineData("#e { transition: color .1s }", "e.style.opacity = 0")]
    [InlineData("#e { transition: height .1s }", "e.style.height = '100px'")]
    [InlineData("#e { transition: max-height .1s }", "e.style.maxHeight = '10px'")]
    [InlineData("#e { transition: all .1s }", "e.style.display = 'inline'")]
    [InlineData("#e { transition: color .1s; color: red }", "e.style.color = '#f00'")]
    [InlineData("#e { transition: width .1s; font-size: 16px; width: 32px }", "e.style.width = '2em'")]
    [InlineData("#e { transition: opacity .1s; opacity: 1 !important }", "e.style.opacity = 0")]
    [InlineData("#e { transition: all .1s; --a: 1 }", "e.style.setProperty('--a', '2')")]
    [InlineData("#e { transition: opacity .1s; opacity: 0; display: none }", "e.style.display = 'block'; e.style.opacity = 1")]
    [InlineData("#e { transition: opacity .1s }", "e.style.opacity = 0; e.style.opacity = 1")]
    public void OfNoTransition(string style, string change) => Assert.Equal("[change]", NotesOf(style, $"listen(e); later(100, 'change', () => {{ {change} }})"));

    /// <summary>A change that a timer of 0 ms takes back has not been seen: no frame was drawn in between.</summary>
    [Theory]
    [InlineData(0, "[back]")]
    [InlineData(20, "transitionrun opacity 0, transitionstart opacity 0, [back], transitioncancel opacity 0.02, transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.02")]
    public void AFrameIsDrawnWhenTimePasses(int delay, string expected) => Assert.Equal(expected, NotesOf("#e { transition: opacity .1s linear }",
        $"listen(e); setTimeout(() => {{ e.style.opacity = 0; later({delay}, 'back', () => e.style.opacity = 1) }}, 100)"));

    [Theory]
    [InlineData("e.onanimationend = note", "animationend e")]
    [InlineData("document.onanimationend = note", "animationend e")]
    [InlineData("window.onanimationend = note", "animationend e")]
    [InlineData("e.setAttribute('onanimationend', 'note(event)')", "animationend e")]
    [InlineData("e.addEventListener('webkitAnimationEnd', note)", "webkitAnimationEnd e")]
    [InlineData("e.onwebkitanimationend = note", "webkitAnimationEnd e")]
    [InlineData("e.addEventListener('webkitAnimationEnd', note); e.addEventListener('animationend', note)", "animationend e")]
    [InlineData("p.addEventListener('webkitAnimationEnd', note); e.addEventListener('animationend', note)", "animationend e, webkitAnimationEnd e")]
    [InlineData("p.addEventListener('animationend', note); e.addEventListener('animationend', event => event.stopPropagation())", "")]
    [InlineData("e.addEventListener('animationend', event => notes.push([event.constructor.name, event.bubbles, event.cancelable, event.composed, event.isTrusted]))",
        "AnimationEvent,true,true,false,true")]
    public void ByAnyHandler(string script, string expected) => Assert.Equal(expected,
        NotesOf("#e { animation: k .1s }", "function note(event) { notes.push(event.type + ' ' + event.target.id) } window.note = note; " + script));

    /// <summary>The attribute <c>ontransitionend</c> is the handler of the event's old name, and the property that of the new one.</summary>
    [Theory]
    [InlineData("e.setAttribute('ontransitionend', 'note(event)')", "webkitTransitionEnd")]
    [InlineData("e.ontransitionend = note", "transitionend")]
    [InlineData("e.setAttribute('ontransitionrun', 'note(event)')", "")]
    [InlineData("e.ontransitionrun = note", "transitionrun")]
    public void OfATransitionByAnyHandler(string script, string expected) => Assert.Equal(expected, NotesOf("#e { transition: opacity .1s }",
        $"function note(event) {{ notes.push(event.type) }} window.note = note; {script}; e.offsetWidth; e.style.opacity = 0"));

    /// <summary>A loading screen goes once its animation is over, and the page behind it is there.</summary>
    [Fact]
    public void ALoadingScreenGoes()
    {
        using var session = Load("#e { animation: k .3s }", "e.addEventListener('animationend', () => e.remove())", out _);

        session.SettleLoadWindow();

        Assert.DoesNotContain("id=\"e\"", session.CurrentHtml(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An animation that nobody waits for is no work that is left to do, for a host that waits until there is none
    /// (<see cref="DomBridge.HasPendingTimers"/>): its page is drawn as it is.
    /// </summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("e.addEventListener('animationend', () => {})", true)]
    [InlineData("document.addEventListener('animationend', () => {})", true)]
    [InlineData("e.addEventListener('transitionend', () => {})", false)]
    [InlineData("e.getAnimations()[0].finished", true)]
    public void OnlyAnAnimationThatIsWaitedForIsWorkToDo(string script, bool isWork)
    {
        using var session = Load("#e { animation: k 1s }", script, out var bridge);

        Assert.Equal(isWork, bridge.HasPendingTimers);
    }

    /// <summary>One that repeats for ever does not keep a host waiting, and is heard as long as it does.</summary>
    [Fact]
    public void AnAnimationWithoutEndIsNoWorkToDo()
    {
        using var session = Load("#e { animation: k 1s infinite }", "e.addEventListener('animationiteration', event => notes.push(event.elapsedTime))", out var bridge);

        Assert.False(bridge.HasPendingTimers);
        session.SettleLoadWindow();
        Assert.Equal("1, 2, 3, 4, 5", Ask(bridge, "notes.join(', ')"));
    }

    // ------------------------------------------------------------------
    //  Animation
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("var a = e.animate([{ opacity: 0 }, { opacity: 1 }], 50); a.addEventListener('finish', () => notes.push('listener')); a.onfinish = () => notes.push('handler');" +
        " a.finished.then(it => notes.push('promise ' + (it === a) + ' ' + a.playState + ' ' + a.currentTime)); notes.push(a.playState)",
        "running, promise true finished 50, handler, listener")]
    [InlineData("var a = e.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 50, delay: 30, endDelay: 20, iterations: 2 }); a.onfinish = () => notes.push(a.currentTime)", "150")]
    [InlineData("var a = e.animate(null, 50); a.onfinish = () => notes.push('finish')", "finish")]
    [InlineData("var a = e.animate([{ opacity: 0 }]); a.onfinish = () => notes.push('finish'); notes.push(a.playState)", "finished, finish")]
    [InlineData("var a = e.animate([{ opacity: 0 }], 5000); a.finished.then(() => notes.push('promise')); a.onfinish = () => notes.push('finish'); a.finish();" +
        " notes.push(a.playState + ' ' + a.currentTime)", "finished 5000, promise, finish")]
    [InlineData("var a = e.animate([{ opacity: 0 }], 5000); a.onfinish = () => notes.push('finish'); a.currentTime = 5000; notes.push(a.playState)", "finished, finish")]
    [InlineData("var a = e.animate([{ opacity: 0 }], 5000); a.finished.catch(error => notes.push(error.name)); a.oncancel = event => notes.push(event.type + ' ' + event.currentTime);" +
        " a.onfinish = () => notes.push('finish'); a.cancel(); notes.push(a.playState + ' ' + a.currentTime)", "idle null, AbortError, cancel null")]
    [InlineData("var a = e.animate([{ opacity: 0 }], 50); a.onfinish = () => notes.push('finish'); a.pause(); notes.push(a.playState); later(150, 'play', () => a.play())",
        "paused, [play], finish")]
    [InlineData("var a = e.animate([{ opacity: 0 }], 50); a.onfinish = () => notes.push(a.currentTime + ' ' + a.playbackRate); a.reverse()", "0 -1")]
    [InlineData("var a = e.animate([{ opacity: 0 }], 200); a.playbackRate = 4; a.onfinish = () => notes.push(a.currentTime); later(49, 'before', () => {}); later(51, 'after', () => {})",
        "[before], 200, [after]")]
    [InlineData("var a = e.animate([{ opacity: 0 }], { duration: 50, iterations: Infinity }); a.onfinish = () => notes.push('finish');" +
        " try { a.finish() } catch (error) { notes.push(error.name) } later(200, 'still', () => notes.push(a.playState))", "InvalidStateError, [still], running")]
    [InlineData("listen(document); e.animate([{ opacity: 0 }], 50)", "")]
    public void OfAnAnimationOfItsOwn(string script, string expected) => Assert.Equal(expected, NotesOf("", script));

    [Theory]
    [InlineData("#e { animation: k .1s, m .2s }",
        "var l = e.getAnimations(); notes.push(l.map(a => a.constructor.name + ' ' + a.animationName + ' ' + a.playState)); notes.push(l[0] === document.getAnimations()[0]);" +
        " notes.push(p.getAnimations().length + ' ' + p.getAnimations({ subtree: true }).length); Promise.all(l.map(a => a.finished)).then(() => notes.push(e.getAnimations().length))",
        "CSSAnimation k running,CSSAnimation m running, true, 0 2, 0")]
    [InlineData("#e { transition: opacity .1s }",
        "e.offsetWidth; e.style.opacity = 0; var a = e.getAnimations()[0]; notes.push(a.constructor.name + ' ' + a.transitionProperty); a.finished.then(() => notes.push('promise'));" +
        " a.onfinish = () => notes.push('finish'); e.addEventListener('transitionend', () => notes.push('transitionend'))", "CSSTransition opacity, promise, transitionend, finish")]
    [InlineData("#e { animation: k 5s }", "listen(e); later(60, 'cancel', () => { var a = e.getAnimations()[0]; a.finished.catch(error => notes.push(error.name)); a.cancel() })",
        "animationstart k 0, [cancel], AbortError, animationcancel k 0.06")]
    [InlineData("#e { animation: k 5s } #e.x { animation: none }",
        "e.getAnimations()[0].finished.catch(error => notes.push(error.name)); listen(e); later(100, 'none', () => e.className = 'x')",
        "animationstart k 0, [none], AbortError, animationcancel k 0.1")]
    [InlineData("#e { transition: opacity 5s }",
        "listen(e); e.offsetWidth; e.style.opacity = 0; e.getAnimations()[0].finished.catch(error => notes.push(error.name)); later(100, 'hide', () => e.style.display = 'none')",
        "transitionrun opacity 0, transitionstart opacity 0, [hide], AbortError, transitioncancel opacity 0.1")]
    public void OfAnAnimationOfAStyleByItsObject(string style, string script, string expected) => Assert.Equal(expected, NotesOf(style, script));

    /// <summary>
    /// What <c>animate()</c> has drawn goes when it is over, unless it is to stay. It stayed at the first frame, so that what it let fade in
    /// was never to be seen.
    /// </summary>
    [Theory]
    [InlineData("[{ opacity: 0 }, { opacity: 1 }], 500", "")]
    [InlineData("[{ opacity: 0 }, { opacity: 0.5 }], { duration: 500, fill: 'forwards' }", "opacity: 0.5")]
    [InlineData("[{ opacity: 0 }, { opacity: 0.5 }], { duration: 500, fill: 'forwards', direction: 'reverse' }", "opacity: 0")]
    [InlineData("[{ width: '0px' }, { width: '100px' }], { duration: 100000, delay: -50000 }", "width: 50px")]
    public void AnAnimationOfAScriptIsDrawnAsItEnds(string arguments, string expected)
    {
        using var session = Load("", $"e.animate({arguments})", out _);

        session.SettleLoadWindow();

        Assert.Equal(expected, StyleOf(session));
    }

    /// <summary>What it draws meanwhile is no declaration of the element: another one that a script writes does not take it into the attribute.</summary>
    [Theory]
    [InlineData("e.getAttribute('style')")]
    [InlineData("e.cloneNode().getAttribute('style')")]
    public void WhatAnAnimationDrawsIsNotInTheAttribute(string expression)
    {
        using var session = Load("", "e.animate([{ opacity: 0 }, { opacity: 1 }], 500); e.style.color = 'red'", out var bridge);

        Assert.Equal("color: red", Ask(bridge, expression));
        Assert.Equal("color: red; opacity: 0", StyleOf(session));
        session.SettleLoadWindow();
        Assert.Equal("color: red", StyleOf(session));
    }

    /// <summary>The last of several decides, and the one before it again when that is over.</summary>
    [Theory]
    [InlineData("e.animate([{ opacity: 0.1 }, { opacity: 0.2 }], { duration: 100, fill: 'forwards' }); e.animate([{ opacity: 0.3 }, { opacity: 0.4 }], { duration: 200 })", "opacity: 0.2")]
    [InlineData("e.animate([{ opacity: 0.1 }, { opacity: 0.2 }], { duration: 200, fill: 'forwards' }); e.animate([{ opacity: 0.3 }, { opacity: 0.4 }], { duration: 100, fill: 'forwards' })", "opacity: 0.4")]
    [InlineData("var a = e.animate([{ opacity: 0.1 }, { opacity: 0.2 }], { duration: 100, fill: 'forwards' }); a.finished.then(() => a.cancel())", "")]
    [InlineData("var a = e.animate([{ opacity: 0.1 }, { opacity: 0.2 }], { duration: 100, fill: 'forwards' }); a.finished.then(() => { a.commitStyles(); a.cancel() })", "opacity: 0.2")]
    public void OfSeveralAnimationsTheLastOneDecides(string script, string expected)
    {
        using var session = Load("", script, out _);

        session.SettleLoadWindow();

        Assert.Equal(expected, StyleOf(session));
    }

    // ------------------------------------------------------------------

    /// <summary>A frame has animations of its own, and the page does not hear them.</summary>
    [Fact]
    public void OfAFrame() => Assert.Equal(
        "animationstart k 0, animationend k 0.1, transitionrun opacity 0, transitionstart opacity 0, transitionend opacity 0.1",
        NotesOf("", """
            addEventListener('animationend', () => notes.push('the page'));
            p.insertAdjacentHTML('beforeend', `<iframe srcdoc="
                <style>@keyframes k { from { opacity: 0 } } b { animation: k .1s; transition: opacity .1s } .x { opacity: 0 }</style><b>1</b>
                <script>
                    const b = document.querySelector('b');
                    parent.listen(document);
                    b.onanimationend = () => b.className = 'x';
                </script>"></iframe>`);
            """));

    /// <summary>A bridge that is given another page leaves the one before as it was, and takes none of its animations along.</summary>
    [Fact]
    public void AnotherPageHasItsOwnAnimations()
    {
        var factory = new CapturingBridgeFactory();
        var engine = new ScriptEngine(factory);
        using var first = engine.ExecuteInteractive(["var own = Animation; var event = AnimationEvent"], [], Page("#e { animation: k 5s }", "x"), "https://example.com/a")!;
        var firstRealm = factory.Bridge!.Realm;
        Assert.Equal("1 true", Ask(factory.Bridge, "document.getAnimations().length + ' ' + (document.getAnimations()[0] instanceof own)"));

        using var second = engine.ExecuteInteractive(["var heard = 0; addEventListener('animationcancel', () => heard++)"], [], Page("", "y"), "https://example.com/b")!;
        second.SettleLoadWindow();
        Assert.NotSame(firstRealm, factory.Bridge.Realm);
        Assert.Equal("0 0", Ask(factory.Bridge, "document.getAnimations().length + ' ' + heard"));
        Assert.Equal("true", firstRealm.ToJsString(firstRealm.EvaluateClassicScript("String(window.Animation === own && window.AnimationEvent === event)", "test")));
    }

    /// <summary>The event loop can be asked what is next and given more at the same time, and so can the animations on its clock.</summary>
    [Fact]
    public void AnAnimationCanComeWhileTheOthersAreLookedAt()
    {
        var host = new HostThatAdds();
        var animations = host.Animations;
        Action[] looks =
        [
            () => Assert.Equal(0, animations.NextChange),
            () => Assert.True(animations.IsAwaited),
            () => Assert.True(animations.IsDueBy(0)),
            animations.Sweep,
            () => animations.Pass(1),
            () => animations.Run(() => true),
        ];

        foreach (var look in looks)
        {
            host.Add();
            var added = host.Added;
            look();
            Assert.True(host.Added > added);
        }
    }

    /// <summary>One that has another animation whenever it is asked about one.</summary>
    private sealed class HostThatAdds : IPageAnimationHost
    {
        internal HostThatAdds() => Animations = new PageAnimations(this, () => 0);

        internal PageAnimations Animations { get; }

        internal int Added { get; private set; }

        internal bool Add()
        {
            var animation = new PageAnimation(new DomDocument().CreateElement("p"), null, AnimationSource.Style, "k", default);
            animation.Play(0);
            Animations.Add(animation);
            Added++;
            return true;
        }

        public bool IsHeard(PageAnimation animation, string type) => Add();

        public bool IsEndAwaited(PageAnimation animation) => Add();

        public void FollowStyles(bool onlyFirst) { }

        public void Send(PageAnimation animation, AnimationChange change) { }

        public void End(PageAnimation animation) { }

        public void SendFinish(PageAnimation animation) { }
    }

    /// <summary>What the page hears: the same whether it is drawn after each step, as a window does it, or only at its end.</summary>
    internal static string NotesOf(string style, string script)
    {
        using var session = Load(style, script, out var bridge);
        session.SettleLoadWindow();
        var notes = Ask(bridge, "notes.join(', ')");

        using var window = Load(style, script, out bridge);
        window.CurrentHtml();
        StepToTheEnd(window);
        Assert.Equal(notes, Ask(bridge, "notes.join(', ')"));
        return notes;
    }

    /// <summary>Takes a page step by step, as a window does it, until it has no more to do.</summary>
    internal static void StepToTheEnd(InteractiveSession session)
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (session.HasWorkDueInLoadWindow)
        {
            session.Step();
            Assert.True(time.Elapsed < TimeSpan.FromSeconds(20), "The page does not come to an end.");
        }
    }

    internal static string Ask(DomBridge bridge, string expression) => bridge.Realm.ToJsString(bridge.Realm.EvaluateClassicScript(expression, "test"));

    private static string StyleOf(InteractiveSession session) =>
        System.Text.RegularExpressions.Regex.Match(session.CurrentHtml(), "<p id=\"e\"(?: style=\"([^\"]*)\")?>").Groups[1].Value;

    internal static InteractiveSession Load(string style, string script, out DomBridge bridge)
    {
        const string prelude = """
            var notes = [], e = document.getElementById('e'), p = document.getElementById('p');
            function later(delay, note, change) { setTimeout(() => { notes.push('[' + note + ']'); change() }, delay) }
            function listen(target) {
                for (const type of ['start', 'iteration', 'end', 'cancel']) target.addEventListener('animation' + type, hear);
                for (const type of ['run', 'start', 'end', 'cancel']) target.addEventListener('transition' + type, hear);
            }
            function hear(event) {
                notes.push(event.type + ' ' + (event.animationName || event.propertyName) + event.pseudoElement + ' ' + event.elapsedTime);
            }
            """;
        var factory = new CapturingBridgeFactory();
        var session = new ScriptEngine(factory).ExecuteInteractive([prelude, script], [], Page(style, "x"), "https://example.com/")!;
        bridge = factory.Bridge!;
        return session;
    }

    private static string Page(string style, string text) =>
        $"<!DOCTYPE html><html><head><style>{Keyframes} {style}</style></head><body><div id=\"p\"><p id=\"e\">{text}</p></div></body></html>";

    private sealed class CapturingBridgeFactory : Dom.IDomBridgeRuntimeFactory
    {
        internal DomBridge? Bridge { get; private set; }

        public Dom.IDomBridgeRuntime Create() => Bridge ??= new DomBridge();
    }
}
