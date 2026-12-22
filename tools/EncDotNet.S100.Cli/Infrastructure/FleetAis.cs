using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Nmea;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// The AIS sources a fleet is followed with: an online feed is asked only for
/// the fleet's MMSIs, wherever they are; a receiver or a recording gives
/// everything it hears.
/// </summary>
internal static class FleetAis
{
    /// <summary>The provider id of a receiver or a recording; a second one adds a number.</summary>
    public const string ReceiverId = "nmea";

    /// <summary>What <c>--source</c> takes, for a message.</summary>
    public const string Hint = "use ais.openwaters, ais.aisstream (needs the " + AisFeedOptions.KeyEnvironmentVariable
        + " environment variable), or ais.aisstream:NmeaInput=udp:10110 for a receiver or an NMEA recording's path";

    /// <summary>Builds the source, not yet started, or says why not.</summary>
    /// <param name="sources">The <c>--source</c> arguments; at least one.</param>
    /// <param name="problem">Why it couldn't be built.</param>
    /// <param name="loggerFactory">The loggers, or <see langword="null"/>.</param>
    public static AggregatedAisFeatureSource? TryCreate(IReadOnlyList<string> sources, out string? problem, ILoggerFactory? loggerFactory = null)
    {
        var registry = SourceRegistry.CreateDefault();
        var providers = new List<AisProviderEntry>();
        foreach (var text in sources)
        {
            if (SourceArgument.TryParse(text, out problem) is not { } source)
                return null;
            if (source.Id is not (S100Sources.AisStreamId or S100Sources.OpenWatersId))
            {
                problem = $"--source {text}: not an AIS source; {Hint}.";
                return null;
            }

            if (!LiveSourceFactory.TryBuildOptions(registry, source.Id, source.Options, Environment.GetEnvironmentVariable, out _, out var options, out var refused))
            {
                problem = $"--source {text}: {refused!.Reason}.";
                return null;
            }

            try
            {
                var context = HeadlessSources.Context(options, loggerFactory);
                if (options is OpenWatersFeedOptions openWaters)
                    Add(source.Id, S100Sources.CreateOpenWatersMessageSource(context, openWaters), AisAreaUse.Required, 50);
                else if (options is AisFeedOptions ais)
                    AddAisStream(source.Id, context, ais);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                problem = $"--source {text}: {ex.Message}";
                return null;
            }
        }

        problem = null;
        return new AggregatedAisFeatureSource("ais", providers, deferSubscription: true);

        void AddAisStream(string id, SourceCreationContext context, AisFeedOptions ais)
        {
            var hasInput = !string.IsNullOrWhiteSpace(ais.NmeaInput);
            if (ais.NmeaInput is { } input && hasInput)
            {
                if (LooksLikeFile(input) && !File.Exists(input))
                    throw new ArgumentException($"NMEA recording not found: {input}");
                var lines = NmeaInput.Parse(input, context.TimeProvider)
                    ?? throw new ArgumentException($"'{input}' isn't an NMEA input: use udp, udp:PORT, udp://ADDRESS:PORT, tcp://HOST:PORT or a recording's path.");
                Add(ReceiverId, new NmeaAisMessageSource(lines, timeProvider: context.TimeProvider, loggerFactory: context.LoggerFactory), AisAreaUse.Ignore, 100);
            }

            // With a receiver alone, a key in the environment doesn't also start the online feed.
            if (!hasInput || !string.IsNullOrWhiteSpace(ais.Endpoint))
                Add(id, S100Sources.CreateAisStreamMessageSource(context, ais), AisAreaUse.Required, 50);
        }

        void Add(string id, IAisMessageSource source, AisAreaUse areaUse, int priority)
        {
            var unique = id;
            for (var n = 2; providers.Any(p => p.ProviderId == unique); n++)
                unique = $"{id}-{n}";
            providers.Add(new AisProviderEntry { ProviderId = unique, MessageSource = source, AreaUse = areaUse, Priority = priority });
        }
    }

    private static bool LooksLikeFile(string input) =>
        !input.Contains("://", StringComparison.Ordinal)
        && !input.Trim().StartsWith("udp", StringComparison.OrdinalIgnoreCase);
}
