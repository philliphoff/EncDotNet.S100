using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking;

/// <summary>
/// A retained historical fix along a target's past track.
/// </summary>
public sealed record TrackSample
{
    /// <summary>UTC timestamp of the fix.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>WGS-84 position of the fix.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>Course over ground at this fix, when known.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Speed over ground at this fix, when known.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Feed or sensor that supplied this fix.</summary>
    public required string SourceId { get; init; }
}
