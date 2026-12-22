namespace EncDotNet.S100.Tracking;

/// <summary>
/// Active or debouncing collision/crossing alert tracked by
/// <see cref="EncounterAlertTracker"/>.
/// </summary>
public sealed record EncounterAlert
{
    /// <summary>Reference vessel identifier.</summary>
    public required TargetId ReferenceId { get; init; }

    /// <summary>Target vessel identifier.</summary>
    public required TargetId TargetId { get; init; }

    /// <summary>Current hysteresis state of the alert.</summary>
    public required EncounterAlertState State { get; init; }

    /// <summary>Most recent encounter assessment for this pair.</summary>
    public required EncounterAssessment LatestAssessment { get; init; }

    /// <summary>UTC timestamp when the alert first entered <see cref="EncounterAlertState.Alerting"/>, if confirmed.</summary>
    public DateTimeOffset? TriggeredAt { get; init; }
}
