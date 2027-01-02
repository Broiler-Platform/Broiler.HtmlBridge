using Broiler.Dom;

namespace Broiler.HtmlBridge;

/// <summary>
/// The changes to a document's tree that change an element's state as HTML defines it: a showing popover
/// taken out of its document or given another <c>popover</c> state, which closes it; a modal dialog taken
/// out of its document, which stops being modal (DomBridge/Inertness.cs); an element in fullscreen taken out
/// of its document, which leaves it (DomBridge/ElementStates.cs); any change that can leave the
/// focused element unable to have focus, which the focus fixup checks at the next frame (DomBridge/Focus.cs);
/// a scrolled box taken out of its document, which is at the top when it comes back, and another root element of the
/// page, which can end before where the page is scrolled to (DomBridge/ScrolledBoxes.cs);
/// a frame that comes into the page or into another frame's document, and loads (DomBridge/NestedFrames.cs);
/// a details that comes, or whose <c>open</c> or <c>name</c> changes (DomBridge/Details.cs); an element with an
/// <c>autofocus</c> attribute that comes into the page (DomBridge/Autofocus.cs); and options added to or taken
/// out of a select, or their <c>selected</c> attribute, or the select's <c>multiple</c>, which change which of
/// them are selected (DomBridge/SelectState.cs); and an attribute of a style sheet's element, which can turn the
/// sheet on or off, or have it replaced by another one (DomBridge/StyleSheetSets.cs); and a link to a style sheet that comes
/// into a document, which loads that (DomBridge/LinkLoads.cs); and the size of a canvas, which empties it (DomBridge/CanvasContexts.cs).
/// </summary>
public sealed partial class DomBridge
{
    private void OnElementStateMutation(DomMutationRecord record)
    {
        if (record.Type is DomMutationType.ChildList or DomMutationType.Attributes)
            QueueFocusFixup();
        DoubtScrollsBy(record);

        switch (record.Type)
        {
            case DomMutationType.ChildList:
                foreach (var removed in record.RemovedNodes ?? [])
                {
                    HideRemovedPopovers(removed);
                    UnblockRemovedModalDialogs(removed);
                    EndFullscreenOfRemoved(removed);
                }

                if (record.RemovedNodes is { Count: > 0 })
                    ForgetScrollsOfRemovedBoxes();
                if (ReferenceEquals(record.Target, _document))
                    OnRootOfPageChanged();

                foreach (var added in record.AddedNodes ?? [])
                {
                    OnDetailsAdded(added);
                    AddAutofocusCandidates(added);
                    QueueFrameLoadsIn(added);
                    QueueLinkLoadsIn(added);
                }

                OnSelectChildListMutation(record);
                break;

            case DomMutationType.Attributes when record.Target is DomElement element && record.AttributeName is { } name:
                if (IsImageElement(element) && (name.Equals("src", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("crossorigin", StringComparison.OrdinalIgnoreCase)))
                    UpdateImage(element);
                if (record.AttributeNamespace is null && name is "width" or "height" && IsCanvas(element))
                    OnCanvasSizeChanged(element);
                if (IsDetails(element))
                    OnDetailsAttributeChanged(element, name, record.OldValue);
                OnStyleSheetAttributeMutation(element, name);
                if (name.Equals("popover", StringComparison.OrdinalIgnoreCase))
                    OnPopoverAttributeChanged(element, record.OldValue);
                else
                    OnSelectAttributeMutation(element, name, record.OldValue);
                break;
        }
    }
}
