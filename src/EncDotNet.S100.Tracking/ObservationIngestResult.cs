namespace EncDotNet.S100.Tracking;

/// <summary>
/// Result returned by <see cref="TargetTracker.Ingest"/> describing how an
/// observation was handled.
/// </summary>
public sealed record ObservationIngestResult
{
    /// <summary>Identifier of the target referenced by the observation.</summary>
    public required TargetId Id { get; init; }

    /// <summary>How the tracker handled the observation.</summary>
    public required ObservationIngestStatus Status { get; init; }

    /// <summary>Any data-quality or kinematic anomaly flagged during ingest.</summary>
    public TargetAnomaly Anomaly { get; init; }

    /// <summary>Optional human-readable diagnostic reason (for example why a fix was rejected).</summary>
    public string? Reason { get; init; }
}
