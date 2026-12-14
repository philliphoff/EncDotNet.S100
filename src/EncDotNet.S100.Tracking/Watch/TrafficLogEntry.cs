using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// One line of the <see cref="TrafficLog"/>: a crossing, an area entry or
/// exit, or the operator's answer to a report, with its time.
/// </summary>
/// <remarks>
/// The entry keeps names as well as ids, so the log reads the same after an
/// area or line is renamed or removed.
/// </remarks>
public sealed record TrafficLogEntry
{
    /// <summary>When it happened: the crossing time, or when the operator answered.</summary>
    public required DateTimeOffset Time { get; init; }

    /// <summary>What happened.</summary>
    public required TrafficLogEntryKind Kind { get; init; }

    /// <summary>The vessel's tracking id.</summary>
    public required TargetId VesselId { get; init; }

    /// <summary>The vessel's name, or <see langword="null"/> when unknown.</summary>
    public string? VesselName { get; init; }

    /// <summary>The watch area's id.</summary>
    public required string AreaId { get; init; }

    /// <summary>The watch area's name.</summary>
    public required string AreaName { get; init; }

    /// <summary>The sector's name at <see cref="Position"/>, or <see langword="null"/> when in none.</summary>
    public string? SectorName { get; init; }

    /// <summary>The reporting line's id, for <see cref="TrafficLogEntryKind.LineCrossed"/> and <see cref="TrafficLogEntryKind.ReportAnswered"/>.</summary>
    public string? LineId { get; init; }

    /// <summary>The reporting line's name, with <see cref="LineId"/>.</summary>
    public string? LineName { get; init; }

    /// <summary>Where it happened: on the line for a crossing, the vessel's first position on the new side for an entry or exit.</summary>
    public GeoPosition? Position { get; init; }

    /// <summary>The vessel's course, from true north, when known.</summary>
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
}
