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
    private readonly Dictionary<(TargetId ReferenceId, TargetId TargetId), EncounterAlertEntry> _entries = [];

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
                    if (entry.IsActive)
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

                    entry = new EncounterAlertEntry(assessment);
                    _entries[key] = entry;
                }

                entry.Advance(assessment, now, _thresholds);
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

                entry.AdvanceMissing(now, _thresholds);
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
                if (entry.IsActive)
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
}
