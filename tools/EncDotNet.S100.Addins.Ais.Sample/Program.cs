using System.Net;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core;

// SoundCharts starts an add-in with a socket. With --port, it's a remote endpoint
// on this computer instead, to add by its address (http://localhost:<port>).
// --port 0 listens on a free port of 127.0.0.1, and READY gives its address.
var port = int.TryParse(ArgumentAfter(args, "--port"), out var number) ? number : (int?)null;
var socketPath = ArgumentAfter(args, "--uds") ?? Environment.GetEnvironmentVariable(AddinCapabilities.UnixSocketEnvironmentVariable);
if (port is null && string.IsNullOrWhiteSpace(socketPath))
{
    Console.Error.WriteLine("Missing --uds <socketPath> or --port <number> argument, or S100_ADDIN_UDS_PATH environment variable.");
    return 1;
}

if (port is null && File.Exists(socketPath))
{
    File.Delete(socketPath);
}

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.WebHost.ConfigureKestrel(options =>
{
    if (port == 0)
    {
        // Kestrel picks a free port only on an explicit address, not on localhost.
        options.Listen(IPAddress.Loopback, 0, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
    }
    else if (port is { } tcp)
    {
        options.ListenLocalhost(tcp, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
    }
    else if (socketPath is not null)
    {
        options.ListenUnixSocket(socketPath, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
    }
});
builder.Services.AddGrpc();

var app = builder.Build();
app.MapGrpcService<SampleAddinHostService>();
app.MapGrpcService<SampleAisProviderService>();

// Exit cleanly when parent closes stdin (cross-platform orphan prevention).
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
_ = Task.Run(async () =>
{
    try
    {
        while (await Console.In.ReadLineAsync().ConfigureAwait(false) is not null)
        {
            // Keep reading until EOF.
        }
    }
    catch (IOException)
    {
        // Parent pipe closed.
    }

    lifetime.StopApplication();
});

await app.StartAsync().ConfigureAwait(false);
var address = port switch
{
    0 => app.Urls.First(),
    { } listening => $"http://localhost:{listening}",
    null => socketPath,
};
Console.Out.WriteLine($"{AddinCapabilities.ReadyPrefix} {address}");
await Console.Out.FlushAsync().ConfigureAwait(false);

await app.WaitForShutdownAsync().ConfigureAwait(false);
return 0;

static string? ArgumentAfter(string[] cliArgs, string name)
{
    for (var i = 0; i < cliArgs.Length - 1; i++)
    {
        if (string.Equals(cliArgs[i], name, StringComparison.Ordinal))
        {
            return cliArgs[i + 1];
        }
    }

    return null;
}

internal sealed class SampleAddinHostService(IHostApplicationLifetime lifetime) : AddinHost.AddinHostBase
{
    public override Task<AddinManifest> GetManifest(GetManifestRequest request, ServerCallContext context)
    {
        var manifest = new AddinManifest
        {
            Id = "sample.ais.simulator",
            DisplayName = "Sample Out-of-Proc AIS Simulator",
            Description = "Reference out-of-process gRPC AIS add-in streaming synthetic vessels over UDS.",
            Version = "1.0.0",
            ProtocolVersion = AddinCapabilities.CurrentProtocolVersion,
        };
        manifest.Capabilities.Add(AddinCapabilities.AisProviderV1);
        manifest.Options.Add(new OptionFieldSchema
        {
            Name = "IntervalMs",
            Label = "Update interval (ms)",
            Description = "Cadence between synthetic vessel batches.",
            Kind = OptionKind.Integer,
            Required = false,
        });
        manifest.Options.Add(new OptionFieldSchema
        {
            Name = "ApiToken",
            Label = "Optional token",
            Description = "Demonstrates host secret-store resolution.",
            Kind = OptionKind.Secret,
            Required = false,
            EnvironmentVariable = "SAMPLE_AIS_TOKEN",
        });
        manifest.DefaultOptions["IntervalMs"] = "200";
        return Task.FromResult(manifest);
    }

    public override Task<ValidateConfigResponse> ValidateConfig(ValidateConfigRequest request, ServerCallContext context)
    {
        var response = new ValidateConfigResponse { IsValid = true };
        if (request.Config.TryGetValue("IntervalMs", out var text)
            && (!int.TryParse(text, out var ms) || ms < 10))
        {
            response.IsValid = false;
            response.Errors.Add("IntervalMs must be an integer >= 10.");
        }

        return Task.FromResult(response);
    }

    public override Task<HealthStatus> CheckHealth(CheckHealthRequest request, ServerCallContext context) =>
        Task.FromResult(new HealthStatus
        {
            Status = ServingStatus.Serving,
            Message = "OK",
        });

    public override Task<ShutdownResponse> Shutdown(ShutdownRequest request, ServerCallContext context)
    {
        lifetime.StopApplication();
        return Task.FromResult(new ShutdownResponse());
    }
}

internal sealed class SampleAisProviderService(IHostApplicationLifetime lifetime) : AisProvider.AisProviderBase
{
    public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context) =>
        Task.FromResult(new AisProviderCapabilities
        {
            SupportsAreaFilter = true,
            SupportsLiveAreaUpdate = true,
            SupportsMmsiFilter = true,
            SupportsTargetLost = true,
            MaxViewportSpanDegrees = 0,
        });

    public override async Task Stream(
        IAsyncStreamReader<AisClientCommand> requestStream,
        IServerStreamWriter<AisServerBatch> responseStream,
        ServerCallContext context)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            context.CancellationToken,
            lifetime.ApplicationStopping);
        var ct = linkedCts.Token;
        if (!await requestStream.MoveNext(ct).ConfigureAwait(false)
            || requestStream.Current.CommandCase != AisClientCommand.CommandOneofCase.Subscribe)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "First command must be Subscribe."));
        }

        var subscribe = requestStream.Current.Subscribe;
        var intervalMs = subscribe.Config.TryGetValue("IntervalMs", out var msText) && int.TryParse(msText, out var parsed) && parsed >= 10
            ? parsed
            : 200;

        var currentAreas = AreasOf(subscribe.Areas, subscribe.Area);
        var areaGate = new Lock();
        var mmsiFilter = subscribe.Mmsis.Count > 0 ? new HashSet<uint>(subscribe.Mmsis) : null;

        // Read live area updates concurrently while streaming batches.
        var readerTask = Task.Run(async () =>
        {
            try
            {
                while (await requestStream.MoveNext(ct).ConfigureAwait(false))
                {
                    if (requestStream.Current.CommandCase == AisClientCommand.CommandOneofCase.UpdateArea)
                    {
                        lock (areaGate)
                        {
                            var update = requestStream.Current.UpdateArea;
                            currentAreas = AreasOf(update.Areas, update.Area);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stream ended.
            }
        }, ct);

        try
        {
            var tick = 0;
            while (!ct.IsCancellationRequested)
            {
                var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var batch = new AisServerBatch
                {
                    Status = new AisStreamStatusProto
                    {
                        State = AisStreamState.Streaming,
                        Message = "Streaming synthetic Puget Sound targets.",
                    },
                };

                IReadOnlyList<GeoBoundingBox> areas;
                lock (areaGate)
                {
                    areas = currentAreas;
                }

                // Vessel 1 in Puget Sound (47.60, -122.40) moving north.
                var lat1 = 47.60 + tick * 0.0005;
                var lon1 = -122.40;
                // Vessel 2 in San Francisco Bay (37.80, -122.42) moving east — lets tests verify UpdateArea filtering!
                var lat2 = 37.80;
                var lon2 = -122.42 + tick * 0.0005;

                if (subscribe.IncludeStatic && tick == 0)
                {
                    if (mmsiFilter is null || mmsiFilter.Contains(366900001u))
                    {
                        batch.StaticData.Add(new AisStaticVoyageDataProto
                        {
                            Mmsi = 366900001u,
                            TimestampUnixMs = nowMs,
                            VesselName = "PUGET SOUND SAMPLE",
                            CallSign = "WDF0001",
                            ShipType = 60,
                            Destination = "BAINBRIDGE",
                            Dimensions = new AisDimensionsProto { LengthMetres = 110, BeamMetres = 26, BowOffsetMetres = 55, PortOffsetMetres = 13 },
                        });
                    }
                }

                if (subscribe.IncludePositions)
                {
                    if ((mmsiFilter is null || mmsiFilter.Contains(366900001u)) && InAreas(areas, lat1, lon1))
                    {
                        batch.Positions.Add(new AisPositionReportProto
                        {
                            Mmsi = 366900001u,
                            TimestampUnixMs = nowMs,
                            Latitude = lat1,
                            Longitude = lon1,
                            CourseOverGroundDeg = 0.0,
                            HeadingDeg = 0.0,
                            SpeedOverGroundKnots = 12.0,
                            NavigationStatus = 0,
                        });
                    }

                    if ((mmsiFilter is null || mmsiFilter.Contains(366900002u)) && InAreas(areas, lat2, lon2))
                    {
                        batch.Positions.Add(new AisPositionReportProto
                        {
                            Mmsi = 366900002u,
                            TimestampUnixMs = nowMs,
                            Latitude = lat2,
                            Longitude = lon2,
                            CourseOverGroundDeg = 90.0,
                            HeadingDeg = 90.0,
                            SpeedOverGroundKnots = 10.0,
                            NavigationStatus = 0,
                        });
                    }
                }

                await responseStream.WriteAsync(batch, ct).ConfigureAwait(false);
                tick++;
                await Task.Delay(intervalMs, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                await readerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
        }
    }

    // A host that predates areas sends only area; neither is everywhere.
    private static IReadOnlyList<GeoBoundingBox> AreasOf(IReadOnlyCollection<GeoBoundingBox> areas, GeoBoundingBox? area) =>
        areas.Count > 0 ? [.. areas] : area is null ? [] : [area];

    private static bool InAreas(IReadOnlyList<GeoBoundingBox> areas, double lat, double lon) =>
        areas.Count == 0
        || areas.Any(area =>
            lat >= area.SouthLatitude && lat <= area.NorthLatitude
            && lon >= area.WestLongitude && lon <= area.EastLongitude);
}
