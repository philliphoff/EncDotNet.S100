namespace EncDotNet.S100.Tracking;

/// <summary>
/// The alert state of one pair of vessels: the Schmitt-trigger hysteresis
/// and the dwell (<see cref="EncounterThresholds.AlertDebounce"/>) to alert
/// and to clear. Shared by <see cref="EncounterAlertTracker"/> and
/// <see cref="Watch.AreaEncounterMonitor"/> so both follow the same rules.
/// </summary>
internal sealed class EncounterAlertEntry(EncounterAssessment latest)
{
    public EncounterAssessment Latest { get; private set; } = latest;

    public EncounterAlertState State { get; private set; } = EncounterAlertState.Clear;

    public DateTimeOffset TransitionStartedAt { get; private set; }

    public DateTimeOffset? TriggeredAt { get; private set; }

    /// <summary>Whether the pair is alerting, or alerting and waiting to clear.</summary>
    public bool IsActive => State is EncounterAlertState.Alerting or EncounterAlertState.PendingClear;

    /// <summary>Advances the state with a new assessment of the pair.</summary>
    public void Advance(EncounterAssessment assessment, DateTimeOffset now, EncounterThresholds thresholds)
    {
        Latest = assessment;
        var shouldEnter = assessment.IsDangerous;
        var shouldExit = IsOutsideExitBand(assessment, thresholds);

        switch (State)
        {
            case EncounterAlertState.Clear:
                if (shouldEnter)
                {
                    if (thresholds.AlertDebounce <= TimeSpan.Zero)
                    {
                        State = EncounterAlertState.Alerting;
                        TriggeredAt = now;
                        TransitionStartedAt = now;
                    }
                    else
                    {
                        State = EncounterAlertState.PendingAlert;
                        TransitionStartedAt = now;
                    }
                }

                break;

            case EncounterAlertState.PendingAlert:
                if (!shouldEnter)
                {
                    State = EncounterAlertState.Clear;
                }
                else if (now - TransitionStartedAt >= thresholds.AlertDebounce)
                {
                    State = EncounterAlertState.Alerting;
                    TriggeredAt = now;
                }

                break;

            case EncounterAlertState.Alerting:
                if (shouldExit)
                {
                    if (thresholds.AlertDebounce <= TimeSpan.Zero)
                    {
                        State = EncounterAlertState.Clear;
                        TriggeredAt = null;
                    }
                    else
                    {
                        State = EncounterAlertState.PendingClear;
                        TransitionStartedAt = now;
                    }
                }

                break;

            case EncounterAlertState.PendingClear:
                if (!shouldExit)
                {
                    State = EncounterAlertState.Alerting;
                }
                else if (now - TransitionStartedAt >= thresholds.AlertDebounce)
                {
                    State = EncounterAlertState.Clear;
                    TriggeredAt = null;
                }

                break;
        }
    }

    /// <summary>Advances the state of a pair that was not assessed this update.</summary>
    public void AdvanceMissing(DateTimeOffset now, EncounterThresholds thresholds)
    {
        switch (State)
        {
            case EncounterAlertState.PendingAlert:
                State = EncounterAlertState.Clear;
                break;

            case EncounterAlertState.Alerting:
                if (thresholds.AlertDebounce <= TimeSpan.Zero)
                {
                    State = EncounterAlertState.Clear;
                    TriggeredAt = null;
                }
                else
                {
                    State = EncounterAlertState.PendingClear;
                    TransitionStartedAt = now;
                }

                break;

            case EncounterAlertState.PendingClear:
                if (now - TransitionStartedAt >= thresholds.AlertDebounce)
                {
                    State = EncounterAlertState.Clear;
                    TriggeredAt = null;
                }

                break;
        }
    }

    public EncounterAlert ToAlert() =>
        new()
        {
            ReferenceId = Latest.ReferenceId,
            TargetId = Latest.TargetId,
            State = State,
            LatestAssessment = Latest,
            TriggeredAt = TriggeredAt,
        };

    private static bool IsOutsideExitBand(EncounterAssessment assessment, EncounterThresholds thresholds)
    {
        if (assessment.IsDangerous)
        {
            return false;
        }

        if (!assessment.IsApproaching && assessment.CurrentRange > thresholds.ExitCpa)
        {
            return true;
        }

        var effectiveCpa = thresholds.UseHullClearance && assessment.HullClearanceCpa is { } hullCpa
            ? hullCpa
            : assessment.Cpa;

        return effectiveCpa > thresholds.ExitCpa || assessment.Tcpa > thresholds.ExitTcpa;
    }
}
