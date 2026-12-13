namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>What a time-varying dataset's time steps are.</summary>
public enum TimeStepKind
{
    /// <summary>Each step is a model forecast for that time (S-111, S-104 today, weather grids).</summary>
    Forecast,

    /// <summary>Each step is a model analysis: the model's best estimate of a past or present time.</summary>
    Analysis,

    /// <summary>Each step is an observation or measurement (a tide gauge, a buoy, an ice chart).</summary>
    Observation,
}

/// <summary>Which time step a dataset draws when the map time falls between steps.</summary>
public enum TimeStepSelection
{
    /// <summary>The nearest step, before or after, within the validity either side.</summary>
    Nearest,

    /// <summary>The latest step at or before the map time, held for the validity.</summary>
    AtOrBefore,

    /// <summary>
    /// The map time itself, to the minute: the dataset draws any time, not
    /// just its steps, which are the points to step between. Its range runs
    /// from the validity before the first step to the last step; outside it
    /// the processor draws only what doesn't move with time (a tropical
    /// cyclone, whose storm moves between forecast points and whose cone
    /// stays, V11, V14).
    /// </summary>
    Continuous,
}

/// <summary>
/// How a time-varying dataset behaves on the timeline (design note
/// <c>docs/design/weather-sources.md</c> §8.4): what its steps are, which step
/// it draws between steps, and how long a step stays valid. Reported by
/// <see cref="ITimeAwareDatasetProcessor.TimeSemantics"/>, so a host needs no
/// per-product rules.
/// </summary>
/// <param name="Kind">What the steps are.</param>
/// <param name="Selection">Which step is drawn between steps.</param>
/// <param name="Validity">
/// How far from the map time a step may be and still be drawn (either side for
/// <see cref="TimeStepSelection.Nearest"/>, after the step for
/// <see cref="TimeStepSelection.AtOrBefore"/>), or <see langword="null"/> for
/// the dataset's typical step: the median interval between its steps, or one
/// hour when it has a single step. For <see cref="TimeStepSelection.Continuous"/>,
/// how long before the first step the dataset already draws (a storm's past
/// track), or <see langword="null"/> for none.
/// </param>
/// <param name="StaleAfter">
/// For <see cref="TimeStepSelection.AtOrBefore"/>: how long after its step the
/// data is stale, still drawn (within <paramref name="Validity"/>) but marked
/// as old, or <see langword="null"/> for never (design note
/// <c>vector-weather.md</c> §7, V28). A host passes the step's age at the map
/// time in <see cref="RenderContext.TimeStepAge"/> once it is past this.
/// </param>
/// <param name="Supersession">
/// A key shared by datasets of which only one should draw at a time, or
/// <see langword="null"/> for none: among the datasets with the same key that
/// have a step at the map time, the one whose step is latest draws (an
/// analysis or observation before a forecast for the same time), so a newer
/// analysis, or a forecast valid nearer the map time, takes over (V30).
/// </param>
/// <param name="StaleAfterIssue">
/// How long after the dataset's <see cref="ITimeAwareDatasetProcessor.IssueTime"/>
/// it is stale, whatever step is drawn, or <see langword="null"/> for never:
/// a tropical cyclone advisory is stale 7 hours after it's issued, when a newer
/// one is likely (design note <c>vector-weather.md</c> V28). The age is taken
/// at the map time, or at the host's clock when the map time is later, so
/// looking ahead through a forecast doesn't make it older; a host passes it in
/// <see cref="RenderContext.TimeStepAge"/> once it is past this. Unlike
/// <paramref name="StaleAfter"/>, it counts from the issue, not the step.
/// </param>
public sealed record TimeSemantics(
    TimeStepKind Kind,
    TimeStepSelection Selection,
    TimeSpan? Validity = null,
    TimeSpan? StaleAfter = null,
    string? Supersession = null,
    TimeSpan? StaleAfterIssue = null)
{
    /// <summary>
    /// Forecast steps, drawn from the nearest step within the typical step: the
    /// behaviour of a processor that does not say.
    /// </summary>
    public static TimeSemantics Default { get; } = new(TimeStepKind.Forecast, TimeStepSelection.Nearest);

    /// <summary>
    /// How old <paramref name="sample"/> is at <paramref name="time"/>, to the
    /// nearest hour as the panels round a layer's offset, once past
    /// <paramref name="staleAfter"/>; else null (also when there is no limit or
    /// no sample).
    /// </summary>
    /// <param name="sample">The step drawn.</param>
    /// <param name="time">The map time.</param>
    /// <param name="staleAfter">The dataset's <see cref="StaleAfter"/>.</param>
    public static TimeSpan? StaleAge(DateTime? sample, DateTime time, TimeSpan? staleAfter)
    {
        if (sample is not { } drawn || staleAfter is not { } limit)
            return null;
        var age = time - drawn;
        return age > limit ? TimeSpan.FromHours(Math.Round(age.TotalHours, MidpointRounding.AwayFromZero)) : null;
    }

    /// <summary>
    /// How old a dataset issued at <paramref name="issued"/> is when looked at
    /// at <paramref name="time"/>, to the nearest hour, once past
    /// <paramref name="staleAfterIssue"/> (<see cref="StaleAfterIssue"/>);
    /// else null. The age is taken at <paramref name="time"/>, or at
    /// <paramref name="now"/> when that's earlier, so looking ahead through a
    /// forecast doesn't make the dataset older than it is.
    /// </summary>
    /// <param name="issued">When the dataset was issued, if known.</param>
    /// <param name="time">The map time.</param>
    /// <param name="now">The host's clock, or null to take the age at the map time.</param>
    /// <param name="staleAfterIssue">The limit.</param>
    public static TimeSpan? StaleAgeFromIssue(DateTime? issued, DateTime time, DateTime? now, TimeSpan? staleAfterIssue)
    {
        if (issued is not { } issue || staleAfterIssue is not { } limit)
            return null;
        var at = now is { } clock && clock < time ? clock : time;
        var age = at - issue;
        return age > limit ? TimeSpan.FromHours(Math.Round(age.TotalHours, MidpointRounding.AwayFromZero)) : null;
    }
}

/// <summary>
/// The model run a forecast dataset belongs to (design note
/// <c>docs/design/weather-sources.md</c> §8.4), reported by
/// <see cref="ITimeAwareDatasetProcessor.ForecastRun"/>.
/// </summary>
/// <param name="Model">
/// The model or producer that ran it, as users read it: <c>gfs</c>,
/// <c>cbofs</c>, or the product (<c>S-111</c>) when the data names no model.
/// </param>
/// <param name="ReferenceTime">
/// The run's reference time (UTC), the time its forecast hours count from, or
/// <see langword="null"/> when the data does not carry it. A host may then
/// fall back to a run time in the file name, or to the later
/// <see cref="ITimeAwareDatasetProcessor.IssueTime"/>.
/// </param>
public sealed record DatasetForecastRun(string Model, DateTime? ReferenceTime = null);
