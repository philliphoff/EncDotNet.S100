using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Thread-safe, stateful monitor that evaluates fleet presence snapshots,
/// voyage assessments, voyage risk deltas, and MMSI binding changes to produce
/// proactive, noise-hygienic <see cref="FleetAlert"/> snapshots.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="FleetAlertMonitor"/> applies four noise-hygiene rules:
/// </para>
/// <list type="bullet">
/// <item>
/// <description>
/// <b>No startup silence flood:</b> vessels already in
/// <see cref="FleetVesselPresence.Silent"/> when first observed (for example
/// restored from <see cref="IVesselLastKnownStore"/>) do not raise
/// <see cref="FleetAlertKind.VesselSilent"/>. Only transitions from
/// <see cref="FleetVesselPresence.Live"/> or
/// <see cref="FleetVesselPresence.Stale"/> to
/// <see cref="FleetVesselPresence.Silent"/> trigger silence alerts.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Deduplication and escalation:</b> repeated evaluations with the same
/// condition update details in place without resetting
/// <see cref="FleetAlertState.Acknowledged"/> back to
/// <see cref="FleetAlertState.New"/> unless the condition escalates (higher
/// severity, unseen voyage risk finding keys, or a new reflag MMSI).
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Auto-clear:</b> alerts clear automatically when their underlying
/// condition resolves or when the vessel's voyage or fleet membership ends.
/// </description>
/// </item>
/// <item>
/// <description>
/// <b>Mute expiry:</b> muted alerts resume alerting once
/// <see cref="FleetAlert.MutedUntil"/> elapses while the condition remains active.
/// </description>
/// </item>
/// </list>
/// <para>
/// All public members are thread-safe. <see cref="Changed"/> is raised on the
/// calling thread outside the internal lock and only when the snapshot
/// actually changes.
/// </para>
/// </remarks>
public sealed class FleetAlertMonitor
{
    private const double NauticalMileDisplayThresholdMetres = 185.2;
    private const double UkcWorseningDropMetres = 0.5;
    private static readonly TimeSpan ImminentHazardWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FinalImminentReAlertWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FinalImminentBaselineWindow = TimeSpan.FromMinutes(2);

    private readonly Lock _gate = new();
    private readonly Dictionary<AlertKey, AlertEntry> _entries = [];
    private readonly Dictionary<AlertKey, DismissedCondition> _dismissed = [];
    private readonly Dictionary<VesselKey, PresenceState> _presenceHistory = [];
    private readonly Dictionary<VesselKey, BindingSignature> _seenBindings = [];
    private FleetAlertOptions _options;
    private FleetAlertSnapshot _current = FleetAlertSnapshot.Empty;

    /// <summary>Creates a fleet alert monitor.</summary>
    /// <param name="options">Optional alert configuration; defaults to <see cref="FleetAlertOptions.Default"/>.</param>
    public FleetAlertMonitor(FleetAlertOptions? options = null)
    {
        _options = options ?? FleetAlertOptions.Default;
    }

    /// <summary>
    /// Raised on the calling thread whenever <see cref="Current"/> changes due
    /// to an alert being raised, updated, escalated, acknowledged, muted,
    /// unmuted, expired, dismissed, or cleared.
    /// </summary>
    public event EventHandler<FleetAlertSnapshot>? Changed;

    /// <summary>
    /// Active monitor options. Setting new options takes effect on subsequent
    /// <see cref="Evaluate"/> and <see cref="RecordBindingChange"/> calls.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when set to <see langword="null"/>.</exception>
    public FleetAlertOptions Options
    {
        get
        {
            lock (_gate)
            {
                return _options;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate)
            {
                _options = value;
            }
        }
    }

    /// <summary>Most recently produced immutable alert snapshot.</summary>
    public FleetAlertSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Evaluates current fleet snapshots, optional voyage assessments, optional
    /// chart-neutral voyage risk inputs, and optional live UKC/grounding status
    /// snapshots at <paramref name="now"/>, updating active alerts and clearing
    /// resolved ones.
    /// </summary>
    /// <param name="now">UTC evaluation timestamp.</param>
    /// <param name="fleets">Current fleet snapshots from <see cref="FleetMonitor.Evaluate"/>.</param>
    /// <param name="voyages">Optional current voyage assessments from <see cref="VoyageMonitor.Evaluate(TargetTracker, DateTimeOffset)"/>.</param>
    /// <param name="risks">Optional current chart-neutral voyage risk observations.</param>
    /// <param name="ukcStatuses">Optional current chart-neutral live UKC and grounding-ahead evaluations.</param>
    /// <returns>The current <see cref="FleetAlertSnapshot"/> after evaluation.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="fleets"/> or any element within <paramref name="fleets"/>,
    /// <paramref name="voyages"/>, <paramref name="risks"/>, or <paramref name="ukcStatuses"/>
    /// is <see langword="null"/>.
    /// </exception>
    public FleetAlertSnapshot Evaluate(
        DateTimeOffset now,
        IReadOnlyList<FleetSnapshot> fleets,
        IReadOnlyList<VoyageAssessment>? voyages = null,
        IReadOnlyList<FleetVoyageRiskInput>? risks = null,
        IReadOnlyList<FleetVesselUkcStatus>? ukcStatuses = null)
    {
        ArgumentNullException.ThrowIfNull(fleets);

        FleetAlertSnapshot result;
        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            var options = _options;
            var fleetVessels = BuildVesselContextMap(fleets);
            var desired = new Dictionary<AlertKey, DesiredAlert>();

            EvaluateFleetMembersLocked(now, options, fleetVessels, desired);
            PruneDepartedFleetVesselsLocked(fleetVessels);

            if (voyages is not null)
            {
                EvaluateVoyages(options, fleetVessels, voyages, desired);
            }

            if (risks is not null)
            {
                EvaluateRisks(options, fleetVessels, risks, desired);
            }

            if (ukcStatuses is not null)
            {
                EvaluateUkcStatuses(options, fleetVessels, ukcStatuses, desired);
            }

            if (ReconcileLocked(now, desired))
            {
                _current = BuildSnapshotLocked(now);
                changedSnapshot = _current;
            }

            result = _current;
        }

        if (changedSnapshot is not null)
        {
            Changed?.Invoke(this, changedSnapshot);
        }

        return result;
    }

    /// <summary>
    /// Records an MMSI binding change reported by <see cref="FleetMonitor.VesselBindingChanged"/>.
    /// Raises or updates a <see cref="FleetAlertKind.MmsiRebound"/> alert when
    /// <see cref="VesselBindingChangedEventArgs.IsReflag"/> is <see langword="true"/>;
    /// initial binds (<see cref="VesselBindingChangedEventArgs.IsReflag"/> is
    /// <see langword="false"/>) do not raise an alert.
    /// </summary>
    /// <param name="bindingChange">The binding change event payload.</param>
    /// <param name="vesselName">Optional vessel display name for alert formatting.</param>
    /// <param name="fleetIds">Optional identifiers of fleets containing the vessel.</param>
    /// <returns>The current <see cref="FleetAlertSnapshot"/> after recording the change.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="bindingChange"/> is <see langword="null"/> or
    /// <paramref name="fleetIds"/> contains a <see langword="null"/> element.
    /// </exception>
    public FleetAlertSnapshot RecordBindingChange(
        VesselBindingChangedEventArgs bindingChange,
        string? vesselName = null,
        IReadOnlyList<string>? fleetIds = null)
    {
        ArgumentNullException.ThrowIfNull(bindingChange);
        var normalizedFleetIds = NormalizeFleetIds(fleetIds);
        var normalizedName = NormalizeName(vesselName);

        FleetAlertSnapshot result;
        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            if (!bindingChange.IsReflag)
            {
                return _current;
            }

            var signature = new BindingSignature(
                bindingChange.PreviousMmsi,
                bindingChange.NewMmsi,
                bindingChange.OccurredAt);
            _seenBindings[bindingChange.VesselKey] = signature;

            if (!_options.IsEnabled(FleetAlertKind.MmsiRebound))
            {
                return _current;
            }

            var key = new AlertKey(bindingChange.VesselKey, FleetAlertKind.MmsiRebound, string.Empty);
            _entries.TryGetValue(key, out var existing);

            var effectiveName = normalizedName ?? existing?.Alert.VesselName;
            var effectiveFleetIds = normalizedFleetIds.Count > 0
                ? normalizedFleetIds
                : existing?.Alert.FleetIds ?? [];
            var effectivePosition = existing?.Alert.Position;

            var spec = CreateMmsiReboundSpec(
                bindingChange.VesselKey,
                effectiveName,
                effectiveFleetIds,
                effectivePosition,
                bindingChange.PreviousMmsi,
                bindingChange.NewMmsi,
                bindingChange.OccurredAt);

            var changed = false;

            if (_dismissed.TryGetValue(key, out var dismissed))
            {
                if (!IsEscalatedBeyondDismissed(dismissed, spec))
                {
                    return _current;
                }

                _dismissed.Remove(key);
            }

            if (existing is null)
            {
                var entry = CreateEntry(key, spec, bindingChange.OccurredAt);
                _entries[key] = entry;
                changed = true;
            }
            else if (UpdateEntry(existing, spec, bindingChange.OccurredAt))
            {
                changed = true;
            }

            if (changed)
            {
                _current = BuildSnapshotLocked(bindingChange.OccurredAt);
                changedSnapshot = _current;
            }

            result = _current;
        }

        if (changedSnapshot is not null)
        {
            Changed?.Invoke(this, changedSnapshot);
        }

        return result;
    }

    /// <summary>Acknowledges an active alert by identifier.</summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to acknowledge.</param>
    /// <param name="now">UTC timestamp of the acknowledgement.</param>
    /// <returns>
    /// <see langword="true"/> when the alert existed and transitioned to
    /// <see cref="FleetAlertState.Acknowledged"/>; <see langword="false"/> when
    /// not found or already acknowledged.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="alertId"/> is null, empty, or whitespace.</exception>
    public bool Acknowledge(string alertId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alertId);

        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            var entry = FindEntryByIdLocked(alertId);
            if (entry is null)
            {
                return false;
            }

            if (entry.State == FleetAlertState.Acknowledged && entry.MutedUntil is null)
            {
                return false;
            }

            entry.State = FleetAlertState.Acknowledged;
            entry.AcknowledgedAt = now;
            entry.MutedUntil = null;
            entry.UpdatedAt = now;
            entry.CaptureEscalationBaseline();
            entry.Alert = RebuildWithLifecycle(entry);

            _current = BuildSnapshotLocked(now);
            changedSnapshot = _current;
        }

        Changed?.Invoke(this, changedSnapshot);
        return true;
    }

    /// <summary>Acknowledges every active alert currently in <see cref="FleetAlertState.New"/>.</summary>
    /// <param name="now">UTC timestamp of the acknowledgement.</param>
    /// <returns>The number of alerts newly transitioned to <see cref="FleetAlertState.Acknowledged"/>.</returns>
    public int AcknowledgeAll(DateTimeOffset now)
    {
        var count = 0;
        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            foreach (var entry in _entries.Values)
            {
                if (entry.State == FleetAlertState.New)
                {
                    entry.State = FleetAlertState.Acknowledged;
                    entry.AcknowledgedAt = now;
                    entry.UpdatedAt = now;
                    entry.CaptureEscalationBaseline();
                    entry.Alert = RebuildWithLifecycle(entry);
                    count++;
                }
            }

            if (count > 0)
            {
                _current = BuildSnapshotLocked(now);
                changedSnapshot = _current;
            }
        }

        if (changedSnapshot is not null)
        {
            Changed?.Invoke(this, changedSnapshot);
        }

        return count;
    }

    /// <summary>
    /// Mutes an active alert until <paramref name="now"/> plus
    /// <paramref name="duration"/> (or <see cref="FleetAlertOptions.DefaultMuteDuration"/>
    /// when <paramref name="duration"/> is <see langword="null"/>).
    /// </summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to mute.</param>
    /// <param name="now">UTC timestamp when the mute begins.</param>
    /// <param name="duration">Optional mute duration; must be positive when specified.</param>
    /// <returns><see langword="true"/> when the alert exists and is now muted; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="alertId"/> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="duration"/> is zero or negative.</exception>
    public bool Mute(string alertId, DateTimeOffset now, TimeSpan? duration = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alertId);

        if (duration is { } explicitDuration)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(explicitDuration, TimeSpan.Zero, nameof(duration));
        }

        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            var entry = FindEntryByIdLocked(alertId);
            if (entry is null)
            {
                return false;
            }

            var effectiveDuration = duration ?? _options.DefaultMuteDuration;
            var until = now + effectiveDuration;

            if (entry.State == FleetAlertState.Muted && entry.MutedUntil == until)
            {
                return true;
            }

            entry.State = FleetAlertState.Muted;
            entry.MutedUntil = until;
            entry.UpdatedAt = now;
            entry.Alert = RebuildWithLifecycle(entry);

            _current = BuildSnapshotLocked(now);
            changedSnapshot = _current;
        }

        Changed?.Invoke(this, changedSnapshot);
        return true;
    }

    /// <summary>Ends an active mute on an alert, restoring its prior state.</summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to unmute.</param>
    /// <returns><see langword="true"/> when the alert existed and was muted; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="alertId"/> is null, empty, or whitespace.</exception>
    public bool Unmute(string alertId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alertId);

        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            var entry = FindEntryByIdLocked(alertId);
            if (entry is null || entry.State != FleetAlertState.Muted)
            {
                return false;
            }

            entry.MutedUntil = null;
            entry.State = entry.AcknowledgedAt.HasValue
                ? FleetAlertState.Acknowledged
                : FleetAlertState.New;
            entry.Alert = RebuildWithLifecycle(entry);

            _current = BuildSnapshotLocked(_current.GeneratedAt);
            changedSnapshot = _current;
        }

        Changed?.Invoke(this, changedSnapshot);
        return true;
    }

    /// <summary>
    /// Dismisses an active alert, removing it from <see cref="Current"/> until
    /// the underlying condition clears and re-occurs or escalates.
    /// </summary>
    /// <param name="alertId">The <see cref="FleetAlert.AlertId"/> to dismiss.</param>
    /// <returns><see langword="true"/> when the alert existed and was dismissed; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="alertId"/> is null, empty, or whitespace.</exception>
    public bool Dismiss(string alertId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alertId);

        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            AlertKey foundKey = default;
            AlertEntry? foundEntry = null;
            foreach (var (key, entry) in _entries)
            {
                if (string.Equals(entry.Alert.AlertId, alertId, StringComparison.Ordinal))
                {
                    foundKey = key;
                    foundEntry = entry;
                    break;
                }
            }

            if (foundEntry is null)
            {
                return false;
            }

            _entries.Remove(foundKey);
            _dismissed[foundKey] = new DismissedCondition(
                foundEntry.Alert.Severity,
                foundEntry.SeenFindingKeys.Count > 0
                    ? new HashSet<string>(foundEntry.SeenFindingKeys, StringComparer.Ordinal)
                    : null,
                foundEntry.Alert.RiskFindingCount ?? 0,
                foundEntry.Alert.NewMmsi,
                foundEntry.BindingOccurredAt,
                foundEntry.Alert.ObservedUkc,
                foundEntry.Alert.TimeToReach,
                foundEntry.CurrentHazardSummary);

            _current = BuildSnapshotLocked(_current.GeneratedAt);
            changedSnapshot = _current;
        }

        Changed?.Invoke(this, changedSnapshot);
        return true;
    }

    /// <summary>
    /// Clears all active alerts, dismissed markers, presence history, and
    /// binding history, resetting the monitor to its initial empty state.
    /// </summary>
    public void Clear()
    {
        FleetAlertSnapshot? changedSnapshot = null;

        lock (_gate)
        {
            var hadAlerts = _current.Alerts.Count > 0;
            _entries.Clear();
            _dismissed.Clear();
            _presenceHistory.Clear();
            _seenBindings.Clear();

            if (hadAlerts)
            {
                _current = FleetAlertSnapshot.Empty;
                changedSnapshot = _current;
            }
        }

        if (changedSnapshot is not null)
        {
            Changed?.Invoke(this, changedSnapshot);
        }
    }

    private static Dictionary<VesselKey, VesselContext> BuildVesselContextMap(IReadOnlyList<FleetSnapshot> fleets)
    {
        var map = new Dictionary<VesselKey, VesselContext>();
        for (var f = 0; f < fleets.Count; f++)
        {
            var fleet = fleets[f];
            ArgumentNullException.ThrowIfNull(fleet, nameof(fleets));
            var fleetId = fleet.Fleet.Id;

            for (var m = 0; m < fleet.Members.Count; m++)
            {
                var member = fleet.Members[m];
                var key = member.Profile.Key;
                if (!map.TryGetValue(key, out var context))
                {
                    context = new VesselContext(member, NormalizeName(member.Profile.Name));
                    context.AddFleetId(fleetId);
                    map[key] = context;
                }
                else
                {
                    context.AddFleetId(fleetId);
                    if (context.VesselName is null)
                    {
                        context.VesselName = NormalizeName(member.Profile.Name);
                    }

                    if (ShouldPreferMember(member, context.Member))
                    {
                        context.Member = member;
                    }
                }
            }
        }

        return map;
    }

    private static bool ShouldPreferMember(FleetMemberSnapshot candidate, FleetMemberSnapshot existing)
    {
        if (candidate.Presence < existing.Presence)
        {
            return true;
        }

        if (candidate.LastSeenAt is { } candidateSeen
            && (existing.LastSeenAt is null || candidateSeen > existing.LastSeenAt.Value))
        {
            return true;
        }

        return false;
    }

    private void EvaluateFleetMembersLocked(
        DateTimeOffset now,
        FleetAlertOptions options,
        Dictionary<VesselKey, VesselContext> fleetVessels,
        Dictionary<AlertKey, DesiredAlert> desired)
    {
        foreach (var (vesselKey, ctx) in fleetVessels)
        {
            var member = ctx.Member;
            var position = ctx.Position;
            var fleetIds = ctx.FleetIds;
            var vesselName = ctx.VesselName;

            // Presence tracking for VesselSilent (with startup suppression).
            if (!_presenceHistory.TryGetValue(vesselKey, out var presenceState))
            {
                presenceState = new PresenceState();
                _presenceHistory[vesselKey] = presenceState;
            }

            if (member.Presence is FleetVesselPresence.Live or FleetVesselPresence.Stale)
            {
                presenceState.HasBeenObservedActive = true;
                presenceState.SilentSince = null;
            }
            else if (member.Presence == FleetVesselPresence.Silent)
            {
                if (presenceState.HasBeenObservedActive)
                {
                    presenceState.SilentSince ??= now;
                    var effectiveSilence = member.SilenceDuration
                        ?? (now >= presenceState.SilentSince.Value ? now - presenceState.SilentSince.Value : TimeSpan.Zero);

                    if (options.IsEnabled(FleetAlertKind.VesselSilent)
                        && effectiveSilence >= options.SilenceThreshold)
                    {
                        var silentKey = new AlertKey(vesselKey, FleetAlertKind.VesselSilent, string.Empty);
                        var vesselLabel = vesselName ?? vesselKey.Value;
                        desired[silentKey] = new DesiredAlert
                        {
                            VesselKey = vesselKey,
                            VesselName = vesselName,
                            FleetIds = fleetIds,
                            Kind = FleetAlertKind.VesselSilent,
                            SubjectKey = string.Empty,
                            Severity = FleetAlertSeverity.Warning,
                            Title = "Vessel silent",
                            Summary = effectiveSilence > TimeSpan.Zero
                                ? $"{vesselLabel} silent for {FormatDuration(effectiveSilence)}"
                                : $"{vesselLabel} stopped reporting",
                            Position = position,
                            SilenceDuration = effectiveSilence,
                        };
                    }
                }
            }
            else
            {
                presenceState.SilentSince = null;
            }

            // DraftDiscrepancy.
            if (options.IsEnabled(FleetAlertKind.DraftDiscrepancy) && member.HasDraftDiscrepancy)
            {
                var draftKey = new AlertKey(vesselKey, FleetAlertKind.DraftDiscrepancy, string.Empty);
                var vesselLabel = vesselName ?? vesselKey.Value;
                var deltaText = member.DraftDiscrepancy is { } delta
                    ? string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0} m", delta.TotalMetres)
                    : "beyond tolerance";

                desired[draftKey] = new DesiredAlert
                {
                    VesselKey = vesselKey,
                    VesselName = vesselName,
                    FleetIds = fleetIds,
                    Kind = FleetAlertKind.DraftDiscrepancy,
                    SubjectKey = string.Empty,
                    Severity = FleetAlertSeverity.Warning,
                    Title = "Draft discrepancy",
                    Summary = $"{vesselLabel} AIS draught differs from profile by {deltaText}",
                    Position = position,
                    DraftDiscrepancy = member.DraftDiscrepancy,
                };
            }

            // MmsiRebound (either newly detected on snapshot or preserved from RecordBindingChange).
            if (options.IsEnabled(FleetAlertKind.MmsiRebound))
            {
                var reboundKey = new AlertKey(vesselKey, FleetAlertKind.MmsiRebound, string.Empty);
                if (member.LastBindingChange is { IsReflag: true } binding)
                {
                    var signature = new BindingSignature(binding.PreviousMmsi, binding.NewMmsi, binding.OccurredAt);
                    var alreadySeen = _seenBindings.TryGetValue(vesselKey, out var seen) && seen == signature;
                    if (!alreadySeen)
                    {
                        _seenBindings[vesselKey] = signature;
                        desired[reboundKey] = CreateMmsiReboundSpec(
                            vesselKey,
                            vesselName,
                            fleetIds,
                            position,
                            binding.PreviousMmsi,
                            binding.NewMmsi,
                            binding.OccurredAt);
                    }
                    else if (_entries.TryGetValue(reboundKey, out var activeRebound))
                    {
                        desired[reboundKey] = CreateMmsiReboundSpec(
                            vesselKey,
                            vesselName ?? activeRebound.Alert.VesselName,
                            fleetIds,
                            position ?? activeRebound.Alert.Position,
                            activeRebound.Alert.PreviousMmsi,
                            activeRebound.Alert.NewMmsi ?? binding.NewMmsi,
                            activeRebound.BindingOccurredAt ?? binding.OccurredAt);
                    }
                }
                else if (_entries.TryGetValue(reboundKey, out var existingRebound)
                    && existingRebound.Alert.NewMmsi is { } newMmsi)
                {
                    desired[reboundKey] = CreateMmsiReboundSpec(
                        vesselKey,
                        vesselName ?? existingRebound.Alert.VesselName,
                        fleetIds,
                        position ?? existingRebound.Alert.Position,
                        existingRebound.Alert.PreviousMmsi,
                        newMmsi,
                        existingRebound.BindingOccurredAt);
                }
            }
        }
    }

    private void PruneDepartedFleetVesselsLocked(Dictionary<VesselKey, VesselContext> fleetVessels)
    {
        if (_presenceHistory.Count > 0)
        {
            List<VesselKey>? departed = null;
            foreach (var key in _presenceHistory.Keys)
            {
                if (!fleetVessels.ContainsKey(key))
                {
                    (departed ??= []).Add(key);
                }
            }

            if (departed is not null)
            {
                foreach (var key in departed)
                {
                    _presenceHistory.Remove(key);
                }
            }
        }

        if (_seenBindings.Count > 0)
        {
            List<VesselKey>? departed = null;
            foreach (var key in _seenBindings.Keys)
            {
                if (!fleetVessels.ContainsKey(key))
                {
                    (departed ??= []).Add(key);
                }
            }

            if (departed is not null)
            {
                foreach (var key in departed)
                {
                    _seenBindings.Remove(key);
                }
            }
        }
    }

    private static void EvaluateVoyages(
        FleetAlertOptions options,
        Dictionary<VesselKey, VesselContext> fleetVessels,
        IReadOnlyList<VoyageAssessment> voyages,
        Dictionary<AlertKey, DesiredAlert> desired)
    {
        for (var i = 0; i < voyages.Count; i++)
        {
            var assessment = voyages[i];
            ArgumentNullException.ThrowIfNull(assessment, nameof(voyages));

            fleetVessels.TryGetValue(assessment.VesselKey, out var ctx);
            var vesselName = ctx?.VesselName;
            var vesselLabel = vesselName ?? assessment.VesselKey.Value;
            var fleetIds = ctx?.FleetIds ?? [];
            var position = ctx?.Position ?? assessment.NearestPointOnRoute;
            var subjectKey = assessment.VoyageId ?? string.Empty;
            var routeLabel = !string.IsNullOrWhiteSpace(assessment.RouteName)
                ? assessment.RouteName.Trim()
                : !string.IsNullOrWhiteSpace(assessment.VoyageId)
                    ? assessment.VoyageId.Trim()
                    : "assigned route";

            switch (assessment.Status)
            {
                case VoyageStatus.Diverted when options.IsEnabled(FleetAlertKind.VoyageDiverted):
                    desired[new AlertKey(assessment.VesselKey, FleetAlertKind.VoyageDiverted, subjectKey)] = new DesiredAlert
                    {
                        VesselKey = assessment.VesselKey,
                        VesselName = vesselName,
                        FleetIds = fleetIds,
                        Kind = FleetAlertKind.VoyageDiverted,
                        SubjectKey = subjectKey,
                        Severity = FleetAlertSeverity.Critical,
                        Title = "Voyage diverted",
                        Summary = $"{vesselLabel} diverted from {routeLabel} ({FormatCrossTrack(assessment.CrossTrack)} off track)",
                        Position = position,
                        CrossTrackError = assessment.CrossTrack,
                        ScheduleVariance = assessment.ScheduleVariance,
                        RouteId = assessment.VoyageId,
                        RouteName = assessment.RouteName,
                    };
                    break;

                case VoyageStatus.OffTrack when options.IsEnabled(FleetAlertKind.VoyageOffTrack):
                    desired[new AlertKey(assessment.VesselKey, FleetAlertKind.VoyageOffTrack, subjectKey)] = new DesiredAlert
                    {
                        VesselKey = assessment.VesselKey,
                        VesselName = vesselName,
                        FleetIds = fleetIds,
                        Kind = FleetAlertKind.VoyageOffTrack,
                        SubjectKey = subjectKey,
                        Severity = FleetAlertSeverity.Warning,
                        Title = "Voyage off track",
                        Summary = $"{vesselLabel} off track on {routeLabel} ({FormatCrossTrack(assessment.CrossTrack)} off track)",
                        Position = position,
                        CrossTrackError = assessment.CrossTrack,
                        ScheduleVariance = assessment.ScheduleVariance,
                        RouteId = assessment.VoyageId,
                        RouteName = assessment.RouteName,
                    };
                    break;

                case VoyageStatus.SignalLost when options.IsEnabled(FleetAlertKind.VoyageSignalLost):
                    var silence = assessment.SilenceDuration ?? ctx?.Member.SilenceDuration;
                    desired[new AlertKey(assessment.VesselKey, FleetAlertKind.VoyageSignalLost, subjectKey)] = new DesiredAlert
                    {
                        VesselKey = assessment.VesselKey,
                        VesselName = vesselName,
                        FleetIds = fleetIds,
                        Kind = FleetAlertKind.VoyageSignalLost,
                        SubjectKey = subjectKey,
                        Severity = FleetAlertSeverity.Warning,
                        Title = "Voyage signal lost",
                        Summary = silence is { } dur && dur > TimeSpan.Zero
                            ? $"Signal lost for {vesselLabel} on {routeLabel} ({FormatDuration(dur)})"
                            : $"Signal lost for {vesselLabel} on {routeLabel}",
                        Position = position,
                        SilenceDuration = silence,
                        RouteId = assessment.VoyageId,
                        RouteName = assessment.RouteName,
                    };
                    break;

                case VoyageStatus.Arrived when options.IsEnabled(FleetAlertKind.VoyageArrived):
                    desired[new AlertKey(assessment.VesselKey, FleetAlertKind.VoyageArrived, subjectKey)] = new DesiredAlert
                    {
                        VesselKey = assessment.VesselKey,
                        VesselName = vesselName,
                        FleetIds = fleetIds,
                        Kind = FleetAlertKind.VoyageArrived,
                        SubjectKey = subjectKey,
                        Severity = FleetAlertSeverity.Info,
                        Title = "Voyage arrived",
                        Summary = $"{vesselLabel} arrived on {routeLabel}",
                        Position = position,
                        ScheduleVariance = assessment.ScheduleVariance,
                        RouteId = assessment.VoyageId,
                        RouteName = assessment.RouteName,
                    };
                    break;
            }

            if (options.IsEnabled(FleetAlertKind.VoyageDelayed)
                && assessment.IsScheduleDelayed
                && assessment.Status is not (VoyageStatus.Arrived or VoyageStatus.SignalLost))
            {
                var delayText = assessment.ScheduleVariance is { } variance && variance > TimeSpan.Zero
                    ? $" (+{FormatDuration(variance)})"
                    : string.Empty;

                desired[new AlertKey(assessment.VesselKey, FleetAlertKind.VoyageDelayed, subjectKey)] = new DesiredAlert
                {
                    VesselKey = assessment.VesselKey,
                    VesselName = vesselName,
                    FleetIds = fleetIds,
                    Kind = FleetAlertKind.VoyageDelayed,
                    SubjectKey = subjectKey,
                    Severity = FleetAlertSeverity.Warning,
                    Title = "Voyage delayed",
                    Summary = $"{vesselLabel} delayed on {routeLabel}{delayText}",
                    Position = position,
                    ScheduleVariance = assessment.ScheduleVariance,
                    RouteId = assessment.VoyageId,
                    RouteName = assessment.RouteName,
                };
            }
        }
    }

    private static void EvaluateRisks(
        FleetAlertOptions options,
        Dictionary<VesselKey, VesselContext> fleetVessels,
        IReadOnlyList<FleetVoyageRiskInput> risks,
        Dictionary<AlertKey, DesiredAlert> desired)
    {
        for (var i = 0; i < risks.Count; i++)
        {
            var risk = risks[i];
            ArgumentNullException.ThrowIfNull(risk, nameof(risks));

            fleetVessels.TryGetValue(risk.VesselKey, out var ctx);
            var vesselName = ctx?.VesselName;
            var vesselLabel = vesselName ?? risk.VesselKey.Value;
            var fleetIds = ctx?.FleetIds ?? [];
            var position = risk.Position ?? ctx?.Position;
            var subjectKey = risk.RouteId ?? string.Empty;
            var routeLabel = !string.IsNullOrWhiteSpace(risk.RouteName)
                ? risk.RouteName.Trim()
                : !string.IsNullOrWhiteSpace(risk.RouteId)
                    ? risk.RouteId.Trim()
                    : "assigned route";

            var addedCount = Math.Max(risk.AddedCount, risk.AddedFindingKeys.Count);
            var addedSeverity = risk.WorstAddedSeverity ?? risk.WorstSeverity;
            if (options.IsEnabled(FleetAlertKind.VoyageRiskAdded)
                && addedCount > 0
                && addedSeverity >= options.MinimumRiskSeverity)
            {
                var summary = !string.IsNullOrWhiteSpace(risk.Summary)
                    ? risk.Summary.Trim()
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: {1} new voyage {2} on {3}",
                        vesselLabel,
                        addedCount,
                        addedCount == 1 ? "risk" : "risks",
                        routeLabel);

                desired[new AlertKey(risk.VesselKey, FleetAlertKind.VoyageRiskAdded, subjectKey)] = new DesiredAlert
                {
                    VesselKey = risk.VesselKey,
                    VesselName = vesselName,
                    FleetIds = fleetIds,
                    Kind = FleetAlertKind.VoyageRiskAdded,
                    SubjectKey = subjectKey,
                    Severity = addedSeverity,
                    Title = addedCount == 1 ? "New voyage risk" : "New voyage risks",
                    Summary = summary,
                    Position = position,
                    RouteId = risk.RouteId,
                    RouteName = risk.RouteName,
                    RiskFindingCount = addedCount,
                    FindingKeys = risk.AddedFindingKeys,
                };
            }

            var worsenedCount = Math.Max(risk.WorsenedCount, risk.WorsenedFindingKeys.Count);
            var worsenedSeverity = risk.WorstWorsenedSeverity ?? risk.WorstSeverity;
            if (options.IsEnabled(FleetAlertKind.VoyageRiskWorsened)
                && worsenedCount > 0
                && worsenedSeverity >= options.MinimumRiskSeverity)
            {
                var summary = !string.IsNullOrWhiteSpace(risk.Summary)
                    ? risk.Summary.Trim()
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: {1} worsened voyage {2} on {3}",
                        vesselLabel,
                        worsenedCount,
                        worsenedCount == 1 ? "risk" : "risks",
                        routeLabel);

                desired[new AlertKey(risk.VesselKey, FleetAlertKind.VoyageRiskWorsened, subjectKey)] = new DesiredAlert
                {
                    VesselKey = risk.VesselKey,
                    VesselName = vesselName,
                    FleetIds = fleetIds,
                    Kind = FleetAlertKind.VoyageRiskWorsened,
                    SubjectKey = subjectKey,
                    Severity = worsenedSeverity,
                    Title = worsenedCount == 1 ? "Voyage risk worsened" : "Voyage risks worsened",
                    Summary = summary,
                    Position = position,
                    RouteId = risk.RouteId,
                    RouteName = risk.RouteName,
                    RiskFindingCount = worsenedCount,
                    FindingKeys = risk.WorsenedFindingKeys,
                };
            }
        }
    }

    private static void EvaluateUkcStatuses(
        FleetAlertOptions options,
        Dictionary<VesselKey, VesselContext> fleetVessels,
        IReadOnlyList<FleetVesselUkcStatus> ukcStatuses,
        Dictionary<AlertKey, DesiredAlert> desired)
    {
        for (var i = 0; i < ukcStatuses.Count; i++)
        {
            var status = ukcStatuses[i];
            ArgumentNullException.ThrowIfNull(status, nameof(ukcStatuses));

            if (!status.IsUkcBreach && !status.IsGroundingAhead)
            {
                continue;
            }

            fleetVessels.TryGetValue(status.VesselKey, out var ctx);
            var vesselName = ctx?.VesselName;
            var vesselLabel = vesselName ?? status.VesselKey.Value;
            var fleetIds = ctx?.FleetIds ?? [];
            var position = status.Position ?? ctx?.Position;
            var controllingUkc = MinLength(status.UnderHullUkc, status.MinimumLookAheadUkc);
            var depthBasis = NormalizeName(status.DepthBasis);
            var hazardSummary = NormalizeName(status.HazardSummary);

            if (status.IsUkcBreach && options.IsEnabled(FleetAlertKind.UkcBreach))
            {
                var isUnderHullBreach = status.UnderHullUkc is { } underHull
                    && (underHull.TotalMetres <= 0.0
                        || (status.RequiredUkc is { } required && underHull.TotalMetres < required.TotalMetres));
                var isZeroOrNegative = controllingUkc is { } ctrl && ctrl.TotalMetres <= 0.0;
                var isImminent = status.TimeToReach is { } ttr && ttr <= ImminentHazardWindow;
                var severity = isUnderHullBreach || isZeroOrNegative || isImminent
                    ? FleetAlertSeverity.Critical
                    : FleetAlertSeverity.Warning;

                desired[new AlertKey(status.VesselKey, FleetAlertKind.UkcBreach, string.Empty)] = new DesiredAlert
                {
                    VesselKey = status.VesselKey,
                    VesselName = vesselName,
                    FleetIds = fleetIds,
                    Kind = FleetAlertKind.UkcBreach,
                    SubjectKey = string.Empty,
                    Severity = severity,
                    Title = "UKC breach",
                    Summary = FormatUkcBreachSummary(
                        vesselLabel,
                        controllingUkc,
                        status.RequiredUkc,
                        status.TimeToReach,
                        hazardSummary),
                    Position = position,
                    ObservedUkc = controllingUkc,
                    RequiredUkc = status.RequiredUkc,
                    WaterDepth = status.WaterDepth,
                    TimeToReach = status.TimeToReach,
                    DepthBasis = depthBasis,
                    HazardSummary = hazardSummary,
                };
            }

            if (status.IsGroundingAhead && options.IsEnabled(FleetAlertKind.GroundingAhead))
            {
                var isZeroOrNegative = controllingUkc is { } ctrl && ctrl.TotalMetres <= 0.0;
                var isImminentOrImmediate = status.TimeToReach is null
                    || status.TimeToReach.Value <= ImminentHazardWindow;
                var severity = isZeroOrNegative || isImminentOrImmediate
                    ? FleetAlertSeverity.Critical
                    : FleetAlertSeverity.Warning;

                desired[new AlertKey(status.VesselKey, FleetAlertKind.GroundingAhead, string.Empty)] = new DesiredAlert
                {
                    VesselKey = status.VesselKey,
                    VesselName = vesselName,
                    FleetIds = fleetIds,
                    Kind = FleetAlertKind.GroundingAhead,
                    SubjectKey = string.Empty,
                    Severity = severity,
                    Title = "Grounding ahead",
                    Summary = FormatGroundingAheadSummary(vesselLabel, status.TimeToReach, hazardSummary),
                    Position = position,
                    ObservedUkc = controllingUkc,
                    RequiredUkc = status.RequiredUkc,
                    WaterDepth = status.WaterDepth,
                    TimeToReach = status.TimeToReach,
                    DepthBasis = depthBasis,
                    HazardSummary = hazardSummary,
                };
            }
        }
    }

    private bool ReconcileLocked(DateTimeOffset now, Dictionary<AlertKey, DesiredAlert> desired)
    {
        var changed = false;

        // Auto-clear active alerts whose condition is no longer present.
        List<AlertKey>? toRemove = null;
        foreach (var key in _entries.Keys)
        {
            if (!desired.ContainsKey(key))
            {
                (toRemove ??= []).Add(key);
            }
        }

        if (toRemove is not null)
        {
            foreach (var key in toRemove)
            {
                _entries.Remove(key);
                changed = true;
            }
        }

        // Clear dismissed markers once their condition has resolved.
        if (_dismissed.Count > 0)
        {
            List<AlertKey>? clearedDismissals = null;
            foreach (var key in _dismissed.Keys)
            {
                if (!desired.ContainsKey(key))
                {
                    (clearedDismissals ??= []).Add(key);
                }
            }

            if (clearedDismissals is not null)
            {
                foreach (var key in clearedDismissals)
                {
                    _dismissed.Remove(key);
                }
            }
        }

        // Add or update desired alerts.
        foreach (var (key, spec) in desired)
        {
            if (_dismissed.TryGetValue(key, out var dismissed))
            {
                if (!IsEscalatedBeyondDismissed(dismissed, spec))
                {
                    continue;
                }

                _dismissed.Remove(key);
            }

            if (!_entries.TryGetValue(key, out var existing))
            {
                var timestamp = spec.Kind == FleetAlertKind.MmsiRebound && spec.BindingOccurredAt is { } occurred
                    ? occurred
                    : now;
                _entries[key] = CreateEntry(key, spec, timestamp);
                changed = true;
            }
            else
            {
                if (UpdateEntry(existing, spec, now))
                {
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static AlertEntry CreateEntry(AlertKey key, DesiredAlert spec, DateTimeOffset timestamp)
    {
        var alertId = BuildAlertId(key.VesselKey, key.Kind, key.SubjectKey);
        var seenKeys = new HashSet<string>(spec.FindingKeys, StringComparer.Ordinal);
        var alert = BuildAlert(alertId, spec, FleetAlertState.New, timestamp, timestamp, acknowledgedAt: null, mutedUntil: null);
        return new AlertEntry(
            alert,
            seenKeys,
            spec.BindingOccurredAt,
            spec.ObservedUkc,
            spec.TimeToReach,
            spec.HazardSummary);
    }

    private static bool UpdateEntry(AlertEntry existing, DesiredAlert spec, DateTimeOffset now)
    {
        var entryChanged = false;

        // Check mute expiry first so expired mutes resume alerting.
        if (existing.State == FleetAlertState.Muted
            && existing.MutedUntil is { } mutedUntil
            && now >= mutedUntil)
        {
            existing.MutedUntil = null;
            existing.State = existing.AcknowledgedAt.HasValue
                ? FleetAlertState.Acknowledged
                : FleetAlertState.New;
            entryChanged = true;
        }

        var escalated = IsEscalated(existing, spec);
        if (escalated)
        {
            existing.AcknowledgedAt = null;
            if (existing.State != FleetAlertState.Muted)
            {
                existing.State = FleetAlertState.New;
            }

            existing.BaselineObservedUkc = spec.ObservedUkc;
            existing.BaselineTimeToReach = spec.TimeToReach;
            existing.BaselineHazardSummary = spec.HazardSummary;
            entryChanged = true;
        }

        existing.CurrentHazardSummary = spec.HazardSummary;

        if (spec.FindingKeys.Count > 0)
        {
            existing.SeenFindingKeys.Clear();
            foreach (var findingKey in spec.FindingKeys)
            {
                existing.SeenFindingKeys.Add(findingKey);
            }
        }
        else if (existing.SeenFindingKeys.Count > 0)
        {
            existing.SeenFindingKeys.Clear();
        }

        if (spec.BindingOccurredAt is { } occurred)
        {
            existing.BindingOccurredAt = occurred;
        }

        var payloadChanged = !PayloadEquals(existing.Alert, spec);
        if (!entryChanged && !payloadChanged)
        {
            return false;
        }

        existing.UpdatedAt = now;
        existing.Alert = BuildAlert(
            existing.Alert.AlertId,
            spec,
            existing.State,
            existing.Alert.RaisedAt,
            existing.UpdatedAt,
            existing.AcknowledgedAt,
            existing.MutedUntil);
        return true;
    }

    private static bool IsEscalated(AlertEntry existing, DesiredAlert spec)
    {
        if (spec.Severity > existing.Alert.Severity)
        {
            return true;
        }

        if (spec.Kind is FleetAlertKind.VoyageRiskAdded or FleetAlertKind.VoyageRiskWorsened)
        {
            if (spec.FindingKeys.Count > 0)
            {
                for (var i = 0; i < spec.FindingKeys.Count; i++)
                {
                    if (!existing.SeenFindingKeys.Contains(spec.FindingKeys[i]))
                    {
                        return true;
                    }
                }
            }
            else if (spec.RiskFindingCount is { } nextCount
                && existing.Alert.RiskFindingCount is { } prevCount
                && nextCount > prevCount)
            {
                return true;
            }
        }

        if (spec.Kind == FleetAlertKind.MmsiRebound
            && spec.NewMmsi is { } nextMmsi
            && existing.Alert.NewMmsi is { } prevMmsi
            && nextMmsi != prevMmsi)
        {
            return true;
        }

        if (IsUkcOrGroundingWorsened(
            spec.Kind,
            existing.BaselineObservedUkc,
            existing.BaselineTimeToReach,
            existing.BaselineHazardSummary,
            spec))
        {
            return true;
        }

        return false;
    }

    private static bool IsEscalatedBeyondDismissed(DismissedCondition dismissed, DesiredAlert spec)
    {
        if (spec.Severity > dismissed.Severity)
        {
            return true;
        }

        if (spec.Kind is FleetAlertKind.VoyageRiskAdded or FleetAlertKind.VoyageRiskWorsened)
        {
            if (spec.FindingKeys.Count > 0)
            {
                if (dismissed.FindingKeys is null)
                {
                    return true;
                }

                for (var i = 0; i < spec.FindingKeys.Count; i++)
                {
                    if (!dismissed.FindingKeys.Contains(spec.FindingKeys[i]))
                    {
                        return true;
                    }
                }
            }
            else if (spec.RiskFindingCount is { } nextCount && nextCount > dismissed.RiskFindingCount)
            {
                return true;
            }
        }

        if (spec.Kind == FleetAlertKind.MmsiRebound
            && ((spec.NewMmsi is { } nextMmsi && nextMmsi != dismissed.NewMmsi)
                || (spec.BindingOccurredAt is { } occurred
                    && dismissed.BindingOccurredAt is { } prevOccurred
                    && occurred > prevOccurred)))
        {
            return true;
        }

        if (IsUkcOrGroundingWorsened(
            spec.Kind,
            dismissed.ObservedUkc,
            dismissed.TimeToReach,
            dismissed.HazardSummary,
            spec))
        {
            return true;
        }

        return false;
    }

    private static bool IsUkcOrGroundingWorsened(
        FleetAlertKind kind,
        Length? baselineUkc,
        TimeSpan? baselineTtr,
        string? baselineHazard,
        DesiredAlert spec)
    {
        if (kind is not (FleetAlertKind.UkcBreach or FleetAlertKind.GroundingAhead))
        {
            return false;
        }

        if (spec.ObservedUkc is { } nextUkc && baselineUkc is { } prevUkc)
        {
            if (prevUkc.TotalMetres > 0.0 && nextUkc.TotalMetres <= 0.0)
            {
                return true;
            }

            if (nextUkc.TotalMetres <= prevUkc.TotalMetres - UkcWorseningDropMetres)
            {
                return true;
            }
        }

        if (spec.TimeToReach is { } nextTtr
            && baselineTtr is { } prevTtr
            && prevTtr >= FinalImminentBaselineWindow
            && nextTtr <= FinalImminentReAlertWindow)
        {
            return true;
        }

        if (kind == FleetAlertKind.GroundingAhead
            && !string.IsNullOrWhiteSpace(spec.HazardSummary)
            && !string.Equals(spec.HazardSummary, baselineHazard, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool PayloadEquals(FleetAlert current, DesiredAlert spec) =>
        current.Severity == spec.Severity
        && string.Equals(current.VesselName, spec.VesselName, StringComparison.Ordinal)
        && FleetIdsEqual(current.FleetIds, spec.FleetIds)
        && string.Equals(current.Title, spec.Title, StringComparison.Ordinal)
        && string.Equals(current.Summary, spec.Summary, StringComparison.Ordinal)
        && current.Position == spec.Position
        && current.CrossTrackError == spec.CrossTrackError
        && current.ScheduleVariance == spec.ScheduleVariance
        && current.SilenceDuration == spec.SilenceDuration
        && current.PreviousMmsi == spec.PreviousMmsi
        && current.NewMmsi == spec.NewMmsi
        && current.DraftDiscrepancy == spec.DraftDiscrepancy
        && string.Equals(current.RouteId, spec.RouteId, StringComparison.Ordinal)
        && string.Equals(current.RouteName, spec.RouteName, StringComparison.Ordinal)
        && current.RiskFindingCount == spec.RiskFindingCount
        && current.ObservedUkc == spec.ObservedUkc
        && current.RequiredUkc == spec.RequiredUkc
        && current.WaterDepth == spec.WaterDepth
        && current.TimeToReach == spec.TimeToReach
        && string.Equals(current.DepthBasis, spec.DepthBasis, StringComparison.Ordinal);

    private static bool FleetIdsEqual(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static FleetAlert BuildAlert(
        string alertId,
        DesiredAlert spec,
        FleetAlertState state,
        DateTimeOffset raisedAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? acknowledgedAt,
        DateTimeOffset? mutedUntil) =>
        new()
        {
            AlertId = alertId,
            VesselKey = spec.VesselKey,
            VesselName = spec.VesselName,
            FleetIds = spec.FleetIds,
            Kind = spec.Kind,
            SubjectKey = spec.SubjectKey,
            Severity = spec.Severity,
            State = state,
            Title = spec.Title,
            Summary = spec.Summary,
            Position = spec.Position,
            CrossTrackError = spec.CrossTrackError,
            ScheduleVariance = spec.ScheduleVariance,
            SilenceDuration = spec.SilenceDuration,
            PreviousMmsi = spec.PreviousMmsi,
            NewMmsi = spec.NewMmsi,
            DraftDiscrepancy = spec.DraftDiscrepancy,
            RouteId = spec.RouteId,
            RouteName = spec.RouteName,
            RiskFindingCount = spec.RiskFindingCount,
            ObservedUkc = spec.ObservedUkc,
            RequiredUkc = spec.RequiredUkc,
            WaterDepth = spec.WaterDepth,
            TimeToReach = spec.TimeToReach,
            DepthBasis = spec.DepthBasis,
            RaisedAt = raisedAt,
            UpdatedAt = updatedAt,
            AcknowledgedAt = acknowledgedAt,
            MutedUntil = mutedUntil,
        };

    private static FleetAlert RebuildWithLifecycle(AlertEntry entry) =>
        new()
        {
            AlertId = entry.Alert.AlertId,
            VesselKey = entry.Alert.VesselKey,
            VesselName = entry.Alert.VesselName,
            FleetIds = entry.Alert.FleetIds,
            Kind = entry.Alert.Kind,
            SubjectKey = entry.Alert.SubjectKey,
            Severity = entry.Alert.Severity,
            State = entry.State,
            Title = entry.Alert.Title,
            Summary = entry.Alert.Summary,
            Position = entry.Alert.Position,
            CrossTrackError = entry.Alert.CrossTrackError,
            ScheduleVariance = entry.Alert.ScheduleVariance,
            SilenceDuration = entry.Alert.SilenceDuration,
            PreviousMmsi = entry.Alert.PreviousMmsi,
            NewMmsi = entry.Alert.NewMmsi,
            DraftDiscrepancy = entry.Alert.DraftDiscrepancy,
            RouteId = entry.Alert.RouteId,
            RouteName = entry.Alert.RouteName,
            RiskFindingCount = entry.Alert.RiskFindingCount,
            ObservedUkc = entry.Alert.ObservedUkc,
            RequiredUkc = entry.Alert.RequiredUkc,
            WaterDepth = entry.Alert.WaterDepth,
            TimeToReach = entry.Alert.TimeToReach,
            DepthBasis = entry.Alert.DepthBasis,
            RaisedAt = entry.Alert.RaisedAt,
            UpdatedAt = entry.UpdatedAt,
            AcknowledgedAt = entry.AcknowledgedAt,
            MutedUntil = entry.MutedUntil,
        };

    private static DesiredAlert CreateMmsiReboundSpec(
        VesselKey vesselKey,
        string? vesselName,
        IReadOnlyList<string> fleetIds,
        GeoPosition? position,
        uint? previousMmsi,
        uint newMmsi,
        DateTimeOffset? occurredAt)
    {
        var vesselLabel = vesselName ?? vesselKey.Value;
        var summary = previousMmsi is { } prev
            ? string.Format(
                CultureInfo.InvariantCulture,
                "{0} MMSI changed from {1} to {2}",
                vesselLabel,
                prev,
                newMmsi)
            : string.Format(
                CultureInfo.InvariantCulture,
                "{0} rebound to MMSI {1}",
                vesselLabel,
                newMmsi);

        return new DesiredAlert
        {
            VesselKey = vesselKey,
            VesselName = vesselName,
            FleetIds = fleetIds,
            Kind = FleetAlertKind.MmsiRebound,
            SubjectKey = string.Empty,
            Severity = FleetAlertSeverity.Warning,
            Title = "MMSI rebound",
            Summary = summary,
            Position = position,
            PreviousMmsi = previousMmsi,
            NewMmsi = newMmsi,
            BindingOccurredAt = occurredAt,
        };
    }

    private FleetAlertSnapshot BuildSnapshotLocked(DateTimeOffset generatedAt)
    {
        if (_entries.Count == 0)
        {
            return new FleetAlertSnapshot([], generatedAt);
        }

        var alerts = new FleetAlert[_entries.Count];
        var i = 0;
        foreach (var entry in _entries.Values)
        {
            alerts[i++] = entry.Alert;
        }

        return new FleetAlertSnapshot(alerts, generatedAt);
    }

    private AlertEntry? FindEntryByIdLocked(string alertId)
    {
        foreach (var candidate in _entries.Values)
        {
            if (string.Equals(candidate.Alert.AlertId, alertId, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string BuildAlertId(VesselKey vesselKey, FleetAlertKind kind, string subjectKey) =>
        string.IsNullOrEmpty(subjectKey)
            ? $"{vesselKey.Value}:{kind}"
            : $"{vesselKey.Value}:{kind}:{subjectKey}";

    private static string? NormalizeName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    private static IReadOnlyList<string> NormalizeFleetIds(IReadOnlyList<string>? fleetIds)
    {
        if (fleetIds is null || fleetIds.Count == 0)
        {
            return [];
        }

        var result = new List<string>(fleetIds.Count);
        for (var i = 0; i < fleetIds.Count; i++)
        {
            var id = fleetIds[i];
            ArgumentNullException.ThrowIfNull(id, nameof(fleetIds));
            if (!result.Contains(id, StringComparer.Ordinal))
            {
                result.Add(id);
            }
        }

        return result;
    }

    private static string FormatCrossTrack(Length crossTrack)
    {
        var absMetres = Math.Abs(crossTrack.TotalMetres);
        if (absMetres >= NauticalMileDisplayThresholdMetres)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.00} nm",
                Math.Abs(crossTrack.TotalNauticalMiles));
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0} m", absMetres);
    }

    private static string FormatDuration(TimeSpan duration)
    {
        var abs = duration < TimeSpan.Zero ? duration.Negate() : duration;
        if (abs.TotalHours >= 1.0)
        {
            var totalHours = (int)abs.TotalHours;
            return abs.Minutes > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0}h {1}m", totalHours, abs.Minutes)
                : string.Format(CultureInfo.InvariantCulture, "{0}h", totalHours);
        }

        if (abs.TotalMinutes >= 1.0)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}m", (int)Math.Round(abs.TotalMinutes));
        }

        return string.Format(CultureInfo.InvariantCulture, "{0}s", Math.Max(1, (int)Math.Round(abs.TotalSeconds)));
    }

    private static Length? MinLength(Length? a, Length? b)
    {
        if (a is { } left && b is { } right)
        {
            return left.TotalMetres <= right.TotalMetres ? left : right;
        }

        return a ?? b;
    }

    private static string FormatUkcBreachSummary(
        string vesselLabel,
        Length? observedUkc,
        Depth? requiredUkc,
        TimeSpan? timeToReach,
        string? hazardSummary)
    {
        if (!string.IsNullOrWhiteSpace(hazardSummary))
        {
            return hazardSummary;
        }

        if (observedUkc is { } ukc && requiredUkc is { } req)
        {
            if (timeToReach is { } ttr && ttr > TimeSpan.Zero)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} look-ahead UKC {1:0.0} m below {2:0.0} m required (in {3})",
                    vesselLabel,
                    ukc.TotalMetres,
                    req.TotalMetres,
                    FormatDuration(ttr));
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} UKC {1:0.0} m below {2:0.0} m required",
                vesselLabel,
                ukc.TotalMetres,
                req.TotalMetres);
        }

        if (observedUkc is { } onlyUkc)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} UKC {1:0.0} m",
                vesselLabel,
                onlyUkc.TotalMetres);
        }

        return $"{vesselLabel} under-keel clearance breach";
    }

    private static string FormatGroundingAheadSummary(
        string vesselLabel,
        TimeSpan? timeToReach,
        string? hazardSummary)
    {
        if (!string.IsNullOrWhiteSpace(hazardSummary))
        {
            return hazardSummary;
        }

        if (timeToReach is { } ttr && ttr > TimeSpan.Zero)
        {
            return $"{vesselLabel} grounding hazard ahead in {FormatDuration(ttr)}";
        }

        return $"{vesselLabel} grounding hazard ahead";
    }

    private readonly record struct AlertKey(VesselKey VesselKey, FleetAlertKind Kind, string SubjectKey);

    private readonly record struct BindingSignature(uint? PreviousMmsi, uint NewMmsi, DateTimeOffset OccurredAt);

    private sealed class PresenceState
    {
        public bool HasBeenObservedActive { get; set; }

        public DateTimeOffset? SilentSince { get; set; }
    }

    private sealed class VesselContext(FleetMemberSnapshot member, string? vesselName)
    {
        private readonly List<string> _fleetIds = [];

        public FleetMemberSnapshot Member { get; set; } = member;

        public string? VesselName { get; set; } = vesselName;

        public IReadOnlyList<string> FleetIds => _fleetIds;

        public GeoPosition? Position => Member.TrackedTarget?.LastPosition ?? Member.LastKnown?.Position;

        public void AddFleetId(string fleetId)
        {
            if (!_fleetIds.Contains(fleetId, StringComparer.Ordinal))
            {
                _fleetIds.Add(fleetId);
            }
        }
    }

    private sealed class DesiredAlert
    {
        public required VesselKey VesselKey { get; init; }

        public string? VesselName { get; init; }

        public required IReadOnlyList<string> FleetIds { get; init; }

        public required FleetAlertKind Kind { get; init; }

        public required string SubjectKey { get; init; }

        public required FleetAlertSeverity Severity { get; init; }

        public required string Title { get; init; }

        public required string Summary { get; init; }

        public GeoPosition? Position { get; init; }

        public Length? CrossTrackError { get; init; }

        public TimeSpan? ScheduleVariance { get; init; }

        public TimeSpan? SilenceDuration { get; init; }

        public uint? PreviousMmsi { get; init; }

        public uint? NewMmsi { get; init; }

        public Depth? DraftDiscrepancy { get; init; }

        public string? RouteId { get; init; }

        public string? RouteName { get; init; }

        public int? RiskFindingCount { get; init; }

        public Length? ObservedUkc { get; init; }

        public Depth? RequiredUkc { get; init; }

        public Depth? WaterDepth { get; init; }

        public TimeSpan? TimeToReach { get; init; }

        public string? DepthBasis { get; init; }

        public string? HazardSummary { get; init; }

        public IReadOnlyList<string> FindingKeys { get; init; } = [];

        public DateTimeOffset? BindingOccurredAt { get; init; }
    }

    private sealed class AlertEntry(
        FleetAlert alert,
        HashSet<string> seenFindingKeys,
        DateTimeOffset? bindingOccurredAt,
        Length? observedUkc,
        TimeSpan? timeToReach,
        string? hazardSummary)
    {
        public FleetAlert Alert { get; set; } = alert;

        public FleetAlertState State { get; set; } = alert.State;

        public DateTimeOffset UpdatedAt { get; set; } = alert.UpdatedAt;

        public DateTimeOffset? AcknowledgedAt { get; set; } = alert.AcknowledgedAt;

        public DateTimeOffset? MutedUntil { get; set; } = alert.MutedUntil;

        public HashSet<string> SeenFindingKeys { get; } = seenFindingKeys;

        public DateTimeOffset? BindingOccurredAt { get; set; } = bindingOccurredAt;

        public Length? BaselineObservedUkc { get; set; } = observedUkc;

        public TimeSpan? BaselineTimeToReach { get; set; } = timeToReach;

        public string? BaselineHazardSummary { get; set; } = hazardSummary;

        public string? CurrentHazardSummary { get; set; } = hazardSummary;

        public void CaptureEscalationBaseline()
        {
            BaselineObservedUkc = Alert.ObservedUkc;
            BaselineTimeToReach = Alert.TimeToReach;
            BaselineHazardSummary = CurrentHazardSummary;
        }
    }

    private sealed record DismissedCondition(
        FleetAlertSeverity Severity,
        HashSet<string>? FindingKeys,
        int RiskFindingCount,
        uint? NewMmsi,
        DateTimeOffset? BindingOccurredAt,
        Length? ObservedUkc,
        TimeSpan? TimeToReach,
        string? HazardSummary);
}
