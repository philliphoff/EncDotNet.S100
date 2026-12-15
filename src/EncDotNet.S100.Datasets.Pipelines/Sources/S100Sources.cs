using System.Diagnostics.CodeAnalysis;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Ais.Drivers.AisStreamIo;
using EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;
using EncDotNet.S100.DynamicSources.Ndbc;
using EncDotNet.S100.DynamicSources.Nmea;
using EncDotNet.S100.Nmea;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>The built-in <see cref="SourceRegistration"/>s.</summary>
public static class S100Sources
{
    /// <summary>The id of <see cref="NdbcObservations"/>.</summary>
    public const string NdbcObservationsId = "ndbc.realtime";

    /// <summary>The id of <see cref="NmeaWeather"/>.</summary>
    public const string NmeaWeatherId = "nmea.weather";

    /// <summary>The id of <see cref="AisStream"/>.</summary>
    public const string AisStreamId = "ais.aisstream";

    /// <summary>The id of <see cref="OpenWaters"/>.</summary>
    public const string OpenWatersId = "ais.openwaters";

    /// <summary>
    /// AIS targets from aisstream.io, or another service that speaks its
    /// protocol at <see cref="AisFeedOptions.Endpoint"/> (data source design
    /// note D9, slice 11a), subscribed for the area in view while the view is
    /// narrower than <see cref="AisFeedOptions.ActivationSpanDegrees"/>.
    /// aisstream.io needs an API key: <see cref="AisFeedOptions.ApiKey"/>, or
    /// the <c>ENCDOTNET_AIS_STREAM_KEY</c> environment variable. A host can
    /// wrap it, as SoundCharts does for pirate mode, with <see cref="CreateAisSource"/>.
    /// </summary>
    public static SourceRegistration AisStream { get; } = AisRegistration(new AisFeedOptions());

    /// <summary>
    /// <see cref="AisStream"/> with other default options, such as the key and
    /// threshold a host kept before its feeds had settings.
    /// </summary>
    /// <param name="defaults">The defaults.</param>
    public static SourceRegistration AisRegistration(AisFeedOptions defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        return new SourceRegistration
        {
            Id = AisStreamId,
            DisplayName = "AIS targets",
            Description = "Live vessel positions for the area in view from aisstream.io, which needs an API key, or another service that speaks its protocol.",
            Spec = SpecName.Ais,
            Group = SourceGroup.Vessels,
            // Targets report every few seconds to 3 minutes (ITU-R M.1371-5 §4.2.1).
            StaleAfter = TimeSpan.FromMinutes(5),
            Activation = AisActivation(defaults),
            ActivationFromOptions = options => AisActivation(options as AisFeedOptions ?? defaults),
            OptionsType = typeof(AisFeedOptions),
            DefaultOptions = defaults,
            Create = context => new DynamicSourceProcessor(
                CreateAisSource(context, context.GetOptions(defaults)),
                EncDotNet.S100.Portrayals.Application.VesselPortrayal.Ais,
                new SpecRef(SpecName.Ais, default),
                ownsSource: true,
                timeProvider: context.TimeProvider),
        };
    }

    /// <summary>
    /// The AIS source of <paramref name="options"/>, its subscription deferred
    /// until the host starts it and gives it an area.
    /// </summary>
    /// <param name="context">The host's context, for the key and loggers.</param>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentException"><see cref="AisFeedOptions.Endpoint"/> isn't a <c>ws://</c> or <c>wss://</c> address.</exception>
    /// <exception cref="InvalidOperationException">It's for aisstream.io, and there's no key.</exception>
    public static AisDynamicFeatureSource CreateAisSource(SourceCreationContext context, AisFeedOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        return new AisDynamicFeatureSource(
            id: "ais",
            messageSource: CreateAisStreamMessageSource(context, options),
            request: new AisSubscriptionRequest(),
            deferSubscription: true);
    }

    /// <summary>
    /// The driver of <paramref name="options"/>: aisstream.io, or the service
    /// at <see cref="AisFeedOptions.Endpoint"/>, with the key if there's one.
    /// </summary>
    /// <param name="context">The host's context, for the key and loggers.</param>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentException"><see cref="AisFeedOptions.Endpoint"/> isn't a <c>ws://</c> or <c>wss://</c> address.</exception>
    /// <exception cref="InvalidOperationException">It's for aisstream.io, and there's no key.</exception>
    public static AisStreamIoMessageSource CreateAisStreamMessageSource(SourceCreationContext context, AisFeedOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        var endpoint = AisFeedOptions.ParseEndpoint(options.Endpoint, nameof(options));
        var key = context.ResolveSecret(options.ApiKey, AisFeedOptions.KeyEnvironmentVariable);
        if (endpoint is null && key is null)
        {
            throw new InvalidOperationException(
                $"AIS targets from aisstream.io need an API key: set the {AisFeedOptions.KeyEnvironmentVariable} environment variable, or give the endpoint of another service.");
        }

        return new AisStreamIoMessageSource(
            new AisStreamIoOptions
            {
                ApiKey = key,
                Endpoint = endpoint ?? AisStreamIoOptions.DefaultEndpoint,
            },
            () => new ClientWebSocketTextTransport(),
            context.LoggerFactory);
    }

    /// <summary>
    /// Creates a tracking-backed <see cref="AggregatedAisFeatureSource"/>
    /// combining any configured built-in providers (aisstream.io and/or local
    /// NMEA 0183 <c>!AIVDM</c>/<c>!AIVDO</c>) with optional
    /// <paramref name="additionalProviders"/> (such as out-of-proc gRPC add-ins).
    /// </summary>
    /// <param name="context">The host's context, for secrets, time, and loggers.</param>
    /// <param name="options">The feed options.</param>
    /// <param name="additionalProviders">Optional extra AIS providers (for example add-ins).</param>
    /// <param name="deferSubscription">Whether subscriptions wait for <see cref="AggregatedAisFeatureSource.Start"/>.</param>
    /// <exception cref="InvalidOperationException">No AIS provider is configured.</exception>
    public static AggregatedAisFeatureSource CreateAggregatedAisSource(
        SourceCreationContext context,
        AisFeedOptions options,
        IEnumerable<AisProviderEntry>? additionalProviders = null,
        bool deferSubscription = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);

        var providers = new List<AisProviderEntry>();

        var nmeaSpec = !string.IsNullOrWhiteSpace(options.NmeaInput)
            ? options.NmeaInput.Trim()
            : Environment.GetEnvironmentVariable(AisFeedOptions.NmeaInputEnvironmentVariable) is { } envNmea && !string.IsNullOrWhiteSpace(envNmea)
                ? envNmea.Trim()
                : null;
        if (nmeaSpec is not null)
        {
            var lineSource = NmeaInput.Parse(nmeaSpec, context.TimeProvider)
                ?? throw new ArgumentException($"'{nmeaSpec}' isn't a valid NMEA AIS input: use udp, udp:PORT, udp://ADDRESS:PORT, tcp://HOST:PORT or a recording path.", nameof(options));
            providers.Add(new AisProviderEntry
            {
                ProviderId = "nmea-ais",
                MessageSource = new NmeaAisMessageSource(lineSource, timeProvider: context.TimeProvider, loggerFactory: context.LoggerFactory),
                Priority = 100,
            });
        }

        // aisstream.io needs a key; another service at its own endpoint may not.
        if (context.ResolveSecret(options.ApiKey, AisFeedOptions.KeyEnvironmentVariable) is not null
            || !string.IsNullOrWhiteSpace(options.Endpoint))
        {
            providers.Add(new AisProviderEntry
            {
                ProviderId = "aisstream.io",
                MessageSource = CreateAisStreamMessageSource(context, options),
                Priority = 50,
            });
        }

        if (additionalProviders is not null)
        {
            providers.AddRange(additionalProviders);
        }

        if (providers.Count == 0)
        {
            throw new InvalidOperationException(
                $"AIS targets need at least one provider: set the {AisFeedOptions.KeyEnvironmentVariable} API key, an endpoint, a local NMEA AIS input, or an AIS add-in.");
        }

        return new AggregatedAisFeatureSource(
            id: "ais",
            providers: providers,
            request: new AisSubscriptionRequest(),
            timeProvider: context.TimeProvider,
            deferSubscription: deferSubscription);
    }

    /// <summary>
    /// AIS targets from the Open Waters stream
    /// (<c>wss://ais.openwaters.io/v1/stream</c>) for the area in view, while
    /// the view is narrower than <see cref="OpenWatersFeedOptions.ActivationSpanDegrees"/>.
    /// It needs no token: without one it runs within the service's anonymous
    /// limits, and areas larger than they allow are shrunk about their centres.
    /// A token, <see cref="OpenWatersFeedOptions.Token"/> or the
    /// <c>ENCDOTNET_OPENWATERS_TOKEN</c> environment variable, raises them.
    /// </summary>
    public static SourceRegistration OpenWaters { get; } = new()
    {
        Id = OpenWatersId,
        DisplayName = "AIS targets (Open Waters)",
        Description = $"Live vessel positions for the area in view from {OpenWatersMessageSource.Attribution}. Needs no key.",
        Spec = SpecName.Ais,
        Group = SourceGroup.Vessels,
        // Targets report every few seconds to 3 minutes (ITU-R M.1371-5 §4.2.1).
        StaleAfter = TimeSpan.FromMinutes(5),
        Activation = OpenWatersActivation(new OpenWatersFeedOptions()),
        ActivationFromOptions = options => OpenWatersActivation(options as OpenWatersFeedOptions ?? new OpenWatersFeedOptions()),
        OptionsType = typeof(OpenWatersFeedOptions),
        DefaultOptions = new OpenWatersFeedOptions(),
        Create = context => new DynamicSourceProcessor(
            new AisDynamicFeatureSource(
                id: OpenWatersId,
                messageSource: CreateOpenWatersMessageSource(context, context.GetOptions(new OpenWatersFeedOptions())),
                request: new AisSubscriptionRequest(),
                deferSubscription: true),
            EncDotNet.S100.Portrayals.Application.VesselPortrayal.Ais,
            new SpecRef(SpecName.Ais, default),
            ownsSource: true,
            timeProvider: context.TimeProvider),
    };

    /// <summary>The Open Waters driver of <paramref name="options"/>, with the token if there's one.</summary>
    /// <param name="context">The host's context, for the token and loggers.</param>
    /// <param name="options">The options.</param>
    /// <exception cref="ArgumentException"><see cref="OpenWatersFeedOptions.Endpoint"/> isn't a <c>ws://</c> or <c>wss://</c> address.</exception>
    public static OpenWatersMessageSource CreateOpenWatersMessageSource(SourceCreationContext context, OpenWatersFeedOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        return new OpenWatersMessageSource(
            new OpenWatersOptions
            {
                Token = context.ResolveSecret(options.Token, OpenWatersFeedOptions.TokenEnvironmentVariable),
                Endpoint = AisFeedOptions.ParseEndpoint(options.Endpoint, nameof(options)) ?? OpenWatersOptions.DefaultEndpoint,
            },
            () => new ClientWebSocketTextTransport(),
            context.LoggerFactory);
    }

    private static SourceActivation OpenWatersActivation(OpenWatersFeedOptions options) =>
        options.ActivationSpanDegrees is > 0 and var span && double.IsFinite(span)
            ? SourceActivation.BelowViewportSpan(span)
            : SourceActivation.Always;

    private static SourceActivation AisActivation(AisFeedOptions options) =>
        options.ActivationSpanDegrees is > 0 and var span && double.IsFinite(span)
            ? SourceActivation.BelowViewportSpan(span)
            : SourceActivation.Always;

    /// <summary>
    /// The latest observations from NOAA NDBC buoys and C-MAN stations,
    /// fetched for the stations in view and polled every 10 minutes. Options:
    /// <see cref="NdbcObservationSourceOptions"/>.
    /// </summary>
    public static SourceRegistration NdbcObservations { get; } = new()
    {
        Id = NdbcObservationsId,
        DisplayName = "NDBC observations",
        Description = "Latest wind, wave and weather observations from NOAA NDBC buoys and C-MAN stations. Not for navigation.",
        Spec = SpecName.Ndbc,
        Group = SourceGroup.Observations,
        // Polled every 10 minutes, so three missed polls in a row is stale.
        StaleAfter = TimeSpan.FromMinutes(30),
        // The source fetches nothing wider than this (NdbcObservationSourceOptions.MaxViewportSpanDegrees).
        Activation = SourceActivation.BelowViewportSpan(25),
        OptionsType = typeof(NdbcObservationSourceOptions),
        DefaultOptions = new NdbcObservationSourceOptions(),
        Create = context =>
        {
            var options = context.GetOptions(new NdbcObservationSourceOptions());
            var http = context.CreateHttpClient();
            try
            {
                var source = new NdbcObservationSource(
                    http,
                    options,
                    context.TimeProvider,
                    context.LoggerFactory.CreateLogger<NdbcObservationSource>());
                return new DynamicSourceProcessor(
                    source,
                    NdbcStationPortrayal.Instance,
                    new SpecRef(SpecName.Ndbc, default),
                    ownsSource: true,
                    ownedResources: [http],
                    timeProvider: context.TimeProvider);
            }
            catch
            {
                http.Dispose();
                throw;
            }
        },
    };

    /// <summary>
    /// Wind, air and water temperature, pressure and humidity from the
    /// vessel's own instruments, read from an NMEA 0183 input. Options:
    /// <see cref="NmeaWeatherSourceSettings"/>, whose
    /// <see cref="NmeaWeatherSourceSettings.Input"/> is required.
    /// </summary>
    public static SourceRegistration NmeaWeather { get; } = CreateNmeaWeather();

    /// <summary>
    /// Creates the own-ship NMEA 0183 weather source registration, optionally
    /// sharing its underlying NMEA input through <paramref name="nmeaLineHub"/>
    /// so AIS, own-ship position, and weather share one connection when pointed
    /// at the same endpoint.
    /// </summary>
    /// <param name="nmeaLineHub">Optional shared NMEA 0183 line hub.</param>
    public static SourceRegistration CreateNmeaWeather(NmeaLineHub? nmeaLineHub = null) => new()
    {
        Id = NmeaWeatherId,
        DisplayName = "Own-ship weather (NMEA)",
        Description = "Wind, temperature, pressure and humidity from the vessel's own instruments over NMEA 0183.",
        Spec = SpecName.Nmea,
        Group = SourceGroup.OwnShipSensors,
        // Instruments send several sentences a second.
        StaleAfter = TimeSpan.FromMinutes(1),
        OptionsType = typeof(NmeaWeatherSourceSettings),
        Create = context =>
        {
            var settings = context.GetOptions(new NmeaWeatherSourceSettings());
            if (string.IsNullOrWhiteSpace(settings.Input))
                throw new ArgumentException("Own-ship weather needs an NMEA input.", nameof(context));
            var input = nmeaLineHub?.GetOrCreate(settings.Input)
                ?? NmeaInput.Parse(settings.Input, context.TimeProvider)
                ?? throw new ArgumentException($"'{settings.Input}' isn't an NMEA input: use udp, udp:PORT, udp://ADDRESS:PORT, tcp://HOST:PORT or a recording's path.", nameof(context));
            var source = new NmeaWeatherSource(
                input,
                settings.Source,
                context.TimeProvider,
                context.LoggerFactory.CreateLogger<NmeaWeatherSource>());
            return new DynamicSourceProcessor(
                source,
                OwnShipWeatherPortrayal.Instance,
                new SpecRef(SpecName.Nmea, default),
                ownsSource: true,
                timeProvider: context.TimeProvider);
        },
    };
}

/// <summary>The options of <see cref="S100Sources.NmeaWeather"/>.</summary>
public sealed record NmeaWeatherSourceSettings
{
    /// <summary>
    /// The NMEA input: <c>udp</c>, <c>udp:PORT</c>, <c>udp://ADDRESS:PORT</c>,
    /// <c>tcp://HOST:PORT</c>, or a recording's path, replayed in a loop
    /// (<see cref="NmeaInput.Parse"/>).
    /// </summary>
    [SourceOption("NMEA input", Required = true, Description = "udp, udp:PORT, udp://ADDRESS:PORT, tcp://HOST:PORT, or a recording's path.")]
    public string Input { get; init; } = "";

    /// <summary>The source's own options.</summary>
    public NmeaWeatherSourceOptions Source { get; init; } = new();
}

/// <summary>
/// The options of <see cref="S100Sources.AisStream"/> (data source design note
/// D8, D9): the aisstream.io key, an optional local NMEA AIS input, and the
/// widest view it runs in.
/// </summary>
public sealed record AisFeedOptions
{
    /// <summary>The environment variable that supplies the key ahead of a stored one.</summary>
    public const string KeyEnvironmentVariable = "ENCDOTNET_AIS_STREAM_KEY";

    /// <summary>The environment variable that supplies an optional local NMEA 0183 AIS input.</summary>
    public const string NmeaInputEnvironmentVariable = "ENCDOTNET_AIS_NMEA_INPUT";

    /// <summary>The default widest view, in degrees.</summary>
    public const double DefaultActivationSpanDegrees = 50;

    /// <summary>
    /// The API key, or a <c>sc-secret:</c> reference to it. aisstream.io needs
    /// one; a service at another <see cref="Endpoint"/> may not.
    /// </summary>
    [SourceOption("API key", Description = "aisstream.io needs a key. Another service may not.")]
    [Secret(EnvironmentVariable = KeyEnvironmentVariable)]
    public string? ApiKey { get; init; }

    /// <summary>
    /// The <c>ws://</c> or <c>wss://</c> address of a service that speaks the
    /// aisstream.io protocol, such as Open Waters'
    /// <c>wss://ais.openwaters.io/v0/stream</c>; empty for aisstream.io.
    /// </summary>
    [SourceOption("Endpoint", Description = "Address of a service that speaks the aisstream.io protocol, such as wss://ais.openwaters.io/v0/stream. Empty for aisstream.io.")]
    public string? Endpoint { get; init; }

    /// <summary>Optional local NMEA 0183 <c>!AIVDM</c>/<c>!AIVDO</c> input aggregated alongside other AIS feeds.</summary>
    [SourceOption("Local NMEA AIS input", Description = "Optional local receiver or replay: udp:PORT, tcp://HOST:PORT, or a recording path.")]
    public string? NmeaInput { get; init; }

    /// <summary>The widest view, in degrees of latitude and longitude, it runs in; 0 or less for any view.</summary>
    [SourceOption("Runs in views narrower than (degrees)", Description = "Wider views would subscribe to an ocean's worth of targets. 0 runs it in any view.")]
    public double ActivationSpanDegrees { get; init; } = DefaultActivationSpanDegrees;

    /// <summary>
    /// Reads an endpoint option: <see langword="null"/> when it's empty, or the
    /// <c>ws://</c> or <c>wss://</c> address it holds.
    /// </summary>
    /// <param name="endpoint">The option's text.</param>
    /// <param name="paramName">The parameter to name when it's not an address.</param>
    /// <exception cref="ArgumentException">It isn't a <c>ws://</c> or <c>wss://</c> address.</exception>
    public static Uri? ParseEndpoint(string? endpoint, string paramName)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
            return null;
        return TryParseEndpoint(endpoint, out var uri)
            ? uri
            : throw new ArgumentException($"'{endpoint}' isn't a ws:// or wss:// address.", paramName);
    }

    /// <summary>Whether <paramref name="endpoint"/> is a <c>ws://</c> or <c>wss://</c> address.</summary>
    /// <param name="endpoint">The text.</param>
    /// <param name="uri">The address, when it is one.</param>
    public static bool TryParseEndpoint(string? endpoint, [NotNullWhen(true)] out Uri? uri)
    {
        if (Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var parsed) && parsed.Scheme is "ws" or "wss")
        {
            uri = parsed;
            return true;
        }

        uri = null;
        return false;
    }
}

/// <summary>The options of <see cref="S100Sources.OpenWaters"/>: an optional token, the endpoint, and the widest view it runs in.</summary>
public sealed record OpenWatersFeedOptions
{
    /// <summary>The environment variable that supplies the token ahead of a stored one.</summary>
    public const string TokenEnvironmentVariable = "ENCDOTNET_OPENWATERS_TOKEN";

    /// <summary>
    /// The default widest view, in degrees: the anonymous stream takes 100
    /// square degrees, a 10° by 10° view.
    /// </summary>
    public const double DefaultActivationSpanDegrees = 10;

    /// <summary>An Open Waters token, or a <c>sc-secret:</c> reference to it; empty to connect anonymously.</summary>
    [SourceOption("Open Waters token", Description = "Optional. Without one the stream covers up to 100 square degrees; a free personal token from openwaters.io raises that.")]
    [Secret(EnvironmentVariable = TokenEnvironmentVariable)]
    public string? Token { get; init; }

    /// <summary>The <c>ws://</c> or <c>wss://</c> address of the stream; empty for <c>wss://ais.openwaters.io/v1/stream</c>.</summary>
    [SourceOption("Endpoint", Description = "Empty for wss://ais.openwaters.io/v1/stream.")]
    public string? Endpoint { get; init; }

    /// <summary>The widest view, in degrees of latitude and longitude, it runs in; 0 or less for any.</summary>
    [SourceOption("Runs in views narrower than (degrees)", Description = "Wider views are shrunk to the area the stream allows. 0 runs it in any view.")]
    public double ActivationSpanDegrees { get; init; } = DefaultActivationSpanDegrees;
}
