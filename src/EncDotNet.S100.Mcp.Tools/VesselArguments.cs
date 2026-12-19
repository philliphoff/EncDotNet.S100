using System.ComponentModel;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Mcp.Tools;

/// <summary>
/// The vessel and its safety settings, as the route tools take them: the
/// draft and allowances the clearance is judged against, the safety contour
/// and depth the chart check uses, and the speed the ETAs come from.
/// </summary>
/// <remarks>
/// One shape for every tool that judges water against a boat
/// (<c>check_route</c> now, route planning later), so a plan and its check
/// use the same values. Each value is optional: a host route keeps its own
/// leg values for anything left unset.
/// </remarks>
/// <param name="DraftMeters">A draft for every leg; with one, the clearance check runs and dangers are also judged against each leg's keel.</param>
/// <param name="SquatMeters">A fixed squat allowance for every leg.</param>
/// <param name="RequiredUkcMeters">A required under-keel clearance for every leg.</param>
/// <param name="SafetyContourMeters">The safety contour for the depth checks; with <paramref name="SafetyDepthMeters"/>, turns them on.</param>
/// <param name="SafetyDepthMeters">The safety depth for the sounding check.</param>
/// <param name="SpeedKnots">A speed for every leg; speeds give the ETAs.</param>
/// <param name="SpeedThroughWater">Whether the speeds are through the water, so the ETAs add the current along the track (#1033).</param>
/// <param name="AirDraftMeters">The air draft (a host route's own otherwise); with <paramref name="RequiredAirGapMeters"/> it is the S-101 PC 2.1.0 <c>SafetyHeight</c> bridge spans are judged against.</param>
/// <param name="RequiredAirGapMeters">The clearance to keep above the air draft (a host route's own otherwise; default 0).</param>
/// <param name="BlockCoefficient">The block coefficient Cb; with one, each leg's squat is estimated from its speed (Barrass, <see cref="SquatEstimate"/>) instead of the fixed allowance.</param>
/// <param name="ConfinedWater">With <paramref name="BlockCoefficient"/>, whether the route runs in a confined channel (twice the open-water squat).</param>
public sealed record VesselArguments(
    [property: Description("Draft in metres, for every leg (a route's own otherwise). With a draft on every leg the clearance check runs, and each leg's dangers are also judged against its draft + squat + required UKC.")] double? DraftMeters = null,
    [property: Description("Fixed squat allowance in metres, for every leg (a route's own otherwise; default 0).")] double? SquatMeters = null,
    [property: Description("Required under-keel clearance in metres, for every leg (a route's own otherwise). Unset checks against 0 m and sets clearance.noMarginSet.")] double? RequiredUkcMeters = null,
    [property: Description("Safety contour in metres. With safetyDepthMeters, turns on the depth checks: depth, dredged and drying areas and S-102 cells shallower than it, and charted dangers. SoundCharts' findings list uses the mariner's settings (get_mariner_settings).")] double? SafetyContourMeters = null,
    [property: Description("Safety depth in metres, for soundings. Goes with safetyContourMeters.")] double? SafetyDepthMeters = null,
    [property: Description("Speed in knots, for every leg (a route's own otherwise). Speeds give the ETAs that warnings, seasonal areas, S-104 water levels and weather are judged at. Over the ground unless speedThroughWater is true.")] double? SpeedKnots = null,
    [property: Description("The speeds are through the water: every check's ETAs add the current along the track, from loaded S-111 and, where it doesn't cover the place and time, current-station predictions (s100 mcp serve --tide-predictions). The result's 'currents' says what was read, and data.no_current_coverage (info) marks stretches with no current at the ETA, where the speed is taken as over the ground. Default false.")] bool? SpeedThroughWater = null,
    [property: Description("Air draft in metres, for the route (a route's own otherwise). With requiredAirGapMeters it is the S-101 2.1.0 Safety Height: a bridge span whose charted vertical clearance is at or below their sum is route_check.overhead_on_route in must_review. Without an air draft every span is listed to check.")] double? AirDraftMeters = null,
    [property: Description("Clearance to keep above the air draft, in metres (a route's own otherwise; default 0). Goes with airDraftMeters.")] double? RequiredAirGapMeters = null,
    [property: Description("Block coefficient Cb (greater than 0, at most 1; typically 0.5 to 0.85). With one, each leg with a speed has its squat estimated from that speed (Barrass: Cb × V² / 100 m in open water, V in knots) instead of squatMeters, which stays the fallback for legs without a speed. The speed is over the ground unless speedThroughWater is true, so the estimate is approximate in a current. Default: no estimate, the fixed squatMeters.")] double? BlockCoefficient = null,
    [property: Description("With blockCoefficient: the route runs in a confined channel, where the squat estimate is doubled (Cb × V² / 50 m). Default false (open shallow water).")] bool? ConfinedWater = null)
{
    /// <summary>
    /// The first invalid value, as <c>(name, problem)</c> with the name
    /// relative to this object, or <c>null</c> when every value is valid.
    /// </summary>
    /// <returns>The problem, or <c>null</c>.</returns>
    public (string Name, string Problem)? Validate()
    {
        if ((SafetyContourMeters is null) != (SafetyDepthMeters is null)) return ("safetyDepthMeters", "safetyContourMeters and safetyDepthMeters go together");
        if (Arguments.Negative(SafetyContourMeters)) return ("safetyContourMeters", "must be zero or more metres");
        if (Arguments.Negative(SafetyDepthMeters)) return ("safetyDepthMeters", "must be zero or more metres");
        if (Arguments.NotPositive(DraftMeters)) return ("draftMeters", "must be a positive number of metres");
        if (Arguments.NotPositive(SpeedKnots)) return ("speedKnots", "must be a positive number of knots");
        if (Arguments.Negative(SquatMeters)) return ("squatMeters", "must be zero or more metres");
        if (Arguments.Negative(RequiredUkcMeters)) return ("requiredUkcMeters", "must be zero or more metres");
        if (Arguments.NotPositive(AirDraftMeters)) return ("airDraftMeters", "must be a positive number of metres");
        if (Arguments.Negative(RequiredAirGapMeters)) return ("requiredAirGapMeters", "must be zero or more metres");
        if (BlockCoefficient is { } cb && (!double.IsFinite(cb) || cb <= 0 || cb > 1)) return ("blockCoefficient", "must be greater than 0 and at most 1");
        if (ConfinedWater is true && BlockCoefficient is null) return ("confinedWater", "goes with blockCoefficient");
        return null;
    }

    /// <summary>The speed-based squat estimate these arguments ask for, or <c>null</c> for the fixed allowance.</summary>
    /// <returns>The estimate, or <c>null</c> without a <see cref="BlockCoefficient"/>.</returns>
    /// <remarks>Call <see cref="Validate"/> first: an out-of-range coefficient throws.</remarks>
    public SquatEstimate? ToSquatEstimate() => BlockCoefficient is { } cb
        ? new SquatEstimate(cb, ConfinedWater is true ? SquatWaterway.Confined : SquatWaterway.OpenWater)
        : null;
}

/// <summary>Range checks shared by the grouped tool arguments.</summary>
internal static class Arguments
{
    /// <summary>Set and not a finite number of zero or more.</summary>
    public static bool Negative(double? value) => value is { } x && (!double.IsFinite(x) || x < 0);

    /// <summary>Set and not a finite positive number.</summary>
    public static bool NotPositive(double? value) => value is { } x && (!double.IsFinite(x) || x <= 0);
}
