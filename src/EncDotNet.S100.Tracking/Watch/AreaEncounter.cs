using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>
/// A close approach between two vessels whose closest-approach position falls
/// inside a watch area, with its alert state.
/// </summary>
public sealed record AreaEncounter
{
    /// <summary>The two vessels. The assessment's reference is <see cref="TargetPair.First"/>.</summary>
    public required TargetPair Pair { get; init; }

    /// <summary>
    /// The area and sector of the closest-approach position. Where areas
    /// overlap, the area with the tightest limits.
    /// </summary>
    public required WatchLocation Location { get; init; }

    /// <summary>The area the pair is attributed to; the same as <c>Location.Area</c>.</summary>
    public WatchArea Area => Location.Area;

    /// <summary>The sector of the closest-approach position, if the area has one there.</summary>
    public WatchSector? Sector => Location.Sector;

    /// <summary>The limits the pair was assessed and alerted by: those of <see cref="Area"/>.</summary>
    public WatchLimits Limits => Location.Area.Limits;

    /// <summary>
    /// The predicted closest-approach position: midway between the two
    /// vessels at the time of closest approach.
    /// </summary>
    public required GeoPosition ClosestApproachPosition { get; init; }

    /// <summary>The assessment, with <see cref="TargetPair.First"/> as reference.</summary>
    public required EncounterAssessment Assessment { get; init; }

    /// <summary>
    /// The alert state, with the same dwell to alert and to clear as own-ship
    /// alerts (<see cref="EncounterThresholds.AlertDebounce"/>). Always
    /// <see cref="EncounterAlertState.Clear"/> for a quiet pair.
    /// </summary>
    public required EncounterAlertState State { get; init; }

    /// <summary>When the pair began alerting, while it is alerting.</summary>
    public DateTimeOffset? TriggeredAt { get; init; }

    /// <summary>Why the pair does not alert, or <see cref="AreaEncounterQuiet.None"/>.</summary>
    public AreaEncounterQuiet Quiet { get; init; }

    /// <summary>Whether the pair is alerting, or alerting and waiting to clear.</summary>
    public bool IsAlerting => State is EncounterAlertState.Alerting or EncounterAlertState.PendingClear;
}
