namespace EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;

/// <summary>
/// Configuration for an <see cref="AisStreamIoMessageSource"/>.
/// </summary>
public sealed record AisStreamIoOptions
{
    /// <summary>The aisstream.io service, <c>wss://stream.aisstream.io/v0/stream</c>.</summary>
    public static Uri DefaultEndpoint { get; } = new("wss://stream.aisstream.io/v0/stream");

    /// <summary>
    /// The API key sent in the subscribe frame's <c>APIKey</c> field, or
    /// <see langword="null"/> to send none. aisstream.io itself needs one; a
    /// service that speaks its protocol may not.
    /// </summary>
    /// <remarks>
    /// The key is sensitive — it MUST be redacted from logs and
    /// exception messages. Loggers wired by this driver run every
    /// outgoing JSON frame through the redactor before emission.
    /// </remarks>
    public string? ApiKey { get; init; }

    /// <summary>
    /// The WebSocket endpoint: <see cref="DefaultEndpoint"/>, or the address
    /// of another service that speaks the aisstream.io protocol, such as
    /// Open Waters' <c>wss://ais.openwaters.io/v0/stream</c>.
    /// </summary>
    public Uri Endpoint { get; init; } = DefaultEndpoint;

    /// <summary>
    /// How long a connect may take before the driver gives up on it and goes
    /// through its reconnect backoff, or <see langword="null"/> for no limit.
    /// Defaults to 15 s.
    /// </summary>
    public TimeSpan? ConnectTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// How long a connection may go without an inbound frame before the
    /// driver treats it as stalled, drops it and reconnects, or
    /// <see langword="null"/> to never do so. Defaults to 60 s: aisstream.io
    /// streams constantly for any reasonably sized area.
    /// </summary>
    /// <remarks>
    /// The watchdog applies only while the subscription has no MMSI filter
    /// (<see cref="AisSubscriptionRequest.Mmsis"/>): a few pinned vessels can
    /// rightly stay quiet for much longer. Those connections rely on the
    /// socket's keep-alive (<see cref="ClientWebSocketTextTransport.DefaultKeepAliveTimeout"/>)
    /// to notice a dead peer.
    /// </remarks>
    public TimeSpan? IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Hard deadline within which the subscribe frame must be sent
    /// after connect (aisstream.io closes the socket on timeout).
    /// Defaults to 3 s per the documentation.
    /// </summary>
    public TimeSpan SubscribeDeadline { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Initial backoff between reconnect attempts. Doubles up to
    /// <see cref="MaxReconnectBackoff"/> on consecutive failures.
    /// </summary>
    public TimeSpan InitialReconnectBackoff { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Maximum backoff between reconnect attempts.
    /// </summary>
    public TimeSpan MaxReconnectBackoff { get; init; } = TimeSpan.FromSeconds(30);
}
