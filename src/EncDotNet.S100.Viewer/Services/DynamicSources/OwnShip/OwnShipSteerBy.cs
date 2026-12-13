namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>How the simulated own ship is steered (own-ship UX design P4, P5a, P6).</summary>
internal enum OwnShipSteerBy
{
    /// <summary>To the set heading and engine order the user gives.</summary>
    Heading,

    /// <summary>
    /// Along a route's legs, like an autopilot in Track: the course follows
    /// the leg and the speed is the leg's (decision Q8).
    /// </summary>
    Track,
}

/// <summary>How own ship joins a route it starts to follow (own-ship UX design P6).</summary>
internal enum OwnShipTrackJoin
{
    /// <summary>At the nearest point on the route ahead of it.</summary>
    NearestPoint,

    /// <summary>At the first waypoint: own ship is put there, on the first leg's course.</summary>
    FirstWaypoint,
}

/// <summary>
/// Own ship's progress along the route it follows in Track: the readout of
/// the Own ship panel and the status cell (own-ship UX design P6, P8).
/// </summary>
/// <param name="RouteId">The followed route's id.</param>
/// <param name="RouteName">The followed route's name, or <see langword="null"/>.</param>
/// <param name="LegIndex">The leg own ship is on, from 0.</param>
/// <param name="NextWaypointLabel">"WP 3", or the next waypoint's name.</param>
/// <param name="CrossTrackMetres">How far off the leg own ship is, in metres, positive to starboard.</param>
/// <param name="CrossTrackLimitMetres">The leg's cross-track limit on that side, in metres.</param>
/// <param name="DistanceToNextMetres">The distance to the next waypoint, in metres.</param>
/// <param name="TimeToNext">The time to the next waypoint at the speed over ground, or <see langword="null"/> when stopped.</param>
internal sealed record OwnShipTrackStatus(
    string RouteId,
    string? RouteName,
    int LegIndex,
    string NextWaypointLabel,
    double CrossTrackMetres,
    double CrossTrackLimitMetres,
    double DistanceToNextMetres,
    TimeSpan? TimeToNext);
