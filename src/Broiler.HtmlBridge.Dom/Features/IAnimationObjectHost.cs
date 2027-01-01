using Broiler.HtmlBridge.Dom.Runtime;
using Broiler.JSeal;

namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>What the objects of animations (<see cref="AnimationObjectBinding"/>) need of the bridge.</summary>
internal interface IAnimationObjectHost : IRealmHost, INodeWrapperHost
{
    /// <summary>The time on the clock that the animations run on, in milliseconds.</summary>
    double AnimationTime { get; }

    /// <summary>The time of <c>document.timeline</c>, which the page compares with that of its frames and with <c>performance.now()</c>.</summary>
    double TimelineTime { get; }

    /// <summary>The styles are looked at, as before any answer that a style can change.</summary>
    void FollowStyles();

    /// <summary>A script has let <paramref name="animation"/> run or held it, or has moved it to another time.</summary>
    void OnAnimationMoved(PageAnimation animation);

    void CancelAnimation(PageAnimation animation);

    /// <summary>Writes what <paramref name="animation"/> draws now into the <c>style</c> attribute of its element.</summary>
    void CommitStyles(PageAnimation animation);

    IReadOnlyList<KeyframeEntry> KeyframesOf(PageAnimation animation);

    /// <summary>Gives <paramref name="target"/> the three methods of an event target.</summary>
    void MakeEventTarget(JsValue target);

    bool HasListener(JsValue target, string type);

    void Dispatch(JsValue target, JsValue evt);
}
