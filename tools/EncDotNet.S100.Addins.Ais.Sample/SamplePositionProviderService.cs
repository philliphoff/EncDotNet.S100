using EncDotNet.S100.Addins.Protocol.Position.V1;
using EncDotNet.S100.Addins.Sdk;
using Grpc.Core;
using Microsoft.Extensions.Hosting;

internal sealed class SamplePositionProviderService(
    IHostApplicationLifetime lifetime,
    SampleCapabilitiesOptions options,
    AddinOptionsBinder<SampleOptions> optionsBinder) : PositionProvider.PositionProviderBase
{
    public override Task<PositionProviderCapabilities> GetCapabilities(
        GetPositionCapabilitiesRequest request,
        ServerCallContext context) =>
        Task.FromResult(new PositionProviderCapabilities
        {
            ProvidesPosition = true,
            ProvidesHeading = true,
            SupportsOneShotQuery = !options.DisableUnaryPosition,
            ProvidesAccuracy = true,
            ProvidesSatellites = true,
            SupportsRateControl = true,
            MaxUpdateRateHz = 20.0,
        });

    public override Task<GetCurrentPositionResponse> GetCurrentPosition(
        GetCurrentPositionRequest request,
        ServerCallContext context)
    {
        if (options.DisableUnaryPosition)
        {
            throw new RpcException(new Status(StatusCode.Unimplemented, "One-shot query disabled."));
        }

        return Task.FromResult(new GetCurrentPositionResponse
        {
            Fix = BuildFix(0),
            Status = new PositionStreamStatusProto
            {
                State = PositionStreamState.Streaming,
                Message = "Synthetic one-shot fix.",
            },
        });
    }

    public override async Task Stream(
        IAsyncStreamReader<PositionClientCommand> requestStream,
        IServerStreamWriter<PositionServerEvent> responseStream,
        ServerCallContext context)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            context.CancellationToken,
            lifetime.ApplicationStopping);
        var ct = linked.Token;

        var intervalMs = 50;
        if (!await requestStream.MoveNext(ct).ConfigureAwait(false))
        {
            return;
        }

        if (requestStream.Current.CommandCase == PositionClientCommand.CommandOneofCase.Subscribe)
        {
            var sub = requestStream.Current.Subscribe;
            var sampleOptions = optionsBinder.BindOrThrow(sub.Config);
            if (sub.Config.ContainsKey(nameof(SampleOptions.IntervalMs)))
            {
                intervalMs = sampleOptions.IntervalMs;
            }
            else if (sub.HasMinUpdateIntervalMs && sub.MinUpdateIntervalMs >= 10)
            {
                intervalMs = (int)Math.Min(sub.MinUpdateIntervalMs, 5000);
            }
        }

        var readerTask = Task.Run(async () =>
        {
            while (await requestStream.MoveNext(ct).ConfigureAwait(false))
            {
                if (requestStream.Current.CommandCase == PositionClientCommand.CommandOneofCase.UpdateRequest
                    && requestStream.Current.UpdateRequest.HasMinUpdateIntervalMs
                    && requestStream.Current.UpdateRequest.MinUpdateIntervalMs >= 10)
                {
                    intervalMs = (int)Math.Min(requestStream.Current.UpdateRequest.MinUpdateIntervalMs, 5000);
                }
            }
        }, ct);

        try
        {
            var tick = 0;
            while (!ct.IsCancellationRequested)
            {
                var evt = new PositionServerEvent
                {
                    Status = new PositionStreamStatusProto
                    {
                        State = PositionStreamState.Streaming,
                        Message = "Streaming synthetic own-ship fixes.",
                    },
                    Heading = new HeadingReadingProto
                    {
                        TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        HeadingDeg = 91.5,
                        RateOfTurnDegPerMin = 1.2,
                    },
                };
                evt.Fixes.Add(BuildFix(tick));
                await responseStream.WriteAsync(evt, ct).ConfigureAwait(false);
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

    private static PositionFixProto BuildFix(int tick) =>
        new()
        {
            TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Latitude = 47.6100 + (tick * 0.0001),
            Longitude = -122.3500 + (tick * 0.0001),
            AltitudeMetres = 4.5,
            CourseOverGroundDeg = 90.0,
            SpeedOverGroundKnots = 10.2,
            HeadingDeg = 91.5,
            RateOfTurnDegPerMin = 1.2,
            MagneticVariationDeg = 15.0,
            HorizontalAccuracyMetres = 1.8,
            VerticalAccuracyMetres = 2.4,
            Hdop = 0.7,
            SatellitesInUse = 12,
            Quality = PositionFixQualityProto.PositionFixQualityDifferential,
        };
}
