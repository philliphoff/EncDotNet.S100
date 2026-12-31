namespace EncDotNet.S100.Navigation;

/// <summary>
/// A debounced active under-keel clearance or look-ahead hazard alert tracked
/// by <see cref="LiveUkcMonitor"/> after satisfying
/// <see cref="LiveUkcOptions.DwellToRaise"/>.
/// </summary>
public sealed class LiveUkcAlert
{
    /// <summary>Deterministic identity of this alert (<c>(VesselId, Kind)</c>).</summary>
    public required LiveUkcAlertKey AlertKey { get; init; }

    /// <summary>Identifier of the vessel.</summary>
    public required string VesselId { get; init; }

    /// <summary>Kind of finding represented by this alert.</summary>
    public required LiveUkcFindingKind Kind { get; init; }

    /// <summary>Current severity of the alert.</summary>
    public required LiveUkcSeverity Severity { get; init; }

    /// <summary>Latest worst representative <see cref="LiveUkcFinding"/> for this vessel and kind.</summary>
    public required LiveUkcFinding Finding { get; init; }

    /// <summary>When the condition was first observed (before raise dwell elapsed).</summary>
    public required DateTimeOffset EnteredAt { get; init; }

    /// <summary>When the condition met <see cref="LiveUkcOptions.DwellToRaise"/> and became active.</summary>
    public required DateTimeOffset RaisedAt { get; init; }

    /// <summary>When the alert was last updated.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>When an operator acknowledged this alert, or <see langword="null"/> if unacknowledged.</summary>
    public DateTimeOffset? AcknowledgedAt { get; init; }

    /// <summary>Whether an operator has acknowledged this alert.</summary>
    public bool IsAcknowledged => AcknowledgedAt.HasValue;
}
