using System.ComponentModel;
using System.Globalization;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Protocol.Fleet.V1;
using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 addin probe</c> connects to an add-in, a local folder or a remote
/// address, subscribes to one capability with the given options and writes each
/// message that arrives to standard output as a line of JSON.
/// </summary>
internal sealed class AddinProbeCommand : AsyncCommand<AddinProbeCommand.Settings>
{
    internal sealed class Settings : CliSettings
    {
        [CommandArgument(0, "<TARGET>")]
        [Description("An add-in folder (one with an addin.json, or a folder of add-in folders), or a running add-in's address, such as http://127.0.0.1:5000.")]
        public string Target { get; init; } = string.Empty;

        [CommandOption("--capability <CAPABILITY>")]
        [Description("The capability to subscribe to: ais, position, sonar, alerts, fleet or a full identifier such as fleet.provider.v1. Needed only when the add-in offers more than one.")]
        public string? Capability { get; init; }

        [CommandOption("--id <ID>")]
        [Description("The add-in to start, when the folder holds more than one.")]
        public string? Id { get; init; }

        [CommandOption("--option <NAME=VALUE>")]
        [Description("An option to send with the subscription, as SoundCharts sends the add-in's settings. May be specified multiple times.")]
        public string[] Options { get; init; } = [];

        [CommandOption("--bbox <BBOX>")]
        [Description("AIS only: ask for positions in this WGS-84 box, minLon,minLat,maxLon,maxLat; a minLon greater than maxLon crosses the antimeridian. Without it, positions anywhere.")]
        public string? BoundingBox { get; init; }

        [CommandOption("--count <N>")]
        [Description("Stop after this many messages (default 5).")]
        public int Count { get; init; } = 5;

        [CommandOption("--timeout <SECONDS>")]
        [Description("Stop after this many seconds in all, starting the add-in included (default 30).")]
        public int TimeoutSeconds { get; init; } = 30;

        public override ValidationResult Validate()
        {
            if (Count < 1)
                return ValidationResult.Error("--count must be at least 1.");
            if (TimeoutSeconds < 1)
                return ValidationResult.Error("--timeout must be at least 1.");
            if (BoundingBox is not null && !TryParseBoundingBox(BoundingBox, out _))
                return ValidationResult.Error("--bbox must be minLon,minLat,maxLon,maxLat, with each longitude from -180 to 180, each latitude from -90 to 90 and the minimum latitude below the maximum.");
            foreach (var option in Options)
            {
                if (!TryParseOption(option, out _, out _))
                    return ValidationResult.Error($"--option '{option}' must be NAME=VALUE.");
            }

            return ValidationResult.Success();
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));

        var config = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in settings.Options)
        {
            TryParseOption(option, out var name, out var value);
            config[name] = value;
        }

        if (Uri.TryCreate(settings.Target, UriKind.Absolute, out var address) && address.Scheme is "http" or "https")
        {
            if (!AddinChannelFactory.IsAllowedRemoteAddress(address))
            {
                Console.Error.WriteLine($"Error: {address} must use https, unless it's on this computer.");
                return 2;
            }

            using var channel = AddinChannelFactory.CreateRemoteChannel(address);
            AddinManifest manifest;
            try
            {
                manifest = await new AddinHost.AddinHostClient(channel)
                    .GetManifestAsync(new GetManifestRequest(), cancellationToken: deadline.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is RpcException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                Console.Error.WriteLine($"Error: {address} didn't answer: {(deadline.IsCancellationRequested ? "it took too long." : ex.Message)}");
                return AddinValidateCommand.AddinFailedExitCode;
            }

            return await ProbeAsync(channel, manifest, settings, config, deadline.Token, cancellationToken).ConfigureAwait(false);
        }

        if (!Directory.Exists(settings.Target))
        {
            Console.Error.WriteLine($"Error: '{settings.Target}' is neither a folder nor an http or https address.");
            return 2;
        }

        var found = AddinRunner.Discover(settings.Target).Where(d => d.IsValid).ToList();
        var chosen = settings.Id is null
            ? found
            : found.Where(d => string.Equals(d.Manifest?.Id, settings.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        if (chosen.Count != 1 || chosen[0].Manifest is not { } file)
        {
            Console.Error.WriteLine(chosen.Count == 0
                ? $"Error: there's no valid addin.json{(settings.Id is null ? string.Empty : $" with id '{settings.Id}'")} in '{settings.Target}'. Run s100 addin validate to see why."
                : $"Error: '{settings.Target}' holds {chosen.Count} add-ins; choose one with --id: {string.Join(", ", chosen.Select(d => d.Manifest?.Id))}.");
            return 2;
        }

        var start = await AddinRunner.StartAsync(file, TimeSpan.FromSeconds(settings.TimeoutSeconds), deadline.Token).ConfigureAwait(false);
        if (start is not { Host: { Channel: { } hostChannel } host, Runtime: { } runtime })
        {
            Console.Error.WriteLine($"Error: {start.Error ?? "the add-in didn't start."}");
            return AddinValidateCommand.AddinFailedExitCode;
        }

        await using (host.ConfigureAwait(false))
            return await ProbeAsync(hostChannel, runtime, settings, config, deadline.Token, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ProbeAsync(
        GrpcChannel channel,
        AddinManifest manifest,
        Settings settings,
        Dictionary<string, string> config,
        CancellationToken deadline,
        CancellationToken cancellationToken)
    {
        if (!TryChooseCapability(manifest, settings.Capability, out var capability, out var problem))
        {
            Console.Error.WriteLine($"Error: {problem}");
            return 2;
        }

        Console.Error.WriteLine($"{manifest.Id} {manifest.Version}: {capability}");
        var received = 0;
        try
        {
            var messages = capability switch
            {
                AddinCapabilities.AisProviderV1 => ReadAisAsync(channel, config, settings.BoundingBox, deadline),
                AddinCapabilities.PositionProviderV1 => ReadPositionAsync(channel, config, deadline),
                AddinCapabilities.AlertsProviderV1 => ReadAlertsAsync(channel, config, deadline),
                AddinCapabilities.FleetProviderV1 => ReadFleetAsync(channel, config, deadline),
                _ => ReadSonarAsync(channel, config, deadline),
            };
            await foreach (var message in messages.ConfigureAwait(false))
            {
                Console.Out.WriteLine(JsonFormatter.Default.Format(message));
                if (++received >= settings.Count)
                    break;
            }
        }
        catch (Exception ex) when (ex is RpcException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            if (!deadline.IsCancellationRequested)
            {
                Console.Error.WriteLine($"Error: {(ex is RpcException { Status.Detail: { Length: > 0 } detail } ? detail : ex.Message)}");
                return AddinValidateCommand.AddinFailedExitCode;
            }
        }

        if (received == 0)
        {
            Console.Error.WriteLine($"Error: nothing arrived within {settings.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)} s.");
            return AddinValidateCommand.AddinFailedExitCode;
        }

        Console.Error.WriteLine($"{received.ToString(CultureInfo.InvariantCulture)} message(s).");
        return 0;
    }

    private static async IAsyncEnumerable<IMessage> ReadAisAsync(
        GrpcChannel channel,
        Dictionary<string, string> config,
        string? boundingBox,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = new AisProvider.AisProviderClient(channel);
        WriteCapabilities(await client.GetCapabilitiesAsync(new GetAisCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false));
        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new AisSubscribeCommand { IncludePositions = true, IncludeStatic = true };
        subscribe.Config.Add(config);
        if (boundingBox is not null && TryParseBoundingBox(boundingBox, out var box))
        {
            // A box that crosses the antimeridian is sent as two (AisSubscribeCommand.areas).
            if (box.WestLongitude <= box.EastLongitude)
            {
                subscribe.Areas.Add(box);
            }
            else
            {
                subscribe.Areas.Add(new GeoBoundingBox { WestLongitude = box.WestLongitude, SouthLatitude = box.SouthLatitude, EastLongitude = 180, NorthLatitude = box.NorthLatitude });
                subscribe.Areas.Add(new GeoBoundingBox { WestLongitude = -180, SouthLatitude = box.SouthLatitude, EastLongitude = box.EastLongitude, NorthLatitude = box.NorthLatitude });
            }

            subscribe.Area = subscribe.Areas.Count == 1
                ? box
                : new GeoBoundingBox { WestLongitude = -180, SouthLatitude = box.SouthLatitude, EastLongitude = 180, NorthLatitude = box.NorthLatitude };
        }

        await call.RequestStream.WriteAsync(new AisClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);
        await foreach (var batch in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return batch;
    }

    private static async IAsyncEnumerable<IMessage> ReadPositionAsync(
        GrpcChannel channel,
        Dictionary<string, string> config,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = new PositionProvider.PositionProviderClient(channel);
        WriteCapabilities(await client.GetCapabilitiesAsync(new GetPositionCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false));
        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new PositionSubscribeCommand();
        subscribe.Config.Add(config);
        await call.RequestStream.WriteAsync(new PositionClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);
        await foreach (var message in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return message;
    }

    private static async IAsyncEnumerable<IMessage> ReadSonarAsync(
        GrpcChannel channel,
        Dictionary<string, string> config,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = new SonarProvider.SonarProviderClient(channel);
        WriteCapabilities(await client.GetCapabilitiesAsync(new GetSonarCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false));
        var request = new SonarSubscribeRequest();
        request.Config.Add(config);
        using var call = client.Stream(request, cancellationToken: cancellationToken);
        await foreach (var message in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return message;
    }

    private static async IAsyncEnumerable<IMessage> ReadAlertsAsync(
        GrpcChannel channel,
        Dictionary<string, string> config,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Alerts are only read: probe acknowledges none.
        var client = new AlertsProvider.AlertsProviderClient(channel);
        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new AlertsSubscribeCommand();
        subscribe.Config.Add(config);
        await call.RequestStream.WriteAsync(new AlertsClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);
        await foreach (var message in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return message;
    }

    private static async IAsyncEnumerable<IMessage> ReadFleetAsync(
        GrpcChannel channel,
        Dictionary<string, string> config,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = new FleetProvider.FleetProviderClient(channel);
        WriteCapabilities(await client.GetCapabilitiesAsync(new GetFleetCapabilitiesRequest(), cancellationToken: cancellationToken).ConfigureAwait(false));
        using var call = client.Stream(cancellationToken: cancellationToken);
        var subscribe = new FleetSubscribeRequest();
        subscribe.Config.Add(config);
        await call.RequestStream.WriteAsync(new FleetClientCommand { Subscribe = subscribe }, cancellationToken).ConfigureAwait(false);
        await foreach (var message in call.ResponseStream.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return message;
    }

    private static void WriteCapabilities(IMessage capabilities) =>
        Console.Error.WriteLine($"Capabilities: {JsonFormatter.Default.Format(capabilities)}");

    /// <summary>
    /// The capability to probe: <paramref name="requested"/>, by its short name
    /// or identifier, or the add-in's only one.
    /// </summary>
    internal static bool TryChooseCapability(AddinManifest manifest, string? requested, out string capability, out string problem)
    {
        string[] probed =
        [
            AddinCapabilities.AisProviderV1,
            AddinCapabilities.PositionProviderV1,
            AddinCapabilities.SonarProviderV1,
            AddinCapabilities.AlertsProviderV1,
            AddinCapabilities.FleetProviderV1,
        ];
        var offered = manifest.Capabilities.Where(c => probed.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        capability = string.Empty;
        problem = string.Empty;
        if (requested is not null)
        {
            var wanted = requested.Trim().ToLowerInvariant() switch
            {
                "ais" => AddinCapabilities.AisProviderV1,
                "position" => AddinCapabilities.PositionProviderV1,
                "sonar" => AddinCapabilities.SonarProviderV1,
                "alerts" => AddinCapabilities.AlertsProviderV1,
                "fleet" => AddinCapabilities.FleetProviderV1,
                var other => other,
            };
            if (!probed.Contains(wanted, StringComparer.Ordinal))
            {
                problem = $"--capability '{requested}' isn't one probe can read; use ais, position, sonar, alerts or fleet.";
                return false;
            }

            if (!offered.Contains(wanted, StringComparer.OrdinalIgnoreCase))
            {
                problem = $"{manifest.Id} doesn't offer {wanted}; it offers {Describe(manifest.Capabilities)}.";
                return false;
            }

            capability = wanted;
            return true;
        }

        if (offered.Count == 1)
        {
            capability = offered[0].ToLowerInvariant();
            return true;
        }

        problem = offered.Count == 0
            ? $"{manifest.Id} offers no capability probe can read; it offers {Describe(manifest.Capabilities)}."
            : $"{manifest.Id} offers {Describe(offered)}; choose one with --capability.";
        return false;

        static string Describe(IEnumerable<string> capabilities) =>
            capabilities.Any() ? string.Join(", ", capabilities) : "none";
    }

    internal static bool TryParseOption(string option, out string name, out string value)
    {
        var equals = option.IndexOf('=', StringComparison.Ordinal);
        name = equals > 0 ? option[..equals].Trim() : string.Empty;
        value = equals > 0 ? option[(equals + 1)..] : string.Empty;
        return name.Length > 0;
    }

    internal static bool TryParseBoundingBox(string text, out GeoBoundingBox box)
    {
        box = new GeoBoundingBox();
        var parts = text.Split(',');
        if (parts.Length != 4)
            return false;
        var values = new double[4];
        for (var i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                return false;
        }

        var (west, south, east, north) = (values[0], values[1], values[2], values[3]);
        if (west is < -180 or > 180 || east is < -180 or > 180 || south is < -90 or > 90 || north is < -90 or > 90 || south >= north)
            return false;
        box = new GeoBoundingBox { WestLongitude = west, SouthLatitude = south, EastLongitude = east, NorthLatitude = north };
        return true;
    }
}
