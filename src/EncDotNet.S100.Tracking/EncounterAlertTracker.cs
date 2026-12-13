namespace EncDotNet.S100.Tracking;

/// <summary>
/// Stateful Schmitt-trigger hysteresis tracker over pairwise
/// <see cref="EncounterAssessment"/> updates, preventing noisy COG/SOG jitter
/// from rapidly toggling collision or path-crossing alerts.
/// </summary>
public sealed class EncounterAlertTracker
{
    private EncounterThresholds _thresholds;
    private readonly Lock _lock = new();
    private readonly Dictionary<(TargetId ReferenceId, TargetId TargetId), Entry> _entries = [];

    /// <summary>Creates an alert tracker with the supplied hysteresis thresholds.</summary>
    /// <param name="thresholds">Optional enter/exit and debounce thresholds.</param>
    public EncounterAlertTracker(EncounterThresholds? thresholds = null)
    {
        _thresholds = thresholds ?? EncounterThresholds.Default;
    }

    /// <summary>
    /// Thresholds governing alert enter, exit, and debounce behaviour. Setting
    /// them keeps the current alerts, which are tested against the new
    /// thresholds at the next <see cref="Update"/>.
    /// </summary>
    public EncounterThresholds Thresholds
    {
        get
        {
            lock (_lock)
            {
                return _thresholds;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_lock)
            {
                _thresholds = value;
            }
        }
    }

    /// <summary>
    /// Currently confirmed alerts (those in
    /// <see cref="EncounterAlertState.Alerting"/> or
    /// <see cref="EncounterAlertState.PendingClear"/>).
    /// </summary>
    public IReadOnlyList<EncounterAlert> ActiveAlerts
    {
        get
        {
            lock (_lock)
            {
                var list = new List<EncounterAlert>();
                foreach (var entry in _entries.Values)
                {
                    if (entry.State is EncounterAlertState.Alerting or EncounterAlertState.PendingClear)
                    {
                        list.Add(entry.ToAlert());
                    }
                }

                return list;
            }
        }
    }

    /// <summary>
    /// Updates alert states from the latest batch of encounter assessments at
    /// <paramref name="now"/> and returns all currently active alerts.
    /// Pairs absent from <paramref name="assessments"/> transition toward
    /// clearing.
    /// </summary>
    /// <param name="now">UTC evaluation timestamp.</param>
    /// <param name="assessments">Latest encounter assessments.</param>
    public IReadOnlyList<EncounterAlert> Update(
        DateTimeOffset now,
        IReadOnlyList<EncounterAssessment> assessments)
    {
        ArgumentNullException.ThrowIfNull(assessments);

        lock (_lock)
        {
            var seen = new HashSet<(TargetId, TargetId)>();
            foreach (var assessment in assessments)
            {
                var key = (assessment.ReferenceId, assessment.TargetId);
                seen.Add(key);

                if (!_entries.TryGetValue(key, out var entry))
                {
                    if (!assessment.IsDangerous)
                    {
                        continue;
                    }

                    entry = new Entry(assessment);
                    _entries[key] = entry;
                }

                AdvanceEntry(entry, assessment, now);
                if (entry.State == EncounterAlertState.Clear)
                {
                    _entries.Remove(key);
                }
            }

            // Pairs no longer reported (e.g. out of broad-phase range or expired) clear via debounce.
            List<(TargetId, TargetId)>? toRemove = null;
            foreach (var (key, entry) in _entries)
            {
                if (seen.Contains(key))
                {
                    continue;
                }

                AdvanceMissing(entry, now);
                if (entry.State == EncounterAlertState.Clear)
                {
                    (toRemove ??= []).Add(key);
                }
            }

            if (toRemove is not null)
            {
                foreach (var key in toRemove)
                {
                    _entries.Remove(key);
                }
            }

            var active = new List<EncounterAlert>();
            foreach (var entry in _entries.Values)
            {
                if (entry.State is EncounterAlertState.Alerting or EncounterAlertState.PendingClear)
                {
                    active.Add(entry.ToAlert());
                }
            }

            return active;
        }
    }

    /// <summary>Drops every alert state of a target at once, without the clearing dwell.</summary>
    /// <param name="targetId">The target.</param>
    public void Remove(TargetId targetId)
    {
        lock (_lock)
        {
            foreach (var key in _entries.Keys.Where(k => k.TargetId == targetId).ToArray())
            {
                _entries.Remove(key);
            }
        }
    }

    /// <summary>Clears all tracked alert states.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    private void AdvanceEntry(Entry entry, EncounterAssessment assessment, DateTimeOffset now)
    {
        entry.Latest = assessment;
        var shouldEnter = assessment.IsDangerous;
        var shouldExit = IsOutsideExitBand(assessment);

        switch (entry.State)
        {
            case EncounterAlertState.Clear:
                if (shouldEnter)
                {
                    if (_thresholds.AlertDebounce <= TimeSpan.Zero)
                    {
                        entry.State = EncounterAlertState.Alerting;
                        entry.TriggeredAt = now;
                        entry.TransitionStartedAt = now;
                    }
                    else
                    {
                        entry.State = EncounterAlertState.PendingAlert;
                        entry.TransitionStartedAt = now;
                    }
                }

                break;

            case EncounterAlertState.PendingAlert:
                if (!shouldEnter)
                {
                    entry.State = EncounterAlertState.Clear;
                }
                else if (now - entry.TransitionStartedAt >= _thresholds.AlertDebounce)
                {
                    entry.State = EncounterAlertState.Alerting;
                    entry.TriggeredAt = now;
                }

                break;

            case EncounterAlertState.Alerting:
                if (shouldExit)
                {
                    if (_thresholds.AlertDebounce <= TimeSpan.Zero)
                    {
                        entry.State = EncounterAlertState.Clear;
                        entry.TriggeredAt = null;
                    }
                    else
                    {
                        entry.State = EncounterAlertState.PendingClear;
                        entry.TransitionStartedAt = now;
                    }
                }

                break;

            case EncounterAlertState.PendingClear:
                if (!shouldExit)
                {
                    entry.State = EncounterAlertState.Alerting;
                }
                else if (now - entry.TransitionStartedAt >= _thresholds.AlertDebounce)
                {
                    entry.State = EncounterAlertState.Clear;
                    entry.TriggeredAt = null;
                }

                break;
        }
    }

    private void AdvanceMissing(Entry entry, DateTimeOffset now)
    {
        switch (entry.State)
        {
            case EncounterAlertState.PendingAlert:
                entry.State = EncounterAlertState.Clear;
                break;

            case EncounterAlertState.Alerting:
                if (_thresholds.AlertDebounce <= TimeSpan.Zero)
                {
                    entry.State = EncounterAlertState.Clear;
                    entry.TriggeredAt = null;
                }
                else
                {
                    entry.State = EncounterAlertState.PendingClear;
                    entry.TransitionStartedAt = now;
                }

                break;

            case EncounterAlertState.PendingClear:
                if (now - entry.TransitionStartedAt >= _thresholds.AlertDebounce)
                {
                    entry.State = EncounterAlertState.Clear;
                    entry.TriggeredAt = null;
                }

                break;
        }
    }

    private bool IsOutsideExitBand(EncounterAssessment assessment)
    {
        if (assessment.IsDangerous)
        {
            return false;
        }

        if (!assessment.IsApproaching && assessment.CurrentRange > _thresholds.ExitCpa)
        {
            return true;
        }

        var effectiveCpa = _thresholds.UseHullClearance && assessment.HullClearanceCpa is { } hullCpa
            ? hullCpa
            : assessment.Cpa;

        return effectiveCpa > _thresholds.ExitCpa || assessment.Tcpa > _thresholds.ExitTcpa;
    }

    private sealed class Entry(EncounterAssessment latest)
    {
        public EncounterAssessment Latest { get; set; } = latest;
        public EncounterAlertState State { get; set; } = EncounterAlertState.Clear;
        public DateTimeOffset TransitionStartedAt { get; set; }
        public DateTimeOffset? TriggeredAt { get; set; }

        public EncounterAlert ToAlert() =>
            new()
            {
                ReferenceId = Latest.ReferenceId,
                TargetId = Latest.TargetId,
                State = State,
                LatestAssessment = Latest,
                TriggeredAt = TriggeredAt,
            };
    }
}
