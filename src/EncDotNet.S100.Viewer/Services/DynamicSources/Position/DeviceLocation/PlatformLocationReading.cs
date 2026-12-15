namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>Raw location reading emitted by an OS-specific <see cref="IPlatformLocationBackend"/>.</summary>
internal sealed record PlatformLocationReading
{
    /// <summary>WGS-84 latitude in decimal degrees (−90 to +90).</summary>
    public required double Latitude { get; init; }

    /// <summary>WGS-84 longitude in decimal degrees (−180 to +180).</summary>
    public required double Longitude { get; init; }

    /// <summary>UTC timestamp reported by the OS location service.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>Estimated horizontal accuracy radius in metres, or <see langword="null"/> if unknown (negative values indicate an invalid fix).</summary>
    public double? HorizontalAccuracyMetres { get; init; }

    /// <summary>Altitude in metres above mean sea level / WGS-84, or <see langword="null"/> if unavailable.</summary>
    public double? AltitudeMetres { get; init; }

    /// <summary>Estimated vertical accuracy in metres, or <see langword="null"/> if unknown (negative values indicate invalid altitude).</summary>
    public double? VerticalAccuracyMetres { get; init; }

    /// <summary>Course over ground in degrees true (0–360), or <see langword="null"/> if unavailable (negative values are ignored).</summary>
    public double? CourseDegrees { get; init; }

    /// <summary>Speed over ground in metres per second, or <see langword="null"/> if unavailable (negative values are ignored).</summary>
    public double? SpeedMetresPerSecond { get; init; }

    /// <summary>True heading in degrees (0–360), or <see langword="null"/> if unavailable (negative values are ignored).</summary>
    public double? HeadingDegrees { get; init; }

    /// <summary>
    /// Optional platform hint indicating whether the fix was derived from coarse
    /// network/Wi-Fi/IP positioning rather than satellite GNSS.
    /// </summary>
    public bool? IsNetworkDerived { get; init; }
}
