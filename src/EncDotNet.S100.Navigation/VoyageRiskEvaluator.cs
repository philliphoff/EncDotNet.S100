using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Continuously re-evaluates dynamic voyage risks along the remaining portion
/// of a <see cref="PassagePlan"/> and diffs each run against the previous
/// <see cref="RouteCheckReport"/>.
/// </summary>
/// <remarks>
/// <para>
/// By default (<see cref="VoyageRiskCheckKinds.Dynamic"/>), the evaluator
/// configures its <see cref="RouteChecker"/> with only time-varying checks
/// (<see cref="AreaCheck"/>, <see cref="WarningCheck"/>,
/// <see cref="ClearanceCheck"/> and <see cref="WeatherCheck"/>), avoiding
/// unnecessary static <see cref="ChartCheck"/> sweeps during underway
/// monitoring.
/// </para>
/// <para>This is an aid for exploring the data. It isn't for navigation.</para>
/// </remarks>
public sealed class VoyageRiskEvaluator
{
    /// <summary>Creates an evaluator for the selected built-in checks and any additional checks.</summary>
    /// <param name="sources">The loaded data sources.</param>
    /// <param name="checkKinds">Which built-in checks to include. Defaults to <see cref="VoyageRiskCheckKinds.Dynamic"/>.</param>
    /// <param name="options">Tuning options, or <c>null</c> for <see cref="RouteCheckOptions.Default"/>.</param>
    /// <param name="additionalChecks">Extra checks to run after the selected built-in checks, or <c>null</c>.</param>
    /// <exception cref="ArgumentException">An additional check is null, or two checks have the same name.</exception>
    public VoyageRiskEvaluator(
        RouteCheckSources sources,
        VoyageRiskCheckKinds checkKinds = VoyageRiskCheckKinds.Dynamic,
        RouteCheckOptions? options = null,
        IEnumerable<IRouteCheck>? additionalChecks = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        CheckKinds = checkKinds;
        Checker = new RouteChecker(sources, BuildChecks(checkKinds, additionalChecks), options);
    }

    /// <summary>Which built-in checks this evaluator runs.</summary>
    public VoyageRiskCheckKinds CheckKinds { get; }

    /// <summary>The underlying route checker configured with the selected checks.</summary>
    public RouteChecker Checker { get; }

    /// <summary>
    /// Evaluates an already-sliced passage plan and diffs the resulting report
    /// against <paramref name="previousReport"/>. Synchronous and CPU-bound;
    /// <paramref name="cancellationToken"/> cancels cooperatively.
    /// </summary>
    /// <param name="slicedPlan">The remaining passage plan to check.</param>
    /// <param name="settings">The check settings for this run.</param>
    /// <param name="previousReport">The previous report to diff against, or <c>null</c> for an initial evaluation.</param>
    /// <param name="cancellationToken">Cancels the evaluation cooperatively.</param>
    /// <returns>The current report and its delta from <paramref name="previousReport"/>.</returns>
    public VoyageRiskDelta Evaluate(
        PassagePlan slicedPlan,
        RouteCheckSettings settings,
        RouteCheckReport? previousReport = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(slicedPlan);
        ArgumentNullException.ThrowIfNull(settings);
        var report = Checker.Check(slicedPlan, settings, cancellationToken);
        return VoyageRiskDelta.Diff(report, previousReport);
    }

    /// <summary>
    /// Slices <paramref name="fullPlan"/> from the vessel's current leg and
    /// position at <paramref name="now"/>, evaluates the remaining route, and
    /// diffs against <paramref name="previousReport"/>. Synchronous and
    /// CPU-bound; <paramref name="cancellationToken"/> cancels cooperatively.
    /// </summary>
    /// <param name="fullPlan">The full passage plan.</param>
    /// <param name="legIndex">Zero-based index of the active leg in <paramref name="fullPlan"/>.</param>
    /// <param name="currentPosition">The vessel's current WGS-84 position.</param>
    /// <param name="now">The current time, used as the sliced plan's departure.</param>
    /// <param name="settings">The check settings for this run.</param>
    /// <param name="actualSog">The vessel's actual speed over ground, or <c>null</c> to use planned speeds.</param>
    /// <param name="vesselOverrides">Optional vessel parameter overrides applied to the sliced plan.</param>
    /// <param name="previousReport">The previous report to diff against, or <c>null</c> for an initial evaluation.</param>
    /// <param name="cancellationToken">Cancels the evaluation cooperatively.</param>
    /// <returns>The current report and its delta from <paramref name="previousReport"/>.</returns>
    public VoyageRiskDelta EvaluateFromPosition(
        PassagePlan fullPlan,
        int legIndex,
        GeoPosition currentPosition,
        DateTimeOffset now,
        RouteCheckSettings settings,
        Speed? actualSog = null,
        PassageVesselOverrides? vesselOverrides = null,
        RouteCheckReport? previousReport = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fullPlan);
        ArgumentNullException.ThrowIfNull(settings);
        var sliced = fullPlan.SliceFrom(legIndex, currentPosition, now, actualSog, vesselOverrides);
        return Evaluate(sliced, settings, previousReport, cancellationToken);
    }

    private static List<IRouteCheck> BuildChecks(VoyageRiskCheckKinds checkKinds, IEnumerable<IRouteCheck>? additionalChecks)
    {
        var checks = new List<IRouteCheck>();
        if (checkKinds.HasFlag(VoyageRiskCheckKinds.Chart))
        {
            checks.Add(new ChartCheck());
        }

        if (checkKinds.HasFlag(VoyageRiskCheckKinds.Areas))
        {
            checks.Add(new AreaCheck());
        }

        if (checkKinds.HasFlag(VoyageRiskCheckKinds.Warnings))
        {
            checks.Add(new WarningCheck());
        }

        if (checkKinds.HasFlag(VoyageRiskCheckKinds.Clearance))
        {
            checks.Add(new ClearanceCheck());
        }

        if (checkKinds.HasFlag(VoyageRiskCheckKinds.Weather))
        {
            checks.Add(new WeatherCheck());
        }

        if (additionalChecks is not null)
        {
            checks.AddRange(additionalChecks);
        }

        return checks;
    }
}
