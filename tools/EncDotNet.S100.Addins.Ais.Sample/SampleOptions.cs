using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

/// <summary>The sample add-in's options. The SDK's generator writes their schema and binder.</summary>
[AddinOptions]
internal sealed partial record SampleOptions
{
    /// <summary>The time between batches of synthetic vessels, in milliseconds.</summary>
    [AddinOption("Update interval (ms)", Description = "Cadence between synthetic vessel batches.")]
    [Range(10, int.MaxValue)]
    public int IntervalMs { get; init; } = 200;

    /// <summary>A token that does nothing, to show how a host resolves a secret.</summary>
    [AddinOption("Optional token", Description = "Demonstrates host secret-store resolution.", Secret = true, EnvironmentVariable = "SAMPLE_AIS_TOKEN")]
    public string? ApiToken { get; init; }
}
