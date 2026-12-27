using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;

/// <summary>
/// <see cref="IAisMessageSource"/> backed by the aisstream.io
/// WebSocket service, or another service that speaks its protocol
/// (<see cref="AisStreamIoOptions.Endpoint"/>). Each call to <see cref="Subscribe"/> opens an
/// independent transport and runs its own receive loop.
/// </summary>
/// <remarks>
/// <para>
/// Reconnect is automatic — on any transport-level disconnect the
/// driver waits with truncated exponential backoff, reconnects, and
/// re-sends the active subscribe frame (areas and MMSIs) within the 3 s
/// deadline. A connect that takes longer than
/// <see cref="AisStreamIoOptions.ConnectTimeout"/>, or a connection that
/// stays quiet for <see cref="AisStreamIoOptions.IdleTimeout"/>, counts as a
/// disconnect. The
/// returned <see cref="IAisSubscription"/> instance survives across
/// reconnects.
/// </para>
/// <para>
/// API keys are never written to logs — every outgoing frame is
/// passed through <see cref="AisStreamIoJson.RedactApiKey"/> before
/// emission, and a regression test pins this behaviour.
/// </para>
/// </remarks>
public sealed class AisStreamIoMessageSource : IAisMessageSource
{
    private readonly AisStreamIoOptions _options;
    private readonly Func<IWebSocketTextTransport> _transportFactory;
    private readonly ILoggerFactory _loggerFactory;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the source.</summary>
    /// <param name="options">The connection options.</param>
    /// <param name="transportFactory">
    /// Opens a transport per subscription (the app passes a
    /// <see cref="ClientWebSocketTextTransport"/>).
    /// </param>
    /// <param name="loggerFactory">Creates loggers; <see langword="null"/> for none.</param>
    /// <param name="timeProvider">
    /// The clock for timeouts and reconnect backoff; <see langword="null"/>
    /// for <see cref="TimeProvider.System"/>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// The endpoint isn't a <c>ws://</c> or <c>wss://</c> address, or a
    /// timeout isn't positive.
    /// </exception>
    public AisStreamIoMessageSource(
        AisStreamIoOptions options,
        Func<IWebSocketTextTransport> transportFactory,
        ILoggerFactory? loggerFactory = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Endpoint);
        if (!options.Endpoint.IsAbsoluteUri || options.Endpoint.Scheme is not ("ws" or "wss"))
            throw new ArgumentException($"The endpoint '{options.Endpoint}' isn't a ws:// or wss:// address.", nameof(options));
        if (options.ConnectTimeout is { } connect && connect <= TimeSpan.Zero)
            throw new ArgumentException("ConnectTimeout must be positive, or null for no limit.", nameof(options));
        if (options.IdleTimeout is { } idle && idle <= TimeSpan.Zero)
            throw new ArgumentException("IdleTimeout must be positive, or null for no limit.", nameof(options));
        ArgumentNullException.ThrowIfNull(transportFactory);
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _transportFactory = transportFactory;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        var name = ServiceName(options.Endpoint);
        Metadata = new AisSourceMetadata
        {
            DisplayName = name,
            Kind = DynamicSourceKind.Live,
            Description = $"AIS targets streamed live from {name}.",
        };
    }

    /// <inheritdoc />
    public AisSourceMetadata Metadata { get; }

    /// <summary>The name of the service at <paramref name="endpoint"/>: aisstream.io, or the endpoint's host.</summary>
    /// <param name="endpoint">The endpoint.</param>
    internal static string ServiceName(Uri endpoint) =>
        endpoint.Host.Equals(AisStreamIoOptions.DefaultEndpoint.Host, StringComparison.OrdinalIgnoreCase)
            ? "aisstream.io"
            : endpoint.Host;

    /// <inheritdoc />
    public IAisSubscription Subscribe(AisSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var subscription = new AisStreamIoSubscription(
            _options,
            _transportFactory,
            Metadata.DisplayName,
            request,
            _timeProvider,
            _loggerFactory.CreateLogger<AisStreamIoSubscription>());
        return subscription;
    }
}
