using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// Danger, lookahead, broad-phase, and alert hysteresis thresholds for
/// <see cref="EncounterAnalyzer"/> and <see cref="EncounterAlertTracker"/>.
/// </summary>
public sealed record EncounterThresholds
{
    /// <summary>Default marine collision-avoidance thresholds (0.5 NM CPA, 15 min TCPA).</summary>
    public static EncounterThresholds Default { get; } = new();

    /// <summary>Limits for confined waters: 0.2 NM within 6 minutes.</summary>
    public static EncounterThresholds Harbour { get; } =
        ForLimits(Length.FromNauticalMiles(0.2), TimeSpan.FromMinutes(6));

    /// <summary>Limits for coastal passages: 1 NM within 20 minutes.</summary>
    public static EncounterThresholds Coastal { get; } =
        ForLimits(Length.FromNauticalMiles(1.0), TimeSpan.FromMinutes(20));

    /// <summary>
    /// Thresholds for a pair of limits. An alert clears beyond 1.3 times the
    /// distance or 1.2 times the time, and the crossing-ahead distance follows
    /// <paramref name="maxCpa"/>.
    /// </summary>
    /// <param name="maxCpa">The closest point of approach to alert at; must be positive.</param>
    /// <param name="maxTcpa">The time to it to alert within; must be positive.</param>
    /// <param name="includeCrossingAhead">Whether a target crossing ahead within <paramref name="maxCpa"/> also alerts.</param>
    public static EncounterThresholds ForLimits(Length maxCpa, TimeSpan maxTcpa, bool includeCrossingAhead = true)
    {
        if (!(maxCpa.TotalMetres > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(maxCpa), maxCpa, "The distance limit must be positive.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxTcpa, TimeSpan.Zero);
        var exitTcpa = maxTcpa * 1.2;
        var horizon = TimeSpan.FromMinutes(30);
        return new EncounterThresholds
        {
            MaxCpa = maxCpa,
            MaxTcpa = maxTcpa,
            ExitCpa = Length.FromMetres(maxCpa.TotalMetres * 1.3),
            ExitTcpa = exitTcpa,
            LookaheadHorizon = exitTcpa > horizon ? exitTcpa : horizon,
            MinBowCrossingRange = includeCrossingAhead ? maxCpa : null,
        };
    }

    /// <summary>Closest point of approach at or below which an encounter is dangerous. Defaults to 0.5 NM.</summary>
    public Length MaxCpa { get; init; } = Length.FromNauticalMiles(0.5);

    /// <summary>Time to CPA at or below which an encounter is dangerous. Defaults to 15 minutes.</summary>
    public TimeSpan MaxTcpa { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// CPA above which an active alert begins clearing (Schmitt-trigger
    /// hysteresis). Defaults to 0.65 NM.
    /// </summary>
    public Length ExitCpa { get; init; } = Length.FromNauticalMiles(0.65);

    /// <summary>
    /// TCPA above which an active alert begins clearing (Schmitt-trigger
    /// hysteresis). Defaults to 18 minutes.
    /// </summary>
    public TimeSpan ExitTcpa { get; init; } = TimeSpan.FromMinutes(18);

    /// <summary>Maximum forward time horizon considered for CPA, BCR, and path crossings. Defaults to 30 minutes.</summary>
    public TimeSpan LookaheadHorizon { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Maximum current separation considered during broad-phase filtering. Defaults to 25 NM.</summary>
    public Length BroadPhaseRange { get; init; } = Length.FromNauticalMiles(25.0);

    /// <summary>
    /// Continuous dwell time required before raising or clearing an alert in
    /// <see cref="EncounterAlertTracker"/>. Defaults to 5 seconds.
    /// </summary>
    public TimeSpan AlertDebounce { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Optional positive bow-crossing range threshold: when set, a target
    /// crossing ahead of the bow within this range and within
    /// <see cref="MaxTcpa"/> also marks the encounter dangerous.
    /// </summary>
    public Length? MinBowCrossingRange { get; init; } = Length.FromNauticalMiles(0.5);

    /// <summary>
    /// Whether to evaluate danger against <see cref="EncounterAssessment.HullClearanceCpa"/>
    /// when hull dimensions are available. Defaults to <see langword="true"/>.
    /// </summary>
    public bool UseHullClearance { get; init; } = true;
}
