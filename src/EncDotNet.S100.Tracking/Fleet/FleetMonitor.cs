using System.Collections.ObjectModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Thread-safe coordinator that tracks managed <see cref="FleetDefinition"/>
/// groups against a <see cref="TargetTracker"/>, resolving IMO-primary vessel
/// identities to AIS MMSIs (including auto-binding and reflagging), persisting
/// last-known positions across silence/restarts, and checking static draught
/// discrepancies.
/// </summary>
public sealed class FleetMonitor
{
    private readonly IVesselLastKnownStore? _lastKnownStore;
    private readonly Lock _lock = new();
    private readonly List<string> _fleetOrder = [];
    private readonly Dictionary<string, FleetDefinition> _fleets = new(StringComparer.Ordinal);
    private readonly Dictionary<VesselKey, BindingRecord> _bindings = [];
    private readonly Dictionary<uint, VesselStaticMetadata> _staticByMmsi = [];

    /// <summary>Default absolute draft difference threshold that triggers a discrepancy flag (0.5 metres).</summary>
    public static Depth DefaultDraftDiscrepancyTolerance { get; } = Depth.FromMetres(0.5);

    /// <summary>Creates a fleet monitor.</summary>
    /// <param name="lastKnownStore">
    /// Optional persistence store updated with each observed fleet vessel position and
    /// consulted as a <see cref="FleetVesselPresence.Silent"/> fallback when a vessel is
    /// not currently present in the <see cref="TargetTracker"/>.
    /// </param>
    /// <param name="draftDiscrepancyTolerance">
    /// Minimum absolute difference between AIS-reported draught and profile draft required
    /// to flag <see cref="FleetMemberSnapshot.HasDraftDiscrepancy"/>. Defaults to
    /// <see cref="DefaultDraftDiscrepancyTolerance"/> (0.5 m).
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="draftDiscrepancyTolerance"/> is negative or non-finite.
    /// </exception>
    public FleetMonitor(
        IVesselLastKnownStore? lastKnownStore = null,
        Depth? draftDiscrepancyTolerance = null)
    {
        var tolerance = draftDiscrepancyTolerance ?? DefaultDraftDiscrepancyTolerance;
        if (!double.IsFinite(tolerance.TotalMetres) || tolerance.TotalMetres < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(draftDiscrepancyTolerance),
                tolerance,
                "Draft discrepancy tolerance must be finite and non-negative.");
        }

        _lastKnownStore = lastKnownStore;
        DraftDiscrepancyTolerance = tolerance;
    }

    /// <summary>
    /// Minimum absolute difference between AIS-reported draught and profile draft
    /// that sets <see cref="FleetMemberSnapshot.HasDraftDiscrepancy"/>.
    /// </summary>
    public Depth DraftDiscrepancyTolerance { get; }

    /// <summary>
    /// Raised when an IMO-matched <see cref="VesselStaticMetadata"/> report binds
    /// an unbound fleet vessel to an MMSI or re-binds an already-bound vessel to a
    /// new MMSI (reflagging).
    /// </summary>
    public event EventHandler<VesselBindingChangedEventArgs>? VesselBindingChanged;

    /// <summary>Adds a new fleet or replaces an existing fleet with the same <see cref="FleetDefinition.Id"/>.</summary>
    /// <param name="fleet">The fleet definition to register.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fleet"/> is <see langword="null"/>.</exception>
    public void AddOrUpdateFleet(FleetDefinition fleet)
    {
        ArgumentNullException.ThrowIfNull(fleet);

        lock (_lock)
        {
            var isNew = !_fleets.ContainsKey(fleet.Id);
            _fleets[fleet.Id] = fleet;
            if (isNew)
            {
                _fleetOrder.Add(fleet.Id);
            }

            foreach (var vessel in fleet.Vessels)
            {
                var configuredMmsi = vessel.BoundMmsi ?? vessel.Key.Mmsi;
                if (!_bindings.TryGetValue(vessel.Key, out var existing))
                {
                    _bindings[vessel.Key] = new BindingRecord(
                        configuredMmsi,
                        configuredMmsi.HasValue ? VesselBindingStatus.Bound : VesselBindingStatus.Unbound,
                        LastChange: null);
                }
                else if (configuredMmsi is { } explicitMmsi
                    && (existing.BoundMmsi is null
                        || (existing.LastChange is null && existing.BoundMmsi != explicitMmsi)))
                {
                    _bindings[vessel.Key] = new BindingRecord(
                        explicitMmsi,
                        VesselBindingStatus.Bound,
                        existing.LastChange);
                }
            }

            PruneUnusedBindingsLocked();
        }
    }

    /// <summary>Removes a fleet by identifier.</summary>
    /// <param name="fleetId">The identifier of the fleet to remove.</param>
    /// <returns><see langword="true"/> when a fleet with <paramref name="fleetId"/> existed and was removed.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fleetId"/> is null, empty, or whitespace.</exception>
    public bool RemoveFleet(string fleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);

        lock (_lock)
        {
            if (!_fleets.Remove(fleetId))
            {
                return false;
            }

            _fleetOrder.Remove(fleetId);
            PruneUnusedBindingsLocked();
            return true;
        }
    }

    /// <summary>Gets a registered fleet by identifier, or <see langword="null"/> when not found.</summary>
    /// <param name="fleetId">The fleet identifier.</param>
    /// <returns>The matching <see cref="FleetDefinition"/>, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fleetId"/> is null, empty, or whitespace.</exception>
    public FleetDefinition? GetFleet(string fleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);

        lock (_lock)
        {
            return _fleets.TryGetValue(fleetId, out var fleet) ? fleet : null;
        }
    }

    /// <summary>Returns all registered fleets in registration order.</summary>
    /// <returns>A read-only snapshot of registered fleets.</returns>
    public IReadOnlyList<FleetDefinition> GetFleets()
    {
        lock (_lock)
        {
            if (_fleetOrder.Count == 0)
            {
                return ReadOnlyCollection<FleetDefinition>.Empty;
            }

            var copy = new FleetDefinition[_fleetOrder.Count];
            for (var i = 0; i < _fleetOrder.Count; i++)
            {
                copy[i] = _fleets[_fleetOrder[i]];
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// Ingests an AIS static/voyage metadata report, caching its latest values by
    /// MMSI and matching by IMO to auto-bind unbound vessels or re-bind reflagged
    /// vessels.
    /// </summary>
    /// <param name="metadata">The inbound static metadata report.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="metadata"/> is <see langword="null"/>.</exception>
    public void IngestStaticMetadata(VesselStaticMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        List<VesselBindingChangedEventArgs>? raised = null;

        lock (_lock)
        {
            if (!_staticByMmsi.TryGetValue(metadata.Mmsi, out var existingMeta)
                || metadata.ObservedAt >= existingMeta.ObservedAt)
            {
                _staticByMmsi[metadata.Mmsi] = metadata;
            }

            if (metadata.Imo is { } imo)
            {
                HashSet<VesselKey>? matchedKeys = null;
                foreach (var fleet in _fleets.Values)
                {
                    foreach (var vessel in fleet.Vessels)
                    {
                        var vesselImo = vessel.Imo ?? vessel.Key.Imo;
                        if (vesselImo == imo)
                        {
                            (matchedKeys ??= []).Add(vessel.Key);
                        }
                    }
                }

                if (matchedKeys is not null)
                {
                    foreach (var key in matchedKeys)
                    {
                        if (!_bindings.TryGetValue(key, out var current))
                        {
                            current = new BindingRecord(null, VesselBindingStatus.Unbound, null);
                        }

                        if (current.BoundMmsi == metadata.Mmsi)
                        {
                            continue;
                        }

                        if (current.LastChange is not null && metadata.ObservedAt < current.LastChange.OccurredAt)
                        {
                            continue;
                        }

                        var isReflag = current.BoundMmsi.HasValue;
                        var nextStatus = isReflag ? VesselBindingStatus.Rebound : VesselBindingStatus.Bound;
                        var change = new VesselBindingChangedEventArgs(
                            key,
                            current.BoundMmsi,
                            metadata.Mmsi,
                            metadata.ObservedAt,
                            isReflag);

                        _bindings[key] = new BindingRecord(metadata.Mmsi, nextStatus, change);
                        (raised ??= []).Add(change);
                    }
                }
            }
        }

        if (raised is not null)
        {
            var handler = VesselBindingChanged;
            if (handler is not null)
            {
                foreach (var args in raised)
                {
                    handler.Invoke(this, args);
                }
            }
        }
    }

    /// <summary>Gets the most recent cached static metadata for <paramref name="mmsi"/>, if any.</summary>
    /// <param name="mmsi">The vessel MMSI.</param>
    /// <param name="metadata">The cached metadata when found; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when cached metadata exists for <paramref name="mmsi"/>.</returns>
    public bool TryGetStaticMetadata(uint mmsi, out VesselStaticMetadata? metadata)
    {
        lock (_lock)
        {
            return _staticByMmsi.TryGetValue(mmsi, out metadata);
        }
    }

    /// <summary>
    /// Returns the set of <see cref="TargetId"/> values for all currently bound
    /// MMSIs across all registered fleets, suitable for passing to
    /// <see cref="TargetTracker.SetPinnedTargets"/>.
    /// </summary>
    /// <returns>A read-only set of target identifiers for all bound fleet vessels.</returns>
    public IReadOnlySet<TargetId> GetPinnedTargetIds()
    {
        lock (_lock)
        {
            var pinned = new HashSet<TargetId>();
            foreach (var binding in _bindings.Values)
            {
                if (binding.BoundMmsi is { } mmsi)
                {
                    pinned.Add(TargetId.ForMmsi(mmsi));
                }
            }

            return pinned.Count == 0
                ? ReadOnlySet<TargetId>.Empty
                : new ReadOnlySet<TargetId>(pinned);
        }
    }

    /// <summary>
    /// Evaluates every registered fleet against <paramref name="tracker"/> at
    /// <paramref name="now"/>, updating the last-known store where live or
    /// tracked positions exist.
    /// </summary>
    /// <param name="tracker">The target tracker providing current kinematic snapshots.</param>
    /// <param name="now">The UTC evaluation timestamp.</param>
    /// <returns>Evaluated snapshots for all registered fleets in registration order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="tracker"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<FleetSnapshot> Evaluate(TargetTracker tracker, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tracker);

        FleetDefinition[] fleets;
        Dictionary<VesselKey, BindingRecord> bindings;
        Dictionary<uint, VesselStaticMetadata> staticByMmsi;

        lock (_lock)
        {
            if (_fleetOrder.Count == 0)
            {
                return ReadOnlyCollection<FleetSnapshot>.Empty;
            }

            fleets = new FleetDefinition[_fleetOrder.Count];
            for (var i = 0; i < _fleetOrder.Count; i++)
            {
                fleets[i] = _fleets[_fleetOrder[i]];
            }

            bindings = new Dictionary<VesselKey, BindingRecord>(_bindings);
            staticByMmsi = new Dictionary<uint, VesselStaticMetadata>(_staticByMmsi);
        }

        var snapshots = new FleetSnapshot[fleets.Length];
        for (var i = 0; i < fleets.Length; i++)
        {
            snapshots[i] = EvaluateFleetCore(fleets[i], tracker, now, bindings, staticByMmsi);
        }

        return Array.AsReadOnly(snapshots);
    }

    /// <summary>
    /// Evaluates a single registered fleet against <paramref name="tracker"/> at
    /// <paramref name="now"/>.
    /// </summary>
    /// <param name="fleetId">The identifier of the fleet to evaluate.</param>
    /// <param name="tracker">The target tracker providing current kinematic snapshots.</param>
    /// <param name="now">The UTC evaluation timestamp.</param>
    /// <returns>The evaluated <see cref="FleetSnapshot"/>, or <see langword="null"/> when no fleet matches <paramref name="fleetId"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fleetId"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="tracker"/> is <see langword="null"/>.</exception>
    public FleetSnapshot? EvaluateFleet(string fleetId, TargetTracker tracker, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        ArgumentNullException.ThrowIfNull(tracker);

        FleetDefinition? fleet;
        Dictionary<VesselKey, BindingRecord> bindings;
        Dictionary<uint, VesselStaticMetadata> staticByMmsi;

        lock (_lock)
        {
            if (!_fleets.TryGetValue(fleetId, out fleet))
            {
                return null;
            }

            bindings = new Dictionary<VesselKey, BindingRecord>(_bindings);
            staticByMmsi = new Dictionary<uint, VesselStaticMetadata>(_staticByMmsi);
        }

        return EvaluateFleetCore(fleet, tracker, now, bindings, staticByMmsi);
    }

    private FleetSnapshot EvaluateFleetCore(
        FleetDefinition fleet,
        TargetTracker tracker,
        DateTimeOffset now,
        Dictionary<VesselKey, BindingRecord> bindings,
        Dictionary<uint, VesselStaticMetadata> staticByMmsi)
    {
        var members = new FleetMemberSnapshot[fleet.Vessels.Count];
        for (var i = 0; i < fleet.Vessels.Count; i++)
        {
            var profile = fleet.Vessels[i];
            if (!bindings.TryGetValue(profile.Key, out var binding))
            {
                var fallbackMmsi = profile.BoundMmsi ?? profile.Key.Mmsi;
                binding = new BindingRecord(
                    fallbackMmsi,
                    fallbackMmsi.HasValue ? VesselBindingStatus.Bound : VesselBindingStatus.Unbound,
                    null);
            }

            TrackedTargetSnapshot? tracked = null;
            if (binding.BoundMmsi is { } mmsi)
            {
                tracker.TryGetTarget(TargetId.ForMmsi(mmsi), out tracked);
            }

            VesselLastKnownState? lastKnown = null;
            FleetVesselPresence presence;

            if (tracked is not null)
            {
                lastKnown = new VesselLastKnownState
                {
                    Key = profile.Key,
                    BoundMmsi = binding.BoundMmsi,
                    Position = tracked.LastPosition,
                    ObservedAt = tracked.LastObserved,
                    CourseOverGround = tracked.CourseOverGround,
                    Heading = tracked.Heading,
                    SpeedOverGround = tracked.SpeedOverGround,
                    SourceId = tracked.LastSourceId,
                };
                _lastKnownStore?.Set(lastKnown);

                presence = MapPresence(tracked, now, tracker.Options);
            }
            else if (_lastKnownStore is not null && _lastKnownStore.TryGet(profile.Key, out var stored) && stored is not null)
            {
                lastKnown = stored;
                presence = FleetVesselPresence.Silent;
            }
            else
            {
                presence = FleetVesselPresence.Unheard;
            }

            var lastSeenAt = tracked?.LastObserved ?? lastKnown?.ObservedAt;
            TimeSpan? silenceDuration = lastSeenAt is { } seen
                ? (now >= seen ? now - seen : TimeSpan.Zero)
                : null;

            Depth? reportedDraught = binding.BoundMmsi is { } boundMmsi
                && staticByMmsi.TryGetValue(boundMmsi, out var staticMeta)
                ? staticMeta.Draught
                : null;

            Depth? draftDiscrepancy = null;
            var hasDraftDiscrepancy = false;
            if (profile.Draft is { } profileDraft && reportedDraught is { } reported)
            {
                var deltaMetres = reported.TotalMetres - profileDraft.TotalMetres;
                draftDiscrepancy = Depth.FromMetres(deltaMetres);
                hasDraftDiscrepancy = Math.Abs(deltaMetres) >= DraftDiscrepancyTolerance.TotalMetres;
            }

            members[i] = new FleetMemberSnapshot
            {
                Profile = profile,
                BoundMmsi = binding.BoundMmsi,
                BindingStatus = binding.Status,
                Presence = presence,
                TrackedTarget = tracked,
                LastKnown = lastKnown,
                LastSeenAt = lastSeenAt,
                SilenceDuration = silenceDuration,
                ReportedDraught = reportedDraught,
                HasDraftDiscrepancy = hasDraftDiscrepancy,
                DraftDiscrepancy = draftDiscrepancy,
                LastBindingChange = binding.LastChange,
            };
        }

        return new FleetSnapshot(fleet, now, members);
    }

    private static FleetVesselPresence MapPresence(
        TrackedTargetSnapshot tracked,
        DateTimeOffset now,
        TargetTrackerOptions options)
    {
        var effectiveState = tracked.LifecycleState switch
        {
            TargetLifecycleState.Silent => TargetLifecycleState.Silent,
            TargetLifecycleState.Lost => TargetLifecycleState.Lost,
            _ => TargetKinematics.ComputeEffectiveLifecycleState(
                tracked.IsStationary,
                now > tracked.LastObserved ? now - tracked.LastObserved : TimeSpan.Zero,
                options),
        };

        return effectiveState switch
        {
            TargetLifecycleState.Active or TargetLifecycleState.Sleeping => FleetVesselPresence.Live,
            TargetLifecycleState.Coasting or TargetLifecycleState.Lost => FleetVesselPresence.Stale,
            TargetLifecycleState.Silent => FleetVesselPresence.Silent,
            _ => FleetVesselPresence.Unheard,
        };
    }

    private void PruneUnusedBindingsLocked()
    {
        if (_bindings.Count == 0)
        {
            return;
        }

        var activeKeys = new HashSet<VesselKey>();
        foreach (var fleet in _fleets.Values)
        {
            foreach (var vessel in fleet.Vessels)
            {
                activeKeys.Add(vessel.Key);
            }
        }

        List<VesselKey>? toRemove = null;
        foreach (var key in _bindings.Keys)
        {
            if (!activeKeys.Contains(key))
            {
                (toRemove ??= []).Add(key);
            }
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                _bindings.Remove(key);
            }
        }
    }

    private readonly record struct BindingRecord(
        uint? BoundMmsi,
        VesselBindingStatus Status,
        VesselBindingChangedEventArgs? LastChange);
}
