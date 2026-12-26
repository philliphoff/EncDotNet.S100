using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Addins.Fleet;

/// <summary>One planned waypoint in a voyage assignment supplied by a fleet add-in.</summary>
/// <param name="Position">WGS-84 position of the waypoint.</param>
/// <param name="Name">Optional waypoint name.</param>
/// <param name="PlannedSpeed">Optional planned speed over ground for the leg ending at this waypoint.</param>
/// <param name="PlannedEta">Optional planned UTC arrival time at this waypoint.</param>
/// <param name="PortCrossTrackLimit">Optional port cross-track distance limit for the leg ending at this waypoint.</param>
/// <param name="StarboardCrossTrackLimit">Optional starboard cross-track distance limit for the leg ending at this waypoint.</param>
public sealed record AddinFleetWaypoint(
    GeoPosition Position,
    string? Name = null,
    Speed? PlannedSpeed = null,
    DateTimeOffset? PlannedEta = null,
    Length? PortCrossTrackLimit = null,
    Length? StarboardCrossTrackLimit = null);
