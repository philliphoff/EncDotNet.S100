using EncDotNet.S100.DynamicSources.Sonar.Transport;

namespace EncDotNet.S100.DynamicSources.Sonar;

/// <summary>Whether a sonar source's pings are real and current.</summary>
/// <remarks>Never put pings of different kinds in one <see cref="ForwardSonarSource"/>.</remarks>
public enum SonarSourceKind
{
    /// <summary>A sonar measuring now.</summary>
    Live,

    /// <summary>Made-up pings.</summary>
    Simulated,

    /// <summary>A recording, which is read once and in full.</summary>
    Replayed,
}

/// <summary>What a sonar source is.</summary>
public sealed record SonarSourceMetadata
{
    /// <summary>The source's id, unique among the sources feeding one <see cref="ForwardSonarSource"/>.</summary>
    public required string Id { get; init; }

    /// <summary>The name to show.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Whether its pings are real and current.</summary>
    public required SonarSourceKind Kind { get; init; }
}

/// <summary>
/// A producer of sonar pings that aren't placed yet: a network sonar, an echo
/// sounder, a recording, an add-in. <see cref="SonarIngestPipeline"/> places
/// them with the vessel's pose.
/// </summary>
public interface ISonarSource
{
    /// <summary>What the source is.</summary>
    SonarSourceMetadata Metadata { get; }

    /// <summary>Creates a subscription. Nothing is opened until its pings are read.</summary>
    /// <returns>The subscription, for one reading at a time.</returns>
    ISonarSubscription Subscribe();
}

/// <summary>One reading of an <see cref="ISonarSource"/>.</summary>
public interface ISonarSubscription
{
    /// <summary>The state of the connection and what has arrived. Safe to read from any thread.</summary>
    SonarSourceStatus Status { get; }

    /// <summary>Raised on a background thread when the state or error in <see cref="Status"/> changes.</summary>
    event EventHandler? StatusChanged;

    /// <summary>Opens the source and reads its pings, until it's cancelled or a recording ends.</summary>
    /// <remarks>
    /// Other than a recording, a source that fails is opened again for as long
    /// as it takes, and the failure is in <see cref="Status"/>. A recording that
    /// can't be read throws. Ending the enumeration closes the source.
    /// </remarks>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The pings, in the transducer's frame.</returns>
    IAsyncEnumerable<DecodedSonarPing> ReadPingsAsync(CancellationToken cancellationToken = default);
}

/// <summary>The state of a sonar source's connection.</summary>
public enum SonarConnectionState
{
    /// <summary>Not running.</summary>
    Stopped,

    /// <summary>Opening the source.</summary>
    Connecting,

    /// <summary>The source is open.</summary>
    Connected,

    /// <summary>The source failed or dropped, and will be opened again.</summary>
    Waiting,
}

/// <summary>The state of a sonar source, and what has arrived from it.</summary>
/// <param name="State">The state of the connection.</param>
/// <param name="Error">Why it last failed, or <c>null</c> while it's open.</param>
/// <param name="MessagesReceived">The messages read.</param>
/// <param name="MessagesRejected">The messages that were corrupt or another protocol's.</param>
public sealed record SonarSourceStatus(
    SonarConnectionState State,
    string? Error = null,
    long MessagesReceived = 0,
    long MessagesRejected = 0);
