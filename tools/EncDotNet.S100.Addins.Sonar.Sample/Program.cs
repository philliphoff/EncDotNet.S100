using System.Globalization;
using System.Net;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core;

// A sonar add-in with no sonar: it makes up a flat seabed with a shoal ahead.
// SoundCharts starts an add-in with a socket. With --port, it's a remote endpoint
// on this computer instead, to add by its address (http://localhost:<port>);
// --port 0 takes a free port, and READY gives the address.
// The tests also use --as-live, --motion-compensated, --motion and --fail.
var port = int.TryParse(ArgumentAfter("--port"), CultureInfo.InvariantCulture, out var number) ? number : (int?)null;
var socketPath = ArgumentAfter("--uds") ?? Environment.GetEnvironmentVariable(AddinCapabilities.UnixSocketEnvironmentVariable);
if (port is null && string.IsNullOrWhiteSpace(socketPath))
{
    Console.Error.WriteLine($"Use --uds <path> or --port <number>, or set {AddinCapabilities.UnixSocketEnvironmentVariable}.");
    return 1;
}

var builder = WebApplication.CreateSlimBuilder(args);

// Standard output is for READY only.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.WebHost.ConfigureKestrel(options =>
{
    if (port is { } tcp)
    {
        options.Listen(IPAddress.Loopback, tcp, static listen => listen.Protocols = HttpProtocols.Http2);
    }
    else if (socketPath is not null)
    {
        File.Delete(socketPath);
        options.ListenUnixSocket(socketPath, static listen => listen.Protocols = HttpProtocols.Http2);
    }
});
builder.Services.AddSingleton(new SampleSonar(
    IsSimulated: !args.Contains("--as-live"),
    IsMotionCompensated: args.Contains("--motion-compensated"),
    SendsMotion: args.Contains("--motion"),
    Fails: args.Contains("--fail")));
builder.Services.AddGrpc();

var app = builder.Build();
app.MapGrpcService<SampleAddinHostService>();
app.MapGrpcService<SampleSonarProviderService>();

// SoundCharts keeps standard input open for as long as it wants the add-in.
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
if (port is null)
{
    _ = Task.Run(async () =>
    {
        while (await Console.In.ReadLineAsync().ConfigureAwait(false) is not null)
        {
        }

        lifetime.StopApplication();
    });
}

await app.StartAsync().ConfigureAwait(false);
await Console.Out.WriteLineAsync($"{AddinCapabilities.ReadyPrefix} {(port is null ? socketPath : app.Urls.First())}").ConfigureAwait(false);
await Console.Out.FlushAsync().ConfigureAwait(false);
await app.WaitForShutdownAsync().ConfigureAwait(false);
return 0;

string? ArgumentAfter(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

internal sealed record SampleSonar(bool IsSimulated, bool IsMotionCompensated, bool SendsMotion, bool Fails);

internal sealed class SampleAddinHostService(IHostApplicationLifetime lifetime) : AddinHost.AddinHostBase
{
    public override Task<AddinManifest> GetManifest(GetManifestRequest request, ServerCallContext context)
    {
        // As in addin.json, for a host that reaches the add-in by its address.
        var manifest = new AddinManifest
        {
            Id = "sample.sonar.seabed",
            DisplayName = "Sample sonar",
            Description = "Sends a made-up seabed with a shoal on it, to show how a sonar add-in works.",
            Version = "1.0.0",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        manifest.Capabilities.Add(AddinCapabilities.SonarProviderV1);
        manifest.Options.Add(new OptionFieldSchema
        {
            Name = "DepthMetres",
            Label = "Depth below the transducer (m)",
            Description = "The depth of the made-up seabed.",
            Kind = OptionKind.Number,
        });
        manifest.Options.Add(new OptionFieldSchema { Name = "IntervalMs", Label = "Time between pings (ms)", Kind = OptionKind.Integer });
        manifest.DefaultOptions["DepthMetres"] = "12";
        manifest.DefaultOptions["IntervalMs"] = "500";
        return Task.FromResult(manifest);
    }

    public override Task<ValidateConfigResponse> ValidateConfig(ValidateConfigRequest request, ServerCallContext context) =>
        Task.FromResult(new ValidateConfigResponse { IsValid = true });

    public override Task<HealthStatus> CheckHealth(CheckHealthRequest request, ServerCallContext context) =>
        Task.FromResult(new HealthStatus { Status = ServingStatus.Serving, Message = "OK" });

    public override Task<ShutdownResponse> Shutdown(ShutdownRequest request, ServerCallContext context)
    {
        lifetime.StopApplication();
        return Task.FromResult(new ShutdownResponse());
    }
}

internal sealed class SampleSonarProviderService(IHostApplicationLifetime lifetime, SampleSonar sonar) : SonarProvider.SonarProviderBase
{
    private const float Range = 120;
    private const float Sector = 90;
    private const float ShoalAhead = 80;
    private const float ShoalRadius = 12;

    public override Task<SonarProviderCapabilities> GetCapabilities(GetSonarCapabilitiesRequest request, ServerCallContext context) =>
        Task.FromResult(new SonarProviderCapabilities
        {
            Model = "Sample sonar",
            IsSimulated = sonar.IsSimulated,
            IsMotionCompensated = sonar.IsMotionCompensated,
        });

    public override async Task Stream(SonarSubscribeRequest request, IServerStreamWriter<SonarServerEvent> responseStream, ServerCallContext context)
    {
        var depth = float.TryParse(request.Config.GetValueOrDefault("DepthMetres"), CultureInfo.InvariantCulture, out var d) && d > 0 ? d : 12;
        var interval = int.TryParse(request.Config.GetValueOrDefault("IntervalMs"), CultureInfo.InvariantCulture, out var ms) && ms >= 10 ? ms : 500;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, lifetime.ApplicationStopping);
        try
        {
            await responseStream.WriteAsync(
                new SonarServerEvent
                {
                    Status = sonar.Fails
                        ? new SonarStreamStatusProto { State = SonarStreamState.Error, Message = "The sonar is switched off." }
                        : new SonarStreamStatusProto { State = SonarStreamState.Streaming },
                },
                stop.Token).ConfigureAwait(false);
            while (true)
            {
                if (!sonar.Fails)
                {
                    await responseStream.WriteAsync(new SonarServerEvent { Pings = { Ping(depth) } }, stop.Token).ConfigureAwait(false);
                }

                await Task.Delay(interval, stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // SoundCharts has had enough, or is closing.
        }
    }

    private SonarPingProto Ping(float depth)
    {
        var ping = new SonarPingProto
        {
            TimestampUnixUs = (DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond,
            MaxRangeMetres = Range,
            SectorWidthDeg = Sector,
        };
        for (var bearing = -Sector / 2; bearing <= Sector / 2; bearing += 2)
        {
            var (sin, cos) = MathF.SinCos(bearing * MathF.PI / 180);
            for (var distance = 5f; distance <= Range; distance += 2.5f)
            {
                var (forward, starboard) = (distance * cos, distance * sin);
                var fromShoal = MathF.Sqrt(((forward - ShoalAhead) * (forward - ShoalAhead)) + (starboard * starboard));
                ping.ForwardMetres.Add(forward);
                ping.StarboardMetres.Add(starboard);
                ping.DepthMetres.Add(fromShoal <= ShoalRadius ? depth / 2 : depth);
            }
        }

        if (sonar.SendsMotion)
        {
            ping.Motion = new SonarMotionProto { PitchDeg = 2, RollDeg = -3, HeaveMetres = 0.4 };
        }

        return ping;
    }
}
