using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

/// <summary>The sample fleet add-in's options. The SDK's generator writes their schema and binder.</summary>
[AddinOptions]
internal sealed partial record SampleFleetOptions
{
    /// <summary>The display name of the sample managed fleet.</summary>
    [AddinOption("Fleet name", Description = "Display name of the sample managed fleet.")]
    public string FleetName { get; init; } = "Puget Sound Express";

    /// <summary>Whether to include sample planned voyage routes with the fleet snapshot.</summary>
    [AddinOption("Include voyage routes", Description = "Publish sample planned voyage routes alongside vessel profiles.")]
    public bool IncludeVoyageRoutes { get; init; } = true;

    /// <summary>The time between periodic snapshot refreshes, in milliseconds.</summary>
    [AddinOption("Sync interval (ms)", Description = "Interval between periodic fleet snapshots.")]
    [Range(20, 3_600_000)]
    public int IntervalMs { get; init; } = 30_000;
}
