using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Geodesy;

namespace EncDotNet.S100.Navigation;

/// <summary>
/// Which live observations are trusted enough to act on: the rule
/// <see cref="CompositeChartedDepthSource"/> and
/// <see cref="LookAheadEvaluator"/> share.
/// </summary>
/// <remarks>
/// A single ping can return a fish, a wake or air bubbles. Where the live
/// source tracks confirmation
/// (<see cref="DynamicCoverageMetadata.ConfirmationPings"/>), only
/// <see cref="DynamicCoverageCellSample.ConfirmedDepth"/> is read: the depth
/// several separate pings agree on, set by the source. Otherwise the cell's
/// depth is read once it has <see cref="MinimumHits"/> observations, which is
/// a weaker test.
/// </remarks>
public sealed record LiveDepthGate
{
    /// <summary>The default gate.</summary>
    public static LiveDepthGate Default { get; } = new();

    /// <summary>The least confidence to accept, from 0 to 1. Default 0.5.</summary>
    public double MinimumConfidence { get; init; } = 0.5;

    /// <summary>The oldest observation to accept. Default 5 minutes.</summary>
    public TimeSpan MaximumAge { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The least observations a cell needs when the source doesn't track
    /// confirmation. Default 3.
    /// </summary>
    public int MinimumHits { get; init; } = 3;

    internal void Validate(string paramName)
    {
        if (!(MinimumConfidence is >= 0 and <= 1) || MaximumAge <= TimeSpan.Zero || MinimumHits < 1)
        {
            throw new ArgumentException("The gate needs a confidence from 0 to 1, a positive age and at least one hit.", paramName);
        }
    }

    /// <summary>The depth to act on, or <c>null</c> when the observation isn't trusted yet or any more.</summary>
    internal double? Read(in DynamicCoverageCellSample sample, int? confirmationPings, DateTimeOffset now)
    {
        if (now - sample.LastObservedUtc > MaximumAge || !(sample.Confidence >= MinimumConfidence))
        {
            return null;
        }

        var depth = confirmationPings is not null
            ? sample.ConfirmedDepth
            : sample.HitCount >= MinimumHits ? sample.Depth : null;
        return depth is { } d && float.IsFinite(d) ? d : null;
    }
}

/// <summary>Geometry of a live coverage's cells.</summary>
public static class LiveCoverageCells
{
    /// <summary>
    /// The shorter side of a cell on the ground, in metres. A Web Mercator
    /// cell's <see cref="DynamicCoverageMetadata.CellSize"/> overstates it away
    /// from the equator.
    /// </summary>
    /// <param name="metadata">The coverage's metadata.</param>
    /// <param name="latitude">The cell's latitude, in degrees.</param>
    /// <returns>The size in metres.</returns>
    public static double SizeMeters(DynamicCoverageMetadata metadata, double latitude)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        var (north, east) = Wgs84Geodesy.MetresPerDegree(latitude);
        return metadata.HorizontalCrs switch
        {
            // Web Mercator stretches ground distances by 1 / cos(latitude).
            "EPSG:3857" => metadata.CellSize * Math.Cos(latitude * Math.PI / 180.0),
            "EPSG:4326" => metadata.CellSize * Math.Min(north, east),
            _ => metadata.CellSize,
        };
    }
}
