using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using EncDotNet.S100.Viewer.ViewModels.Validation;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Validation tab's list (validation-findings-ux D17, D18): a plain
/// virtualised <see cref="ListBox"/> whose rows expose a group's open state
/// through <see cref="IExpandCollapseProvider"/>, so a screen reader and the
/// <c>ui_*</c> tools can read and change it as they do a tree item's.
/// </summary>
internal sealed class ValidationListBox : ListBox
{
    protected override Type StyleKeyOverride => typeof(ListBox);

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        new ValidationListBoxItem();

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey) =>
        NeedsContainer<ValidationListBoxItem>(item, out recycleKey);
}

/// <summary>A row of <see cref="ValidationListBox"/>; see <see cref="ValidationListItemAutomationPeer"/>.</summary>
internal sealed class ValidationListBoxItem : ListBoxItem
{
    protected override Type StyleKeyOverride => typeof(ListBoxItem);

    protected override AutomationPeer OnCreateAutomationPeer() => new ValidationListItemAutomationPeer(this);
}

/// <summary>
/// A Validation row's automation peer: a list item that a group row of
/// several findings can also open and close.
/// </summary>
internal sealed class ValidationListItemAutomationPeer : ListItemAutomationPeer, IExpandCollapseProvider
{
    public ValidationListItemAutomationPeer(ListBoxItem owner)
        : base(owner)
    {
    }

    private ValidationGroupRowViewModel? Group =>
        Owner.DataContext is ValidationGroupRowViewModel { IsExpandable: true } group ? group : null;

    /// <inheritdoc />
    public ExpandCollapseState ExpandCollapseState => Group switch
    {
        null => ExpandCollapseState.LeafNode,
        { IsExpanded: true } => ExpandCollapseState.Expanded,
        _ => ExpandCollapseState.Collapsed,
    };

    /// <inheritdoc />
    public bool ShowsMenu => false;

    /// <inheritdoc />
    public void Expand() => Group?.Expand();

    /// <inheritdoc />
    public void Collapse() => Group?.Collapse();
}
