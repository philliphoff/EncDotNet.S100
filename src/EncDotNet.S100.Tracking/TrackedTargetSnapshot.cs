using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Immutable point-in-time snapshot of a tracked target, including its fused
/// kinematic state, provenance, anomalies, and gap-segmented past-track history.
/// </summary>
public sealed class TrackedTargetSnapshot
{
    private readonly string[] _sourceIds;
    private readonly TrackSegment[] _history;

    /// <summary>Creates an immutable tracked-target snapshot.</summary>
    public TrackedTargetSnapshot(
        TargetId id,
        DateTimeOffset firstSeen,
        DateTimeOffset lastObserved,
        GeoPosition lastPosition,
        Angle? courseOverGround,
        Angle? heading,
        Speed? speedOverGround,
        double? rateOfTurnDegPerMin,
        Length? positionAccuracy,
        bool isKinematicsDerived,
        bool isStationary,
        TargetLifecycleState lifecycleState,
        TargetAnomaly anomalies,
        string lastSourceId,
        IReadOnlyList<string> sourceIds,
        IReadOnlyList<TrackSegment> history,
        int observationCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lastSourceId);
        ArgumentNullException.ThrowIfNull(sourceIds);
        ArgumentNullException.ThrowIfNull(history);

        Id = id;
        FirstSeen = firstSeen;
        LastObserved = lastObserved;
        LastPosition = lastPosition;
        CourseOverGround = courseOverGround;
        Heading = heading;
        SpeedOverGround = speedOverGround;
        RateOfTurnDegPerMin = rateOfTurnDegPerMin;
        PositionAccuracy = positionAccuracy;
        IsKinematicsDerived = isKinematicsDerived;
        IsStationary = isStationary;
        LifecycleState = lifecycleState;
        Anomalies = anomalies;
        LastSourceId = lastSourceId;
        _sourceIds = [.. sourceIds];
        _history = [.. history];
        ObservationCount = observationCount;
    }

    /// <summary>Stable identifier of the target.</summary>
    public TargetId Id { get; }

    /// <summary>UTC timestamp of the first accepted observation for this target.</summary>
    public DateTimeOffset FirstSeen { get; }

    /// <summary>UTC timestamp of the latest accepted observation for this target.</summary>
    public DateTimeOffset LastObserved { get; }

    /// <summary>WGS-84 position of the latest accepted observation.</summary>
    public GeoPosition LastPosition { get; }

    /// <summary>
    /// Latest course over ground (true, clockwise from north), either reported
    /// or derived from consecutive fixes.
    /// </summary>
    public Angle? CourseOverGround { get; }

    /// <summary>Latest true heading, when reported.</summary>
    public Angle? Heading { get; }

    /// <summary>Latest speed over ground, either reported or derived from consecutive fixes.</summary>
    public Speed? SpeedOverGround { get; }

    /// <summary>Latest rate of turn in degrees per minute, when reported.</summary>
    public double? RateOfTurnDegPerMin { get; }

    /// <summary>Reported horizontal accuracy radius of the latest fix, when available.</summary>
    public Length? PositionAccuracy { get; }

    /// <summary>
    /// <see langword="true"/> when <see cref="CourseOverGround"/> and/or
    /// <see cref="SpeedOverGround"/> were derived from consecutive fixes rather
    /// than reported directly in the latest observation.
    /// </summary>
    public bool IsKinematicsDerived { get; }

    /// <summary>Whether the target is currently considered stationary.</summary>
    public bool IsStationary { get; }

    /// <summary>Current operational lifecycle state.</summary>
    public TargetLifecycleState LifecycleState { get; }

    /// <summary>Cumulative anomalies detected for this target.</summary>
    public TargetAnomaly Anomalies { get; }

    /// <summary>Feed or sensor that supplied the latest accepted observation.</summary>
    public string LastSourceId { get; }

    /// <summary>Distinct feeds or sensors that have contributed observations for this target.</summary>
    public IReadOnlyList<string> SourceIds => _sourceIds;

    /// <summary>Gap-segmented past-track history ordered chronologically.</summary>
    public IReadOnlyList<TrackSegment> History => _history;

    /// <summary>Total number of accepted observations ingested for this target.</summary>
    public int ObservationCount { get; }

    /// <summary>
    /// Evaluates the target's state at <paramref name="time"/> by interpolating
    /// retained history (past) or dead reckoning forward (future).
    /// </summary>
    /// <param name="time">The UTC timestamp to evaluate.</param>
    /// <param name="options">Optional kinematics options; defaults to <see cref="TargetTrackerOptions.Default"/>.</param>
    public ProjectedTargetState ProjectAt(DateTimeOffset time, TargetTrackerOptions? options = null) =>
        TargetKinematics.Project(this, time, options);
}
