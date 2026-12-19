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
    /// How long a connect may take before the driver gives up on it and goes
    /// through its reconnect backoff, or <see langword="null"/> for no limit.
    /// Defaults to 15 s.
    /// </summary>
    public TimeSpan? ConnectTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long a connection may go without an inbound frame before the
    /// driver treats it as stalled, drops it and reconnects, or
    /// <see langword="null"/> to never do so. Defaults to 2 minutes, which
    /// leaves room for a small area under the anonymous limits to be quiet
    /// for a while.
    /// </summary>
    /// <remarks>
    /// The watchdog applies only while the subscription has no MMSI filter
    /// (<see cref="AisSubscriptionRequest.Mmsis"/>): a few pinned vessels can
    /// rightly stay quiet for much longer. Those connections rely on the
    /// socket's keep-alive (<see cref="ClientWebSocketTextTransport.DefaultKeepAliveTimeout"/>)
    /// to notice a dead peer.
    /// </remarks>
    public TimeSpan? IdleTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The first wait between reconnects. It doubles up to
    /// <see cref="MaxReconnectBackoff"/> while connections keep failing.
    /// </summary>
    public TimeSpan InitialReconnectBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between reconnects.</summary>
    public TimeSpan MaxReconnectBackoff { get; init; } = TimeSpan.FromMinutes(1);
}
