using System.Collections.ObjectModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Configuration for <see cref="TargetTracker"/> and
/// <see cref="TargetKinematics"/> covering plausibility gating, multi-source
/// fusion, adaptive history thinning, dead reckoning, and lifecycle timeouts.
/// </summary>
public sealed record TargetTrackerOptions
{
    private IReadOnlyDictionary<string, int> _sourcePriorities =
        new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(StringComparer.Ordinal));

    /// <summary>Default tracker options with ITU-R M.1371-5 aligned timings.</summary>
    public static TargetTrackerOptions Default { get; } = new();

    /// <summary>
    /// Maximum physically plausible implied speed between consecutive fixes
    /// before an observation is treated as a jump. Defaults to 70 knots.
    /// </summary>
    public Speed MaxPlausibleSpeed { get; init; } = Speed.FromKnots(70.0);

    /// <summary>
    /// Additive distance tolerance for short-interval GPS jitter when testing
    /// plausibility jumps. Defaults to 250 metres.
    /// </summary>
    public Length JumpTolerance { get; init; } = Length.FromMetres(250.0);

    /// <summary>
    /// Number of consecutive mutually consistent observations required to
    /// re-lock onto a new location after an implausible jump (guards against
    /// shared or spoofed MMSIs). Defaults to 3.
    /// </summary>
    public int JumpRelockCount { get; init; } = 3;

    /// <summary>
    /// Speed at or below which a target is treated as stationary for derived
    /// course suppression and lifecycle thresholds. Defaults to 0.3 knots.
    /// </summary>
    public Speed StationarySpeedThreshold { get; init; } = Speed.FromKnots(0.3);

    /// <summary>
    /// Exponential moving-average smoothing factor (0–1) used when deriving
    /// COG/SOG from consecutive positions when omitted by a feed. Defaults to 0.4.
    /// </summary>
    public double DerivedKinematicsSmoothingAlpha { get; init; } = 0.4;

    /// <summary>
    /// Whether to reject observations at Null Island (within ~0.001° of 0°N, 0°E).
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool RejectNullIsland { get; init; } = true;

    /// <summary>
    /// Relative trust/priority ranks by <see cref="TargetObservation.SourceId"/>
    /// (higher value wins during multi-source deduplication). Unlisted sources
    /// default to priority 0.
    /// </summary>
    public IReadOnlyDictionary<string, int> SourcePriorities
    {
        get => _sourcePriorities;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _sourcePriorities = new ReadOnlyDictionary<string, int>(
                new Dictionary<string, int>(value, StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// Time window within which a lower-priority source's observation for the
    /// same target is suppressed after a higher-priority fix. Defaults to 3 seconds.
    /// </summary>
    public TimeSpan DeduplicationWindow { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Maximum age of retained past-track history samples. Defaults to 30 minutes.</summary>
    public TimeSpan HistoryRetention { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Maximum age of retained past-track history samples for pinned targets
    /// (for example managed fleet vessels). Defaults to 24 hours.
    /// </summary>
    public TimeSpan PinnedHistoryRetention { get; init; } = TimeSpan.FromHours(24);

    /// <summary>Maximum number of retained past-track samples per target. Defaults to 256.</summary>
    public int MaxHistorySamplesPerTarget { get; init; } = 256;

    /// <summary>
    /// Minimum course change that forces a past-track sample to be kept during
    /// online thinning. Defaults to 4 degrees.
    /// </summary>
    public Angle HistoryThinningCourseDelta { get; init; } = Angle.FromDegrees(4.0);

    /// <summary>
    /// Minimum perpendicular cross-track deviation from the chord that forces
    /// a past-track sample to be kept. Defaults to 20 metres.
    /// </summary>
    public Length HistoryThinningCrossTrackError { get; init; } = Length.FromMetres(20.0);

    /// <summary>
    /// Maximum elapsed time between kept past-track samples while a target is
    /// reporting (produces regular time ticks along straight legs). Defaults to 60 seconds.
    /// </summary>
    public TimeSpan HistoryThinningMaxInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Minimum reporting gap that splits past-track history into a new
    /// <see cref="TrackSegment"/>. Defaults to 5 minutes.
    /// </summary>
    public TimeSpan HistoryGapThreshold { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Maximum forward dead-reckoning horizon. Projections further ahead clamp
    /// kinematics to this horizon. Defaults to 30 minutes.
    /// </summary>
    public TimeSpan MaxProjectionHorizon { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Minimum absolute rate of turn (deg/min) before CTRV curved dead reckoning
    /// activates. Defaults to 1.0 deg/min.
    /// </summary>
    public double MinTurnRateDegPerMin { get; init; } = 1.0;

    /// <summary>
    /// Maximum absolute rate of turn (deg/min) accepted for CTRV projection
    /// (clamps extreme sensor noise). Defaults to 180.0 deg/min.
    /// </summary>
    public double MaxTurnRateDegPerMin { get; init; } = 180.0;

    /// <summary>
    /// Exponential decay time constant applied to rate of turn during forward
    /// CTRV projection so turning vessels straighten smoothly rather than
    /// looping indefinitely. Set to <see cref="TimeSpan.Zero"/> to disable decay.
    /// Defaults to 2 minutes.
    /// </summary>
    public TimeSpan TurnRateDecayTimeConstant { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Base horizontal position uncertainty at observation time. Defaults to 15 metres.</summary>
    public Length BasePositionUncertainty { get; init; } = Length.FromMetres(15.0);

    /// <summary>
    /// Fraction of dead-reckoned distance added to the uncertainty radius
    /// during coasting. Defaults to 0.15.
    /// </summary>
    public double UncertaintyGrowthFactor { get; init; } = 0.15;

    /// <summary>
    /// Minimum rate at which position uncertainty grows while coasting even for
    /// slow or stationary targets. Defaults to 0.5 m/s.
    /// </summary>
    public Speed MinimumUncertaintyGrowthRate { get; init; } = Speed.FromMetresPerSecond(0.5);

    /// <summary>
    /// Quiet duration after which a moving target transitions from
    /// <see cref="TargetLifecycleState.Active"/> to
    /// <see cref="TargetLifecycleState.Coasting"/>. Defaults to 45 seconds.
    /// </summary>
    public TimeSpan MovingCoastingAfter { get; init; } = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Quiet duration after which a stationary target transitions to
    /// <see cref="TargetLifecycleState.Sleeping"/> (ITU-R M.1371-5 §4.2.1 nominal
    /// anchored/still interval is 3 minutes). Defaults to 3 minutes.
    /// </summary>
    public TimeSpan StationarySleepingAfter { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Quiet duration after which a moving target transitions to
    /// <see cref="TargetLifecycleState.Lost"/>. Defaults to 3 minutes.
    /// </summary>
    public TimeSpan MovingLostAfter { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Quiet duration after which a stationary/sleeping target transitions to
    /// <see cref="TargetLifecycleState.Lost"/>. Defaults to 6 minutes.
    /// </summary>
    public TimeSpan StationaryLostAfter { get; init; } = TimeSpan.FromMinutes(6);

    /// <summary>
    /// Additional duration a <see cref="TargetLifecycleState.Lost"/> target is
    /// retained before being expired and removed on sweep. Defaults to 2 minutes.
    /// </summary>
    public TimeSpan ExpireAfterLost { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Returns the configured priority for <paramref name="sourceId"/> (0 if unlisted).</summary>
    /// <param name="sourceId">The feed or sensor identifier.</param>
    public int GetSourcePriority(string sourceId)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        return _sourcePriorities.TryGetValue(sourceId, out var priority) ? priority : 0;
    }
}
