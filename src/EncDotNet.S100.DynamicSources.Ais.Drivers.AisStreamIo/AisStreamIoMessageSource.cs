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
/// re-sends the active subscribe frame within the 3 s deadline. The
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

    /// <summary>Creates the source.</summary>
    /// <param name="options">The connection options.</param>
    /// <param name="transportFactory">
    /// Opens a transport per subscription (the app passes a
    /// <see cref="ClientWebSocketTextTransport"/>).
    /// </param>
    /// <param name="loggerFactory">Creates loggers; <see langword="null"/> for none.</param>
    public AisStreamIoMessageSource(
        AisStreamIoOptions options,
        Func<IWebSocketTextTransport> transportFactory,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Endpoint);
        if (!options.Endpoint.IsAbsoluteUri || options.Endpoint.Scheme is not ("ws" or "wss"))
            throw new ArgumentException($"The endpoint '{options.Endpoint}' isn't a ws:// or wss:// address.", nameof(options));
        ArgumentNullException.ThrowIfNull(transportFactory);
        _options = options;
        _transportFactory = transportFactory;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        var name = ServiceName(options.Endpoint);
        Metadata = new AisSourceMetadata
        {
            DisplayName = name,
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
            _loggerFactory.CreateLogger<AisStreamIoSubscription>());
        subscription.Start();
        return subscription;
    }
}
