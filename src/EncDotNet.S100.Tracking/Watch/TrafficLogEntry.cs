using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// One line of the <see cref="TrafficLog"/>: a crossing, an area entry or
/// exit, an operator answer to a report, or a compliance event, with its time.
/// </summary>
/// <remarks>
/// The entry keeps names as well as ids, so the log reads the same after an
/// area, line, or compliance zone is renamed or removed.
/// </remarks>
public sealed record TrafficLogEntry
{
    /// <summary>When it happened: the crossing time, compliance event time, or when the operator answered.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>What happened.</summary>
    public required TrafficLogEntryKind Kind { get; init; }

    /// <summary>The vessel's tracking id.</summary>
    public required TargetId VesselId { get; init; }

    /// <summary>The vessel's name, or <see langword="null"/> when unknown.</summary>
    public string? VesselName { get; init; }

    /// <summary>The watch area's id (or the compliance zone's id when outside any watch area).</summary>
    public required string AreaId { get; init; }

    /// <summary>The watch area's name (or the compliance zone's name when outside any watch area).</summary>
    public required string AreaName { get; init; }

    /// <summary>The sector's name at <see cref="Position"/>, or <see langword="null"/> when in none.</summary>
    public string? SectorName { get; init; }

    /// <summary>The reporting line's id, for <see cref="TrafficLogEntryKind.LineCrossed"/> and <see cref="TrafficLogEntryKind.ReportAnswered"/>.</summary>
    public string? LineId { get; init; }

    /// <summary>The reporting line's name, with <see cref="LineId"/>.</summary>
    public string? LineName { get; init; }

    /// <summary>Where it happened: on the line for a crossing, or the vessel's position for area and compliance events.</summary>
    public GeoPosition? Position { get; init; }

    /// <summary>The vessel's course or heading, from true north, when known.</summary>
    public Angle? Course { get; init; }

    /// <summary>
    /// For a crossing: whether it made a report item (its direction reports
    /// and the line's rule covers the vessel); otherwise <see langword="null"/>.
    /// </summary>
    public bool? ReportRequired { get; init; }

    /// <summary>For an answer: the operator's answer; otherwise <see langword="null"/>.</summary>
    public ReportAnswer? Answer { get; init; }

    /// <summary>The <see cref="ReportItem.Id"/> the entry is about, or <see langword="null"/>.</summary>
    public string? ReportItemId { get; init; }

    /// <summary>The compliance zone's id, for compliance entries; otherwise <see langword="null"/>.</summary>
    public string? ZoneId { get; init; }

    /// <summary>The compliance zone's name, with <see cref="ZoneId"/>.</summary>
    public string? ZoneName { get; init; }

    /// <summary>The compliance rule violated, for compliance entries; otherwise <see langword="null"/>.</summary>
    public ComplianceRuleKind? ComplianceRule { get; init; }

    /// <summary>The compliance violation severity, for compliance entries; otherwise <see langword="null"/>.</summary>
    public ComplianceSeverity? ComplianceSeverity { get; init; }

    /// <summary>Optional human-readable summary describing the event.</summary>
    public string? Summary { get; init; }

    /// <summary>Creates a <see cref="TrafficLogEntry"/> describing a compliance lifecycle event.</summary>
    /// <param name="kind">
    /// The compliance event kind: <see cref="TrafficLogEntryKind.ComplianceEntered"/>,
    /// <see cref="TrafficLogEntryKind.ComplianceCleared"/>, or
    /// <see cref="TrafficLogEntryKind.ComplianceAcknowledged"/>.
    /// </param>
    /// <param name="violation">The compliance violation.</param>
    /// <param name="time">When the event occurred.</param>
    /// <returns>The populated log entry.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="violation"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a compliance event kind.</exception>
    public static TrafficLogEntry ForCompliance(
        TrafficLogEntryKind kind,
        ComplianceViolation violation,
        DateTimeOffset time)
    {
        ArgumentNullException.ThrowIfNull(violation);
        if (kind is not (TrafficLogEntryKind.ComplianceEntered
            or TrafficLogEntryKind.ComplianceCleared
            or TrafficLogEntryKind.ComplianceAcknowledged))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Expected a compliance traffic log entry kind.");
        }

        return new TrafficLogEntry
        {
            Time = time,
            Kind = kind,
            VesselId = violation.VesselId,
            VesselName = violation.VesselName,
            AreaId = violation.Location?.Area.Id ?? violation.ZoneId,
            AreaName = violation.Location?.Area.Name ?? violation.ZoneName ?? violation.ZoneId,
            SectorName = violation.Location?.Sector?.Name,
            Position = violation.Position,
            Course = violation.ObservedCourse,
            ZoneId = violation.ZoneId,
            ZoneName = violation.ZoneName,
            ComplianceRule = violation.Rule,
            ComplianceSeverity = violation.Severity,
            Summary = violation.Summary,
        };
    }
}
