using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>The compliance violation selected in the Watch panel's Compliance tab, whose zone and vessel are highlighted on the map.</summary>
internal sealed class SelectedComplianceViolation
{
    /// <summary>The selected violation key, or <see langword="null"/> when none is selected.</summary>
    public ComplianceViolationKey? Key { get; private set; }

    /// <summary>Raised after <see cref="Key"/> changes, on the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Selects a compliance violation. Call it on the UI thread.</summary>
    /// <param name="key">The violation key, or <see langword="null"/> for none.</param>
    public void Select(ComplianceViolationKey? key)
    {
        if (Key == key)
            return;
        Key = key;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A compliance zone polygon highlighted on the map.</summary>
/// <param name="ZoneId">The zone identifier.</param>
/// <param name="Surfaces">The zone's charted surfaces (with interior holes).</param>
/// <param name="Severity">Highest active violation severity in this zone.</param>
/// <param name="IsSelected">Whether this zone belongs to the currently selected violation.</param>
/// <param name="Label">Optional short zone name label.</param>
internal sealed record DrawnComplianceZone(
    string ZoneId,
    IReadOnlyList<SurfacePart> Surfaces,
    ComplianceSeverity Severity,
    bool IsSelected,
    string? Label);

/// <summary>A vessel compliance violation cue drawn on the map.</summary>
/// <param name="Key">The violation key.</param>
/// <param name="Position">The vessel's latest WGS-84 position.</param>
/// <param name="Severity">The violation severity.</param>
/// <param name="IsSelected">Whether this violation is currently selected.</param>
/// <param name="Label">Short map callout label, e.g. "14.2 kn / 10 kn" or "Wrong way 168°".</param>
internal sealed record DrawnComplianceVessel(
    ComplianceViolationKey Key,
    GeoPosition Position,
    ComplianceSeverity Severity,
    bool IsSelected,
    string Label);

/// <summary>A selected UKC/grounding violation's look-ahead corridor and worst hazard point drawn on the map (#2318).</summary>
/// <param name="Key">The violation key.</param>
/// <param name="Outline">The closed WGS-84 look-ahead corridor outline.</param>
/// <param name="HazardPosition">Position of the worst shoal or hazard point inside the corridor, when known.</param>
/// <param name="Severity">The violation severity.</param>
/// <param name="HazardLabel">Optional short label at the worst shoal or hazard point.</param>
internal sealed record DrawnComplianceCorridor(
    ComplianceViolationKey Key,
    IReadOnlyList<GeoPosition> Outline,
    GeoPosition? HazardPosition,
    ComplianceSeverity Severity,
    string? HazardLabel);

/// <summary>Snapshot of compliance highlights for the map overlay.</summary>
/// <param name="Zones">Alerting or selected compliance zone polygons.</param>
/// <param name="Vessels">Violating vessel rings and callout labels.</param>
/// <param name="Corridors">Selected UKC/grounding violation look-ahead corridors and worst hazard markers.</param>
internal sealed record DrawnCompliance(
    IReadOnlyList<DrawnComplianceZone> Zones,
    IReadOnlyList<DrawnComplianceVessel> Vessels,
    IReadOnlyList<DrawnComplianceCorridor>? Corridors = null)
{
    /// <summary>Nothing to highlight.</summary>
    public static DrawnCompliance Empty { get; } = new([], [], []);
}

/// <summary>
/// Computes the compliance zone polygons and vessel violation rings drawn by
/// <see cref="WatchAreaOverlayController"/>: highlights alerting (unmuted)
/// compliance zones and emphasizes the currently selected violation.
/// </summary>
internal sealed class WatchComplianceDrawing : IDisposable
{
    // Round to ~10 m so minor AIS jitter does not force full overlay rebuilds every second.
    private const int PositionDecimals = 4;

    private readonly IWatchCompliance _compliance;
    private readonly ITrafficAlertService _alerts;
    private readonly SelectedComplianceViolation _selected;

    /// <summary>Creates the compliance drawing tracker. Call it on the UI thread.</summary>
    /// <param name="compliance">The compliance service (for zone geometries).</param>
    /// <param name="alerts">The traffic alerts (for active compliance alerts and mute state).</param>
    /// <param name="selected">The selected compliance violation.</param>
    public WatchComplianceDrawing(
        IWatchCompliance compliance,
        ITrafficAlertService alerts,
        SelectedComplianceViolation selected)
    {
        ArgumentNullException.ThrowIfNull(compliance);
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(selected);
        _compliance = compliance;
        _alerts = alerts;
        _selected = selected;
        _compliance.Changed += OnChanged;
        _alerts.Changed += OnChanged;
        _selected.Changed += OnChanged;
        Update();
    }

    /// <summary>The current compliance highlights to draw on the map.</summary>
    public DrawnCompliance Drawn { get; private set; } = DrawnCompliance.Empty;

    /// <summary>Raised on the UI thread when <see cref="Drawn"/> changes.</summary>
    public event EventHandler? Changed;

    private void OnChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        var selectedKey = _selected.Key;
        var zoneSet = _compliance.Zones;
        var zoneMap = new Dictionary<string, (ComplianceZone Zone, ComplianceSeverity Severity, bool IsSelected)>(StringComparer.Ordinal);
        var vessels = new List<DrawnComplianceVessel>();
        var corridors = new List<DrawnComplianceCorridor>();

        foreach (var alert in _alerts.ComplianceAlerts)
        {
            var violation = alert.Violation;
            var isSelected = selectedKey == violation.ViolationKey;
            if (!isSelected && alert.Response == TrafficAlertResponse.Muted)
                continue;

            var rounded = new GeoPosition(
                Math.Round(violation.Position.Latitude, PositionDecimals),
                Math.Round(violation.Position.Longitude, PositionDecimals));
            vessels.Add(new DrawnComplianceVessel(
                violation.ViolationKey,
                rounded,
                violation.Severity,
                isSelected,
                WatchComplianceText.Metric(violation)));

            if (isSelected
                && violation.Rule is ComplianceRuleKind.UnderKeelClearance or ComplianceRuleKind.GroundingAhead
                && _compliance.GetLiveUkc(violation.VesselId) is { Corridor: { Outline.Count: >= 3 } corridor } assessment)
            {
                var matchingFinding = assessment.Findings.FirstOrDefault(
                    f => WatchComplianceService.MapFindingToComplianceRule(f.Kind) == violation.Rule);
                var hazardPosition = matchingFinding?.Position ?? assessment.WorstCorridorSample?.Position;
                var hazardLabel = matchingFinding?.Clearance is { } clearance
                    ? WatchComplianceText.ShortUkc(clearance)
                    : WatchComplianceText.Rule(violation.Rule);
                corridors.Add(new DrawnComplianceCorridor(
                    violation.ViolationKey,
                    corridor.Outline,
                    hazardPosition,
                    violation.Severity,
                    hazardLabel));
            }

            if (zoneSet.Find(violation.ZoneId) is { Surfaces.Count: > 0 } zone)
            {
                if (zoneMap.TryGetValue(zone.Id, out var existing))
                {
                    zoneMap[zone.Id] = (
                        zone,
                        violation.Severity > existing.Severity ? violation.Severity : existing.Severity,
                        existing.IsSelected || isSelected);
                }
                else
                {
                    zoneMap[zone.Id] = (zone, violation.Severity, isSelected);
                }
            }
        }

        DrawnComplianceZone[] zones =
        [
            .. zoneMap.Values
                .OrderBy(z => z.IsSelected)
                .ThenBy(z => z.Severity)
                .ThenBy(z => z.Zone.Id, StringComparer.Ordinal)
                .Select(z => new DrawnComplianceZone(z.Zone.Id, z.Zone.Surfaces, z.Severity, z.IsSelected, z.Zone.Name)),
        ];

        var next = zones.Length == 0 && vessels.Count == 0 && corridors.Count == 0
            ? DrawnCompliance.Empty
            : new DrawnCompliance(zones, vessels, corridors);

        if (AreEqual(Drawn, next))
            return;

        Drawn = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool AreEqual(DrawnCompliance a, DrawnCompliance b) =>
        a.Zones.SequenceEqual(b.Zones)
        && a.Vessels.SequenceEqual(b.Vessels)
        && CorridorsEqual(a.Corridors, b.Corridors);

    private static bool CorridorsEqual(
        IReadOnlyList<DrawnComplianceCorridor>? a,
        IReadOnlyList<DrawnComplianceCorridor>? b)
    {
        var countA = a?.Count ?? 0;
        var countB = b?.Count ?? 0;
        if (countA != countB)
            return false;
        for (var i = 0; i < countA; i++)
        {
            var ca = a![i];
            var cb = b![i];
            if (ca.Key != cb.Key
                || ca.HazardPosition != cb.HazardPosition
                || ca.Severity != cb.Severity
                || ca.HazardLabel != cb.HazardLabel
                || !ca.Outline.SequenceEqual(cb.Outline))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _compliance.Changed -= OnChanged;
        _alerts.Changed -= OnChanged;
        _selected.Changed -= OnChanged;
    }
}
