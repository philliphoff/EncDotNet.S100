namespace EncDotNet.S100.Addins.Fleet;

/// <summary>The retry waits and payload limits of an <see cref="AddinFleetFeed"/>.</summary>
public sealed record AddinFleetFeedOptions
{
    /// <summary>The wait before trying again after a first failure.</summary>
    public TimeSpan FirstRetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between tries; each failure in a row doubles the wait up to it.</summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Timeout for the <c>GetCapabilities</c> call before opening a stream.</summary>
    public TimeSpan CapabilitiesTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The most fleets a feed holds at once.</summary>
    public int MaxFleets { get; init; } = 64;

    /// <summary>The most vessels accepted in a single fleet definition.</summary>
    public int MaxVesselsPerFleet { get; init; } = 500;

    /// <summary>The most voyage assignments a feed holds at once.</summary>
    public int MaxVoyages { get; init; } = 2000;

    /// <summary>The most waypoints accepted in a single voyage assignment.</summary>
    public int MaxWaypointsPerVoyage { get; init; } = 500;

    /// <summary>The most metadata entries accepted on a single vessel profile.</summary>
    public int MaxMetadataEntries { get; init; } = 64;

    /// <summary>The longest raw RTZ XML payload accepted, in characters.</summary>
    public int MaxRtzXmlLength { get; init; } = 512 * 1024;

    /// <summary>The largest raw S-421 payload accepted, in bytes.</summary>
    public int MaxS421PayloadBytes { get; init; } = 1024 * 1024;
}
