namespace EncDotNet.S100.Tracking;

/// <summary>
/// Summary of target lifecycle transitions and expirations produced by a
/// <see cref="TargetTracker.Sweep(DateTimeOffset)"/> pass.
/// </summary>
public sealed class TargetSweepResult
{
    private readonly TargetId[] _transitionedIds;
    private readonly TargetId[] _expiredIds;

    /// <summary>Creates a sweep result.</summary>
    /// <param name="transitionedIds">Targets whose <see cref="TargetLifecycleState"/> changed.</param>
    /// <param name="expiredIds">Targets removed after exceeding lost-target expiry.</param>
    public TargetSweepResult(IReadOnlyList<TargetId> transitionedIds, IReadOnlyList<TargetId> expiredIds)
    {
        ArgumentNullException.ThrowIfNull(transitionedIds);
        ArgumentNullException.ThrowIfNull(expiredIds);
        _transitionedIds = [.. transitionedIds];
        _expiredIds = [.. expiredIds];
    }

    /// <summary>An empty sweep result indicating no state changes occurred.</summary>
    public static TargetSweepResult Empty { get; } = new([], []);

    /// <summary>Targets whose lifecycle state transitioned during this sweep.</summary>
    public IReadOnlyList<TargetId> TransitionedIds => _transitionedIds;

    /// <summary>Targets expired and removed from the tracker during this sweep.</summary>
    public IReadOnlyList<TargetId> ExpiredIds => _expiredIds;

    /// <summary>Whether any target transitioned or expired.</summary>
    public bool HasChanges => _transitionedIds.Length > 0 || _expiredIds.Length > 0;
}
