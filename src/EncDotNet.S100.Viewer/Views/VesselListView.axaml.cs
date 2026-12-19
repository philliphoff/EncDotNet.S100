using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EncDotNet.S100.Viewer.Behaviors;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Vessels panel, backed by <see cref="VesselListViewModel"/>. The view
/// tells it when the panel shows and when the user is in the list, and opens
/// the detail pane while something is selected.
/// </summary>
public partial class VesselListView : UserControl
{
    // The list's share of the height until the user drags the splitter.
    private const double DefaultListShare = 0.45;
    private const double MinDetailHeight = 100;

    private VesselListViewModel? _viewModel;

    /// <summary>Creates the view.</summary>
    public VesselListView()
    {
        InitializeComponent();
        ListArea.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty)
                UpdateHold();
        };
        // The list takes Enter for itself on the way up.
        VesselList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree())
            Follow(DataContext as VesselListViewModel);
    }

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as VesselListViewModel);
        ScrollToSelected();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Follow(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Follow(VesselListViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
            return;
        if (_viewModel is { } old)
        {
            old.PropertyChanged -= OnViewModelPropertyChanged;
            old.ScrollToSelectedRequested -= OnScrollToSelectedRequested;
            old.ScopeFlyoutCloseRequested -= OnScopeFlyoutCloseRequested;
            old.AddVesselFlyoutCloseRequested -= OnAddVesselFlyoutCloseRequested;
            old.IsOrderHeld = false;
            old.IsShown = false;
        }

        _viewModel = viewModel;
        if (viewModel is null)
            return;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.ScrollToSelectedRequested += OnScrollToSelectedRequested;
        viewModel.ScopeFlyoutCloseRequested += OnScopeFlyoutCloseRequested;
        viewModel.AddVesselFlyoutCloseRequested += OnAddVesselFlyoutCloseRequested;
        viewModel.IsShown = true;
        UpdateHold();
        UpdateDetailPane();
    }

    private void UpdateHold()
    {
        if (_viewModel is { } viewModel)
            viewModel.IsOrderHeld = ListArea.IsPointerOver || ListArea.IsKeyboardFocusWithin;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VesselListViewModel.HasDetail))
            UpdateDetailPane();
    }

    private void OnScrollToSelectedRequested(object? sender, EventArgs e) => ScrollToSelected();

    private void OnScopeFlyoutCloseRequested(object? sender, EventArgs e) => FleetScopeButton.Flyout?.Hide();

    private void OnAddVesselFlyoutCloseRequested(object? sender, EventArgs e) => AddFleetVesselButton.Flyout?.Hide();

    // The rows may have changed just now, so scroll after their layout.
    private void ScrollToSelected() => Dispatcher.UIThread.Post(
        () =>
        {
            if (_viewModel?.SelectedRow is { } row)
                VesselList.ScrollIntoView(row);
        },
        DispatcherPriority.Loaded);

    // Without a selection the list has the whole height. The list's share is
    // set first: the splitter saves the pair as soon as both are star-sized.
    private void UpdateDetailPane()
    {
        var list = Body.RowDefinitions[0];
        var detail = Body.RowDefinitions[2];
        var isShown = _viewModel?.HasDetail == true;
        DetailSplitter.IsVisible = isShown;
        if (!isShown)
        {
            detail.MinHeight = 0;
            detail.Height = new GridLength(0);
        }
        else if (!detail.Height.IsStar)
        {
            var share = SplitterPersistence.GetSavedFraction(DetailSplitter) is { } saved and > 0 and < 1
                ? saved
                : DefaultListShare;
            list.Height = new GridLength(share, GridUnitType.Star);
            detail.Height = new GridLength(1 - share, GridUnitType.Star);
            detail.MinHeight = MinDetailHeight;
        }
    }

    // A click centres the map on the row; the keyboard does it with Enter
    // (OnListKeyDown), so the arrow keys can look through the list.
    private void OnListTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
            _viewModel?.CentreOnSelected();
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _viewModel?.SelectedRow is null)
            return;
        _viewModel.CentreOnSelected();
        e.Handled = true;
    }

    // The button goes away when the order is up to date. With the keyboard, go
    // on in the list; with the pointer, the order is held only while it's there.
    private void OnUpdateOrderClick(object? sender, RoutedEventArgs e)
    {
        if (ListArea.IsPointerOver)
            return;
        Dispatcher.UIThread.Post(
            () =>
            {
                var selected = _viewModel?.SelectedRow is { } row ? VesselList.ContainerFromItem(row) : null;
                (selected ?? VesselList.ContainerFromIndex(0))?.Focus(NavigationMethod.Tab);
            },
            DispatcherPriority.Loaded);
    }
}
