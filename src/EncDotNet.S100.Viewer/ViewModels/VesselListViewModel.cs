using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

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
        };
        Detail = new VesselDetailViewModel(_detailActions, "Vessels");
        Display = _services.Traffic is { } traffic ? new VesselDisplayViewModel(traffic, _services.EditLimits) : null;
        if (_services.Tags is { } tags)
        {
            TagFilter = new VesselTagFilterViewModel(tags);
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

        // All three last as long as the panel and raise on the UI thread.
        if (_services.Alerts is { } alerts)
            alerts.Changed += (_, _) => RefreshIfNeeded();
        if (_services.Traffic is { } settings)
            settings.Changed += (_, _) => RefreshIfNeeded();
        if (_services.Selection is { } selection)
            selection.Changed += (_, _) => FollowSelection(selection.Mmsi);
        if (_services.Tags is { } tagState)
            tagState.Changed += (_, _) => Refresh();

        _context = CreateContext();
        Refresh();
    }

    /// <summary>Raised with the vessel own ship is to start from or shadow.</summary>
    public event EventHandler<VesselHelmRequest>? HelmRequested;

    /// <summary>Raised when own ship is to release the vessel it started from or shadows.</summary>
    public event EventHandler? ReleaseHelmRequested;

    /// <summary>Raised when the list should scroll to <see cref="SelectedRow"/>.</summary>
    public event EventHandler? ScrollToSelectedRequested;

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
    public string PendingMovesText => PendingMoves == 1
        ? Strings.Vessels_WouldMoveOne
        : VesselText.Format(Strings.Vessels_WouldMoveFormat, PendingMoves);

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
        OnPropertyChanged(nameof(HasAis));
        OnPropertyChanged(nameof(ShowsInputs));
        OnPropertyChanged(nameof(ShowsOwnShipOff));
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
        VesselFilter.UnderWay => item.Vessel is { IsStationary: false, IsOwnTransponder: false },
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
        if (_ais is not { } ais)
        {
            // Without the layer nothing is known about any vessel.
            foreach (var item in _items.Values)
                item.Expire();
            Select(null);
            _services.Selection?.Select(null);
            return;
        }

        // Only own ship's: those between two other vessels are in the Watch panel.
        var alerts = new Dictionary<string, TrafficAlert>(StringComparer.Ordinal);
        foreach (var own in _services.Alerts?.Alerts ?? [])
        {
            if (own.Mmsi is { } mmsi)
                alerts.Add(AisDynamicFeatureSource.FeatureIdForMmsi(mmsi), own);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var feature in ais.CurrentFeatures)
        {
            if (VesselSnapshot.From(feature, _ownShip?.Position) is not { } vessel)
                continue;
            seen.Add(feature.Id);
            var alert = alerts.GetValueOrDefault(feature.Id);
            var mark = VesselAlertMark.None;
            if (alert is not null)
                mark = MarkOf(alert.Response);
            else if (_services.Alerts is null && vessel.IsDangerous)
                mark = VesselAlertMark.New;
            var item = ItemFor(feature.Id);
            item.Update(vessel, alert, mark, _context);
            UpdateTags(item);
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
        }

        foreach (var (id, item) in _items)
        {
            if (!seen.Contains(id))
                item.Expire();
        }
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
        if (!IsIn(item, Filter) || TagFilter?.Matches(item.Tags) == false)
            return false;
        var search = SearchText.Trim();
        if (search.Length == 0 || item.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            return true;

        // An MMSI can be typed with or without the spaces the panel shows.
        var digits = search.Replace(" ", string.Empty, StringComparison.Ordinal);
        return item.Vessel.Mmsi is { } mmsi
            && mmsi.ToString("000000000", CultureInfo.InvariantCulture).Contains(digits, StringComparison.Ordinal);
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
        if (!IsIn(item, Filter) || TagFilter?.Matches(item.Tags) == false)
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
        else if (!HasAis)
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
            var format = isCheckingAll ? Strings.Vessels_Empty_NothingCloseAllFormat : Strings.Vessels_Empty_NothingCloseFormat;
            SetEmpty(
                Strings.Vessels_Empty_NothingCloseTitle,
                VesselText.Format(count < 2 ? Strings.Vessels_Empty_NothingCloseFewFormat : format, count, distance, minutes));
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
            ({ } input, _, _) => VesselText.Format(Strings.Vessels_Inputs_FailingFormat, input.DisplayName, receiving, total),
            (_, 0, _) => Strings.Vessels_Inputs_NoneOn,
            (_, _, 0) => Strings.Vessels_Inputs_NoneReceiving,
            (_, _, 1) => Strings.Vessels_Inputs_OneReceiving,
            _ => VesselText.Format(Strings.Vessels_Inputs_ReceivingFormat, receiving),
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
}

/// <summary>A request from the Vessels panel to start from or shadow a vessel.</summary>
/// <param name="Mmsi">The vessel.</param>
/// <param name="Mode">Start from it once, or shadow it.</param>
internal sealed record VesselHelmRequest(uint Mmsi, HelmVesselMode Mode);
