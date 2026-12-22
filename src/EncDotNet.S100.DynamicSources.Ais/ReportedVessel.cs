using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// A vessel where it last reported, as <see cref="ReportingMonitor.Observe"/>
/// and, through <see cref="ToAnchorWatchVessel"/>, an <see cref="AnchorWatch"/>
/// take it, from <see cref="AggregatedAisFeatureSource.GetReportedVessels"/>.
/// </summary>
/// <param name="Vessel">The vessel, with the name, length and ship type it sends.</param>
/// <param name="Position">Its last reported position.</param>
/// <param name="ReportedAt">When it was there.</param>
public sealed record ReportedVessel(ReportingVessel Vessel, GeoPosition Position, DateTimeOffset ReportedAt)
{
    /// <summary>The speed over ground it reported; <see langword="null"/> when unknown.</summary>
    public Speed? SpeedOverGround { get; init; }

    /// <summary>The course over ground it reported; <see langword="null"/> when unknown.</summary>
    public Angle? CourseOverGround { get; init; }

    /// <summary>The last navigational status it reported; <see langword="null"/> when it sends none, as Class B doesn't.</summary>
    public AisNavigationStatus? NavigationStatus { get; init; }

    /// <summary>The report as an <see cref="AnchorWatch"/> takes it.</summary>
    public AnchorWatchVessel ToAnchorWatchVessel() => new(Vessel, Position, ReportedAt)
    {
        SpeedOverGround = SpeedOverGround,
        CourseOverGround = CourseOverGround,
        ReportsAtAnchor = NavigationStatus == AisNavigationStatus.AtAnchor,
        ReportsFast = NavigationStatus is AisNavigationStatus.Moored or AisNavigationStatus.Aground,
    };
}
