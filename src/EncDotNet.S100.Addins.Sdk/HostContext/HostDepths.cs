using EncDotNet.S100.Addins.Protocol.Host.V1;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>A depth chosen from a <see cref="DepthSample"/> by <see cref="HostDepths.Choose"/>.</summary>
/// <param name="Value">The value it came from.</param>
/// <param name="DepthMetres">
/// The depth in metres, positive down: the charted depth plus the water level
/// when the host applied one, otherwise the charted depth. For an area, its
/// minimum depth.
/// </param>
/// <param name="IsWaterLevelApplied">Whether <paramref name="DepthMetres"/> includes a water level.</param>
public sealed record HostDepthChoice(DepthValue Value, double DepthMetres, bool IsWaterLevelApplied);

/// <summary>Helpers for the depths <see cref="IHostEnvironmentClient.SampleDepthAsync(IReadOnlyList{GeoPoint}, DateTimeOffset?, CancellationToken)"/> returns.</summary>
public static class HostDepths
{
    /// <summary>
    /// The depth SoundCharts uses at the point, by its depth basis rule: the
    /// value the host marks <c>preferred</c> (S-102 first, then a dredged
    /// area, a depth area and a sounding, from the finest chart), with the
    /// water level when the host applied it (<c>WATER_LEVEL_STATUS_APPLIED</c>).
    /// The sonar is never chosen.
    /// </summary>
    /// <param name="sample">The sample.</param>
    /// <returns>The choice, or <see langword="null"/> when no chart has a depth there.</returns>
    /// <remarks>
    /// A sample from a host older than <c>preferred</c> has no value marked;
    /// then the first charted value is chosen, since the host lists them in the
    /// same order.
    /// </remarks>
    public static HostDepthChoice? Choose(DepthSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var value = sample.Values.FirstOrDefault(static v => v.Preferred && v.Kind != DepthKind.LiveSonar)
            ?? sample.Values.FirstOrDefault(static v => v.Kind is not (DepthKind.LiveSonar or DepthKind.Unspecified));
        return value is null ? null : Of(value);
    }

    /// <summary>The sonar's depth at the point, if the host has one.</summary>
    /// <param name="sample">The sample.</param>
    /// <returns>The sonar's value, or <see langword="null"/>.</returns>
    /// <remarks>
    /// Check <c>SonarMode</c> before acting on it: a simulated depth isn't an
    /// observation. A depth with <c>DEPTH_REFERENCE_WATERLINE</c> is below the
    /// water surface, not a datum.
    /// </remarks>
    public static DepthValue? Sonar(DepthSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        return sample.Values.FirstOrDefault(static v => v.Kind == DepthKind.LiveSonar);
    }

    /// <summary>A value's depth, with the water level when the host applied it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The choice.</returns>
    public static HostDepthChoice Of(DepthValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value is { WaterLevel.Status: WaterLevelStatus.Applied, HasDepthWithWaterLevelMetres: true }
            ? new HostDepthChoice(value, value.DepthWithWaterLevelMetres, IsWaterLevelApplied: true)
            : new HostDepthChoice(value, value.DepthMetres, IsWaterLevelApplied: false);
    }
}
