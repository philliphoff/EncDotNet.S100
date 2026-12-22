using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Viewer.Services.PassageCheck;

/// <summary>
/// What a vessel already on a route has left of it (#2152): Check route
/// checks this part when it's opened from the vessel's voyage, and the voyage
/// risk service checks it as the vessel goes.
/// </summary>
/// <param name="RouteId">The route.</param>
/// <param name="LegCount">How many legs the route had, so a leg added or removed since is noticed.</param>
/// <param name="VesselName">The vessel's name, for the panel.</param>
/// <param name="LegIndex">The leg the vessel is on.</param>
/// <param name="Position">Where the vessel is.</param>
/// <param name="From">When it was there: the departure ETAs run from.</param>
/// <param name="SpeedOverGround">Its speed, for the current leg; <see langword="null"/> for the planned speed.</param>
/// <param name="Vessel">Its draft, air draft and limits, used where the route gives none.</param>
internal sealed record RemainingPassage(
    string RouteId,
    int LegCount,
    string VesselName,
    int LegIndex,
    GeoPosition Position,
    DateTimeOffset From,
    Speed? SpeedOverGround,
    PassageVesselOverrides? Vessel);
