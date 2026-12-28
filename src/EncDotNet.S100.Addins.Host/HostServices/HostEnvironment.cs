using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>
/// The water at given points as a host's loaded data describes it, read by
/// <see cref="Protocol.AddinHostServices.EnvironmentV1"/>.
/// </summary>
/// <remarks>Implementations must be safe to call from several threads at once.</remarks>
public interface IHostEnvironmentSource
{
    /// <summary>Every depth at each point, and with a time, the water level on each.</summary>
    /// <param name="points">The points, in WGS 84.</param>
    /// <param name="time">When to read the water level, or <see langword="null"/> to read none.</param>
    /// <param name="cancellationToken">Cancels the sampling.</param>
    /// <returns>One sample for each point, in the same order.</returns>
    Task<HostDepthSamples> SampleDepthAsync(
        IReadOnlyList<GeoPosition> points,
        DateTimeOffset? time,
        CancellationToken cancellationToken);
}

/// <summary>The depths at the points asked for.</summary>
/// <param name="Samples">One sample for each point, in the order asked.</param>
/// <param name="DatasetsNotRead">
/// The names of the datasets round the points that the host has open but
/// couldn't read, so a point may be charted otherwise than its sample says.
/// </param>
public sealed record HostDepthSamples(IReadOnlyList<HostDepthSample> Samples, IReadOnlyList<string> DatasetsNotRead);

/// <summary>The depths at one point.</summary>
/// <param name="Position">The point.</param>
/// <param name="WaterMask">What the loaded charts show there.</param>
/// <param name="Values">
/// Every depth there, in the order <see cref="IChartedDepthSource.SampleAll"/>
/// gives, then the sonar's; empty when there's none.
/// </param>
public sealed record HostDepthSample(GeoPosition Position, WaterMaskClass WaterMask, IReadOnlyList<HostDepthValue> Values);

/// <summary>One depth at a point and where it came from.</summary>
/// <param name="Depth">
/// The depth. A <see cref="ChartedDepthKind.LiveSonar"/> depth's
/// <see cref="ChartedDepth.DatasetId"/> is the sonar input's id.
/// </param>
public sealed record HostDepthValue(ChartedDepth Depth)
{
    /// <summary>The product, such as <c>S-102</c> or <c>S-101</c>; <see langword="null"/> for the sonar.</summary>
    public string? Product { get; init; }

    /// <summary>Whether this is the depth the host uses at the point.</summary>
    public bool IsPreferred { get; init; }

    /// <summary>
    /// The water level at the time asked for, resolved against this depth's
    /// datum; <see langword="null"/> without a time, and for the sonar.
    /// </summary>
    public WaterLevelAtPoint? WaterLevel { get; init; }

    /// <summary>
    /// For the sonar, whether the depth is below the waterline when it was
    /// observed rather than on <see cref="ChartedDepth.VerticalDatum"/>.
    /// </summary>
    public bool IsBelowWaterline { get; init; }

    /// <summary>For the sonar, whether it's live, simulated or recorded.</summary>
    public HostSonarMode? SonarMode { get; init; }

    /// <summary>For the sonar, the input's name.</summary>
    public string? SourceName { get; init; }

    /// <summary>For the sonar, when the depth was observed.</summary>
    public DateTimeOffset? ObservedAt { get; init; }
}

/// <summary>Where a sonar depth comes from.</summary>
public enum HostSonarMode
{
    /// <summary>Measured now.</summary>
    Live,

    /// <summary>Made up by a simulator: not an observation.</summary>
    Simulated,

    /// <summary>Measured earlier and played back.</summary>
    Recorded,
}
