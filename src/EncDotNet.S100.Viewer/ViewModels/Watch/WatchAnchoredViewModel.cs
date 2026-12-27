using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>What the Anchored tab uses besides the vessels and their alerts.</summary>
internal sealed class WatchAnchoredServices
{
    /// <summary>The watch areas, with whether the map draws the swing circles.</summary>
    public required WatchAreaState Areas { get; init; }

    /// <summary>The vessels' values and tags.</summary>
    public required WatchVessels Vessels { get; init; }

    /// <summary>The selected vessel, shared with the map and the Vessels panel.</summary>
    public required SelectedVessel Selection { get; init; }

    /// <summary>The user's Local/UTC setting.</summary>
    public required ITimeFormatProvider TimeFormat { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Centres the map on a position.</summary>
    public required Action<GeoPosition> CenterOn { get; init; }
}

/// <summary>
/// The Watch panel's Anchored tab (shore watch design note P5, mocks B3 and
/// B8): the vessels at anchor in the operator's sectors, those dragging first,
/// then those in other sectors, and the selected one's swing circle. It shows
/// <see cref="ITrafficAlertService"/>'s anchor alerts and sends the responses to it.
/// </summary>
internal sealed class WatchAnchoredViewModel : ViewModelBase
{
    private readonly ITrafficAlertService _alerts;
    private readonly WatchAnchorService _anchors;
    private readonly WatchAnchoredServices _services;
    private readonly Dictionary<TargetId, WatchAnchorRow> _rows = [];
    private WatchAnchorRow? _selected;
    private bool _isUpdating;
    private string? _summary;

    /// <summary>Creates the tab. Call it on the UI thread.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="anchors">The vessels at anchor.</param>
    /// <param name="services">What else it uses.</param>
    public WatchAnchoredViewModel(ITrafficAlertService alerts, WatchAnchorService anchors, WatchAnchoredServices services)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(anchors);
        ArgumentNullException.ThrowIfNull(services);
        _alerts = alerts;
        _anchors = anchors;
        _services = services;
        AcknowledgeCommand = new RelayCommand(() =>
        {
            if (_selected?.Alert is { } alert)
                _alerts.Acknowledge(alert.Subject);
        });
        ShowOnChartCommand = new RelayCommand(() =>
        {
            if (_selected is { } row)
                _services.CenterOn(row.Anchor.Vessel.Report.Position);
        });
        ResetRadiusCommand = new RelayCommand(() => WithSelected(id => _anchors.SetSwingRadius(id, null)));
        MoveCircleCommand = new RelayCommand(() => WithSelected(_anchors.MoveCircleToVessel));
        _alerts.Changed += (_, _) => Refresh();
        _anchors.Changed += (_, _) => Refresh();
        _services.Areas.Changed += (_, _) => Refresh();
        _services.Vessels.TagsChanged += (_, _) => Refresh();
        _services.TimeFormat.TimeFormatChanged += _ => Refresh();
        _services.Selection.Changed += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>The vessels at anchor in the operator's sectors: those with an alert first, then those outside an anchorage.</summary>
    public ObservableCollection<WatchAnchorRow> Mine { get; } = [];

    /// <summary>Those in other operators' sectors: grey and not counted.</summary>
    public ObservableCollection<WatchAnchorRow> Others { get; } = [];

    /// <summary>Whether the operator's sectors have any.</summary>
    public bool HasMine => Mine.Count > 0;

    /// <summary>Whether other sectors have any.</summary>
    public bool HasOthers => Others.Count > 0;

    /// <summary>Whether there's any, so there are circles to show.</summary>
    public bool HasAny => HasMine || HasOthers;

    /// <summary>"3" beside "MY SECTORS".</summary>
    public string MineCountText => Mine.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>"1 · not counted" beside "OTHER SECTORS".</summary>
    public string OthersCountText => VesselText.Format(Strings.Watch_Encounters_OthersCountFormat, Others.Count);

    /// <summary>How many new alerts the operator's sectors have.</summary>
    public int NewCount => Mine.Count(r => r.IsNew);

    /// <summary>"No vessels at anchor", "No watch areas", or that nothing is being watched.</summary>
    public string EmptyTitle => _services.Areas.Current.IsEmpty
        ? Strings.Watch_NoAreas_Title
        : IsWatched ? Strings.Watch_Anchored_EmptyTitle : Strings.Watch_Encounters_NotWatchingTitle;

    /// <summary>When a vessel appears here, or why nothing is watched.</summary>
    public string EmptyBody => _services.Areas.Current.IsEmpty
        ? Strings.Watch_NoAreas_AnchoredBody
        : IsWatched ? Strings.Watch_Anchored_EmptyBody : Strings.Tooltip_Traffic_NoInput;

    /// <summary>Whether the map draws every vessel's swing circle.</summary>
    public bool ShowSwingCircles
    {
        get => _services.Areas.Current.ShowSwingCircles;
        set => _services.Areas.SetShowSwingCircles(value);
    }

    /// <summary>The selected row of <see cref="Mine"/>.</summary>
    public WatchAnchorRow? SelectedMine
    {
        get => SelectedIn(Mine);
        set => SelectFrom(Mine, value);
    }

    /// <summary>The selected row of <see cref="Others"/>.</summary>
    public WatchAnchorRow? SelectedOther
    {
        get => SelectedIn(Others);
        set => SelectFrom(Others, value);
    }

    /// <summary>The selected row, or <see langword="null"/> when there's no detail to show.</summary>
    public WatchAnchorRow? Selected => _selected;

    /// <summary>Whether a row is selected.</summary>
    public bool HasSelected => _selected is not null;

    /// <summary>"Cargo · tagged Watch".</summary>
    public string? SummaryText => _summary;

    /// <summary>"11:32, 3 h ago".</summary>
    public string? AnchoredText => Vessel is { } vessel
        ? VesselText.Format(
            Strings.Watch_Anchor_SinceFormat, Clock(vessel.AnchoredAt), VesselText.Ago(vessel.AnchoredAt, _services.Time.GetUtcNow()))
        : null;

    /// <summary>"0.18 NM · 152 m + 0.1 NM", or that the operator set it.</summary>
    public string? CircleText => Vessel is { } vessel
        ? VesselText.Join(
            VesselText.Format(Strings.TrafficAlert_DistanceFormat, vessel.SwingRadius.TotalNauticalMiles),
            vessel.IsSwingRadiusSet ? Strings.Watch_Anchor_RadiusSet
            : vessel.Report.Vessel.Length is { } length ? VesselText.Format(
                Strings.Watch_Anchor_RadiusFormat, length.TotalMetres, AnchorWatchOptions.Default.ScopeAllowance.TotalNauticalMiles)
            : Strings.Watch_Anchor_RadiusNoLength)
        : null;

    /// <summary>"0.06 NM, for 2 min", or <see langword="null"/> while it's inside its circle.</summary>
    public string? OutsideText => Vessel is { OutsideBy: not null } vessel
        ? vessel.DraggingSince is { } since
            ? VesselText.Format(
                Strings.Watch_Anchor_OutsideForFormat,
                WatchAnchorText.Distance(vessel),
                WatchAnchorText.Duration(_services.Time.GetUtcNow() - since))
            : WatchAnchorText.Distance(vessel)
        : null;

    /// <summary>"128° · 0.8 kn".</summary>
    public string? NowText => Vessel is { } vessel
        ? VesselText.CourseAndSpeed(vessel.Report.CourseOverGround?.TotalDegrees, vessel.Report.SpeedOverGround?.TotalKnots)
        : null;

    /// <summary>The anchorage it's in, that it's in none, or that none is charted.</summary>
    public string? AnchorageText => Vessel is { } vessel
        ? vessel.Anchorage is { } anchorage ? anchorage.Name ?? Strings.Watch_Anchor_UnnamedAnchorage
            : vessel.IsOutsideAnchorage ? Strings.Watch_Anchor_NoAnchorage
            : Strings.Watch_Anchor_NoneCharted
        : null;

    /// <summary>The fairway it's in, or <see langword="null"/>.</summary>
    public string? FairwayText => Vessel?.Fairway is { } fairway ? fairway.Name ?? Strings.Watch_Anchor_UnnamedFairway : null;

    /// <summary>Whether its alert can be acknowledged.</summary>
    public bool CanAcknowledge => _selected is { IsNew: true };

    /// <summary>Whether its circle can be changed: not once it stopped reporting.</summary>
    public bool CanEditCircle => _selected is not null && _selected.Alert is not { IsSignalLost: true };

    /// <summary>Whether the operator set the circle, so it can be set back.</summary>
    public bool CanResetRadius => Vessel is { IsSwingRadiusSet: true };

    /// <summary>The selected vessel's swing circle radius, in nautical miles to two decimals.</summary>
    public decimal? RadiusNauticalMiles
    {
        // Rounded as a decimal: from .NET 11 the conversion keeps every digit of the double.
        get => Vessel is { } vessel ? Math.Round((decimal)vessel.SwingRadius.TotalNauticalMiles, 2) : null;
        set
        {
            if (value is { } miles and > 0 && miles != RadiusNauticalMiles)
                WithSelected(id => _anchors.SetSwingRadius(id, Length.FromNauticalMiles((double)miles)));
        }
    }

    /// <summary>Acknowledges the selected vessel's alert.</summary>
    public IRelayCommand AcknowledgeCommand { get; }

    /// <summary>Centres the map on the selected vessel.</summary>
    public IRelayCommand ShowOnChartCommand { get; }

    /// <summary>Sets the selected vessel's circle back to its length plus the allowance.</summary>
    public IRelayCommand ResetRadiusCommand { get; }

    /// <summary>Moves the selected vessel's circle to where it is.</summary>
    public IRelayCommand MoveCircleCommand { get; }

    private AnchoredVessel? Vessel => _selected?.Anchor.Vessel;

    private bool IsWatched => _alerts.AreaWatch == AreaWatchState.Watching;

    private string Clock(DateTimeOffset time) => TimeFormatting.FormatClock(time.UtcDateTime, _services.TimeFormat.Current);

    private void WithSelected(Action<TargetId> act)
    {
        if (_selected is { } row)
            act(row.Id);
    }

    private WatchAnchorRow? SelectedIn(ObservableCollection<WatchAnchorRow> list) =>
        _selected is { } row && list.Contains(row) ? row : null;

    private void SelectFrom(ObservableCollection<WatchAnchorRow> list, WatchAnchorRow? row)
    {
        // A list clears its selection while its rows move, and when a row of the other list is selected.
        if (_isUpdating || (row is null && SelectedIn(list) is null))
            return;
        _services.Selection.Select(row is null ? null : WatchVessels.MmsiOf(row.Id));
    }

    private void Refresh()
    {
        var now = _services.Time.GetUtcNow();
        var alerts = _alerts.AnchorAlerts.Concat(_alerts.OtherSectorAnchorAlerts).ToDictionary(a => a.Anchor.Vessel.Id);
        var anchors = _anchors.Current.Vessels.ToDictionary(a => a.Vessel.Id);
        // One that went silent stays until its alert is acknowledged.
        foreach (var lost in alerts.Values.Where(a => a.IsSignalLost))
            anchors.TryAdd(lost.Anchor.Vessel.Id, lost.Anchor);

        var features = _services.Vessels.Find(anchors.Keys);
        foreach (var (id, anchor) in anchors)
        {
            var alert = alerts.GetValueOrDefault(id);
            if (!_rows.TryGetValue(id, out var row))
                _rows[id] = row = new WatchAnchorRow(anchor, alert);
            row.Update(anchor, alert, _services.Vessels.ChipsOf(id, features), now);
        }

        foreach (var gone in _rows.Keys.Where(id => !anchors.ContainsKey(id)).ToArray())
            _rows.Remove(gone);

        _isUpdating = true;
        try
        {
            WatchVessels.Arrange(Mine, Rows(mine: true));
            WatchVessels.Arrange(Others, Rows(mine: false));
        }
        finally
        {
            _isUpdating = false;
        }

        _selected = _services.Selection.Mmsi is { } mmsi ? _rows.GetValueOrDefault(TargetId.ForMmsi(mmsi)) : null;
        _summary = _selected is null ? null : VesselText.Join(
            features.GetValueOrDefault(_selected.Id) is { } feature && VesselSnapshot.From(feature, own: null) is { } vessel
                ? VesselText.ShipType(vessel.ShipType)
                : null,
            _selected.Chips.Count == 0 ? null : VesselText.Format(
                Strings.Watch_Anchor_TaggedFormat, string.Join(", ", _selected.Chips.Select(c => c.Name))),
            _selected.Anchor.Place);
        OnPropertyChanged(string.Empty);
    }

    private List<WatchAnchorRow> Rows(bool mine) =>
    [
        .. _rows.Values
            .Where(r => r.Anchor.IsMine == mine)
            .OrderBy(r => r.Alert?.Kind switch
            {
                AnchorAlertKind.Dragging => 0,
                AnchorAlertKind.InFairway => 1,
                _ => r.IsNotice ? 2 : 3,
            })
            .ThenBy(r => r.Title, StringComparer.CurrentCulture)
            .ThenBy(r => r.Id.Value, StringComparer.Ordinal),
    ];
}
