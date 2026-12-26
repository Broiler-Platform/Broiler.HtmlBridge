namespace Broiler.HtmlBridge.Dom.Features;

/// <summary>What <see cref="SlotBinding"/> needs of the bridge: the realm, and the wrapper of a node.</summary>
internal interface ISlotHost : IRealmHost, INodeWrapperHost;
