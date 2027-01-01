using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;
using Mapsui;
using Mapsui.Projections;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Vessels panel: the AIS targets, filtered, searched and sorted, over the
/// detail of the selected one.
/// </summary>
/// <remarks>
/// <para>
/// The sources report hundreds of changes a second on any thread, so the panel
/// doesn't listen to them: a timer on the UI thread reads their current
/// features twice a second and each row raises only what changed. Nothing is
/// read while nobody looks (<see cref="IsShown"/>).
/// </para>
/// <para>
/// Rows keep their order while the user is in the list
/// (<see cref="IsOrderHeld"/>), and otherwise change it at most every
/// <see cref="ReorderInterval"/>. A change of order is one collection reset.
/// </para>
/// </remarks>
internal sealed class VesselListViewModel : ViewModelBase
{
    /// <summary>The shortest time between two changes of order the user didn't ask for.</summary>
    internal static readonly TimeSpan ReorderInterval = TimeSpan.FromSeconds(5);

    private const string AisRendererKey = "vessel.ais";

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(500);

    private readonly IDynamicFeatureSource? _ownShipSource;
    private readonly ICapabilityAccessor<IMapViewportController> _viewport;
    private readonly VesselListServices _services;
    private readonly VesselDetailActions _detailActions;
    private readonly Dictionary<string, VesselListItem> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<VesselDetailViewModel, VesselListItem> _cards = [];

    private volatile IDynamicFeatureSource? _ais;
    private volatile IDynamicFeatureSource? _helmTargetSource;
    private volatile bool _isSourceNew;
    private DispatcherTimer? _timer;
    private VesselTextContext _context;
    private VesselSnapshot? _ownShip;
    private VesselListItem? _selected;
    private bool _isOwnShipSelected;
    private bool _isArranging;
    private DateTimeOffset _arrangedAt = DateTimeOffset.MinValue;
    private VesselSort _arrangedSort;
    private bool _isShown;
    private bool _isOrderHeld;
    private VesselFilter _filter;
    private VesselSort _sort;
    private string _searchText = string.Empty;
    private int _pendingMoves;
    private string _allText = string.Empty;
    private string _underWayText = string.Empty;
    private string _closeText = string.Empty;
    private string _ownShipText = string.Empty;
    private string? _emptyTitle;
    private string _emptyDescription = string.Empty;
    private bool _isNothingClose;
    private string? _closeLimitsText;
    private string _inputsText = string.Empty;
    private bool _hasInputProblem;
    private string _scopeText = Strings.Fleet_Scope_AllTraffic;
    private string _fleetStatusText = string.Empty;
    private IReadOnlyList<FleetScopeOption> _scopeOptions = [];
    private readonly List<GeoPosition> _fleetPositions = [];
    private FleetEditorViewModel? _fleetEditor;
    private FleetVesselAddViewModel? _addVesselEditor;

    /// <summary>Creates the panel's view model. <see cref="StartUpdating"/> keeps it up to date.</summary>
    /// <param name="sources">The dynamic sources, own ship's among them.</param>
    /// <param name="viewport">The map, to centre on a vessel.</param>
    /// <param name="services">What else the panel uses.</param>
    public VesselListViewModel(
        IEnumerable<IDynamicFeatureSource> sources,
        ICapabilityAccessor<IMapViewportController> viewport,
        VesselListServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(viewport);
        var all = sources.ToArray();
        _ais = all.FirstOrDefault(s => s.Metadata.RendererKey == AisRendererKey);
        _ownShipSource = all.FirstOrDefault(s => s.Metadata.RendererKey == OwnShipSource.FeatureKind);
        _viewport = viewport;
        _services = services ?? new VesselListServices();
        _detailActions = new VesselDetailActions
        {
            Alerts = _services.Alerts,
            TakeHelm = _services.Helm is null ? null : (mmsi, mode) => HelmRequested?.Invoke(this, new VesselHelmRequest(mmsi, mode)),
            ReleaseHelm = _services.Helm is null ? null : () => ReleaseHelmRequested?.Invoke(this, EventArgs.Empty),
            ShowInVessels = ShowVessel,
            Tags = _services.Tags,
            Fleets = _services.Fleets,
            Voyages = _services.Voyages,
            VoyageRisks = _services.VoyageRisks,
            ShowRoute = _services.ShowRoute,
        };
        Detail = new VesselDetailViewModel(_detailActions, "Vessels");
        Display = _services.Traffic is { } traffic ? new VesselDisplayViewModel(traffic, _services.EditLimits) : null;
        if (_services.Tags is { } tags)
        {
            TagFilter = new VesselTagFilterViewModel(tags, _services.Fleets, _services.Dispatch);
            TagFilter.Changed += (_, _) => Arrange(isAsked: true);
        }

        UpdateOrderCommand = new RelayCommand(() => Arrange(isAsked: true));
        SelectOwnShipCommand = new RelayCommand(() =>
        {
            SelectOwnShip();
            CentreOnSelected();
        });
        ShowOwnShipCommand = new RelayCommand(() => _services.ShowOwnShip?.Invoke(), () => _services.ShowOwnShip is not null);
        ShowInputsCommand = new RelayCommand(() => _services.ShowInputs?.Invoke(), () => _services.ShowInputs is not null);
        EditLimitsCommand = new RelayCommand(() => _services.EditLimits?.Invoke(), () => _services.EditLimits is not null);
        ZoomToFleetCommand = new RelayCommand(ZoomToFleet, () => _fleetPositions.Count > 0);
        NewFleetCommand = new RelayCommand(BeginNewFleet, () => _services.Fleets is not null);
        EditActiveFleetCommand = new RelayCommand(BeginEditActiveFleet, () => CanManageActiveFleet);
        DeleteActiveFleetCommand = new RelayCommand(DeleteActiveFleet, () => CanManageActiveFleet);
        BeginAddFleetVesselCommand = new RelayCommand(BeginAddFleetVessel, () => CanManageActiveFleet);
        ImportFleetCommand = new AsyncRelayCommand(ImportFleetAsync, () => _services.Fleets is not null && _services.PickFleetImportFile is not null);
        ExportFleetJsonCommand = new AsyncRelayCommand(ExportFleetJsonAsync, () => _services.Fleets is not null && _services.PickFleetExportJsonFile is not null && HasFleets);
        ExportFleetCsvCommand = new AsyncRelayCommand(ExportFleetCsvAsync, () => _services.Fleets is not null && _services.PickFleetExportCsvFile is not null && IsSingleFleetSelected);
        ManageFleetSourcesCommand = new RelayCommand(
            () =>
            {
                ScopeFlyoutCloseRequested?.Invoke(this, EventArgs.Empty);
                _services.ManageFleetSources?.Invoke();
            },
            () => _services.ManageFleetSources is not null);

        // All last as long as the panel and raise on the UI thread.
        if (_services.Alerts is { } alerts)
            alerts.Changed += (_, _) => RefreshIfNeeded();
        if (_services.Traffic is { } settings)
            settings.Changed += (_, _) => RefreshIfNeeded();
        if (_services.Selection is { } selection)
            selection.Changed += (_, _) => FollowSelection(selection.Mmsi);
        if (_services.Tags is { } tagState)
            tagState.Changed += (_, _) => Refresh();
        if (_services.Voyages is { } voyages)
            voyages.Changed += (_, _) => Refresh();
        if (_services.VoyageRisks is { } risks)
            risks.Changed += (_, _) => Refresh();
        if (_services.Compliance is { } compliance)
            compliance.Changed += (_, _) => RefreshIfNeeded();
        if (_services.Fleets is { } fleetState)
        {
            fleetState.Changed += (_, _) =>
            {
                if (_services.Dispatch is { } dispatch)
                    dispatch(OnFleetsChanged);
                else
                    OnFleetsChanged();
            };
        }

        _context = CreateContext();
        RebuildScopeOptions();
        Refresh();
    }

    /// <summary>Raised with the vessel own ship is to start from or shadow.</summary>
    public event EventHandler<VesselHelmRequest>? HelmRequested;

    /// <summary>Raised when own ship is to release the vessel it started from or shadows.</summary>
    public event EventHandler? ReleaseHelmRequested;

    /// <summary>Raised when the list should scroll to <see cref="SelectedRow"/>.</summary>
    public event EventHandler? ScrollToSelectedRequested;

    /// <summary>Raised when the fleet scope flyout should close.</summary>
    public event EventHandler? ScopeFlyoutCloseRequested;

    /// <summary>Raised when the add-vessel flyout should close.</summary>
    public event EventHandler? AddVesselFlyoutCloseRequested;

    /// <summary>The rows, in the order shown.</summary>
    public BulkObservableCollection<VesselListItem> Vessels { get; } = [];

    /// <summary>The detail of the selected vessel or own ship.</summary>
    public VesselDetailViewModel Detail { get; }

    /// <summary>The Vessel display flyout, or <see langword="null"/> without its settings.</summary>
    public VesselDisplayViewModel? Display { get; }

    /// <summary>The tag filter beside the search, or <see langword="null"/> without tags.</summary>
    public VesselTagFilterViewModel? TagFilter { get; }

    /// <summary>Puts the rows in order now, although the order is held.</summary>
    public RelayCommand UpdateOrderCommand { get; }

    /// <summary>Selects own ship and centres the map on it.</summary>
    public RelayCommand SelectOwnShipCommand { get; }

    /// <summary>Turns own ship on.</summary>
    public RelayCommand ShowOwnShipCommand { get; }

    /// <summary>Opens the AIS inputs in the Library.</summary>
    public RelayCommand ShowInputsCommand { get; }

    /// <summary>Opens Settings › Vessels.</summary>
    public RelayCommand EditLimitsCommand { get; }

    /// <summary>Zooms the map viewport to fit all located vessels in the active fleet scope.</summary>
    public RelayCommand ZoomToFleetCommand { get; }

    /// <summary>Opens the inline editor to create a new managed fleet.</summary>
    public RelayCommand NewFleetCommand { get; }

    /// <summary>Opens the inline editor to rename or recolour the active fleet.</summary>
    public RelayCommand EditActiveFleetCommand { get; }

    /// <summary>Deletes the active fleet.</summary>
    public RelayCommand DeleteActiveFleetCommand { get; }

    /// <summary>Opens the add-vessel flyout for the active fleet.</summary>
    public RelayCommand BeginAddFleetVesselCommand { get; }

    /// <summary>Imports a JSON or CSV fleet file.</summary>
    public IAsyncRelayCommand ImportFleetCommand { get; }

    /// <summary>Exports the active fleet (or all fleets) as a JSON manifest.</summary>
    public IAsyncRelayCommand ExportFleetJsonCommand { get; }

    /// <summary>Exports the active fleet as a CSV table.</summary>
    public IAsyncRelayCommand ExportFleetCsvCommand { get; }

    /// <summary>Whether the panel is on screen. The view sets it.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (!SetProperty(ref _isShown, value) || !value)
                return;
            // The order it had when it was last seen is out of date.
            _arrangedAt = DateTimeOffset.MinValue;
            Refresh();
        }
    }

    /// <summary>Whether the pointer or the keyboard focus is in the list, so rows don't move. The view sets it.</summary>
    public bool IsOrderHeld
    {
        get => _isOrderHeld;
        set
        {
            if (SetProperty(ref _isOrderHeld, value) && !value)
                PendingMoves = 0;
        }
    }

    /// <summary>How many rows would move or leave if the order weren't held.</summary>
    public int PendingMoves
    {
        get => _pendingMoves;
        private set
        {
            if (!SetProperty(ref _pendingMoves, value))
                return;
            OnPropertyChanged(nameof(HasPendingMoves));
            OnPropertyChanged(nameof(PendingMovesText));
        }
    }

    /// <summary>Whether the order shown is out of date.</summary>
    public bool HasPendingMoves => PendingMoves > 0;

    /// <summary>"2 vessels would move".</summary>
    public string PendingMovesText => Strings.Vessels_WouldMove.Format(PendingMoves);

    /// <summary>A part of the name or MMSI to look for.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
                Arrange(isAsked: true);
        }
    }

    /// <summary>Which vessels are listed.</summary>
    public VesselFilter Filter
    {
        get => _filter;
        set
        {
            if (!SetProperty(ref _filter, value))
                return;
            OnPropertyChanged(nameof(IsAllChosen));
            OnPropertyChanged(nameof(IsUnderWayChosen));
            OnPropertyChanged(nameof(IsCloseChosen));
            Arrange(isAsked: true);
        }
    }

    /// <summary>Whether the All segment is chosen.</summary>
    public bool IsAllChosen
    {
        get => Filter == VesselFilter.All;
        set => Choose(value, VesselFilter.All);
    }

    /// <summary>Whether the Under way segment is chosen.</summary>
    public bool IsUnderWayChosen
    {
        get => Filter == VesselFilter.UnderWay;
        set => Choose(value, VesselFilter.UnderWay);
    }

    /// <summary>Whether the Close segment is chosen.</summary>
    public bool IsCloseChosen
    {
        get => Filter == VesselFilter.Close;
        set => Choose(value, VesselFilter.Close);
    }

    /// <summary>"All 214". The counts ignore the search.</summary>
    public string AllText
    {
        get => _allText;
        private set => SetProperty(ref _allText, value);
    }

    /// <summary>"Under way 96".</summary>
    public string UnderWayText
    {
        get => _underWayText;
        private set => SetProperty(ref _underWayText, value);
    }

    /// <summary>"Close 3", or "Close –" while own ship is off.</summary>
    public string CloseText
    {
        get => _closeText;
        private set => SetProperty(ref _closeText, value);
    }

    /// <summary>The order the user chose.</summary>
    public VesselSort Sort
    {
        get => _sort;
        set
        {
            if (!SetProperty(ref _sort, value))
                return;
            RaiseSortChanged();
            Arrange(isAsked: true);
        }
    }

    /// <summary>The order in use: by name while own ship is off, since the others need it.</summary>
    public VesselSort EffectiveSort => IsOwnShipOn ? Sort : VesselSort.Name;

    /// <summary>The name of <see cref="EffectiveSort"/>.</summary>
    public string SortText => EffectiveSort switch
    {
        VesselSort.Distance => Strings.Vessels_Sort_Distance,
        VesselSort.ClosestApproach => Strings.Vessels_Sort_ClosestApproach,
        _ => Strings.Vessels_Sort_Name,
    };

    /// <summary>Whether vessels are sorted by distance.</summary>
    public bool IsSortedByDistance
    {
        get => EffectiveSort == VesselSort.Distance;
        set => Choose(value, VesselSort.Distance);
    }

    /// <summary>Whether vessels are sorted by closest approach.</summary>
    public bool IsSortedByClosestApproach
    {
        get => EffectiveSort == VesselSort.ClosestApproach;
        set => Choose(value, VesselSort.ClosestApproach);
    }

    /// <summary>Whether vessels are sorted by name.</summary>
    public bool IsSortedByName
    {
        get => EffectiveSort == VesselSort.Name;
        set => Choose(value, VesselSort.Name);
    }

    /// <summary>Whether an AIS layer is loaded.</summary>
    public bool HasAis => _ais is not null;

    /// <summary>Whether at least one managed fleet is defined.</summary>
    public bool HasFleets => _services.Fleets?.HasFleets == true;

    /// <summary>Whether the fleet scope bar is shown.</summary>
    public bool ShowsScopeBar => _services.Fleets is not null && (HasAis || HasFleets);

    /// <summary>Whether the search, filter, and sort controls are shown.</summary>
    public bool ShowsControls => HasAis || IsFleetScopeActive;

    /// <summary>Whether a managed fleet scope (all fleets or a specific fleet) is active.</summary>
    public bool IsFleetScopeActive => _services.Fleets?.IsFleetScopeActive == true;

    /// <summary>The active single fleet, or <see langword="null"/> in All traffic / All fleets mode.</summary>
    public FleetDefinition? ActiveFleet =>
        _services.Fleets is { ActiveScopeFleetId: { } scope } fleets
        && !string.Equals(scope, FleetState.AllFleetsScopeId, StringComparison.Ordinal)
            ? fleets.Monitor.GetFleet(scope)
            : null;

    /// <summary>Whether a single specific fleet is currently selected.</summary>
    public bool IsSingleFleetSelected => ActiveFleet is not null;

    /// <summary>Whether vessels can be added to or settings edited on the active fleet.</summary>
    public bool CanManageActiveFleet => ActiveFleet is { IsReadOnly: false };

    /// <summary>Whether external fleet provider sources can be configured from this panel (#2226).</summary>
    public bool CanManageFleetSources => _services.ManageFleetSources is not null;

    /// <summary>Opens the Fleet Sources configuration dialog (#2226).</summary>
    public IRelayCommand ManageFleetSourcesCommand { get; }

    /// <summary>Whether the active single fleet is synced from an external provider (#2226).</summary>
    public bool HasActiveFleetSyncBadge => ActiveFleetSyncMetadata is not null;

    /// <summary>Whether the active synced fleet is showing cached offline data (#2226).</summary>
    public bool IsActiveFleetStale => ActiveFleetSyncMetadata?.IsStale == true;

    /// <summary>Short badge label ("Synced" or "Stale") for a provider-owned active fleet (#2226).</summary>
    public string ActiveFleetSyncBadgeText => ActiveFleetSyncMetadata switch
    {
        null => string.Empty,
        { IsStale: true } => Strings.Fleet_Badge_Stale,
        _ => Strings.Fleet_Badge_Synced,
    };

    /// <summary>Tooltip describing the external provider and freshness of the active synced fleet (#2226).</summary>
    public string ActiveFleetSyncTooltip
    {
        get
        {
            if (ActiveFleetSyncMetadata is not { } meta)
                return string.Empty;

            var provider = string.IsNullOrWhiteSpace(meta.ProviderName) ? Strings.Fleet_Badge_DefaultProvider : meta.ProviderName;
            if (meta.LastSyncedAt is { } syncedAt)
            {
                var when = syncedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.CurrentCulture);
                return VesselText.Format(
                    meta.IsStale ? Strings.Fleet_Badge_StaleAtTooltipFormat : Strings.Fleet_Badge_SyncedAtTooltipFormat,
                    provider,
                    when);
            }

            return VesselText.Format(
                meta.IsStale ? Strings.Fleet_Badge_StaleTooltipFormat : Strings.Fleet_Badge_SyncedTooltipFormat,
                provider);
        }
    }

    private FleetSyncMetadata? ActiveFleetSyncMetadata =>
        ActiveFleet is { } fleet && _services.Fleets is { } fleets
            ? fleets.GetProviderInfo(fleet.Id)
            : null;

    /// <summary>Current scope button label: "All traffic", "All fleets (5)", or "Pacific Tankers (3)".</summary>
    public string ScopeText
    {
        get => _scopeText;
        private set => SetProperty(ref _scopeText, value);
    }

    /// <summary>Status rollup text for the active fleet scope, e.g. "2 live · 1 silent · 1 waiting".</summary>
    public string FleetStatusText
    {
        get => _fleetStatusText;
        private set => SetProperty(ref _fleetStatusText, value);
    }

    /// <summary>Choices shown inside the scope selector flyout.</summary>
    public IReadOnlyList<FleetScopeOption> ScopeOptions
    {
        get => _scopeOptions;
        private set => SetProperty(ref _scopeOptions, value);
    }

    /// <summary>Whether non-fleet background traffic is dimmed on the map.</summary>
    public bool DimOtherTraffic
    {
        get => _services.Fleets?.DimOtherTraffic == true;
        set
        {
            if (_services.Fleets is { } fleets && fleets.DimOtherTraffic != value)
            {
                fleets.DimOtherTraffic = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Active inline fleet create/edit form, or <see langword="null"/> when closed.</summary>
    public FleetEditorViewModel? FleetEditor
    {
        get => _fleetEditor;
        private set
        {
            if (SetProperty(ref _fleetEditor, value))
                OnPropertyChanged(nameof(IsFleetEditorOpen));
        }
    }

    /// <summary>Whether the inline fleet create/edit form is open.</summary>
    public bool IsFleetEditorOpen => FleetEditor is not null;

    /// <summary>Active add-vessel flyout form for the selected fleet.</summary>
    public FleetVesselAddViewModel? AddVesselEditor
    {
        get => _addVesselEditor;
        private set => SetProperty(ref _addVesselEditor, value);
    }

    /// <summary>Sets the active scope (<see langword="null"/> for All traffic, <c>"*"</c> for All fleets, or a fleet id).</summary>
    /// <param name="fleetId">The scope identifier.</param>
    public void SetFleetScope(string? fleetId)
    {
        if (_services.Fleets is not { } fleets)
            return;
        fleets.ActiveScopeFleetId = fleetId;
        ScopeFlyoutCloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Imports a JSON or CSV fleet file from disk and selects the imported fleet.</summary>
    /// <param name="path">The file path to import.</param>
    public void ImportFleetFromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_services.Fleets is not { } fleets)
            return;

        var content = File.ReadAllText(path);
        if (string.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(name))
                name = Strings.Fleet_Scope_AllFleets;
            var imported = fleets.ImportCsv(content, name);
            fleets.ActiveScopeFleetId = imported.Id;
            NotifyInfo(Strings.Fleet_Toast_ImportedTitle, Strings.Fleet_Toast_Imported.Format(1));
        }
        else
        {
            var imported = fleets.ImportJson(content);
            if (imported.Count == 1)
                fleets.ActiveScopeFleetId = imported[0].Id;
            else if (imported.Count > 1)
                fleets.ActiveScopeFleetId = FleetState.AllFleetsScopeId;
            NotifyInfo(Strings.Fleet_Toast_ImportedTitle, Strings.Fleet_Toast_Imported.Format(imported.Count));
        }
    }

    /// <summary>Whether own ship is on, which distances and closest approaches need.</summary>
    public bool IsOwnShipOn => _ownShip is not null;

    /// <summary>Whether to say that own ship is off.</summary>
    public bool ShowsOwnShipOff => HasAis && !IsOwnShipOn;

    /// <summary>Own ship's second line: "Simulated · 040° · 11.0 kn".</summary>
    public string OwnShipText
    {
        get => _ownShipText;
        private set => SetProperty(ref _ownShipText, value);
    }

    /// <summary>Whether the detail shows own ship.</summary>
    public bool IsOwnShipSelected
    {
        get => _isOwnShipSelected;
        private set
        {
            if (SetProperty(ref _isOwnShipSelected, value))
                OnPropertyChanged(nameof(HasDetail));
        }
    }

    /// <summary>The selected vessel, also when no row shows it.</summary>
    public VesselListItem? Selected => _selected;

    /// <summary>
    /// The selected row, for the list to bind to. Setting it selects the
    /// vessel without moving the map, so the arrow keys can look through the list.
    /// </summary>
    public VesselListItem? SelectedRow
    {
        get => _selected is { } selected && Vessels.Contains(selected) ? selected : null;
        set
        {
            // The list clears its selection while its rows are replaced.
            if (!_isArranging)
                Select(value);
        }
    }

    /// <summary>Whether a vessel or own ship is selected.</summary>
    public bool HasDetail => _selected is not null || IsOwnShipSelected;

    /// <summary>Why the list is empty, or <see langword="null"/> when it isn't.</summary>
    public string? EmptyTitle
    {
        get => _emptyTitle;
        private set
        {
            if (SetProperty(ref _emptyTitle, value))
                OnPropertyChanged(nameof(IsEmpty));
        }
    }

    /// <summary>More on why the list is empty.</summary>
    public string EmptyDescription
    {
        get => _emptyDescription;
        private set => SetProperty(ref _emptyDescription, value);
    }

    /// <summary>Whether the list is empty.</summary>
    public bool IsEmpty => EmptyTitle is not null;

    /// <summary>Whether the list is empty because close approaches were looked for and there are none.</summary>
    public bool IsNothingClose
    {
        get => _isNothingClose;
        private set => SetProperty(ref _isNothingClose, value);
    }

    /// <summary>What counts as close, under the close approaches; <see langword="null"/> otherwise.</summary>
    public string? CloseLimitsText
    {
        get => _closeLimitsText;
        private set => SetProperty(ref _closeLimitsText, value);
    }

    /// <summary>"3 inputs receiving", or which one isn't connecting.</summary>
    public string InputsText
    {
        get => _inputsText;
        private set => SetProperty(ref _inputsText, value);
    }

    /// <summary>Whether an input fails or none receives.</summary>
    public bool HasInputProblem
    {
        get => _hasInputProblem;
        private set => SetProperty(ref _hasInputProblem, value);
    }

    /// <summary>Whether the panel knows how the inputs are doing.</summary>
    public bool ShowsInputs => HasAis && _services.Inputs is not null;

    /// <summary>Starts reading the sources on the UI thread.</summary>
    public void StartUpdating()
    {
        if (_timer is not null)
            return;
        _timer = new DispatcherTimer { Interval = RefreshInterval };
        _timer.Tick += (_, _) => RefreshIfNeeded();
        _timer.Start();
    }

    /// <summary>
    /// Follows the loaded AIS layer, or none when it's removed. It shows at
    /// the next update, since this can be called on any thread.
    /// </summary>
    /// <param name="ais">The vessels to list, without the one own ship follows.</param>
    /// <param name="helmTargetSource">The same with that vessel, for its name.</param>
    public void SetAisSource(IDynamicFeatureSource? ais, IDynamicFeatureSource? helmTargetSource)
    {
        _ais = ais;
        _helmTargetSource = helmTargetSource;
        _isSourceNew = true;
    }

    /// <summary>Selects own ship after it starts following a vessel, which leaves the list.</summary>
    public void HandleHelmEngaged()
    {
        Refresh();
        SelectOwnShip();
        Arrange(isAsked: true);
    }

    /// <summary>Updates own ship after it stops following a vessel.</summary>
    public void HandleHelmDisengaged() => Refresh();

    /// <summary>Opens the panel with a vessel selected, clearing a filter or search that hides it.</summary>
    /// <param name="mmsi">The vessel.</param>
    public void ShowVessel(uint mmsi)
    {
        if (IsFleetScopeActive && _services.Fleets is { } fleets && !fleets.GetActiveScopeBoundMmsis().Contains(mmsi))
            fleets.ActiveScopeFleetId = null;

        Refresh();
        if (Find(mmsi) is { } item)
        {
            Select(item);
            if (!item.IsExpired && !Matches(item))
            {
                Filter = VesselFilter.All;
                TagFilter?.Clear();
                SearchText = string.Empty;
            }

            if (!item.IsExpired && !Vessels.Contains(item))
                Arrange(isAsked: true);
        }

        _services.ShowPanel?.Invoke();
        ScrollToSelectedRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the panel with the close approaches listed.</summary>
    public void ShowCloseApproaches()
    {
        Refresh();
        SearchText = string.Empty;
        Filter = VesselFilter.Close;
        _services.ShowPanel?.Invoke();
    }

    /// <summary>Centres the map on what's selected, at the same scale.</summary>
    public void CentreOnSelected()
    {
        if ((IsOwnShipSelected ? _ownShip : _selected?.Vessel)?.Position is { } position)
            _viewport.Current?.CenterOn(position.Latitude, position.Longitude);
    }

    /// <summary>
    /// The detail of a picked vessel, kept up to date until it's released, or
    /// <see langword="null"/> when the AIS layer doesn't have the vessel.
    /// </summary>
    /// <param name="mmsi">The vessel.</param>
    public VesselDetailViewModel? CreateCard(uint mmsi)
    {
        Refresh();
        if (Find(mmsi) is not { } item)
            return null;
        var card = new VesselDetailViewModel(_detailActions, "PickReport.Vessel", released => _cards.Remove(released));
        _cards.Add(card, item);
        UpdateCard(card, item);
        return card;
    }

    /// <summary>Reads the sources and updates the rows, the detail and, if it's time, the order.</summary>
    internal void Refresh()
    {
        _isSourceNew = false;
        _context = CreateContext();
        UpdateOwnShip();
        UpdateVessels();
        UpdateCounts();
        Arrange(isAsked: false);
        UpdateInputs();
        RebuildScopeOptions();
        OnPropertyChanged(nameof(HasAis));
        OnPropertyChanged(nameof(HasFleets));
        OnPropertyChanged(nameof(ShowsScopeBar));
        OnPropertyChanged(nameof(ShowsControls));
        OnPropertyChanged(nameof(IsFleetScopeActive));
        OnPropertyChanged(nameof(ActiveFleet));
        OnPropertyChanged(nameof(IsSingleFleetSelected));
        OnPropertyChanged(nameof(CanManageActiveFleet));
        OnPropertyChanged(nameof(HasActiveFleetSyncBadge));
        OnPropertyChanged(nameof(IsActiveFleetStale));
        OnPropertyChanged(nameof(ActiveFleetSyncBadgeText));
        OnPropertyChanged(nameof(ActiveFleetSyncTooltip));
        OnPropertyChanged(nameof(DimOtherTraffic));
        OnPropertyChanged(nameof(ShowsInputs));
        OnPropertyChanged(nameof(ShowsOwnShipOff));
        ZoomToFleetCommand.NotifyCanExecuteChanged();
        EditActiveFleetCommand.NotifyCanExecuteChanged();
        DeleteActiveFleetCommand.NotifyCanExecuteChanged();
        BeginAddFleetVesselCommand.NotifyCanExecuteChanged();
        ExportFleetJsonCommand.NotifyCanExecuteChanged();
        ExportFleetCsvCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Refreshes if anything shows the vessels, or an alert's vessel has to be remembered.</summary>
    internal void RefreshIfNeeded()
    {
        if (IsShown || _isSourceNew || _cards.Count > 0 || _services.Alerts?.Alerts.Any(a => a.Watch is null) == true)
            Refresh();
    }

    private static VesselAlertMark MarkOf(TrafficAlertResponse response) => response switch
    {
        TrafficAlertResponse.Acknowledged => VesselAlertMark.Acknowledged,
        TrafficAlertResponse.Muted => VesselAlertMark.Muted,
        _ => VesselAlertMark.New,
    };

    private static bool IsIn(VesselListItem item, VesselFilter filter) => filter switch
    {
        VesselFilter.UnderWay => !item.IsUnheard && !item.IsSilent && item.Vessel is { IsStationary: false, IsOwnTransponder: false },
        VesselFilter.Close => item.HasAlert,
        _ => true,
    };

    private uint? FollowedMmsi => _services.Helm is { IsActive: true } helm ? helm.FollowedMmsi : null;

    private VesselTrafficSettings Settings => _services.Traffic?.Current ?? new VesselTrafficSettings();

    private VesselListItem? Find(uint mmsi) => _items.GetValueOrDefault(AisDynamicFeatureSource.FeatureIdForMmsi(mmsi));

    private VesselTextContext CreateContext() => new()
    {
        Now = _services.Time.GetUtcNow(),
        Horizon = Settings.ToThresholds().LookaheadHorizon,
        TimeFormat = _services.TimeFormat?.Current ?? TimeFormat.Local,
        IsOwnShipSimulated = (_services.IsOwnShipSimulatedProvider?.Invoke() ?? _services.IsOwnShipSimulated) && FollowedMmsi is null,
        Inputs = _services.Inputs?.Inputs ?? [],
    };

    private void UpdateOwnShip()
    {
        var wasOn = IsOwnShipOn;

        // The source has no feature while own ship is off.
        _ownShip = _ownShipSource?.CurrentFeatures
            .Select(f => VesselSnapshot.From(f, own: null))
            .FirstOrDefault(v => v is not null);
        OwnShipText = _ownShip is { } own
            ? VesselText.Join(OwnShipStateText(), VesselText.CourseAndSpeed(own.CourseDegrees, own.SpeedKnots))
            : string.Empty;
        if (wasOn == IsOwnShipOn)
            return;
        if (!IsOwnShipOn)
            IsOwnShipSelected = false;
        OnPropertyChanged(nameof(IsOwnShipOn));
        RaiseSortChanged();
    }

    private string? OwnShipStateText()
    {
        if (FollowedMmsi is not { } mmsi || _services.Helm?.Status is not { } status)
            return _context.IsOwnShipSimulated ? Strings.Vessels_OwnShip_Simulated : null;

        var id = AisDynamicFeatureSource.FeatureIdForMmsi(mmsi);
        var name = status.Name ?? (_helmTargetSource?.CurrentFeatures.FirstOrDefault(f => f.Id == id) is { } feature
            ? VesselSnapshot.From(feature, own: null)?.Name
            : null);
        var text = VesselText.Format(
            status.IsWaiting ? Strings.Vessels_OwnShip_WaitingFormat
            : status.IsShadowing ? Strings.OwnShipPanel_ShadowingFormat
            : Strings.OwnShipPanel_StartedFromFormat,
            VesselText.Name(name, mmsi));
        return status.IsLost ? VesselText.Join(text, ViewModels.OwnShipText.VesselState(status)) : text;
    }

    private void UpdateVessels()
    {
        var fleets = _services.Fleets;
        var ais = _ais;

        if (ais is null && !IsFleetScopeActive)
        {
            // Without the layer nothing is known about any vessel.
            foreach (var item in _items.Values)
                item.Expire();
            Select(null);
            _services.Selection?.Select(null);
            _fleetPositions.Clear();
            FleetStatusText = string.Empty;
            return;
        }

        // Only own ship's: those between two other vessels are in the Watch panel.
        var alerts = new Dictionary<string, TrafficAlert>(StringComparer.Ordinal);
        foreach (var own in _services.Alerts?.Alerts ?? [])
        {
            if (own.Mmsi is { } mmsi)
                alerts.Add(AisDynamicFeatureSource.FeatureIdForMmsi(mmsi), own);
        }

        var features = ais?.CurrentFeatures ?? [];
        if (fleets is not null && features.Count > 0)
            fleets.IngestStaticFromFeatures(features);

        var liveById = new Dictionary<string, VesselSnapshot>(StringComparer.Ordinal);
        var liveByMmsi = new Dictionary<uint, (string Id, VesselSnapshot Snapshot)>();
        foreach (var feature in features)
        {
            if (VesselSnapshot.From(feature, _ownShip?.Position) is not { } vessel)
                continue;
            liveById[feature.Id] = vessel;
            if (vessel.Mmsi is { } mmsi)
                liveByMmsi[mmsi] = (feature.Id, vessel);
        }

        var tracker = ResolveTracker();
        var memberByMmsi = new Dictionary<uint, FleetMemberSnapshot>();
        IReadOnlyList<FleetSnapshot> activeSnapshots = [];
        if (fleets is not null && fleets.HasFleets)
        {
            var allSnapshots = fleets.GetSnapshots(tracker, _context.Now);
            foreach (var snapshot in allSnapshots)
            {
                foreach (var rawMember in snapshot.Members)
                {
                    var member = ReconcileWithLive(rawMember, tracker, liveByMmsi, fleets);
                    if (member.BoundMmsi is { } bound)
                        memberByMmsi.TryAdd(bound, member);
                }
            }

            if (IsFleetScopeActive)
            {
                var activeId = fleets.ActiveScopeFleetId;
                activeSnapshots = string.Equals(activeId, FleetState.AllFleetsScopeId, StringComparison.Ordinal)
                    ? allSnapshots
                    : allSnapshots.Where(s => string.Equals(s.Fleet.Id, activeId, StringComparison.Ordinal)).ToArray();
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        _fleetPositions.Clear();

        if (IsFleetScopeActive && fleets is not null)
        {
            var seenKeys = new HashSet<VesselKey>();
            var liveCount = 0;
            var staleCount = 0;
            var silentCount = 0;
            var waitingCount = 0;

            foreach (var snapshot in activeSnapshots)
            {
                foreach (var rawMember in snapshot.Members)
                {
                    if (!seenKeys.Add(rawMember.Profile.Key))
                        continue;

                    var member = ReconcileWithLive(rawMember, tracker, liveByMmsi, fleets);
                    switch (member.Presence)
                    {
                        case FleetVesselPresence.Live:
                            liveCount++;
                            break;
                        case FleetVesselPresence.Stale:
                            staleCount++;
                            break;
                        case FleetVesselPresence.Silent:
                            silentCount++;
                            break;
                        case FleetVesselPresence.Unheard:
                            waitingCount++;
                            break;
                    }

                    var id = member.BoundMmsi is { } bound
                        ? AisDynamicFeatureSource.FeatureIdForMmsi(bound)
                        : "fleet:" + member.Profile.Key.Value;
                    seen.Add(id);

                    var item = ItemFor(id);
                    var memberships = fleets.GetFleetMemberships(member.Profile.Key);
                    if (member.BoundMmsi is { } boundMmsi
                        && liveByMmsi.TryGetValue(boundMmsi, out var live)
                        && member.Presence is FleetVesselPresence.Live or FleetVesselPresence.Stale)
                    {
                        var alert = alerts.GetValueOrDefault(id);
                        var mark = VesselAlertMark.None;
                        if (alert is not null)
                            mark = MarkOf(alert.Response);
                        else if (_services.Alerts is null && live.Snapshot.IsDangerous)
                            mark = VesselAlertMark.New;
                        item.Update(live.Snapshot, alert, mark, _context);
                        item.SetFleets(memberships, member);
                        if (live.Snapshot.Position is { } livePos)
                            _fleetPositions.Add(livePos);
                    }
                    else
                    {
                        item.UpdateFleetMember(member, _context);
                        item.SetFleets(memberships, member);
                        if (member.LastKnown is { } lk)
                            _fleetPositions.Add(lk.Position);
                    }

                    UpdateTags(item);
                    UpdateVoyage(item);
                    UpdateLiveUkc(item);
                }
            }

            FleetStatusText = FormatFleetRollup(liveCount, staleCount, silentCount, waitingCount);
        }
        else
        {
            FleetStatusText = string.Empty;
            foreach (var (id, vessel) in liveById)
            {
                seen.Add(id);
                var alert = alerts.GetValueOrDefault(id);
                var mark = VesselAlertMark.None;
                if (alert is not null)
                    mark = MarkOf(alert.Response);
                else if (_services.Alerts is null && vessel.IsDangerous)
                    mark = VesselAlertMark.New;
                var item = ItemFor(id);
                item.Update(vessel, alert, mark, _context);
                UpdateTags(item);
                UpdateFleets(item, fleets, memberByMmsi);
                UpdateVoyage(item);
                UpdateLiveUkc(item);
            }

            // The layer drops a vessel two minutes after losing it, but its alert
            // stays until something says the vessel is clear.
            foreach (var (id, alert) in alerts)
            {
                if (alert.Mmsi == FollowedMmsi || !seen.Add(id))
                    continue;
                var vessel = _items.TryGetValue(id, out var known)
                    ? known.Vessel
                    : new VesselSnapshot
                    {
                        Mmsi = alert.Mmsi,
                        // The alert repeats the MMSI when the vessel has no name.
                        Name = alert.Name.All(char.IsAsciiDigit) ? null : alert.Name,
                        LastHeard = alert.Assessment.EvaluatedAt,
                    };
                var lost = ItemFor(id);
                lost.Update(vessel.AsLost(), alert, MarkOf(alert.Response), _context);
                UpdateTags(lost);
                UpdateFleets(lost, fleets, memberByMmsi);
                lost.SetLiveUkc(null);
            }
        }

        foreach (var (id, item) in _items)
        {
            if (!seen.Contains(id))
                item.Expire();
        }
    }

    private TargetTracker? ResolveTracker() =>
        _helmTargetSource as AggregatedAisFeatureSource is { } fromHelm ? fromHelm.Tracker
        : _ais is ExcludingAisFeatureSource { Inner: AggregatedAisFeatureSource fromExcluding } ? fromExcluding.Tracker
        : _ais is AggregatedAisFeatureSource direct ? direct.Tracker
        : null;

    private static FleetMemberSnapshot ReconcileWithLive(
        FleetMemberSnapshot member,
        TargetTracker? tracker,
        Dictionary<uint, (string Id, VesselSnapshot Snapshot)> liveByMmsi,
        FleetState fleets)
    {
        if (tracker is not null || member.BoundMmsi is not { } mmsi || !liveByMmsi.TryGetValue(mmsi, out var live))
            return member;

        var snap = live.Snapshot;
        var presence = snap.State switch
        {
            TargetLifecycleState.Active or TargetLifecycleState.Sleeping => FleetVesselPresence.Live,
            TargetLifecycleState.Coasting or TargetLifecycleState.Lost => FleetVesselPresence.Stale,
            TargetLifecycleState.Silent => FleetVesselPresence.Silent,
            _ => member.Presence,
        };

        VesselLastKnownState? lastKnown = member.LastKnown;
        if (snap.Position is { } pos)
        {
            lastKnown = new VesselLastKnownState
            {
                Key = member.Profile.Key,
                BoundMmsi = mmsi,
                Position = pos,
                ObservedAt = snap.LastHeard > DateTimeOffset.MinValue ? snap.LastHeard : fleets.Time.GetUtcNow(),
                CourseOverGround = snap.CourseDegrees is { } cog ? Angle.FromDegrees(cog) : null,
                Heading = snap.HeadingDegrees is { } hdg ? Angle.FromDegrees(hdg) : null,
                SpeedOverGround = snap.SpeedKnots is { } sog ? Speed.FromKnots(sog) : null,
            };
            fleets.RecordLastKnown(lastKnown);
        }

        return new FleetMemberSnapshot
        {
            Profile = member.Profile,
            BoundMmsi = member.BoundMmsi,
            BindingStatus = member.BindingStatus,
            Presence = presence,
            TrackedTarget = member.TrackedTarget,
            LastKnown = lastKnown,
            LastSeenAt = snap.LastHeard > DateTimeOffset.MinValue ? snap.LastHeard : member.LastSeenAt,
            SilenceDuration = member.SilenceDuration,
            ReportedDraught = member.ReportedDraught ?? (snap.DraughtMetres is { } d ? Depth.FromMetres(d) : null),
            HasDraftDiscrepancy = member.HasDraftDiscrepancy,
            DraftDiscrepancy = member.DraftDiscrepancy,
            LastBindingChange = member.LastBindingChange,
        };
    }

    // A fleet vessel's row says how it's doing on its route (#2151).
    private void UpdateVoyage(VesselListItem item)
    {
        if (_services.Voyages is not { } voyages)
            return;
        var vessel = item.FleetMember?.Profile.Key
            ?? (item.Vessel.Mmsi is { } mmsi ? _services.Fleets?.FindProfile(mmsi)?.Key : null);
        if (vessel is not { } key || voyages.BindingOf(key) is null)
        {
            item.SetVoyage(null, VoyageTone.Neutral);
            item.SetRisk(null);
            return;
        }

        if (voyages.RouteOf(key) is null)
            item.SetVoyage(Strings.Voyage_Status_RouteNotOpen, VoyageTone.Neutral);
        else if (voyages.AssessmentOf(key) is { } assessment)
            item.SetVoyage(VoyageText.Status(assessment), VoyageText.Tone(assessment));
        else
            item.SetVoyage(null, VoyageTone.Neutral);

        // Only what needs a look; the card also says when there's nothing.
        item.SetRisk(_services.VoyageRisks?.SummaryOf(key) is { HasRisks: true } risk ? risk : null);
    }

    private void UpdateLiveUkc(VesselListItem item)
    {
        if (_services.Compliance is not { } compliance
            || item.IsLost
            || item.IsSilent
            || item.IsUnheard
            || item.Vessel.Mmsi is not { } mmsi)
        {
            item.SetLiveUkc(null);
            return;
        }

        item.SetLiveUkc(compliance.GetLiveUkc(TargetId.ForMmsi(mmsi)));
    }

    private static void UpdateFleets(
        VesselListItem item,
        FleetState? fleets,
        Dictionary<uint, FleetMemberSnapshot> memberByMmsi)
    {
        if (fleets is null || item.Vessel.Mmsi is not { } mmsi)
        {
            item.SetFleets([]);
            return;
        }

        var memberships = fleets.GetFleetMemberships(mmsi);
        memberByMmsi.TryGetValue(mmsi, out var member);
        item.SetFleets(memberships, member);
    }

    private static string FormatFleetRollup(int live, int stale, int silent, int waiting)
    {
        var parts = new List<string>(4);
        if (live > 0)
            parts.Add(Strings.Fleet_Rollup_Live.Format(live));
        if (stale > 0)
            parts.Add(Strings.Fleet_Rollup_Stale.Format(stale));
        if (silent > 0)
            parts.Add(Strings.Fleet_Rollup_Silent.Format(silent));
        if (waiting > 0)
            parts.Add(Strings.Fleet_Rollup_Waiting.Format(waiting));
        return parts.Count == 0 ? Strings.Fleet_Rollup_Empty : VesselText.Join(parts);
    }

    private void UpdateTags(VesselListItem item)
    {
        if (_services.Tags is not { } tags)
            return;
        var vessel = item.Vessel;
        item.SetTags(
            tags.TagsOf(vessel.Mmsi, vessel.TagFacts),
            vessel.Mmsi is { } mmsi ? tags.Entry(mmsi)?.Note : null);
    }

    private VesselListItem ItemFor(string id)
    {
        if (!_items.TryGetValue(id, out var item))
        {
            item = new VesselListItem(id);
            _items.Add(id, item);
        }

        return item;
    }

    private void UpdateCounts()
    {
        AllText = VesselText.Format(Strings.Vessels_Filter_AllFormat, Count(VesselFilter.All));
        UnderWayText = VesselText.Format(Strings.Vessels_Filter_UnderWayFormat, Count(VesselFilter.UnderWay));
        CloseText = VesselText.Format(
            Strings.Vessels_Filter_CloseFormat,
            IsOwnShipOn ? Count(VesselFilter.Close) : Strings.Vessels_Filter_CountUnknown);
    }

    private int Count(VesselFilter filter) => _items.Values.Count(v => !v.IsExpired && IsIn(v, filter));

    private bool Matches(VesselListItem item)
    {
        if (!IsIn(item, Filter) || TagFilter?.Matches(item.Tags, item.FleetIds) == false)
            return false;
        var search = SearchText.Trim();
        if (search.Length == 0 || item.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            return true;

        if (item.Vessel.CallSign is { } callSign
            && callSign.Contains(search, StringComparison.CurrentCultureIgnoreCase))
        {
            return true;
        }

        // An MMSI or IMO can be typed with or without spaces or an IMO prefix.
        var digits = search.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (item.Vessel.Mmsi is { } mmsi
            && mmsi.ToString("000000000", CultureInfo.InvariantCulture).Contains(digits, StringComparison.Ordinal))
        {
            return true;
        }

        var imoDigits = digits.StartsWith("IMO", StringComparison.OrdinalIgnoreCase) ? digits[3..] : digits;
        return imoDigits.Length > 0
            && item.Vessel.Imo is { } imo
            && imo.ToString(CultureInfo.InvariantCulture).Contains(imoDigits, StringComparison.Ordinal);
    }

    /// <summary>Brings the rows in order, and the detail and the empty state with them.</summary>
    /// <param name="isAsked">Whether the user asked for it, so it waits for nothing.</param>
    private void Arrange(bool isAsked)
    {
        var desired = VesselOrder.Sort(_items.Values.Where(v => !v.IsExpired && Matches(v)), EffectiveSort);
        var isNow = isAsked || Vessels.Count == 0 || !HasAis || _arrangedSort != EffectiveSort;
        if (!isNow && IsOrderHeld)
        {
            var shown = Vessels.ToHashSet();
            Vessels.AddRange(desired.Where(v => !shown.Contains(v)));
            PendingMoves = VesselOrder.CountMoves(Vessels, desired);
        }
        else
        {
            PendingMoves = 0;
            _arrangedSort = EffectiveSort;
            if ((isNow || _context.Now - _arrangedAt >= ReorderInterval) && !Vessels.SequenceEqual(desired))
                Replace(desired);
        }

        ForgetExpired();
        UpdateEmptyState();
        UpdateDetails();
    }

    private void Replace(IReadOnlyList<VesselListItem> vessels)
    {
        _arrangedAt = _context.Now;
        _isArranging = true;
        try
        {
            Vessels.ReplaceAll(vessels);

            // The list lost its selection and ignores a value it was given
            // before, so give it none first.
            var selected = _selected;
            _selected = null;
            OnPropertyChanged(nameof(SelectedRow));
            _selected = selected;
            OnPropertyChanged(nameof(SelectedRow));
        }
        finally
        {
            _isArranging = false;
        }
    }

    // A vessel that's gone is kept only while something shows it.
    private void ForgetExpired()
    {
        var expired = _items.Values.Where(v => v.IsExpired).ToArray();
        if (expired.Length == 0)
            return;
        var kept = Vessels.Concat(_cards.Values).ToHashSet();
        foreach (var item in expired)
        {
            if (item != _selected && !kept.Contains(item))
                _items.Remove(item.Id);
        }
    }

    /// <param name="item">The vessel, or <see langword="null"/> for none.</param>
    /// <param name="isFollowing">Whether <see cref="SelectedVessel"/> changed first, so it keeps its vessel although no row has it.</param>
    private void Select(VesselListItem? item, bool isFollowing = false)
    {
        if (item is not null)
            IsOwnShipSelected = false;
        if (item == _selected)
            return;
        _selected = item;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(SelectedRow));
        UpdateDetails();
        OnPropertyChanged(nameof(HasDetail));
        if (!isFollowing)
            _services.Selection?.Select(item?.Vessel.Mmsi);
    }

    private void SelectOwnShip()
    {
        if (!IsOwnShipOn)
            return;
        IsOwnShipSelected = true;
        Select(null);
        UpdateDetails();
    }

    private void FollowSelection(uint? mmsi)
    {
        if (mmsi == _selected?.Vessel.Mmsi)
            return;

        // A panel that isn't shown may not have read the vessel yet.
        if (mmsi is { } unread && Find(unread) is null)
            Refresh();
        Select(mmsi is { } m ? Find(m) : null, isFollowing: true);
    }

    private void UpdateDetails()
    {
        if (_selected is { } selected)
            Detail.Show(selected, _context, NoticeOf(selected));
        else if (IsOwnShipSelected && _ownShip is { } own)
            Detail.ShowOwnShip(own, OwnShipStateText() ?? string.Empty, FollowedMmsi is not null);

        foreach (var (card, item) in _cards)
            UpdateCard(card, item);
    }

    private void UpdateCard(VesselDetailViewModel card, VesselListItem item)
    {
        // Own ship takes the place of the vessel it follows.
        if (_ownShip is { } own && FollowedMmsi is { } followed && followed == item.Vessel.Mmsi)
            card.ShowOwnShip(own, OwnShipStateText() ?? string.Empty, isFollowing: true);
        else
            card.Show(item, _context, item.IsExpired ? Strings.Vessels_NoLongerTracked : null);
    }

    private string? NoticeOf(VesselListItem item)
    {
        if (item.IsExpired)
            return Strings.Vessels_NoLongerTracked;
        if (!IsIn(item, Filter) || TagFilter?.Matches(item.Tags, item.FleetIds) == false)
            return Strings.Vessels_NotInFilter;
        return Matches(item) ? null : Strings.Vessels_NotInSearch;
    }

    private void UpdateEmptyState()
    {
        var (distance, minutes) = Settings.Limits(Settings.Preset);
        var isNothingClose = false;
        string? limits = null;
        if (Vessels.Count > 0)
        {
            EmptyTitle = null;
            if (Filter == VesselFilter.Close)
            {
                limits = VesselText.Format(
                    Settings.IncludeStationary ? Strings.Vessels_CloseLimitsAllFormat : Strings.Vessels_CloseLimitsFormat,
                    VesselText.Preset(Settings.Preset),
                    distance,
                    minutes);
            }
        }
        else if (IsFleetScopeActive && Count(VesselFilter.All) == 0)
        {
            SetEmpty(Strings.Fleet_Empty_NoVesselsTitle, Strings.Fleet_Empty_NoVesselsDescription);
        }
        else if (!HasAis && !IsFleetScopeActive)
        {
            SetEmpty(Strings.Vessels_Empty_DisabledTitle, Strings.Vessels_Empty_DisabledDescription);
        }
        else if (Filter == VesselFilter.Close && WatchProblem() is { } problem)
        {
            SetEmpty(Strings.Vessels_Empty_NotWatchedTitle, problem);
        }
        else if (Count(VesselFilter.All) == 0)
        {
            SetEmpty(Strings.Vessels_Empty_NoDataTitle, Strings.Vessels_Empty_NoDataDescription);
        }
        else if (Count(Filter) > 0)
        {
            SetEmpty(Strings.Vessels_Empty_NoMatchTitle, Strings.Vessels_Empty_NoMatchDescription);
        }
        else if (Filter == VesselFilter.Close)
        {
            isNothingClose = true;
            var isCheckingAll = Settings.IncludeStationary;
            var count = Count(isCheckingAll ? VesselFilter.All : VesselFilter.UnderWay);
            SetEmpty(
                Strings.Vessels_Empty_NothingCloseTitle,
                count == 0
                    ? VesselText.Format(Strings.Vessels_Empty_NothingCloseNoneFormat, distance, minutes)
                    : (isCheckingAll ? Strings.Vessels_Empty_NothingCloseAll : Strings.Vessels_Empty_NothingClose).Format(count, distance, minutes));
        }
        else
        {
            SetEmpty(Strings.Vessels_Empty_NoneUnderWayTitle, Strings.Vessels_Empty_NoneUnderWayDescription);
        }

        IsNothingClose = isNothingClose;
        CloseLimitsText = limits;
    }

    private void SetEmpty(string title, string description)
    {
        EmptyDescription = description;
        EmptyTitle = title;
    }

    /// <summary>Why no close approach would be found, or <see langword="null"/> when they're watched for.</summary>
    private string? WatchProblem()
    {
        if (!IsOwnShipOn)
            return Strings.Vessels_NotWatched_OwnShipOff;
        if (!Settings.AlertsEnabled)
            return Strings.Vessels_NotWatched_AlertsOff;
        return _services.Alerts?.WatchState switch
        {
            TrafficWatchState.AlertsOff => Strings.Vessels_NotWatched_AlertsOff,
            TrafficWatchState.OwnShipOff => Strings.Vessels_NotWatched_OwnShipOff,
            TrafficWatchState.NoInputReceiving => Strings.Vessels_NotWatched_NoInput,
            TrafficWatchState.OwnShipOutsideArea => Strings.Vessels_NotWatched_OutsideArea,
            _ => null,
        };
    }

    private void UpdateInputs()
    {
        if (_services.Inputs is not { } monitor)
            return;
        var total = monitor.Inputs.Count;
        var receiving = monitor.ReceivingCount;
        var failing = monitor.Failing;
        InputsText = (failing, total, receiving) switch
        {
            ({ } input, _, _) => Strings.Vessels_Inputs_Failing.Format(total, input.DisplayName, receiving),
            (_, 0, _) => Strings.Vessels_Inputs_NoneOn,
            (_, _, 0) => Strings.Vessels_Inputs_NoneReceiving,
            _ => Strings.Vessels_Inputs_Receiving.Format(receiving),
        };
        HasInputProblem = failing is not null || receiving == 0;
    }

    private void RaiseSortChanged()
    {
        OnPropertyChanged(nameof(EffectiveSort));
        OnPropertyChanged(nameof(SortText));
        OnPropertyChanged(nameof(IsSortedByDistance));
        OnPropertyChanged(nameof(IsSortedByClosestApproach));
        OnPropertyChanged(nameof(IsSortedByName));
    }

    private void Choose(bool isChosen, VesselFilter filter)
    {
        if (isChosen)
            Filter = filter;
    }

    private void Choose(bool isChosen, VesselSort sort)
    {
        // While own ship is off the list is sorted by name anyway, and the
        // user's choice comes back with it.
        if (isChosen && IsOwnShipOn)
            Sort = sort;
    }

    private void OnFleetsChanged()
    {
        RebuildScopeOptions();
        Refresh();
        Arrange(isAsked: true);
    }

    private void RebuildScopeOptions()
    {
        if (_services.Fleets is not { } fleets)
        {
            ScopeOptions = [];
            ScopeText = Strings.Fleet_Scope_AllTraffic;
            return;
        }

        var allFleets = fleets.Fleets;
        var active = fleets.ActiveScopeFleetId;
        var options = new List<FleetScopeOption>(allFleets.Count + 2)
        {
            new(null, Strings.Fleet_Scope_AllTraffic, null, active is null, () => SetFleetScope(null)),
        };

        var totalUniqueVessels = allFleets
            .SelectMany(f => f.Vessels)
            .Select(v => v.Key)
            .Distinct()
            .Count();
        if (allFleets.Count > 0)
        {
            var allLabel = VesselText.Format(Strings.Fleet_Scope_AllFleetsCountFormat, totalUniqueVessels);
            options.Add(new FleetScopeOption(
                FleetState.AllFleetsScopeId,
                allLabel,
                null,
                string.Equals(active, FleetState.AllFleetsScopeId, StringComparison.Ordinal),
                () => SetFleetScope(FleetState.AllFleetsScopeId)));
        }

        foreach (var fleet in allFleets)
        {
            var label = VesselText.Format(Strings.Fleet_Scope_FleetCountFormat, fleet.Name, fleet.Vessels.Count);
            options.Add(new FleetScopeOption(
                fleet.Id,
                label,
                FleetState.ColourOf(fleet),
                string.Equals(active, fleet.Id, StringComparison.Ordinal),
                () => SetFleetScope(fleet.Id)));
        }

        ScopeOptions = options;
        ScopeText = options.FirstOrDefault(o => o.IsSelected)?.Name ?? Strings.Fleet_Scope_AllTraffic;
    }

    private void ZoomToFleet()
    {
        if (_fleetPositions.Count == 0 || _viewport.Current is not { } viewport)
            return;
        viewport.ZoomToExtent(ExtentOf(_fleetPositions));
    }

    /// <summary>Computes a padded EPSG:3857 extent covering all <paramref name="positions"/>.</summary>
    internal static MRect ExtentOf(IReadOnlyList<GeoPosition> positions)
    {
        const double minHalfExtentMetres = 2_000.0;
        var anchor = positions[0];
        var points = positions
            .Select(p => SphericalMercator.FromLonLat(
                anchor.Longitude + Math.IEEERemainder(p.Longitude - anchor.Longitude, 360.0),
                Math.Clamp(p.Latitude, -85.0, 85.0)))
            .ToArray();
        var (minX, maxX) = (points.Min(p => p.x), points.Max(p => p.x));
        var (minY, maxY) = (points.Min(p => p.y), points.Max(p => p.y));
        var halfX = Math.Max((maxX - minX) * 0.65, minHalfExtentMetres);
        var halfY = Math.Max((maxY - minY) * 0.65, minHalfExtentMetres);
        var (cx, cy) = ((minX + maxX) / 2.0, (minY + maxY) / 2.0);
        return new MRect(cx - halfX, cy - halfY, cx + halfX, cy + halfY);
    }

    private void BeginNewFleet()
    {
        if (_services.Fleets is not { } fleets)
            return;
        ScopeFlyoutCloseRequested?.Invoke(this, EventArgs.Empty);
        OpenFleetEditor(new FleetEditorViewModel(fleets, existing: null));
    }

    private void BeginEditActiveFleet()
    {
        if (_services.Fleets is not { } fleets || ActiveFleet is not { IsReadOnly: false } fleet)
            return;
        OpenFleetEditor(new FleetEditorViewModel(fleets, fleet));
    }

    private void OpenFleetEditor(FleetEditorViewModel editor)
    {
        if (FleetEditor is { } previous)
            previous.Closed -= OnFleetEditorClosed;
        editor.Closed += OnFleetEditorClosed;
        FleetEditor = editor;
    }

    private void OnFleetEditorClosed(object? sender, FleetDefinition? saved)
    {
        if (sender is FleetEditorViewModel editor)
            editor.Closed -= OnFleetEditorClosed;
        FleetEditor = null;
        if (saved is not null && _services.Fleets is { } fleets)
            fleets.ActiveScopeFleetId = saved.Id;
    }

    private void DeleteActiveFleet()
    {
        if (_services.Fleets is not { } fleets || ActiveFleet is not { IsReadOnly: false } fleet)
            return;
        FleetEditor = null;
        fleets.DeleteFleet(fleet.Id);
    }

    private void BeginAddFleetVessel()
    {
        if (_services.Fleets is not { } fleets || ActiveFleet is not { IsReadOnly: false } fleet)
            return;
        if (AddVesselEditor is { } previous)
            previous.Closed -= OnAddVesselEditorClosed;
        var editor = new FleetVesselAddViewModel(fleets, fleet);
        editor.Closed += OnAddVesselEditorClosed;
        AddVesselEditor = editor;
    }

    private void OnAddVesselEditorClosed(object? sender, VesselProfile? added)
    {
        if (sender is FleetVesselAddViewModel editor)
            editor.Closed -= OnAddVesselEditorClosed;
        AddVesselFlyoutCloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task ImportFleetAsync()
    {
        ScopeFlyoutCloseRequested?.Invoke(this, EventArgs.Empty);
        if (_services.PickFleetImportFile is not { } pick)
            return;

        var path = await pick();
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            ImportFleetFromFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or NotSupportedException or System.Text.Json.JsonException)
        {
            NotifyError(Strings.Fleet_Toast_ErrorTitle, CodedError.From(ex));
        }
    }

    private async Task ExportFleetJsonAsync()
    {
        if (_services.Fleets is not { } fleets || _services.PickFleetExportJsonFile is not { } pick)
            return;

        var active = ActiveFleet;
        var suggested = SuggestedFileName(active?.Name ?? "fleets", ".json");
        var path = await pick(suggested);
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var json = fleets.ExportJson(active?.Id);
            await File.WriteAllTextAsync(path, json);
            NotifyInfo(Strings.Fleet_Toast_ExportedTitle, VesselText.Format(Strings.Fleet_Toast_ExportedFormat, Path.GetFileName(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            NotifyError(Strings.Fleet_Toast_ErrorTitle, CodedError.From(ex));
        }
    }

    private async Task ExportFleetCsvAsync()
    {
        if (_services.Fleets is not { } fleets
            || ActiveFleet is not { } active
            || _services.PickFleetExportCsvFile is not { } pick)
        {
            return;
        }

        var suggested = SuggestedFileName(active.Name, ".csv");
        var path = await pick(suggested);
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            var csv = fleets.ExportCsv(active.Id);
            await File.WriteAllTextAsync(path, csv);
            NotifyInfo(Strings.Fleet_Toast_ExportedTitle, VesselText.Format(Strings.Fleet_Toast_ExportedFormat, Path.GetFileName(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
        {
            NotifyError(Strings.Fleet_Toast_ErrorTitle, CodedError.From(ex));
        }
    }

    private static string SuggestedFileName(string baseName, string extension)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = string.Concat(baseName.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '-' : c));
        return (string.IsNullOrWhiteSpace(cleaned) ? "fleet" : cleaned.ToLowerInvariant()) + extension;
    }

    private void NotifyInfo(string title, string message) =>
        _services.Notifications?.Create(title)
            .WithSeverity(NotificationSeverity.Info)
            .WithContent(message)
            .AutoDismiss(TimeSpan.FromSeconds(4))
            .Show();

    private void NotifyError(string title, CodedError error) =>
        _services.Notifications?.Create(title)
            .WithSeverity(NotificationSeverity.Error)
            .WithContent(ErrorText.WithDetail(error))
            .WithErrorCode(error.Code)
            .AutoDismiss(TimeSpan.FromSeconds(6))
            .Show();
}

/// <summary>One scope option in the Vessels panel's fleet scope flyout.</summary>
internal sealed class FleetScopeOption(
    string? fleetId,
    string name,
    VesselMarkColour? colour,
    bool isSelected,
    Action choose) : ViewModelBase
{
    private bool _isSelected = isSelected;

    /// <summary>Scope id: <see langword="null"/> for All traffic, <c>"*"</c> for All fleets, or a fleet id.</summary>
    public string? FleetId { get; } = fleetId;

    /// <summary>Display label with optional member count.</summary>
    public string Name { get; } = name;

    /// <summary>Optional colour swatch for a specific fleet.</summary>
    public VesselMarkColour? Colour { get; } = colour;

    /// <summary>Whether a fleet colour swatch should show.</summary>
    public bool HasColour => Colour.HasValue;

    /// <summary>Whether this scope is currently active.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Selects this scope.</summary>
    public RelayCommand ChooseCommand { get; } = new(choose);
}

/// <summary>A request from the Vessels panel to start from or shadow a vessel.</summary>
/// <param name="Mmsi">The vessel.</param>
/// <param name="Mode">Start from it once, or shadow it.</param>
internal sealed record VesselHelmRequest(uint Mmsi, HelmVesselMode Mode);
