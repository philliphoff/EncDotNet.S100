using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Thread-safe, source-agnostic maritime target tracker that fuses
/// observations from one or more feeds, gates implausible or out-of-order
/// fixes, derives missing kinematics, maintains online-thinned gap-segmented
/// past-track history, projects future states via dead reckoning, and manages
/// target lifecycles.
/// </summary>
public sealed class TargetTracker
{
    private const double NullIslandToleranceDegrees = 0.001;

    private volatile TargetTrackerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _lock = new();
    private readonly Dictionary<TargetId, TrackState> _targets = [];
    private HashSet<TargetId> _pinnedTargets = [];
    private TrackedTargetSnapshot[]? _cachedSnapshot;

    /// <summary>Creates a target tracker.</summary>
    /// <param name="options">Tracker options; defaults to <see cref="TargetTrackerOptions.Default"/>.</param>
    /// <param name="timeProvider">Clock used by parameterless <see cref="Sweep()"/>; defaults to <see cref="TimeProvider.System"/>.</param>
    public TargetTracker(TargetTrackerOptions? options = null, TimeProvider? timeProvider = null)
    {
        _options = options ?? TargetTrackerOptions.Default;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Configuration active on this tracker.</summary>
    public TargetTrackerOptions Options => _options;

    /// <summary>
    /// Replaces <see cref="TargetTrackerOptions.SourcePriorities"/> while the
    /// tracker runs. Tracked targets keep their state; the new ranks apply from
    /// the next observation.
    /// </summary>
    /// <param name="priorities">The rank of each source (higher wins); unlisted sources rank 0.</param>
    public void SetSourcePriorities(IReadOnlyDictionary<string, int> priorities)
    {
        ArgumentNullException.ThrowIfNull(priorities);
        lock (_lock)
        {
            _options = _options with { SourcePriorities = priorities };
        }
    }

    /// <summary>
    /// Replaces the set of pinned target identifiers. Pinned targets are never
    /// evicted on <see cref="Sweep(DateTimeOffset)"/>; once past the lost-expiry
    /// window they transition to <see cref="TargetLifecycleState.Silent"/> and
    /// retain history up to <see cref="TargetTrackerOptions.PinnedHistoryRetention"/>.
    /// </summary>
    /// <param name="pinned">Target identifiers to keep pinned.</param>
    public void SetPinnedTargets(IEnumerable<TargetId> pinned)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        var next = new HashSet<TargetId>(pinned);
        lock (_lock)
        {
            _pinnedTargets = next;
        }
    }

    /// <summary>Returns a snapshot of the currently pinned target identifiers.</summary>
    public IReadOnlySet<TargetId> PinnedTargets
    {
        get
        {
            lock (_lock)
            {
                return new HashSet<TargetId>(_pinnedTargets);
            }
        }
    }

    /// <summary>Returns whether <paramref name="id"/> is currently pinned.</summary>
    /// <param name="id">Target identifier.</param>
    public bool IsPinned(TargetId id)
    {
        lock (_lock)
        {
            return _pinnedTargets.Contains(id);
        }
    }

    /// <summary>Number of currently tracked targets.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _targets.Count;
            }
        }
    }

    /// <summary>
    /// Ingests a single kinematic observation, applying plausibility gating,
    /// multi-source deduplication, derived-kinematics fallback, and history
    /// thinning.
    /// </summary>
    /// <param name="observation">The inbound target observation.</param>
    public ObservationIngestResult Ingest(TargetObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentException.ThrowIfNullOrWhiteSpace(observation.SourceId);

        if (!IsValidPosition(observation.Position, _options.RejectNullIsland, out var rejectReason))
        {
            return new ObservationIngestResult
            {
                Id = observation.Id,
                Status = ObservationIngestStatus.Rejected,
                Anomaly = TargetAnomaly.ImplausiblePosition,
                Reason = rejectReason,
            };
        }

        lock (_lock)
        {
            if (!_targets.TryGetValue(observation.Id, out var state))
            {
                state = TrackState.Create(observation, _options);
                _targets[observation.Id] = state;
                _cachedSnapshot = null;
                return new ObservationIngestResult
                {
                    Id = observation.Id,
                    Status = ObservationIngestStatus.Added,
                };
            }

            var isPinned = _pinnedTargets.Contains(observation.Id);
            var result = state.Ingest(observation, _options, isPinned);
            if (result.Status is ObservationIngestStatus.Updated
                or ObservationIngestStatus.BackfilledHistory
                or ObservationIngestStatus.Deduplicated)
            {
                _cachedSnapshot = null;
            }

            return result;
        }
    }

    /// <summary>Ingests a batch of observations in order.</summary>
    /// <param name="observations">The observations to ingest.</param>
    public IReadOnlyList<ObservationIngestResult> IngestBatch(IEnumerable<TargetObservation> observations)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var results = new List<ObservationIngestResult>();
        foreach (var observation in observations)
        {
            results.Add(Ingest(observation));
        }

        return results;
    }

    /// <summary>Removes a target by identifier (for example on an explicit target-lost signal).</summary>
    /// <param name="id">Target identifier to remove.</param>
    /// <returns><see langword="true"/> when the target was present and removed.</returns>
    public bool Remove(TargetId id)
    {
        lock (_lock)
        {
            if (!_targets.Remove(id))
            {
                return false;
            }

            _cachedSnapshot = null;
            return true;
        }
    }

    /// <summary>Removes all tracked targets.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _targets.Clear();
            _cachedSnapshot = null;
        }
    }

    /// <summary>
    /// Advances lifecycle states and expires lost targets using the tracker's
    /// <see cref="TimeProvider"/>.
    /// </summary>
    public TargetSweepResult Sweep() => Sweep(_timeProvider.GetUtcNow());

    /// <summary>
    /// Advances lifecycle states (<see cref="TargetLifecycleState.Active"/> →
    /// <see cref="TargetLifecycleState.Coasting"/> /
    /// <see cref="TargetLifecycleState.Sleeping"/> →
    /// <see cref="TargetLifecycleState.Lost"/>) and expires targets that have
    /// remained lost longer than <see cref="TargetTrackerOptions.ExpireAfterLost"/>.
    /// </summary>
    /// <param name="now">Caller-supplied UTC reference time.</param>
    public TargetSweepResult Sweep(DateTimeOffset now)
    {
        List<TargetId>? transitioned = null;
        List<TargetId>? expired = null;

        lock (_lock)
        {
            foreach (var (id, state) in _targets)
            {
                var silence = now - state.LastObserved;
                if (silence < TimeSpan.Zero)
                {
                    continue;
                }

                var isPinned = _pinnedTargets.Contains(id);
                var lostThreshold = state.IsStationary
                    ? _options.StationaryLostAfter
                    : _options.MovingLostAfter;

                if (silence >= lostThreshold + _options.ExpireAfterLost)
                {
                    if (isPinned)
                    {
                        if (state.LifecycleState != TargetLifecycleState.Silent)
                        {
                            state.LifecycleState = TargetLifecycleState.Silent;
                            state.InvalidateSnapshot();
                            (transitioned ??= []).Add(id);
                        }

                        state.PruneHistory(now, _options, isPinned: true);
                        continue;
                    }

                    (expired ??= []).Add(id);
                    continue;
                }

                var nextState = TargetKinematics.ComputeEffectiveLifecycleState(state.IsStationary, silence, _options);
                if (nextState != state.LifecycleState)
                {
                    state.LifecycleState = nextState;
                    state.InvalidateSnapshot();
                    (transitioned ??= []).Add(id);
                }

                state.PruneHistory(now, _options, isPinned);
            }

            if (expired is not null)
            {
                foreach (var id in expired)
                {
                    _targets.Remove(id);
                }
            }

            if (transitioned is not null || expired is not null)
            {
                _cachedSnapshot = null;
            }
        }

        if (transitioned is null && expired is null)
        {
            return TargetSweepResult.Empty;
        }

        return new TargetSweepResult(transitioned ?? [], expired ?? []);
    }

    /// <summary>Returns an immutable snapshot of all currently tracked targets.</summary>
    public IReadOnlyList<TrackedTargetSnapshot> GetSnapshot()
    {
        lock (_lock)
        {
            if (_cachedSnapshot is null)
            {
                var snapshots = new TrackedTargetSnapshot[_targets.Count];
                var i = 0;
                foreach (var state in _targets.Values)
                {
                    snapshots[i++] = state.GetOrBuildSnapshot();
                }

                _cachedSnapshot = snapshots;
            }

            return _cachedSnapshot;
        }
    }

    /// <summary>Gets the current immutable snapshot for <paramref name="id"/>, if tracked.</summary>
    /// <param name="id">Target identifier.</param>
    /// <param name="snapshot">The target snapshot when found; otherwise <see langword="null"/>.</param>
    public bool TryGetTarget(TargetId id, out TrackedTargetSnapshot? snapshot)
    {
        lock (_lock)
        {
            if (_targets.TryGetValue(id, out var state))
            {
                snapshot = state.GetOrBuildSnapshot();
                return true;
            }

            snapshot = null;
            return false;
        }
    }

    /// <summary>
    /// Projects every tracked target to <paramref name="time"/> using
    /// <see cref="TargetKinematics.Project"/>.
    /// </summary>
    /// <param name="time">UTC timestamp to evaluate.</param>
    public IReadOnlyList<ProjectedTargetState> ProjectAll(DateTimeOffset time)
    {
        var snapshots = GetSnapshot();
        var projected = new ProjectedTargetState[snapshots.Count];
        for (var i = 0; i < snapshots.Count; i++)
        {
            projected[i] = TargetKinematics.Project(snapshots[i], time, _options);
        }

        return projected;
    }

    /// <summary>
    /// Returns the gap-segmented past-track history for <paramref name="id"/>,
    /// optionally restricted to samples within <paramref name="window"/> of the
    /// target's latest observation.
    /// </summary>
    /// <param name="id">Target identifier.</param>
    /// <param name="window">Optional lookback duration from the latest observation.</param>
    public IReadOnlyList<TrackSegment> GetHistory(TargetId id, TimeSpan? window = null)
    {
        if (!TryGetTarget(id, out var snapshot) || snapshot is null)
        {
            return [];
        }

        if (window is null)
        {
            return snapshot.History;
        }

        var cutoff = snapshot.LastObserved - window.Value;
        var filtered = new List<TrackSegment>(snapshot.History.Count);
        foreach (var segment in snapshot.History)
        {
            if (segment.EndTime < cutoff)
            {
                continue;
            }

            if (segment.StartTime >= cutoff)
            {
                filtered.Add(segment);
                continue;
            }

            var kept = new List<TrackSample>();
            foreach (var sample in segment.Samples)
            {
                if (sample.Timestamp >= cutoff)
                {
                    kept.Add(sample);
                }
            }

            if (kept.Count > 0)
            {
                filtered.Add(new TrackSegment(kept));
            }
        }

        return filtered;
    }

    private static bool IsValidPosition(GeoPosition position, bool rejectNullIsland, out string? reason)
    {
        if (!double.IsFinite(position.Latitude) || !double.IsFinite(position.Longitude))
        {
            reason = "Coordinate contains NaN or Infinity.";
            return false;
        }

        if (position.Latitude < -90.0 || position.Latitude > 90.0
            || position.Longitude < -180.0 || position.Longitude > 180.0)
        {
            reason = "Coordinate is outside valid WGS-84 latitude/longitude bounds.";
            return false;
        }

        if (rejectNullIsland
            && Math.Abs(position.Latitude) < NullIslandToleranceDegrees
            && Math.Abs(position.Longitude) < NullIslandToleranceDegrees)
        {
            reason = "Coordinate rejected as Null Island (0, 0).";
            return false;
        }

        reason = null;
        return true;
    }

    private sealed class TrackState
    {
        private readonly TargetId _id;
        private readonly HashSet<string> _sources = new(StringComparer.Ordinal);
        private readonly List<SegmentBuilder> _segments = [];
        private readonly List<TargetObservation> _pendingJump = [];
        private TrackedTargetSnapshot? _snapshot;

        private TrackState(TargetObservation initial, TargetTrackerOptions options)
        {
            _id = initial.Id;
            FirstSeen = initial.Timestamp;
            LastObserved = initial.Timestamp;
            LastPosition = initial.Position;
            CourseOverGround = SanitizeAngle(initial.CourseOverGround);
            Heading = SanitizeAngle(initial.Heading);
            SpeedOverGround = SanitizeSpeed(initial.SpeedOverGround);
            RateOfTurnDegPerMin = SanitizeRot(initial.RateOfTurnDegPerMin);
            PositionAccuracy = initial.PositionAccuracy;
            IsKinematicsDerived = false;
            IsStationary = ComputeIsStationary(initial.IsStationaryStatus, SpeedOverGround, options);
            LifecycleState = TargetLifecycleState.Active;
            LastSourceId = initial.SourceId;
            ObservationCount = 1;
            _sources.Add(initial.SourceId);

            var segment = new SegmentBuilder();
            segment.AddInitial(ToSample(initial, CourseOverGround, SpeedOverGround));
            _segments.Add(segment);
        }

        public DateTimeOffset FirstSeen { get; private set; }
        public DateTimeOffset LastObserved { get; private set; }
        public GeoPosition LastPosition { get; private set; }
        public Angle? CourseOverGround { get; private set; }
        public Angle? Heading { get; private set; }
        public Speed? SpeedOverGround { get; private set; }
        public double? RateOfTurnDegPerMin { get; private set; }
        public Length? PositionAccuracy { get; private set; }
        public bool IsKinematicsDerived { get; private set; }
        public bool IsStationary { get; private set; }
        public TargetLifecycleState LifecycleState { get; set; }
        public TargetAnomaly Anomalies { get; private set; }
        public string LastSourceId { get; private set; }
        public int ObservationCount { get; private set; }

        public static TrackState Create(TargetObservation initial, TargetTrackerOptions options) =>
            new(initial, options);

        public void InvalidateSnapshot() => _snapshot = null;

        public TrackedTargetSnapshot GetOrBuildSnapshot()
        {
            if (_snapshot is not null)
            {
                return _snapshot;
            }

            var sources = _sources.ToArray();
            Array.Sort(sources, StringComparer.Ordinal);

            var segments = new List<TrackSegment>(_segments.Count);
            foreach (var builder in _segments)
            {
                var built = builder.Build();
                if (built is not null)
                {
                    segments.Add(built);
                }
            }

            _snapshot = new TrackedTargetSnapshot(
                _id,
                FirstSeen,
                LastObserved,
                LastPosition,
                CourseOverGround,
                Heading,
                SpeedOverGround,
                RateOfTurnDegPerMin,
                PositionAccuracy,
                IsKinematicsDerived,
                IsStationary,
                LifecycleState,
                Anomalies,
                LastSourceId,
                sources,
                segments,
                ObservationCount);
            return _snapshot;
        }

        public ObservationIngestResult Ingest(TargetObservation obs, TargetTrackerOptions options, bool isPinned = false)
        {
            var newPriority = options.GetSourcePriority(obs.SourceId);
            var lastPriority = options.GetSourcePriority(LastSourceId);

            // Exact duplicate timestamp from the same source.
            if (obs.Timestamp == LastObserved && string.Equals(obs.SourceId, LastSourceId, StringComparison.Ordinal))
            {
                return new ObservationIngestResult
                {
                    Id = _id,
                    Status = ObservationIngestStatus.Deduplicated,
                    Reason = "Duplicate observation timestamp from same source.",
                };
            }

            // Multi-source deduplication window: suppress lower-priority source near a higher-priority fix.
            var deltaFromLatest = obs.Timestamp - LastObserved;
            if (!string.Equals(obs.SourceId, LastSourceId, StringComparison.Ordinal)
                && Math.Abs(deltaFromLatest.TotalSeconds) <= options.DeduplicationWindow.TotalSeconds
                && newPriority < lastPriority)
            {
                if (_sources.Add(obs.SourceId))
                {
                    _snapshot = null;
                }

                return new ObservationIngestResult
                {
                    Id = _id,
                    Status = ObservationIngestStatus.Deduplicated,
                    Reason = $"Suppressed lower-priority source '{obs.SourceId}' within deduplication window of '{LastSourceId}'.",
                };
            }

            // Out-of-order (earlier) timestamp: backfill into history if within retention window.
            if (obs.Timestamp < LastObserved)
            {
                Anomalies |= TargetAnomaly.OutOfOrderTimestamp;
                var retention = EffectiveHistoryRetention(options, isPinned);
                if (LastObserved - obs.Timestamp > retention)
                {
                    return new ObservationIngestResult
                    {
                        Id = _id,
                        Status = ObservationIngestStatus.Rejected,
                        Anomaly = TargetAnomaly.OutOfOrderTimestamp,
                        Reason = "Out-of-order observation is older than history retention window.",
                    };
                }

                if (TryBackfillHistory(obs, options))
                {
                    _sources.Add(obs.SourceId);
                    if (obs.Timestamp < FirstSeen)
                    {
                        FirstSeen = obs.Timestamp;
                    }

                    ObservationCount++;
                    EnforceHistoryLimits(LastObserved, options, isPinned);
                    _snapshot = null;
                    return new ObservationIngestResult
                    {
                        Id = _id,
                        Status = ObservationIngestStatus.BackfilledHistory,
                        Anomaly = TargetAnomaly.OutOfOrderTimestamp,
                    };
                }

                return new ObservationIngestResult
                {
                    Id = _id,
                    Status = ObservationIngestStatus.Rejected,
                    Anomaly = TargetAnomaly.OutOfOrderTimestamp | TargetAnomaly.ImplausibleJump,
                    Reason = "Out-of-order observation failed plausibility check against neighboring history.",
                };
            }

            // Forward (or equal-timestamp higher-priority) observation: check kinematic plausibility.
            var dtSeconds = deltaFromLatest.TotalSeconds;
            var distanceMetres = Wgs84Geodesy.GeodesicDistanceMetres(LastPosition, obs.Position);
            var maxAllowedMetres = options.MaxPlausibleSpeed.TotalMetresPerSecond * Math.Max(dtSeconds, 0.0)
                + options.JumpTolerance.TotalMetres;

            if (distanceMetres > maxAllowedMetres)
            {
                return HandleImplausibleJump(obs, options, isPinned);
            }

            // Plausible normal observation: clear any pending jump candidates.
            _pendingJump.Clear();

            var prevPos = LastPosition;
            var prevTime = LastObserved;
            var isGap = deltaFromLatest > options.HistoryGapThreshold;

            ApplyLatestState(obs, prevPos, prevTime, distanceMetres, dtSeconds, isGap, options);

            var sample = ToSample(obs, CourseOverGround, SpeedOverGround);
            if (isGap || _segments.Count == 0)
            {
                CommitPendingOfLastSegment();
                var nextSegment = new SegmentBuilder();
                nextSegment.AddInitial(sample);
                _segments.Add(nextSegment);
            }
            else
            {
                _segments[^1].Append(sample, options);
            }

            EnforceHistoryLimits(LastObserved, options, isPinned);
            _snapshot = null;

            return new ObservationIngestResult
            {
                Id = _id,
                Status = ObservationIngestStatus.Updated,
            };
        }

        public void PruneHistory(DateTimeOffset now, TargetTrackerOptions options, bool isPinned = false)
        {
            if (EnforceHistoryLimits(now, options, isPinned))
            {
                _snapshot = null;
            }
        }

        private ObservationIngestResult HandleImplausibleJump(TargetObservation obs, TargetTrackerOptions options, bool isPinned)
        {
            Anomalies |= TargetAnomaly.ImplausibleJump;

            // Check whether this observation continues a consistent jump candidate chain.
            if (_pendingJump.Count > 0)
            {
                var prevCandidate = _pendingJump[^1];
                var candDt = (obs.Timestamp - prevCandidate.Timestamp).TotalSeconds;
                var candDist = Wgs84Geodesy.GeodesicDistanceMetres(prevCandidate.Position, obs.Position);
                var candMax = options.MaxPlausibleSpeed.TotalMetresPerSecond * Math.Max(candDt, 0.0)
                    + options.JumpTolerance.TotalMetres;

                if (candDt >= 0.0 && candDist <= candMax)
                {
                    _pendingJump.Add(obs);
                }
                else
                {
                    _pendingJump.Clear();
                    _pendingJump.Add(obs);
                }
            }
            else
            {
                _pendingJump.Add(obs);
            }

            var anomaly = TargetAnomaly.ImplausibleJump;
            if (_pendingJump.Count >= 2)
            {
                Anomalies |= TargetAnomaly.AmbiguousIdentity;
                anomaly |= TargetAnomaly.AmbiguousIdentity;
            }

            var relockCount = Math.Max(1, options.JumpRelockCount);
            if (_pendingJump.Count < relockCount)
            {
                _snapshot = null;
                return new ObservationIngestResult
                {
                    Id = _id,
                    Status = ObservationIngestStatus.Rejected,
                    Anomaly = anomaly,
                    Reason = $"Implausible position jump ({_pendingJump.Count}/{relockCount} consistent fixes toward relock).",
                };
            }

            // Re-lock onto the new consistent track in a fresh history segment so
            // no straight line is drawn across the teleportation jump.
            CommitPendingOfLastSegment();
            var newSegment = new SegmentBuilder();
            for (var i = 0; i < _pendingJump.Count; i++)
            {
                var stepObs = _pendingJump[i];
                var prevPos = i == 0 ? stepObs.Position : _pendingJump[i - 1].Position;
                var prevTime = i == 0 ? stepObs.Timestamp : _pendingJump[i - 1].Timestamp;
                var stepDt = (stepObs.Timestamp - prevTime).TotalSeconds;
                var stepDist = i == 0 ? 0.0 : Wgs84Geodesy.GeodesicDistanceMetres(prevPos, stepObs.Position);
                ApplyLatestState(stepObs, prevPos, prevTime, stepDist, stepDt, isGap: i == 0, options);

                var sample = ToSample(stepObs, CourseOverGround, SpeedOverGround);
                if (i == 0)
                {
                    newSegment.AddInitial(sample);
                }
                else
                {
                    newSegment.Append(sample, options);
                }
            }

            _segments.Add(newSegment);
            _pendingJump.Clear();
            EnforceHistoryLimits(LastObserved, options, isPinned);
            _snapshot = null;

            return new ObservationIngestResult
            {
                Id = _id,
                Status = ObservationIngestStatus.Updated,
                Anomaly = anomaly,
                Reason = "Re-locked target onto new consistent position track after repeated jumps.",
            };
        }

        private void ApplyLatestState(
            TargetObservation obs,
            GeoPosition prevPos,
            DateTimeOffset prevTime,
            double distanceMetres,
            double dtSeconds,
            bool isGap,
            TargetTrackerOptions options)
        {
            var reportedSog = SanitizeSpeed(obs.SpeedOverGround);
            var reportedCog = SanitizeAngle(obs.CourseOverGround);
            var reportedHeading = SanitizeAngle(obs.Heading);
            var reportedRot = SanitizeRot(obs.RateOfTurnDegPerMin);

            var derived = false;
            var alpha = Math.Clamp(options.DerivedKinematicsSmoothingAlpha, 0.05, 1.0);

            Speed? resolvedSog = reportedSog;
            Angle? resolvedCog = reportedCog;

            if ((resolvedSog is null || resolvedCog is null) && !isGap && dtSeconds > 0.0)
            {
                var rawSpeedMps = distanceMetres / dtSeconds;
                var rawSpeed = Speed.FromMetresPerSecond(rawSpeedMps);

                if (resolvedSog is null)
                {
                    resolvedSog = SpeedOverGround is { } prevSog
                        ? Speed.FromMetresPerSecond(prevSog.TotalMetresPerSecond * (1.0 - alpha) + rawSpeedMps * alpha)
                        : rawSpeed;
                    derived = true;
                }

                if (resolvedCog is null)
                {
                    if (resolvedSog.Value.TotalMetresPerSecond > options.StationarySpeedThreshold.TotalMetresPerSecond
                        && distanceMetres > 0.5)
                    {
                        var bearingDeg = Wgs84Geodesy.GeodesicInitialBearingDegrees(prevPos, obs.Position);
                        resolvedCog = CourseOverGround is { } prevCog
                            ? SmoothAngle(prevCog, Angle.FromDegrees(bearingDeg), alpha)
                            : Angle.FromDegrees(bearingDeg);
                        derived = true;
                    }
                    else
                    {
                        // Stationary jitter suppression: do not invent a noisy derived COG.
                        resolvedCog = CourseOverGround;
                    }
                }
            }

            LastObserved = obs.Timestamp;
            LastPosition = obs.Position;
            SpeedOverGround = resolvedSog;
            CourseOverGround = resolvedCog;
            Heading = reportedHeading ?? Heading;
            RateOfTurnDegPerMin = reportedRot;
            PositionAccuracy = obs.PositionAccuracy ?? PositionAccuracy;
            IsKinematicsDerived = derived;
            IsStationary = ComputeIsStationary(obs.IsStationaryStatus, resolvedSog, options);
            LifecycleState = TargetLifecycleState.Active;
            LastSourceId = obs.SourceId;
            _sources.Add(obs.SourceId);
            ObservationCount++;
        }

        private bool TryBackfillHistory(TargetObservation obs, TargetTrackerOptions options)
        {
            var sample = ToSample(obs, SanitizeAngle(obs.CourseOverGround), SanitizeSpeed(obs.SpeedOverGround));

            // Find segment whose time bounds are closest/enclosing.
            for (var i = 0; i < _segments.Count; i++)
            {
                var seg = _segments[i];
                if (seg.TryInsertOutOfOrder(sample, options))
                {
                    return true;
                }
            }

            return false;
        }

        private void CommitPendingOfLastSegment()
        {
            if (_segments.Count > 0)
            {
                _segments[^1].CommitPending();
            }
        }

        private static TimeSpan EffectiveHistoryRetention(TargetTrackerOptions options, bool isPinned) =>
            isPinned && options.PinnedHistoryRetention > options.HistoryRetention
                ? options.PinnedHistoryRetention
                : options.HistoryRetention;

        private bool EnforceHistoryLimits(DateTimeOffset referenceNow, TargetTrackerOptions options, bool isPinned)
        {
            var changed = false;
            var cutoff = referenceNow - EffectiveHistoryRetention(options, isPinned);

            for (var i = _segments.Count - 1; i >= 0; i--)
            {
                if (_segments[i].PruneBefore(cutoff))
                {
                    changed = true;
                }

                if (_segments[i].Count == 0)
                {
                    _segments.RemoveAt(i);
                    changed = true;
                }
            }

            var maxSamples = Math.Max(1, options.MaxHistorySamplesPerTarget);
            var total = 0;
            foreach (var seg in _segments)
            {
                total += seg.Count;
            }

            while (total > maxSamples && _segments.Count > 0)
            {
                var overflow = total - maxSamples;
                var removed = _segments[0].TrimOldest(overflow);
                total -= removed;
                changed = true;
                if (_segments[0].Count == 0)
                {
                    _segments.RemoveAt(0);
                }
            }

            return changed;
        }

        private static bool ComputeIsStationary(bool isStationaryStatus, Speed? sog, TargetTrackerOptions options) =>
            isStationaryStatus
            || (sog is { } speed && speed.TotalMetresPerSecond <= options.StationarySpeedThreshold.TotalMetresPerSecond);

        private static Angle? SanitizeAngle(Angle? angle) =>
            angle is { } a && double.IsFinite(a.TotalDegrees) ? a.Normalized() : null;

        private static Speed? SanitizeSpeed(Speed? speed) =>
            speed is { } s && double.IsFinite(s.TotalMetresPerSecond) && s.TotalMetresPerSecond >= 0.0 ? s : null;

        private static double? SanitizeRot(double? rot) =>
            rot is { } r && double.IsFinite(r) ? r : null;

        private static Angle SmoothAngle(Angle previous, Angle current, double alpha)
        {
            var prevRad = previous.TotalRadians;
            var currRad = current.TotalRadians;
            var sin = Math.Sin(prevRad) * (1.0 - alpha) + Math.Sin(currRad) * alpha;
            var cos = Math.Cos(prevRad) * (1.0 - alpha) + Math.Cos(currRad) * alpha;
            if (Math.Abs(sin) < 1e-12 && Math.Abs(cos) < 1e-12)
            {
                return current.Normalized();
            }

            return Angle.FromRadians(Math.Atan2(sin, cos)).Normalized();
        }

        private static TrackSample ToSample(TargetObservation obs, Angle? cog, Speed? sog) =>
            new()
            {
                Timestamp = obs.Timestamp,
                Position = obs.Position,
                CourseOverGround = cog,
                SpeedOverGround = sog,
                SourceId = obs.SourceId,
            };
    }

    private sealed class SegmentBuilder
    {
        private readonly List<TrackSample> _committed = [];
        private TrackSample? _pending;

        public int Count => _committed.Count + (_pending is null ? 0 : 1);

        public void AddInitial(TrackSample sample)
        {
            _committed.Clear();
            _committed.Add(sample);
            _pending = null;
        }

        public void Append(TrackSample next, TargetTrackerOptions options)
        {
            if (_committed.Count == 0)
            {
                _committed.Add(next);
                _pending = null;
                return;
            }

            if (_pending is null)
            {
                _pending = next;
                return;
            }

            var anchor = _committed[^1];
            if (ShouldCommitPending(anchor, _pending, next, options))
            {
                _committed.Add(_pending);
            }

            _pending = next;
        }

        public void CommitPending()
        {
            if (_pending is not null)
            {
                _committed.Add(_pending);
                _pending = null;
            }
        }

        public bool TryInsertOutOfOrder(TrackSample sample, TargetTrackerOptions options)
        {
            CommitPending();
            if (_committed.Count == 0)
            {
                return false;
            }

            var start = _committed[0].Timestamp;
            var end = _committed[^1].Timestamp;
            if (sample.Timestamp < start - options.HistoryGapThreshold
                || sample.Timestamp > end + options.HistoryGapThreshold)
            {
                return false;
            }

            var index = 0;
            while (index < _committed.Count && _committed[index].Timestamp < sample.Timestamp)
            {
                index++;
            }

            // Avoid exact duplicate timestamp in segment.
            if (index < _committed.Count && _committed[index].Timestamp == sample.Timestamp)
            {
                return false;
            }

            // Plausibility check against immediate predecessor and successor.
            if (index > 0 && !IsPlausiblePair(_committed[index - 1], sample, options))
            {
                return false;
            }

            if (index < _committed.Count && !IsPlausiblePair(sample, _committed[index], options))
            {
                return false;
            }

            _committed.Insert(index, sample);
            return true;
        }

        public bool PruneBefore(DateTimeOffset cutoff)
        {
            var changed = false;
            if (_committed.Count > 0 && _committed[0].Timestamp < cutoff)
            {
                var removeCount = 0;
                while (removeCount < _committed.Count && _committed[removeCount].Timestamp < cutoff)
                {
                    removeCount++;
                }

                if (removeCount > 0)
                {
                    _committed.RemoveRange(0, removeCount);
                    changed = true;
                }
            }

            if (_pending is not null && _pending.Timestamp < cutoff)
            {
                _pending = null;
                changed = true;
            }

            return changed;
        }

        public int TrimOldest(int maxToRemove)
        {
            if (maxToRemove <= 0)
            {
                return 0;
            }

            var removed = Math.Min(maxToRemove, _committed.Count);
            if (removed > 0)
            {
                _committed.RemoveRange(0, removed);
            }

            if (removed < maxToRemove && _pending is not null)
            {
                _pending = null;
                removed++;
            }

            return removed;
        }

        public TrackSegment? Build()
        {
            if (Count == 0)
            {
                return null;
            }

            if (_pending is null)
            {
                return new TrackSegment(_committed);
            }

            var combined = new TrackSample[_committed.Count + 1];
            _committed.CopyTo(combined, 0);
            combined[^1] = _pending;
            return new TrackSegment(combined);
        }

        private static bool IsPlausiblePair(TrackSample earlier, TrackSample later, TargetTrackerOptions options)
        {
            var dt = (later.Timestamp - earlier.Timestamp).TotalSeconds;
            if (dt < 0.0)
            {
                return false;
            }

            var dist = Wgs84Geodesy.GeodesicDistanceMetres(earlier.Position, later.Position);
            var maxAllowed = options.MaxPlausibleSpeed.TotalMetresPerSecond * dt + options.JumpTolerance.TotalMetres;
            return dist <= maxAllowed;
        }

        private static bool ShouldCommitPending(
            TrackSample anchor,
            TrackSample pending,
            TrackSample next,
            TargetTrackerOptions options)
        {
            // 1. Periodic time tick along straight legs.
            if (pending.Timestamp - anchor.Timestamp >= options.HistoryThinningMaxInterval)
            {
                return true;
            }

            // 2. Reported course delta.
            if (anchor.CourseOverGround is { } c1 && pending.CourseOverGround is { } c2)
            {
                var cogDelta = Math.Abs(TargetKinematics.ShortestSignedAngleDegrees(c1.TotalDegrees, c2.TotalDegrees));
                if (cogDelta >= options.HistoryThinningCourseDelta.TotalDegrees)
                {
                    return true;
                }
            }

            // 3. Geometric turn angle & cross-track deviation from anchor -> next chord.
            var dAnchorPending = Wgs84Geodesy.GeodesicDistanceMetres(anchor.Position, pending.Position);
            var dPendingNext = Wgs84Geodesy.GeodesicDistanceMetres(pending.Position, next.Position);
            if (dAnchorPending > 1.0 && dPendingNext > 1.0)
            {
                var b1 = Wgs84Geodesy.GeodesicInitialBearingDegrees(anchor.Position, pending.Position);
                var b2 = Wgs84Geodesy.GeodesicInitialBearingDegrees(pending.Position, next.Position);
                var turnDeg = Math.Abs(TargetKinematics.ShortestSignedAngleDegrees(b1, b2));
                if (turnDeg >= options.HistoryThinningCourseDelta.TotalDegrees)
                {
                    return true;
                }

                var chordBearing = Wgs84Geodesy.GeodesicInitialBearingDegrees(anchor.Position, next.Position);
                var angleOffChordRad = TargetKinematics.ShortestSignedAngleDegrees(chordBearing, b1) * Math.PI / 180.0;
                var crossTrackMetres = Math.Abs(dAnchorPending * Math.Sin(angleOffChordRad));
                if (crossTrackMetres >= options.HistoryThinningCrossTrackError.TotalMetres)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
