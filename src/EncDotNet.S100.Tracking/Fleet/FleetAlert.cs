using System.Collections.ObjectModel;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Immutable proactive fleet or voyage alert managed by <see cref="FleetAlertMonitor"/>.
/// </summary>
public sealed class FleetAlert
{
    private readonly IReadOnlyList<string> _fleetIds = ReadOnlyCollection<string>.Empty;

    /// <summary>
    /// Stable identifier uniquely identifying this alert within
    /// <see cref="FleetAlertMonitor"/> (derived from <see cref="VesselKey"/>,
    /// <see cref="Kind"/>, and <see cref="SubjectKey"/>).
    /// </summary>
    public required string AlertId { get; init; }

    /// <summary>Durable key of the vessel associated with this alert.</summary>
    public required VesselKey VesselKey { get; init; }

    /// <summary>Display name of the vessel when known; otherwise <see langword="null"/>.</summary>
    public string? VesselName { get; init; }

    /// <summary>Identifiers of the fleets to which the vessel belongs.</summary>
    /// <exception cref="ArgumentNullException">Thrown when set to <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public IReadOnlyList<string> FleetIds
    {
        get => _fleetIds;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Count == 0)
            {
                _fleetIds = ReadOnlyCollection<string>.Empty;
                return;
            }

            var copy = new string[value.Count];
            for (var i = 0; i < value.Count; i++)
            {
                ArgumentNullException.ThrowIfNull(value[i], nameof(value));
                copy[i] = value[i];
            }

            _fleetIds = Array.AsReadOnly(copy);
        }
    }

    /// <summary>Classification of the alert condition.</summary>
    public required FleetAlertKind Kind { get; init; }

    /// <summary>Optional discriminator within <see cref="VesselKey"/> and <see cref="Kind"/> (for example a voyage or route id).</summary>
    public string SubjectKey { get; init; } = string.Empty;

    /// <summary>Current severity of the alert.</summary>
    public required FleetAlertSeverity Severity { get; init; }

    /// <summary>Current operator lifecycle state of the alert.</summary>
    public required FleetAlertState State { get; init; }

    /// <summary>Short headline describing the alert condition.</summary>
    public required string Title { get; init; }

    /// <summary>Human-readable summary with context about the vessel and condition.</summary>
    public required string Summary { get; init; }

    /// <summary>Latest known WGS-84 position associated with the alert, when available.</summary>
    public GeoPosition? Position { get; init; }

    /// <summary>Signed cross-track error for track deviation alerts, when available.</summary>
    public Length? CrossTrackError { get; init; }

    /// <summary>Signed schedule variance (<c>ETA - PlannedArrival</c>) for schedule alerts, when available.</summary>
    public TimeSpan? ScheduleVariance { get; init; }

    /// <summary>Elapsed time since the vessel's last observation for signal-loss or silence alerts, when available.</summary>
    public TimeSpan? SilenceDuration { get; init; }

    /// <summary>Previously bound MMSI for <see cref="FleetAlertKind.MmsiRebound"/> alerts, when available.</summary>
    public uint? PreviousMmsi { get; init; }

    /// <summary>Newly bound MMSI for <see cref="FleetAlertKind.MmsiRebound"/> alerts, when available.</summary>
    public uint? NewMmsi { get; init; }

    /// <summary>Signed difference <c>ReportedDraught - Profile.Draft</c> for <see cref="FleetAlertKind.DraftDiscrepancy"/> alerts, when available.</summary>
    public Depth? DraftDiscrepancy { get; init; }

    /// <summary>Identifier of the assigned voyage or route associated with the alert, when applicable.</summary>
    public string? RouteId { get; init; }

    /// <summary>Human-readable name of the assigned voyage or route, when applicable.</summary>
    public string? RouteName { get; init; }

    /// <summary>Number of added or worsened risk findings for voyage-risk alerts, when applicable.</summary>
    public int? RiskFindingCount { get; init; }

    /// <summary>Observed minimum under-keel clearance (under-hull or look-ahead) for UKC/grounding alerts, when available.</summary>
    public Length? ObservedUkc { get; init; }

    /// <summary>Required minimum under-keel clearance margin for UKC/grounding alerts, when available.</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>Controlling water depth for UKC/grounding alerts, when available.</summary>
    public Depth? WaterDepth { get; init; }

    /// <summary>Estimated time until the vessel reaches a look-ahead UKC breach or grounding hazard, when available.</summary>
    public TimeSpan? TimeToReach { get; init; }

    /// <summary>Depth datum or water-level basis (e.g. <c>"adjusted"</c>, <c>"charted_only"</c>, or <c>"datum_unverified"</c>) for UKC/grounding alerts, when available.</summary>
    public string? DepthBasis { get; init; }

    /// <summary>UTC timestamp when this alert was first raised.</summary>
    public required DateTimeOffset RaisedAt { get; init; }

    /// <summary>UTC timestamp when this alert's details, severity, or state last changed.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>UTC timestamp when the alert was acknowledged, or <see langword="null"/> if not acknowledged.</summary>
    public DateTimeOffset? AcknowledgedAt { get; init; }

    /// <summary>UTC timestamp until which the alert is muted, or <see langword="null"/> if not muted.</summary>
    public DateTimeOffset? MutedUntil { get; init; }
}
