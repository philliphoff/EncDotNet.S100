using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// A <see cref="TreeView"/> that builds only the rows on screen under each
/// expanded node, for trees whose nodes hold hundreds of items, such as the
/// Datasets panel's. Top-level nodes are always built, so they keep whether
/// they are expanded.
/// </summary>
/// <remarks>
/// <see cref="TreeView"/> allows a virtualizing panel but assumes every row
/// exists: a reused row can select the wrong item or clear the selection, the
/// arrow keys fail when the next row isn't built, and an item that isn't built
/// is not scrolled to when selected. This control handles those cases.
/// </remarks>
internal sealed class VirtualizingTreeView : TreeView
{
    private static readonly FuncTemplate<Panel?> ChildrenPanel = new(() => new VirtualizingStackPanel());

    protected override Type StyleKeyOverride => typeof(TreeView);

    /// <inheritdoc/>
    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey) =>
        new TreeViewItem { ItemsPanel = ChildrenPanel };

    /// <inheritdoc/>
    /// <remarks>
    /// Doesn't call the base method: it takes the state left on a reused row as
    /// the user's choice and toggles the new item's selection, and it scrolls
    /// back to the selected item whenever the user scrolls near it.
    /// </remarks>
    protected override void ContainerForItemPreparedOverride(Control container, object? item, int index) =>
        container.SetCurrentValue(SelectingItemsControl.IsSelectedProperty, SelectedItems.Contains(item));

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemProperty)
        {
            // Selecting opens the details below the tree, which can cover a row
            // just scrolled to, so scroll again after that. A row that was there
            // already (the user clicked it) must not move under the pointer.
            var isBuilt = SelectedItem is not { } item || TreeContainerFromItem(item) is not null;
            ScrollToSelectedItem();
            if (!isBuilt)
                Dispatcher.UIThread.Post(ScrollToSelectedItem, DispatcherPriority.Loaded);
        }
        else if (change.Property == IsVisibleProperty && IsVisible)
            Dispatcher.UIThread.Post(ScrollToSelectedItem, DispatcherPriority.Loaded);
    }

    /// <inheritdoc/>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Dispatcher.UIThread.Post(ScrollToSelectedItem, DispatcherPriority.Loaded);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A virtualizing panel keeps the row it is told is active when it scrolls
    /// off screen. Focus can be on a part of the row, so name the row itself;
    /// otherwise the arrow keys would stop working once it is scrolled away.
    /// </remarks>
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (RowOf(e.Source) is { Parent: ItemsControl parent } row)
            KeyboardNavigation.SetTabOnceActiveElement(parent, row);
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        // The base class moves only between rows that exist, so build the next one first.
        if (!e.Handled && RowOf(e.Source) is { } from)
        {
            if (e.Key == Key.Up)
                BuildRowAbove(from);
            else if (e.Key is Key.Down or Key.Right)
                BuildRowBelow(from);
        }

        base.OnKeyDown(e);
    }

    private static TreeViewItem? RowOf(object? source) =>
        (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true);

    private static void BuildRowAbove(TreeViewItem from)
    {
        if (from.Parent is not ItemsControl parent || parent.IndexFromContainer(from) is not (> 0 and var index))
            return; // the row above is the parent, which exists
        BuildRow(parent, index - 1);
        if (parent.ContainerFromIndex(index - 1) is TreeViewItem { IsExpanded: true, ItemCount: > 0 } above)
            BuildRow(above, above.ItemCount - 1);
    }

    private static void BuildRowBelow(TreeViewItem from)
    {
        if (from is { IsExpanded: true, ItemCount: > 0 })
            BuildRow(from, 0);
        else if (from.Parent is ItemsControl parent && parent.IndexFromContainer(from) is >= 0 and var index && index < parent.ItemCount - 1)
            BuildRow(parent, index + 1);
    }

    private static void BuildRow(ItemsControl parent, int index)
    {
        if (parent.ContainerFromIndex(index) is null)
            parent.ScrollIntoView(index);
    }

    /// <summary>Brings the selected item's row into view, unless it is under a collapsed node.</summary>
    private void ScrollToSelectedItem()
    {
        if (AutoScrollToSelectedItem && IsEffectivelyVisible && SelectedItem is { } item)
            ScrollTo(this, item);
    }

    private static bool ScrollTo(ItemsControl parent, object item)
    {
        if (parent.ItemsView.IndexOf(item) is >= 0 and var index)
        {
            parent.ScrollIntoView(index);
            return true;
        }

        return parent.GetRealizedContainers().OfType<TreeViewItem>()
            .Any(node => node is { IsExpanded: true, ItemCount: > 0 } && ScrollTo(node, item));
    }
}
