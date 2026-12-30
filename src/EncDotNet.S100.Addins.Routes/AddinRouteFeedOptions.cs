namespace EncDotNet.S100.Addins.Routes;

/// <summary>The retry waits and payload limits of an <see cref="AddinRouteFeed"/>.</summary>
public sealed record AddinRouteFeedOptions
{
    /// <summary>The wait before trying again after a first failure.</summary>
    public TimeSpan FirstRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between tries; each failure in a row doubles the wait up to it.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Timeout for the <c>GetCapabilities</c> call before opening a stream.</summary>
    public TimeSpan CapabilitiesTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The most routes a feed holds at once.</summary>
    public int MaxRoutes { get; init; } = 1000;

    /// <summary>The most waypoints accepted in a single contributed route.</summary>
    public int MaxWaypointsPerRoute { get; init; } = 2000;

    /// <summary>The most tags accepted on a single route.</summary>
    public int MaxTagsPerRoute { get; init; } = 32;

    /// <summary>The most associated fleet ids accepted on a single route.</summary>
    public int MaxFleetIdsPerRoute { get; init; } = 32;

    /// <summary>The most metadata entries accepted on a single route.</summary>
    public int MaxMetadataEntries { get; init; } = 64;

    /// <summary>The longest raw RTZ XML payload accepted, in characters.</summary>
    public int MaxRtzXmlLength { get; init; } = 4 * 1024 * 1024;

    /// <summary>The largest raw S-421 payload accepted, in bytes.</summary>
    public int MaxS421PayloadBytes { get; init; } = 4 * 1024 * 1024;
}
