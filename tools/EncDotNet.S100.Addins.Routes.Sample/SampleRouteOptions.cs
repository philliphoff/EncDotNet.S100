using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

/// <summary>The sample route catalog add-in's options.</summary>
[AddinOptions]
internal sealed partial record SampleRouteOptions
{
    /// <summary>Optional fleet id to filter routes by; empty returns all sample routes.</summary>
    [AddinOption("Fleet filter", Description = "Only publish routes associated with this fleet id (empty for all).")]
    public string FleetFilter { get; init; } = string.Empty;

    /// <summary>Whether to include contingency routes alongside standard passages.</summary>
    [AddinOption("Include contingency routes", Description = "Include alternate and contingency passages in the synced catalog.")]
    public bool IncludeContingency { get; init; } = true;

    /// <summary>The time between periodic snapshot refreshes, in milliseconds.</summary>
    [AddinOption("Sync interval (ms)", Description = "Interval between periodic route catalog snapshots.")]
    [Range(20, 3_600_000)]
    public int IntervalMs { get; init; } = 30_000;
}
