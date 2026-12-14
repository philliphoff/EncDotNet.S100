namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;

/// <summary>Configuration for an <see cref="OpenWatersMessageSource"/>.</summary>
public sealed record OpenWatersOptions
{
    /// <summary>The Open Waters stream, <c>wss://ais.openwaters.io/v1/stream</c>.</summary>
    public static Uri DefaultEndpoint { get; } = new("wss://ais.openwaters.io/v1/stream");

    /// <summary>
    /// An Open Waters token, sent as a bearer token when connecting, or
    /// <see langword="null"/> to connect anonymously within the service's
    /// anonymous limits (a smaller area, fewer messages a second).
    /// </summary>
    /// <remarks>The token is sensitive: the driver never logs it.</remarks>
    public string? Token { get; init; }

    /// <summary>The WebSocket endpoint; <see cref="DefaultEndpoint"/>.</summary>
    public Uri Endpoint { get; init; } = DefaultEndpoint;

    /// <summary>
    /// Whether a subscription asks for the last known report of each vessel
    /// in its area at once, rather than waiting for vessels to report again.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool Snapshot { get; init; } = true;

    /// <summary>
    /// How long to wait after connecting for the service's welcome frame,
    /// which states the limits a subscription is fitted to, before
    /// subscribing anyway. Defaults to 5 s.
    /// </summary>
    public TimeSpan WelcomeTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The first wait between reconnects. It doubles up to
    /// <see cref="MaxReconnectBackoff"/> while connections keep failing.
    /// </summary>
    public TimeSpan InitialReconnectBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between reconnects.</summary>
    public TimeSpan MaxReconnectBackoff { get; init; } = TimeSpan.FromMinutes(1);
}
