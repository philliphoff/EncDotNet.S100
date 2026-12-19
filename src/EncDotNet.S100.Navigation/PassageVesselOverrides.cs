using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Vessel parameters applied when slicing a <see cref="PassagePlan"/> for
/// underway risk evaluation (<see cref="PassagePlan.SliceFrom"/>).
/// </summary>
/// <remarks>
/// By default (<see cref="ReplaceExisting"/> is <c>false</c>), non-null
/// values fill only properties omitted by the route or leg. Set
/// <see cref="ReplaceExisting"/> to <c>true</c> so non-null values replace
/// values already carried by the route or leg.
/// </remarks>
public sealed class PassageVesselOverrides
{
    /// <summary>The vessel's draft, or <c>null</c> to leave each leg's draft unchanged.</summary>
    public Depth? Draft { get; init; }

    /// <summary>The fixed squat allowance, or <c>null</c> to leave each leg's squat unchanged.</summary>
    public Depth? Squat { get; init; }

    /// <summary>The required under-keel clearance, or <c>null</c> to leave each leg's required UKC unchanged.</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>The vessel's air draft above the waterline, or <c>null</c> to leave the plan's air draft unchanged.</summary>
    public Length? AirDraft { get; init; }

    /// <summary>The required air gap above <see cref="AirDraft"/>, or <c>null</c> to leave the plan's air gap unchanged.</summary>
    public Length? RequiredAirGap { get; init; }

    /// <summary>The vessel's wind and wave limits, or <c>null</c> to leave the plan's limits unchanged.</summary>
    public WeatherLimits? WeatherLimits { get; init; }

    /// <summary>
    /// When <c>false</c> (the default), non-null overrides fill only values
    /// omitted by the route or leg. When <c>true</c>, non-null overrides
    /// replace values already set on the route or leg.
    /// </summary>
    public bool ReplaceExisting { get; init; }

    /// <summary>Whether at least one effective override value is set.</summary>
    public bool HasAny =>
        Draft is not null
        || Squat is not null
        || RequiredUkc is not null
        || AirDraft is not null
        || RequiredAirGap is not null
        || WeatherLimits is { IsEmpty: false };
}
