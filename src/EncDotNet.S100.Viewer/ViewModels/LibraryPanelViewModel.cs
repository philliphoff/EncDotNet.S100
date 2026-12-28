using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// View model for the Library panel (issue #655), which replaces the former
/// S-128 Catalog panel: the user's dataset collections as a tree, the selected
/// node's datasets as a filterable list, and the selected dataset's details —
/// without loading any dataset. Since #1396 it is a shell over those three
/// parts that passes the list's selection to the details pane.
/// </summary>
internal sealed class LibraryPanelViewModel : ViewModelBase, IDisposable
{
    private readonly LibraryTreeViewModel _tree;
    private readonly LibraryListViewModel _list;
    private readonly LibraryDetailsViewModel _details;
    private bool _detailsDismissed;

    /// <param name="tree">The collections and sources.</param>
    /// <param name="list">The selected node's datasets, the filters and the bulk bar.</param>
    /// <param name="details">The selected dataset's details and actions.</param>
    /// <param name="portrayalWarm">The progress line for background chart preparation; <see langword="null"/> where the host runs no warmer.</param>
    /// <param name="aisInputs">The AIS feed's inputs; <see langword="null"/> where the host has none.</param>
    public LibraryPanelViewModel(
        LibraryTreeViewModel tree,
        LibraryListViewModel list,
        LibraryDetailsViewModel details,
        PortrayalWarmStatusViewModel? portrayalWarm,
        AisInputsViewModel? aisInputs = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(details);
        _tree = tree;
        _list = list;
        _details = details;
        PortrayalWarm = portrayalWarm;
        AisInputs = aisInputs;
        DismissDetailsCommand = new RelayCommand(DismissDetails);
        _details.Item = _list.SelectedItem;
        _list.PropertyChanged += OnListPropertyChanged;
        _list.Refreshed += OnListRefreshed;
        _tree.SelectedNodeChanged += OnSelectedNodeChanged;
        _tree.SecomDetailsChanged += OnSecomDetailsChanged;
        if (aisInputs is not null)
        {
            aisInputs.SummaryChanged += OnAisSummaryChanged;
            _tree.SetLiveStatus(AisSource.Id, aisInputs.Summary);
        }
    }

    /// <summary>The collections and sources; the list shows the selected node's datasets.</summary>
    public LibraryTreeViewModel Tree => _tree;

    /// <summary>The selected node's datasets, the filters over them and the bulk bar.</summary>
    public LibraryListViewModel List => _list;

    /// <summary>The details pane: the selected dataset's actions.</summary>
    public LibraryDetailsViewModel Details => _details;

    /// <summary>The map tap's banner and the list at a map location.</summary>
    public LibraryTapViewModel Tap => _list.Tap;

    /// <summary>
    /// The progress line for background chart preparation (#1266), shown under
    /// the bulk bar; <see langword="null"/> where the host runs no warmer.
    /// </summary>
    public PortrayalWarmStatusViewModel? PortrayalWarm { get; }

    /// <summary>The AIS feed's inputs; <see langword="null"/> where the host has none.</summary>
    public AisInputsViewModel? AisInputs { get; }

    /// <summary>Dismisses the bottom details pane (clears dataset selection or hides source settings).</summary>
    public ICommand DismissDetailsCommand { get; }

    /// <summary>True when the AIS feed is selected: its inputs take the place of the datasets and their details.</summary>
    public bool ShowsAisInputs =>
        AisInputs is not null
        && string.Equals(_tree.LiveFeedSettings?.RegistrationId, AisSource.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>Selects the AIS feed in the tree, which shows its inputs; does nothing when it isn't in the Library.</summary>
    /// <param name="inputId">An input to select too, or <see langword="null"/>.</param>
    public void ShowAisInputs(string? inputId = null)
    {
        _tree.SelectLiveFeed(AisSource.Id);
        AisInputs?.Select(inputId);
    }

    /// <summary>True when the details pane shows a SECOM source's Connection: one is selected and no dataset is.</summary>
    public bool ShowsSecomDetails => _tree.SecomDetails?.SourceId is not null && _list.SelectedItem is null;

    /// <summary>True when the details pane shows a live feed's settings (D8): one is selected and no dataset is.</summary>
    public bool ShowsLiveFeedSettings => _tree.LiveFeedSettings?.SourceId is not null && !ShowsAisInputs && _list.SelectedItem is null;

    /// <summary>True when nothing is selected for the details pane (no dataset, SECOM connection, or live-feed settings).</summary>
    public bool ShowsItemPlaceholder => _list.SelectedItem is null && !ShowsSecomDetails && !ShowsLiveFeedSettings;

    /// <summary>
    /// True while the bottom details pane should be expanded: something is
    /// selected (a dataset, SECOM source, or live-feed settings) and it hasn't
    /// been dismissed. Auto-collapses to 0 px when idle.
    /// </summary>
    public bool IsDetailsVisible => !ShowsAisInputs && !ShowsItemPlaceholder && !_detailsDismissed;

    private void DismissDetails()
    {
        if (_list.SelectedItem is not null)
        {
            _list.SelectedItem = null;
            return;
        }

        if (!_detailsDismissed)
        {
            _detailsDismissed = true;
            OnPropertyChanged(nameof(IsDetailsVisible));
        }
    }

    private void OnListPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryListViewModel.SelectedItem))
            return;
        if (_list.SelectedItem is not null)
            _detailsDismissed = false;
        _details.Item = _list.SelectedItem;
        RaiseDetailsShown();
    }

    private void OnSelectedNodeChanged(object? sender, EventArgs e)
    {
        _detailsDismissed = false;
        RaiseDetailsShown();
    }

    private void OnListRefreshed(object? sender, EventArgs e) => _details.Refresh();

    private void OnSecomDetailsChanged(object? sender, EventArgs e) => RaiseDetailsShown();

    private void OnAisSummaryChanged(object? sender, EventArgs e)
    {
        if (AisInputs is not null)
            _tree.SetLiveStatus(AisSource.Id, AisInputs.Summary);
    }

    private void RaiseDetailsShown()
    {
        OnPropertyChanged(nameof(ShowsAisInputs));
        OnPropertyChanged(nameof(ShowsSecomDetails));
        OnPropertyChanged(nameof(ShowsLiveFeedSettings));
        OnPropertyChanged(nameof(ShowsItemPlaceholder));
        OnPropertyChanged(nameof(IsDetailsVisible));
    }

    public void Dispose()
    {
        _list.PropertyChanged -= OnListPropertyChanged;
        _list.Refreshed -= OnListRefreshed;
        _tree.SelectedNodeChanged -= OnSelectedNodeChanged;
        _tree.SecomDetailsChanged -= OnSecomDetailsChanged;
        if (AisInputs is not null)
            AisInputs.SummaryChanged -= OnAisSummaryChanged;
        _list.Dispose();
    }
}
