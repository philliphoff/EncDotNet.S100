using System.ComponentModel.DataAnnotations;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>A region, to test choice options.</summary>
public enum TestRegion
{
    /// <summary>Everywhere.</summary>
    Global,

    /// <summary>The North Atlantic.</summary>
    NorthAtlantic,
}

/// <summary>Options of every kind, to test the generator's output.</summary>
[AddinOptions]
public sealed partial record TestOptions
{
    /// <summary>A required secret.</summary>
    [AddinOption("API key", Description = "The service's key.", Secret = true, EnvironmentVariable = "TEST_API_KEY")]
    public required string ApiKey { get; init; }

    /// <summary>Text with a default.</summary>
    [AddinOption("Station")]
    public string Station { get; init; } = "home";

    /// <summary>A boolean.</summary>
    [AddinOption("Include static data")]
    public bool IncludeStatic { get; init; } = true;

    /// <summary>An integer with a range.</summary>
    [AddinOption("Batch size")]
    [Range(1, 500)]
    public int BatchSize { get; init; } = 50;

    /// <summary>A 64-bit integer with no default.</summary>
    [AddinOption("Limit")]
    public long? Limit { get; init; }

    /// <summary>A number with an exclusive range.</summary>
    [AddinOption("Ratio")]
    [Range(0.0, 1.0, MinimumIsExclusive = true)]
    public double Ratio { get; init; } = 0.5;

    /// <summary>A duration with a range.</summary>
    [AddinOption("Poll interval")]
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A URL, named differently from its property.</summary>
    [AddinOption("Endpoint", Name = "endpoint_url")]
    public Uri? Endpoint { get; init; }

    /// <summary>A choice.</summary>
    [AddinOption("Region")]
    public TestRegion Region { get; init; } = TestRegion.NorthAtlantic;

    /// <summary>Not an option.</summary>
    public int NotAnOption { get; init; } = 7;
}

/// <summary>A non-sealed record with one optional secret, to test its ToString.</summary>
[AddinOptions]
public partial record OpenOptions
{
    /// <summary>An optional secret.</summary>
    [AddinOption("Token", Secret = true)]
    public string? Token { get; init; }
}
