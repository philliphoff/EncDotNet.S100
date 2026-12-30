using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

namespace Addin1;

/// <summary>The add-in's settings, as SoundCharts shows them for each input.</summary>
[AddinOptions]
public sealed partial record Addin1Options
{
#if (sonar)
    [AddinOption("Depth (m)", Description = "The depth of the synthetic seabed.")]
    [Range(1.0, 12000.0)]
    public double DepthMetres { get; init; } = 20;
#elif (alerts)
    [AddinOption("Least depth (m)", Description = "The alarm sounds where the charted depth is less.")]
    [Range(0.0, 100.0)]
    public double LeastDepthMetres { get; init; } = 5;
#elif (fleet)
    [AddinOption("Fleet name", Description = "The display name of the managed fleet.")]
    public string FleetName { get; init; } = "Addin1 Fleet";
#elif (routes)
    [AddinOption("Group name", Description = "The folder or group label for the sample routes.")]
    public string GroupName { get; init; } = "Standard Passages";
#else
    [AddinOption("Latitude", Description = "Where the synthetic data is, in degrees.")]
    [Range(-90.0, 90.0)]
    public double Latitude { get; init; } = 47.6;

    [AddinOption("Longitude", Description = "Where the synthetic data is, in degrees.")]
    [Range(-180.0, 180.0)]
    public double Longitude { get; init; } = -122.35;
#endif

    [AddinOption("Update interval")]
    [Range(typeof(TimeSpan), "00:00:00.1", "00:01:00")]
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(1);
}
