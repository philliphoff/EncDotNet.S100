using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>Scope filter for the Watch panel's Compliance tab (#2220).</summary>
internal enum WatchComplianceScope
{
    /// <summary>All live AIS traffic violating loaded chart compliance zones.</summary>
    All,

    /// <summary>Only violations inside the operator's watch areas and ticked sectors.</summary>
    WatchAreas,

    /// <summary>Only violations by vessels belonging to managed fleets.</summary>
    Fleets,
}

/// <summary>Dependencies used by <see cref="WatchComplianceViewModel"/> besides compliance and alerts.</summary>
internal sealed class WatchComplianceServices
{
    /// <summary>The watch areas and My sectors, for scope filtering.</summary>
    public required WatchAreaState Areas { get; init; }

    /// <summary>The vessels' features and tag chips.</summary>
    public required WatchVessels Vessels { get; init; }

    /// <summary>The selected vessel, shared with the map and Vessels panel.</summary>
    public required SelectedVessel VesselSelection { get; init; }

    /// <summary>The user's Local/UTC time format setting.</summary>
    public required ITimeFormatProvider TimeFormat { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Centres the map on a position.</summary>
    public required Action<GeoPosition> CenterOn { get; init; }

    /// <summary>Optional: zooms the map to show a bounding box (e.g. a compliance zone).</summary>
    public Action<BoundingBox>? ZoomToBounds { get; init; }
}

/// <summary>
/// The Watch panel's Compliance tab (#2220): lists chart-driven compliance
/// violations across all traffic, watch areas and My sectors, or managed fleets,
/// highlights the selected violation's zone on the map, and routes Acknowledge /
/// Mute / Unmute through <see cref="ITrafficAlertService"/>.
/// </summary>
internal sealed class WatchComplianceViewModel : ViewModelBase
{
    private readonly ITrafficAlertService _alerts;
    private readonly IWatchCompliance _compliance;
    private readonly SelectedComplianceViolation _selection;
    private readonly WatchComplianceServices _services;
    private readonly Dictionary<ComplianceViolationKey, WatchComplianceRow> _rows = [];
    private WatchComplianceScope _scope = WatchComplianceScope.All;
    private WatchComplianceRow? _selected;
    private int _totalAlerts;
    private bool _isUpdating;

    /// <summary>Creates the Compliance tab view model. Call on the UI thread.</summary>
    /// <param name="alerts">The traffic alert service.</param>
    /// <param name="compliance">The compliance service.</param>
    /// <param name="selection">The selected violation shared with the map overlay.</param>
    /// <param name="services">Additional UI/map services.</param>
    public WatchComplianceViewModel(
        ITrafficAlertService alerts,
        IWatchCompliance compliance,
        SelectedComplianceViolation selection,
        WatchComplianceServices services)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(compliance);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(services);
        _alerts = alerts;
        _compliance = compliance;
        _selection = selection;
        _services = services;

        AcknowledgeCommand = new RelayCommand(() =>
        {
            if (_selected is { } row)
                _alerts.Acknowledge(row.Alert.Subject);
        });
        MuteCommand = new RelayCommand<int>(minutes =>
        {
            if (_selected is { } row && minutes > 0)
                _alerts.Mute(row.Alert.Subject, TimeSpan.FromMinutes(minutes));
        });
        UnmuteCommand = new RelayCommand(() =>
        {
            if (_selected is { } row)
                _alerts.Unmute(row.Alert.Subject);
        });
        ShowOnChartCommand = new RelayCommand(ShowSelected);

        _alerts.Changed += (_, _) => Refresh();
        _compliance.Changed += (_, _) => Refresh();
        _services.Areas.Changed += (_, _) => Refresh();
        _services.Vessels.TagsChanged += (_, _) => Refresh();
        _services.TimeFormat.TimeFormatChanged += _ => Refresh();
        _selection.Changed += (_, _) => SyncSelection();
        Refresh();
    }

    /// <summary>Violations matching the active scope filter, most severe first.</summary>
    public ObservableCollection<WatchComplianceRow> Violations { get; } = [];

    /// <summary>Whether any violations match the active scope filter.</summary>
    public bool HasViolations => Violations.Count > 0;

    /// <summary>Count of displayed violations.</summary>
    public string CountText => Violations.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>Count of new (unacknowledged, unmuted) compliance alerts across all traffic.</summary>
    public int NewCount => _alerts.ComplianceAlerts.Count(a => a.Response == TrafficAlertResponse.New);

    /// <summary>Whether chart compliance monitoring is enabled.</summary>
    public bool IsEnabled => _compliance.IsEnabled;

    /// <summary>Whether any compliance zones are extracted from loaded charts.</summary>
    public bool HasZones => _compliance.HasZones;

    /// <summary>Number of extracted compliance zones currently loaded.</summary>
    public int ZoneCount => _compliance.Zones.Count;

    /// <summary>The active scope filter.</summary>
    public WatchComplianceScope Scope
    {
        get => _scope;
        set
        {
            if (!SetProperty(ref _scope, value))
                return;
            Refresh();
        }
    }

    /// <summary>Whether the All traffic scope is active.</summary>
    public bool IsAllScope
    {
        get => _scope == WatchComplianceScope.All;
        set
        {
            if (value)
                Scope = WatchComplianceScope.All;
        }
    }

    /// <summary>Whether the Watch areas &amp; My sectors scope is active.</summary>
    public bool IsWatchAreasScope
    {
        get => _scope == WatchComplianceScope.WatchAreas;
        set
        {
            if (value)
                Scope = WatchComplianceScope.WatchAreas;
        }
    }

    /// <summary>Whether the Managed fleets scope is active.</summary>
    public bool IsFleetsScope
    {
        get => _scope == WatchComplianceScope.Fleets;
        set
        {
            if (value)
                Scope = WatchComplianceScope.Fleets;
        }
    }

    /// <summary>The selected violation row, or <see langword="null"/>.</summary>
    public WatchComplianceRow? Selected
    {
        get => _selected;
        set
        {
            if (_isUpdating || ReferenceEquals(_selected, value))
                return;
            _selected = value;
            _selection.Select(value?.Key);
            if (value is not null && WatchVessels.MmsiOf(value.Violation.VesselId) is { } mmsi)
                _services.VesselSelection.Select(mmsi);
            OnPropertyChanged(string.Empty);
        }
    }

    /// <summary>Whether a violation row is selected.</summary>
    public bool HasSelected => _selected is not null;

    /// <summary>Empty state heading.</summary>
    public string EmptyTitle => !IsEnabled
        ? Strings.Watch_Compliance_EmptyDisabledTitle
        : !HasZones && !_compliance.HasLiveUkcSources
            ? Strings.Watch_Compliance_EmptyNoZonesTitle
            : Strings.Watch_Compliance_EmptyTitle;

    /// <summary>Empty state detail.</summary>
    public string EmptyBody
    {
        get
        {
            if (!IsEnabled)
                return Strings.Watch_Compliance_EmptyDisabledBody;
            if (!HasZones && !_compliance.HasLiveUkcSources)
                return Strings.Watch_Compliance_EmptyNoZonesBody;
            if (_totalAlerts > 0 && Violations.Count == 0)
                return VesselText.Format(Strings.Watch_Compliance_EmptyScopeFilteredFormat, _totalAlerts);
            if (!HasZones)
                return Strings.Watch_Compliance_EmptyLiveUkcBody;
            return Strings.Watch_Compliance_EmptyZones.Format(ZoneCount);
        }
    }

    /// <summary>Rule display name for the selected violation.</summary>
    public string? RuleText => _selected?.RuleText;

    /// <summary>Severity display name for the selected violation.</summary>
    public string? SeverityText => _selected?.SeverityText;

    /// <summary>Zone display name (with source product when available) for the selected violation.</summary>
    public string? ZoneText
    {
        get
        {
            if (_selected is not { Violation: var v })
                return null;
            var product = _compliance.Zones.Find(v.ZoneId)?.SourceProduct;
            return VesselText.Join(WatchComplianceText.Zone(v), product);
        }
    }

    /// <summary>Observed vs. limit detail for the selected violation.</summary>
    public string? DetailText => _selected is { Violation: var v }
        ? !string.IsNullOrWhiteSpace(v.Summary) ? v.Summary : WatchComplianceText.Metric(v)
        : null;

    /// <summary>When the violation started and how long it has persisted.</summary>
    public string? SinceText => _selected is { Violation: var v }
        ? VesselText.Format(
            Strings.Watch_Anchor_SinceFormat,
            Clock(v.EnteredAt),
            WatchAnchorText.Duration(_services.Time.GetUtcNow() - v.EnteredAt))
        : null;

    /// <summary>Watch area and sector containing the selected violation, or <see langword="null"/>.</summary>
    public string? WhereText => _selected?.Violation.Location is { } loc
        ? VesselText.Join(loc.Sector?.Name, loc.Area.Name)
        : null;

    /// <summary>Operator response note (muted until / acknowledged), or <see langword="null"/>.</summary>
    public string? ResponseText => _selected switch
    {
        { IsMuted: true, Alert.MutedUntil: { } until } => TrafficAlertText.Format(Strings.Vessels_MutedUntilFormat, Clock(until)),
        { IsAcknowledged: true } => Strings.Vessels_AcknowledgedNote,
        _ => null,
    };

    /// <summary>Whether the selected violation can be acknowledged.</summary>
    public bool CanAcknowledge => _selected is { IsNew: true };

    /// <summary>Whether the selected violation can be muted.</summary>
    public bool CanMute => _selected is { IsMuted: false };

    /// <summary>Whether the selected violation's mute can be ended.</summary>
    public bool CanUnmute => _selected is { IsMuted: true };

    /// <summary>Acknowledges the selected violation.</summary>
    public IRelayCommand AcknowledgeCommand { get; }

    /// <summary>Mutes the selected violation for a number of minutes.</summary>
    public IRelayCommand<int> MuteCommand { get; }

    /// <summary>Unmutes the selected violation.</summary>
    public IRelayCommand UnmuteCommand { get; }

    /// <summary>Centres the chart on the selected violation's vessel and highlights its zone.</summary>
    public IRelayCommand ShowOnChartCommand { get; }

    /// <summary>Shows the selected violation on the chart (used by both the Show button and double-click).</summary>
    public void ShowSelected()
    {
        if (_selected is not { Violation: var violation })
            return;
        _selection.Select(violation.ViolationKey);
        if (WatchVessels.MmsiOf(violation.VesselId) is { } mmsi)
            _services.VesselSelection.Select(mmsi);
        _services.CenterOn(violation.Position);
    }

    private string Clock(DateTimeOffset time) => TimeFormatting.FormatClock(time.UtcDateTime, _services.TimeFormat.Current);

    private void SyncSelection()
    {
        var row = _selection.Key is { } key ? _rows.GetValueOrDefault(key) : null;
        if (ReferenceEquals(row, _selected))
            return;
        _selected = row;
        OnPropertyChanged(string.Empty);
    }

    private void Refresh()
    {
        var now = _services.Time.GetUtcNow();
        var all = _alerts.ComplianceAlerts;
        _totalAlerts = all.Count;

        var filtered = all.Where(MatchesScope).ToList();
        var features = _services.Vessels.Find(filtered.Select(a => a.Violation.VesselId));

        var ordered = new List<WatchComplianceRow>(filtered.Count);
        foreach (var alert in filtered)
        {
            var key = alert.Violation.ViolationKey;
            if (!_rows.TryGetValue(key, out var row))
                _rows[key] = row = new WatchComplianceRow(alert);
            row.Update(alert, _services.Vessels.ChipsOf(alert.Violation.VesselId, features), now);
            ordered.Add(row);
        }

        var activeKeys = ordered.Select(r => r.Key).ToHashSet();
        foreach (var gone in _rows.Keys.Where(k => !activeKeys.Contains(k)).ToArray())
            _rows.Remove(gone);

        _isUpdating = true;
        try
        {
            WatchVessels.Arrange(Violations, ordered);
        }
        finally
        {
            _isUpdating = false;
        }

        _selected = _selection.Key is { } selectedKey ? _rows.GetValueOrDefault(selectedKey) : null;
        OnPropertyChanged(string.Empty);
        if (_selected is null && _selection.Key is not null)
            _selection.Select(null);
    }

    private bool MatchesScope(ComplianceAlert alert)
    {
        var violation = alert.Violation;
        return _scope switch
        {
            WatchComplianceScope.All => true,
            WatchComplianceScope.Fleets => violation.FleetIds.Count > 0,
            WatchComplianceScope.WatchAreas => IsInOperatorWatchAreas(violation),
            _ => true,
        };
    }

    private bool IsInOperatorWatchAreas(ComplianceViolation violation)
    {
        var watch = _services.Areas.Current;
        if (watch.IsEmpty)
            return false;
        if (violation.Location is { } location && watch.Find(location.Area.Id) is not null)
            return watch.MySectors.IsOperators(location);
        return watch.Areas.Locate(violation.Position).Any(watch.MySectors.IsOperators);
    }
}
