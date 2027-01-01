using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

public partial class LibraryPanelView : UserControl
{
    /// <summary>Semi-bold for collection nodes, normal for source nodes.</summary>
    public static readonly IValueConverter BoolToWeight =
        new FuncValueConverter<bool, FontWeight>(isCollection => isCollection ? FontWeight.SemiBold : FontWeight.Normal);

    public LibraryPanelView()
    {
        InitializeComponent();

        var grid = this.FindControl<Grid>("PanelGrid");
        var splitter = this.FindControl<GridSplitter>("TreeSplitter");
        if (grid is not null && splitter is not null)
            FitTreeToContent(grid, splitter);

        var list = this.FindControl<ListBox>("ItemList");
        if (list is not null)
        {
            list.ContainerPrepared += OnListContainerPrepared;
            list.DoubleTapped += OnItemDoubleTapped;
            // The list marks Enter handled itself, so listen for handled events too.
            list.AddHandler(KeyDownEvent, OnItemListKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
        }
    }

    private const double DetailsMinHeight = 60;
    private GridLength _savedDetailsHeight = new(1, GridUnitType.Star);
    private LibraryPanelViewModel? _viewModel;

    /// <summary>
    /// Lists the live feeds under the Add menu's Live feeds header (data source
    /// design note D8). One already subscribed to is shown as added; choosing
    /// it puts it back on the map.
    /// </summary>
    private void OnAddMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout flyout)
            return;
        var header = flyout.Items.OfType<MenuItem>()
            .FirstOrDefault(i => Avalonia.Automation.AutomationProperties.GetAutomationId(i) == "Library.AddMenu.LiveFeeds");
        if (header is null)
            return;
        var start = flyout.Items.IndexOf(header) + 1;
        while (flyout.Items.Count > start)
            flyout.Items.RemoveAt(start);
        var feeds = App.Services.GetService(typeof(Services.Sources.LiveFeedLibrary)) as Services.Sources.LiveFeedLibrary;
        if (feeds is null)
            return;
        var subscribed = feeds.Subscribed;
        foreach (var registration in feeds.Offered)
        {
            var name = Services.LocalizedText.OfSource(registration.DisplayName);
            var item = new MenuItem
            {
                Header = subscribed.Contains(registration.Id)
                    ? string.Format(System.Globalization.CultureInfo.CurrentCulture, EncDotNet.S100.Viewer.Resources.Strings.Label_DataSourceAlreadyAddedFormat, name)
                    : name,
            };
            ToolTip.SetTip(item, registration.Description is { } description ? Services.LocalizedText.OfSource(description) : null);
            Avalonia.Automation.AutomationProperties.SetAutomationId(item, "Library.AddMenu.LiveFeed." + registration.Id);
            Avalonia.Automation.AutomationProperties.SetName(item, name);
            item.Click += (_, _) =>
            {
                feeds.Subscribe(registration);
                if (registration.Id == Services.DynamicSources.Ais.AisSource.Id)
                    _viewModel?.ShowAisInputs();
            };
            flyout.Items.Add(item);
        }
    }

    /// <summary>Derives the SECOM tone tints (#883) from the live theme.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Secom.SecomTints.Apply(this);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnPanelPropertyChanged;
            _viewModel.List.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.List.Revealed -= OnRevealed;
        }
        _viewModel = DataContext as LibraryPanelViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnPanelPropertyChanged;
            _viewModel.List.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.List.Revealed += OnRevealed;
            UpdateDetailsRowVisibility(_viewModel.IsDetailsVisible);
        }
    }

    private void OnPanelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryPanelViewModel.IsDetailsVisible) && _viewModel is not null)
            UpdateDetailsRowVisibility(_viewModel.IsDetailsVisible);
    }

    private void UpdateDetailsRowVisibility(bool visible)
    {
        var grid = this.FindControl<Grid>("PanelGrid");
        if (grid is null || grid.RowDefinitions.Count < 6)
            return;
        var row = grid.RowDefinitions[5];
        if (visible)
        {
            row.MinHeight = DetailsMinHeight;
            row.Height = _savedDetailsHeight.IsStar && _savedDetailsHeight.Value > 0
                ? _savedDetailsHeight
                : new GridLength(1, GridUnitType.Star);
        }
        else
        {
            if (row.Height.IsStar && row.Height.Value > 0)
                _savedDetailsHeight = row.Height;
            row.MinHeight = 0;
            row.Height = new GridLength(0);
        }
    }

    /// <summary>"Reveal in Library" from the Timeline (#711): bring the row into view.</summary>
    private void OnRevealed(object? sender, LibraryItemViewModel item)
    {
        if (this.FindControl<ListBox>("ItemList") is { } list)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => list.ScrollIntoView(item), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>A map tap selects a dataset without changing the list: bring its row into view.</summary>
    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryListViewModel.SelectedItem)
            || _viewModel is not { Tap.HasTap: true, List.SelectedItem: { } item }
            || this.FindControl<ListBox>("ItemList") is not { } list)
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() => list.ScrollIntoView(item), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The largest share of the panel the tree takes before it scrolls.</summary>
    internal const double TreeMaxFraction = 0.4;

    /// <summary>
    /// Sizes the tree's row to its content (a few sources shouldn't take half the
    /// dock), capped at <see cref="TreeMaxFraction"/> of the panel — unless the
    /// user has a saved splitter position. Dragging the splitter switches both
    /// rows back to proportional heights, so the position is saved as before.
    /// </summary>
    private static void FitTreeToContent(Grid grid, GridSplitter splitter)
    {
        var treeRow = grid.RowDefinitions[1];
        var listRow = grid.RowDefinitions[3];

        void UpdateCap()
        {
            if (treeRow.Height.IsAuto)
                treeRow.MaxHeight = Math.Max(treeRow.MinHeight, grid.Bounds.Height * TreeMaxFraction);
        }

        grid.AttachedToVisualTree += (_, _) =>
        {
            if (Behaviors.SplitterPersistence.GetSavedFraction(splitter) is null)
            {
                treeRow.Height = GridLength.Auto;
                UpdateCap();
            }
        };
        grid.SizeChanged += (_, _) => UpdateCap();
        splitter.PropertyChanged += (_, e) =>
        {
            // A saved position that arrives after attaching (its binding resolves late) still wins.
            if (e.Property == Behaviors.SplitterPersistence.SavedFractionProperty
                && e.NewValue is double f and > 0 and < 1 && treeRow.Height.IsAuto)
            {
                treeRow.MaxHeight = double.PositiveInfinity;
                treeRow.Height = new GridLength(f, GridUnitType.Star);
                listRow.Height = new GridLength(1 - f, GridUnitType.Star);
            }
        };
        splitter.DragStarted += (_, _) =>
        {
            if (!treeRow.Height.IsAuto)
                return;
            var tree = treeRow.ActualHeight;
            var list = listRow.ActualHeight;
            treeRow.MaxHeight = double.PositiveInfinity;
            treeRow.Height = new GridLength(Math.Max(1, tree), GridUnitType.Star);
            listRow.Height = new GridLength(Math.Max(1, list), GridUnitType.Star);
        };
    }

    private void OnRenameBoxAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty && box.IsVisible)
                {
                    box.Focus();
                    box.SelectAll();
                }
            };
            // Leaving the box commits, as in the routes panel.
            box.LostFocus += (_, _) =>
            {
                if (box.IsVisible && DataContext is LibraryPanelViewModel vm)
                    vm.Tree.CommitRenameCommand.Execute(null);
            };
        }
    }

    private void OnCopySourceUrl(object? sender, RoutedEventArgs e) =>
        CopyToClipboard((DataContext as LibraryPanelViewModel)?.Tree.SelectedNode?.SourceUrl?.AbsoluteUri);

    private void CopyToClipboard(string? text)
    {
        try
        {
            if (text is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                _ = clipboard.SetTextAsync(text);
        }
        catch
        {
            // Best-effort, as in the pick report; clipboard access can fail on some Linux WMs.
        }
    }

    // A shortened value (a download URL, a path) copies in full. Clicking the
    // value is the pointer's shortcut; the copy button beside it is the same
    // action for the keyboard and automation clients (#784).
    private void OnDetailValueTapped(object? sender, TappedEventArgs e) => CopyDetailValue(sender);

    private void OnCopyDetailValue(object? sender, RoutedEventArgs e) => CopyDetailValue(sender);

    private void CopyDetailValue(object? sender) =>
        CopyToClipboard((sender as Control)?.DataContext is LibraryDetailField { CopyValue: { } value } ? value : null);

    // Double-click a dataset, or press Enter on it, to bring it into view
    // (keeping the zoom) and load it. Automation clients select the row and
    // invoke the details pane's Load button (Library.Details.Load) instead (#784).
    private void OnItemDoubleTapped(object? sender, TappedEventArgs e) => OpenSelected();

    private void OnItemListKeyDown(object? sender, KeyEventArgs e)
    {
        // Only Enter on the row itself: a tag's button inside the row has its own.
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is ListBoxItem
            && (DataContext as LibraryPanelViewModel)?.List.SelectedItem is not null)
        {
            OpenSelected();
            e.Handled = true;
        }
    }

    private void OpenSelected()
    {
        if (DataContext is not LibraryPanelViewModel vm)
            return;
        vm.Details.CenterOnItem();
        if (vm.Details.LoadCommand.CanExecute(null))
            vm.Details.LoadCommand.Execute(null);
    }

    private void OnListContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is ListBoxItem item)
        {
            // As in the other list panels: commit selection even when the
            // first click is swallowed by a focus shift from the map. Only the
            // pointer needs this: the keyboard (arrow keys) and automation
            // clients (the row's selection item pattern) select through the
            // ListBox's own selection, which this only backs up (#784).
            item.AddHandler(PointerPressedEvent, OnItemPointerPressed,
                RoutingStrategies.Bubble, handledEventsToo: true);
        }
    }

    private void OnItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is LibraryPanelViewModel vm && sender is ListBoxItem { DataContext: LibraryItemViewModel entry })
            vm.List.SelectedItem = entry;
    }
}
