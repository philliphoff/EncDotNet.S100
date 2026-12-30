using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;

/// <summary>
/// <see cref="IAisMessageSource"/> backed by the Open Waters AIS stream
/// (<c>wss://ais.openwaters.io/v1/stream</c>). Each call to
/// <see cref="Subscribe"/> opens its own connection.
/// </summary>
/// <remarks>
/// <para>
/// Without a <see cref="OpenWatersOptions.Token"/> the driver connects
/// anonymously, within the limits the service states in the welcome frame of
/// each connection. Areas larger than the limit are shrunk about their centres
/// to fit, so a wide view gets the targets around its middle.
/// </para>
/// <para>
/// Each event carries the NMEA 0183 sentences of one AIS message, which the
/// driver decodes with <see cref="NmeaAisDecoder"/>, stamped with the time the
/// service received it. The service's data comes from several upstream
/// sources under their own licences; show <see cref="Attribution"/> wherever
/// the targets are shown.
/// </para>
/// </remarks>
public sealed class OpenWatersMessageSource : IAisMessageSource
{
    /// <summary>The credit the service asks to be shown with its data.</summary>
    public const string Attribution = "Open Waters AIS (https://openwaters.io/ais/)";

    private readonly OpenWatersOptions _options;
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
    public OpenWatersMessageSource(
        OpenWatersOptions options,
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
    }

    /// <inheritdoc />
    public AisSourceMetadata Metadata { get; } = new()
    {
        DisplayName = "Open Waters",
        Kind = DynamicSourceKind.Live,
        Description = $"AIS targets streamed live from {Attribution}.",
    };

    /// <inheritdoc />
    public IAisSubscription Subscribe(AisSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var subscription = new OpenWatersSubscription(
            _options,
            _transportFactory,
            request,
            _timeProvider,
            _loggerFactory.CreateLogger<OpenWatersSubscription>());
        return subscription;
    }
}
