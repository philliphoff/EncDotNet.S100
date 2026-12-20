using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

/// <summary>The sample sonar's options. The SDK's generator writes their schema and binder.</summary>
[AddinOptions]
internal sealed partial record SampleSonarOptions
{
    /// <summary>The depth of the made-up seabed below the transducer, in metres.</summary>
    [AddinOption("Depth below the transducer (m)", Description = "The depth of the made-up seabed.")]
    [Range(0.0, 12_000.0, MinimumIsExclusive = true)]
    public double DepthMetres { get; init; } = 12;

    /// <summary>The time between pings, in milliseconds.</summary>
    [AddinOption("Time between pings (ms)")]
    [Range(10, 60_000)]
    public int IntervalMs { get; init; } = 500;
}
