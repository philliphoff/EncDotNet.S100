using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Views;

public partial class DatasetsView : UserControl
{
    private const double InspectorMinHeight = 80;
    private GridLength _savedInspectorHeight = new(1, GridUnitType.Star);
    private DatasetsViewModel? _boundViewModel;

    public DatasetsView()
    {
        InitializeComponent();
        EmptyAddButton.Click += OnAddClick;
        ToolbarAddButton.Click += OnAddClick;
        ((MenuFlyout)EmptyAddSourceButton.Flyout!).Opening += OnAddSourceFlyoutOpening;
        DataContextChanged += OnDatasetsDataContextChanged;
    }

    private void OnDatasetsDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundViewModel is not null)
            _boundViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _boundViewModel = DataContext as DatasetsViewModel;
        if (_boundViewModel is not null)
        {
            _boundViewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdateInspectorRowVisibility(_boundViewModel.IsInspectorVisible);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DatasetsViewModel.IsInspectorVisible) && _boundViewModel is not null)
            UpdateInspectorRowVisibility(_boundViewModel.IsInspectorVisible);
    }

    private void UpdateInspectorRowVisibility(bool visible)
    {
        if (PopulatedGrid.RowDefinitions.Count < 3)
            return;
        var row = PopulatedGrid.RowDefinitions[2];
        if (visible)
        {
            row.MinHeight = InspectorMinHeight;
            row.Height = _savedInspectorHeight.IsStar && _savedInspectorHeight.Value > 0
                ? _savedInspectorHeight
                : new GridLength(1, GridUnitType.Star);
        }
        else
        {
            if (row.Height.IsStar && row.Height.Value > 0)
                _savedInspectorHeight = row.Height;
            row.MinHeight = 0;
            row.Height = new GridLength(0);
        }
    }

    /// <summary>
    /// The live feeds <b>Add a live feed</b> lists; the app's registered
    /// sources when <see langword="null"/>. Set by tests, which have no app.
    /// </summary>
    internal IReadOnlyList<SourceRegistration>? LiveFeeds { get; set; }

    /// <summary>
    /// What choosing a feed does; subscribing it in the Library's Live feeds
    /// when <see langword="null"/>. Set by tests, which have no app.
    /// </summary>
    internal Action<SourceRegistration>? AddLiveFeed { get; set; }

    /// <summary>
    /// Lists the data sources a user can add (design note D3): those that
    /// need no options, or have defaults. One already in the list is shown
    /// as added, and choosing it selects it.
    /// </summary>
    private void OnAddSourceFlyoutOpening(object? sender, EventArgs e)
    {
        if (DataContext is not DatasetsViewModel vm || sender is not MenuFlyout flyout)
            return;
        var registrations = LiveFeeds
            ?? App.Services.GetService<Services.Sources.SourceDatasetService>()?.Registrations
            ?? [];
        var add = AddLiveFeed
            ?? (registration => App.Services.GetService<Services.Sources.LiveFeedLibrary>()?.Subscribe(registration));
        flyout.Items.Clear();
        foreach (var registration in registrations)
        {
            if (registration.OptionsType is not null && registration.DefaultOptions is null)
                continue; // Needs settings first (slice 9's settings pages).
            var added = vm.FindSource(registration.Id) is not null;
            var name = Services.LocalizedText.OfSource(registration.DisplayName);
            var item = new MenuItem
            {
                Header = added
                    ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Label_DataSourceAlreadyAddedFormat, name)
                    : name,
            };
            ToolTip.SetTip(item, registration.Description is { } description ? Services.LocalizedText.OfSource(description) : null);
            Avalonia.Automation.AutomationProperties.SetAutomationId(item, "Datasets.Toolbar.AddSource." + registration.Id);
            Avalonia.Automation.AutomationProperties.SetName(item, name);
            // D8: subscribing puts it in the Library's Live feeds, which puts it on the map.
            item.Click += (_, _) => add(registration);
            flyout.Items.Add(item);
        }
    }

    /// <summary>
    /// Fills the row menu's <b>Show in</b> with the panes (split map step 2
    /// §2.6, D18): a checked item per pane that toggles the dataset there,
    /// <b>Only Map n</b> per pane, and <b>Every map</b>. It is the keyboard
    /// and automation path of the chips' click and Alt-click.
    /// </summary>
    private void OnRowContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        // Raised by a right-click and by the keyboard's context-menu key,
        // before the row menu opens.
        if (sender is Control { ContextMenu: { } menu, DataContext: DatasetEntry entry })
            FillShowIn(menu, entry);
    }

    private void OnRowMenuFlyoutOpening(object? sender, EventArgs e)
    {
        if (sender is MenuFlyout { Target.DataContext: DatasetEntry entry } flyout)
            FillShowIn(flyout.Items, entry);
    }

    /// <summary>Fills <paramref name="menu"/>'s <b>Show in</b> submenu for <paramref name="entry"/>.</summary>
    internal static void FillShowIn(ContextMenu menu, DatasetEntry entry) =>
        FillShowIn(menu.Items, entry);

    private static void FillShowIn(System.Collections.IEnumerable items, DatasetEntry entry)
    {
        if (items.OfType<MenuItem>().FirstOrDefault(i => AutomationProperties.GetAutomationId(i) == "Datasets.RowMenu.ShowIn") is not { } showIn)
            return;
        showIn.Items.Clear();
        var chips = entry.PaneChips;
        foreach (var chip in chips)
        {
            showIn.Items.Add(ShowInItem(
                chip.Pane.Title,
                "Datasets.RowMenu.ShowIn.Map",
                chip.ToggleCommand,
                isChecked: chip.IsShown == true));
        }
        if (chips.Count > 0)
            showIn.Items.Add(new Separator());
        foreach (var chip in chips)
        {
            showIn.Items.Add(ShowInItem(
                string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Menu_ShowOnlyInFormat, chip.Pane.Title),
                "Datasets.RowMenu.ShowIn.Only",
                chip.ShowOnlyCommand,
                isChecked: null));
        }
        showIn.Items.Add(ShowInItem(
            Strings.Menu_ShowInEveryMap,
            "Datasets.RowMenu.ShowIn.Every",
            new CommunityToolkit.Mvvm.Input.RelayCommand(() => entry.SetVisible(true)),
            isChecked: null));
    }

    private static MenuItem ShowInItem(string header, string automationId, System.Windows.Input.ICommand command, bool? isChecked)
    {
        var item = new MenuItem { Header = header, Command = command };
        if (isChecked is { } value)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = value;
        }
        AutomationProperties.SetAutomationId(item, automationId);
        AutomationProperties.SetName(item, header);
        return item;
    }

    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DatasetsViewModel vm) return;

        var fileDialog = App.Services.GetRequiredService<IFileDialogService>();
        var paths = await fileDialog.OpenDatasetsAsync(TopLevel.GetTopLevel(this), allowMultiple: false);
        if (paths.Count == 0) return;

        var path = paths[0];
        if (!File.Exists(path)) return;

        var spec = DatasetPipelineFactory.DetectProductSpec(path);
        if (spec is null)
        {
            vm.ReportUnrecognizedFile(path);
            return;
        }

        var entry = vm.Add(path, spec);
        vm.RequestLoad(entry);
    }

    private async void OnDatasetDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not DatasetsViewModel vm) return;

        // Walk up from the tapped element to find the DatasetEntry data context
        if (e.Source is Control source)
        {
            var current = source;
            while (current is not null)
            {
                if (current.DataContext is DatasetEntry entry)
                {
                    // Reveal: ensure the dataset is loaded, then fly the map to
                    // its extent — including exchange-set cells that have zoomed
                    // out of view (issue #446). Awaited (async void, like the
                    // other event handlers here) so a fault surfaces on the UI
                    // thread instead of becoming an unobserved task exception.
                    await vm.RevealDatasetAsync(entry);
                    return;
                }
                current = current.Parent as Control;
            }
        }
    }
}
