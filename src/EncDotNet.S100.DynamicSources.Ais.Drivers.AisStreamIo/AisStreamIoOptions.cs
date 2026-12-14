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
