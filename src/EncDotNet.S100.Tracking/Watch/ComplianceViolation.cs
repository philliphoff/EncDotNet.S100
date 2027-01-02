using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// An active regulatory, COLREGs, or navigational-warning compliance violation
/// tracked by <see cref="ComplianceMonitor"/>.
/// </summary>
public sealed class ComplianceViolation
{
    private readonly string[] _fleetIds = [];

    /// <summary>Deterministic identity of this violation (<c>(VesselId, ZoneId, Rule)</c>).</summary>
    public required ComplianceViolationKey ViolationKey { get; init; }

    /// <summary>The violating vessel's tracking identifier.</summary>
    public required TargetId VesselId { get; init; }

    /// <summary>The vessel's name, or <see langword="null"/> when unknown.</summary>
    public string? VesselName { get; init; }

    /// <summary>The <see cref="ComplianceZone.Id"/> of the violated zone.</summary>
    public required string ZoneId { get; init; }

    /// <summary>The zone's display name or warning title, when known.</summary>
    public string? ZoneName { get; init; }

    /// <summary>The kind of compliance zone.</summary>
    public required ComplianceZoneKind ZoneKind { get; init; }

    /// <summary>The specific compliance rule violated.</summary>
    public required ComplianceRuleKind Rule { get; init; }

    /// <summary>Severity of the violation.</summary>
    public required ComplianceSeverity Severity { get; init; }

    /// <summary>The vessel's latest observed WGS-84 position.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>When the vessel first entered the violating condition (before raise dwell elapsed).</summary>
    public required DateTimeOffset EnteredAt { get; init; }

    /// <summary>When the violation met <see cref="ComplianceOptions.DwellToRaise"/> and became active.</summary>
    public required DateTimeOffset RaisedAt { get; init; }

    /// <summary>When the violation was last updated.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>When an operator acknowledged the violation, or <see langword="null"/> if unacknowledged.</summary>
    public DateTimeOffset? AcknowledgedAt { get; init; }

    /// <summary>Whether an operator has acknowledged this violation.</summary>
    public bool IsAcknowledged => AcknowledgedAt.HasValue;

    /// <summary>Observed speed over ground, when applicable (e.g. speed limit violation).</summary>
    public Speed? ObservedSpeed { get; init; }

    /// <summary>Applicable maximum speed limit, when applicable.</summary>
    public Speed? SpeedLimit { get; init; }

    /// <summary>Observed vessel heading (or COG fallback) from true north, when applicable (e.g. TSS violation).</summary>
    public Angle? ObservedCourse { get; init; }

    /// <summary>Expected lane traffic orientation from true north, when applicable.</summary>
    public Angle? ExpectedOrientation { get; init; }

    /// <summary>Absolute angular deviation between <see cref="ObservedCourse"/> and <see cref="ExpectedOrientation"/>, when applicable.</summary>
    public Angle? CourseDeviation { get; init; }

    /// <summary>Observed vessel draught, when applicable (e.g. draught limit violation).</summary>
    public Depth? ObservedDraught { get; init; }

    /// <summary>Zone's maximum permitted draught, when applicable.</summary>
    public Depth? MaximumPermittedDraught { get; init; }

    /// <summary>Observed vessel length, when applicable (e.g. length limit violation).</summary>
    public Length? ObservedLength { get; init; }

    /// <summary>Zone's maximum permitted length, when applicable.</summary>
    public Length? MaximumPermittedLength { get; init; }

    /// <summary>Observed minimum under-keel clearance (under-hull or look-ahead), when applicable (e.g. UKC breach or grounding-ahead violation).</summary>
    public Length? ObservedUkc { get; init; }

    /// <summary>Required minimum under-keel clearance margin, when applicable.</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>Observed controlling water depth (charted or water-level adjusted), when applicable.</summary>
    public Depth? ObservedWaterDepth { get; init; }

    /// <summary>Estimated time until the vessel reaches a look-ahead UKC breach or grounding hazard, when applicable.</summary>
    public TimeSpan? TimeToReach { get; init; }

    /// <summary>Estimated distance ahead along the projected track to a look-ahead UKC breach or grounding hazard, when applicable.</summary>
    public Length? DistanceAhead { get; init; }

    /// <summary>Depth datum or water-level basis used for UKC/grounding evaluation (for example <c>"adjusted"</c>, <c>"charted_only"</c>, or <c>"datum_unverified"</c>), when applicable.</summary>
    public string? DepthBasis { get; init; }

    /// <summary>Human-readable summary describing the violation, in English.</summary>
    public string? Summary { get; init; }

    /// <summary><see cref="Summary"/> as a text a host can show in its user's language, when it has one.</summary>
    public LocalizableText? LocalizableSummary { get; init; }

    /// <summary>Watch area and sector containing <see cref="Position"/> when a <see cref="WatchAreaSet"/> is configured, or <see langword="null"/>.</summary>
    public WatchLocation? Location { get; init; }

    /// <summary>Fleet identifiers associated with the vessel, when provided.</summary>
    public IReadOnlyList<string> FleetIds
    {
        get => _fleetIds;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var id in value)
            {
                ArgumentNullException.ThrowIfNull(id, nameof(value));
            }

            _fleetIds = value.ToArray();
        }
    }
}
