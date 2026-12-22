using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// The closest approach between a target and a vessel following its route.
/// </summary>
public sealed record RouteEncounterAssessment
{
    /// <summary>Identifier of the encountering target.</summary>
    public required TargetId TargetId { get; init; }

    /// <summary>Zero-based index of the route leg where closest approach occurs.</summary>
    public required int LegIndex { get; init; }

    /// <summary>UTC timestamp at which the closest approach occurs.</summary>
    public required DateTimeOffset TimeAtCpa { get; init; }

    /// <summary>Time from evaluation until the closest approach.</summary>
    public required TimeSpan Tcpa { get; init; }

    /// <summary>The distance between the two at <see cref="TimeAtCpa"/>.</summary>
    public required Length Cpa { get; init; }

    /// <summary>The route-following vessel's position at <see cref="TimeAtCpa"/>.</summary>
    public required GeoPosition RoutePositionAtCpa { get; init; }

    /// <summary>Projected target position at <see cref="TimeAtCpa"/>.</summary>
    public required GeoPosition TargetPositionAtCpa { get; init; }

    /// <summary>
    /// Where the target is now, as a bearing clockwise from the route's course
    /// at <see cref="RoutePositionAtCpa"/>: around 90° for one that comes from starboard.
    /// </summary>
    public required Angle ApproachBearing { get; init; }

    /// <summary>Whether the closest approach breaches the configured danger thresholds.</summary>
    public required bool IsDangerous { get; init; }
}
