using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Datasets.Pipelines.Navigation;

/// <summary>
/// Joins a fleet vessel (<see cref="VesselProfile"/>), its voyage
/// (<see cref="VoyageMonitor"/>) and its route's <see cref="PassagePlan"/>, so
/// every host follows and checks a voyage the same way (#2152, #2153).
/// </summary>
public static class FleetPassages
{
    // Slower than this a vessel is drifting or stopped: its speed says nothing
    // about when it will be further on.
    private const double SlowestMetresPerSecond = 0.25;

    /// <summary>The vessel's own draft, clearances and weather limits, for what its route leaves out.</summary>
    /// <param name="profile">The vessel.</param>
    /// <returns>The overrides; they fill in only what the route or a leg has no value for.</returns>
    public static PassageVesselOverrides LimitsOf(VesselProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new PassageVesselOverrides
        {
            Draft = profile.Draft,
            Squat = profile.Squat,
            RequiredUkc = profile.RequiredUkc,
            AirDraft = profile.AirDraft,
            RequiredAirGap = profile.RequiredAirGap,
            WeatherLimits = profile.MaxWindSpeed is null && profile.MaxWaveHeight is null
                ? null
                : new WeatherLimits { MaxWind = profile.MaxWindSpeed, MaxWaveHeight = profile.MaxWaveHeight },
        };
    }

    /// <summary>
    /// What a <see cref="VoyageMonitor"/> follows a vessel along a plan with,
    /// or <see langword="null"/> when the plan has no leg. The planned times
    /// come from the plan's departure, when it has one.
    /// </summary>
    /// <param name="plan">The route's plan.</param>
    /// <param name="vessel">The vessel.</param>
    /// <param name="voyageId">The voyage's id, such as the route's.</param>
    /// <param name="routeName">The route's name, or <see langword="null"/>.</param>
    public static VoyageAssignment? ToAssignment(PassagePlan plan, VesselKey vessel, string voyageId, string? routeName = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(voyageId);
        if (plan.Legs.Count == 0)
            return null;

        var schedule = plan.Departure is { } departure ? PassageSchedule.Compute(plan.Legs, departure) : null;
        var legs = new VoyageLeg[plan.Legs.Count];
        for (var i = 0; i < legs.Length; i++)
        {
            var leg = plan.Legs[i];
            legs[i] = new VoyageLeg(ToEncounterLeg(leg), leg.Speed, schedule?.Legs[i].End, leg.Name);
        }

        return new VoyageAssignment(vessel, voyageId, legs, routeName, departure: plan.Departure);
    }

    /// <summary>A plan's leg as the tracking library takes it; a zero cross-track limit counts as none.</summary>
    /// <param name="leg">The leg.</param>
    public static EncounterRouteLeg ToEncounterLeg(PassageLeg leg)
    {
        ArgumentNullException.ThrowIfNull(leg);
        return new EncounterRouteLeg
        {
            Start = leg.Points[0],
            End = leg.Points[^1],
            IsGreatCircle = leg.Geometry == LegGeometry.GreatCircle,
            PortLimit = leg.PortLimit is { TotalMetres: > 0 } ? leg.PortLimit : null,
            StarboardLimit = leg.StarboardLimit is { TotalMetres: > 0 } ? leg.StarboardLimit : null,
        };
    }

    /// <summary>
    /// What a vessel has left of its passage, with its own limits: from where
    /// it last reported, or the whole route from its departure when it hasn't
    /// started or was never heard. <see langword="null"/> once it has arrived.
    /// </summary>
    /// <param name="plan">The route's plan.</param>
    /// <param name="assessment">The voyage's assessment, or <see langword="null"/> when the vessel isn't followed.</param>
    /// <param name="target">The vessel's tracked target, or <see langword="null"/>.</param>
    /// <param name="now">The time to check from.</param>
    /// <param name="limits">The vessel's limits (<see cref="LimitsOf"/>), or <see langword="null"/>.</param>
    public static PassagePlan? Remaining(
        PassagePlan plan,
        VoyageAssessment? assessment,
        TrackedTargetSnapshot? target,
        DateTimeOffset now,
        PassageVesselOverrides? limits)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Legs.Count == 0 || assessment is { Status: VoyageStatus.Arrived })
            return null;

        if (assessment is null || target is null)
            return plan.SliceFrom(0, plan.Legs[0].Points[0], plan.Departure ?? now, null, limits);
        if (assessment.Status == VoyageStatus.BeforeStart)
        {
            var departure = plan.Departure is { } planned && planned > now ? planned : now;
            return plan.SliceFrom(0, plan.Legs[0].Points[0], departure, null, limits);
        }

        var speed = target is { IsStationary: false, SpeedOverGround.TotalMetresPerSecond: >= SlowestMetresPerSecond }
            ? target.SpeedOverGround
            : null;
        var leg = Math.Clamp(assessment.NearestLegIndex, 0, plan.Legs.Count - 1);
        return plan.SliceFrom(leg, target.LastPosition, now, speed, limits);
    }
}
