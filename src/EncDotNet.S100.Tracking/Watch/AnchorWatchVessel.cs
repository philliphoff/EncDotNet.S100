using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Watch;

/// <summary>A vessel's last report, as an <see cref="AnchorWatch"/> takes it.</summary>
/// <param name="Vessel">The vessel, with its length.</param>
/// <param name="Position">Where it reported.</param>
/// <param name="ReportedAt">When it was there.</param>
public sealed record AnchorWatchVessel(ReportingVessel Vessel, GeoPosition Position, DateTimeOffset ReportedAt)
{
    /// <summary>Its speed over ground; <see langword="null"/> when unknown.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>Its course over ground; <see langword="null"/> when unknown.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>Whether it reports At anchor (ITU-R M.1371-5 navigational status 1).</summary>
    public bool ReportsAtAnchor { get; init; }

    /// <summary>Whether it reports Moored or Aground (ITU-R M.1371-5 navigational status 5 or 6), so it isn't anchored however still it is.</summary>
    public bool ReportsFast { get; init; }
}
