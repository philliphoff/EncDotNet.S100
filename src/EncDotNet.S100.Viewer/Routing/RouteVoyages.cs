using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Viewer.Routing;

/// <summary>
/// Turns a <see cref="Route"/> into what the tracking library follows it with:
/// encounter legs for Traffic ahead and a <see cref="VoyageAssignment"/> for a
/// fleet vessel's voyage (#2151). Read the route on the UI thread.
/// </summary>
internal static class RouteVoyages
{
    /// <summary>The route's legs with their cross-track limits; a zero limit counts as none.</summary>
    /// <param name="route">The route.</param>
    public static IReadOnlyList<EncounterRouteLeg> ToEncounterLegs(Route route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return [.. RouteEtas.ToPassageLegs(route).Select(ToEncounterLeg)];
    }

    /// <summary>
    /// What <see cref="VoyageMonitor"/> follows <paramref name="vessel"/> along
    /// <paramref name="route"/> with, or <see langword="null"/> when the route
    /// has no leg. The planned speeds are the legs' speeds; the planned times
    /// come from the route's departure, when it has one.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <param name="vessel">The fleet vessel.</param>
    /// <param name="boundTarget">The vessel's tracked target, when its MMSI is known.</param>
    public static VoyageAssignment? ToAssignment(Route route, VesselKey vessel, TargetId? boundTarget = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.Legs.Count == 0)
            return null;

        var passageLegs = RouteEtas.ToPassageLegs(route);
        var departure = route.Passage.Departure;
        var schedule = departure is { } start ? PassageSchedule.Compute(passageLegs, start) : null;
        var legs = new VoyageLeg[passageLegs.Count];
        for (var i = 0; i < legs.Length; i++)
        {
            legs[i] = new VoyageLeg(
                ToEncounterLeg(passageLegs[i]),
                passageLegs[i].Speed,
                schedule?.Legs[i].End,
                passageLegs[i].Name);
        }

        return new VoyageAssignment(vessel, route.Id, legs, route.Name, boundTarget, departure);
    }

    private static EncounterRouteLeg ToEncounterLeg(PassageLeg leg) => new()
    {
        Start = leg.Points[0],
        End = leg.Points[^1],
        IsGreatCircle = leg.Geometry == LegGeometry.GreatCircle,
        PortLimit = leg.PortLimit is { TotalMetres: > 0 } ? leg.PortLimit : null,
        StarboardLimit = leg.StarboardLimit is { TotalMetres: > 0 } ? leg.StarboardLimit : null,
    };
}
