namespace Broiler.HtmlBridge.Tests;

/// <summary>
/// What is not displayed measures nothing, however the page is scrolled, and nothing scrolls to it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The layout engine has a box for it all the same</b>: at the corner of the page, without a width, and as high as the
/// page is before it. So a script that asks how high something is, to see whether it is shown, was told that it is. That a
/// box keeps what it is scrolled to while it is hidden is <see cref="ScrolledBoxTests"/>'.
/// </para>
/// <para>
/// Every answer is Chromium's, measured over the same page in a window of 1024 by 768 pixels.
/// </para>
/// </remarks>
public class NotDisplayedTests
{
    private const string Measuring = "function rect(id) { var r = $(id).getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(function (n) { return Math.round(n) + 0; }).join(); }";

    private static string Run(string body, string boxes, string script) => LaidOutPage.Run(body, boxes, Measuring + script);

    private const string NotDisplayed = "<div id=\"above\" style=\"height: 500px\"></div>" +
        "<div id=\"gone\" hidden><p id=\"in\">text</p></div><dialog id=\"closed\" style=\"width: 200px; height: 100px\"><p id=\"text\">text</p></dialog>" +
        "<div id=\"popover\" popover style=\"width: 200px; height: 100px\"></div><div id=\"none\" style=\"display: contents\"><div id=\"shown\" style=\"height: 40px\"></div></div>" +
        "<div id=\"below\" style=\"height: 2000px\"></div>";

    private const string NotDisplayedBoxes = "root 0,0,1024,2540 body 0,0,1024,2540 above 0,0,1024,500 gone 0,500,1024,20 in 0,500,1024,20 " +
        "closed 0,500,200,100 text 0,500,200,20 popover 412,334,200,100 none 0,0,0,0 shown 0,500,1024,40 below 0,540,1024,2000";

    /// <summary>
    /// What is not displayed has no box and is nowhere, wherever the page is scrolled to. The layout has one for it, for a
    /// closed dialog and a closed popover the one they would have open. So a script that asked how high something is, as those
    /// do that want to know whether it can be seen, was told that it can.
    /// </summary>
    [Theory]
    [InlineData("gone", "0,0,0,0 0 0,0,0,0,0")]
    [InlineData("in", "0,0,0,0 0 0,0,0,0,0")]
    [InlineData("closed", "0,0,0,0 0 0,0,0,0,0")]
    [InlineData("text", "0,0,0,0 0 0,0,0,0,0")]
    [InlineData("popover", "0,0,0,0 0 0,0,0,0,0")]
    [InlineData("none", "0,0,0,0 0 0,0,0,0,0")]
    [InlineData("shown", "0,100,1024,40 1 1024,40,500,40,40")]
    public void WhatIsNotDisplayedIsNowhere(string id, string expected) =>
        Assert.Equal(expected, Run(NotDisplayed, NotDisplayedBoxes,
            $"scrollTo(0, 400); var e = $('{id}'); return [rect('{id}'), e.getClientRects().length, [e.offsetWidth, e.offsetHeight, e.offsetTop, e.clientHeight, e.scrollHeight].join()].join(' ');"));

    /// <summary>So nothing scrolls to it.</summary>
    [Fact]
    public void NothingScrollsToWhatIsNotDisplayed() =>
        Assert.Equal("0 0 0 0 500", Run(NotDisplayed, NotDisplayedBoxes,
            "return ['gone', 'in', 'closed', 'text', 'shown'].map(function (id) { scrollTo(0, 0); $(id).scrollIntoView(); return scrollY; }).join(' ');"));
}
