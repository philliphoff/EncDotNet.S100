using EncDotNet.S100.Addins.Protocol.Ais.V1;
using EncDotNet.S100.Addins.Sdk;
using Grpc.Core;
using Microsoft.Extensions.Hosting;

internal sealed class SampleAisProviderService(
    IHostApplicationLifetime lifetime,
    AddinOptionsBinder<SampleOptions> optionsBinder) : AisProvider.AisProviderBase
{
    public override Task<AisProviderCapabilities> GetCapabilities(GetAisCapabilitiesRequest request, ServerCallContext context) =>
        Task.FromResult(new AisProviderCapabilities
        {
            SupportsAreaFilter = true,
            SupportsLiveAreaUpdate = true,
            SupportsMmsiFilter = true,
            SupportsTargetLost = true,
            MaxViewportSpanDegrees = 0,
            SupportsLiveMmsiUpdate = true,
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
        var intervalMs = optionsBinder.BindOrThrow(subscribe.Config).IntervalMs;

        var currentAreas = AreasOf(subscribe.Areas, subscribe.Area);
        var filterGate = new Lock();
        var currentMmsis = subscribe.Mmsis.Count > 0 ? new HashSet<uint>(subscribe.Mmsis) : null;

        // Read live area and MMSI filter updates concurrently while streaming batches.
        var readerTask = Task.Run(async () =>
        {
            try
            {
                while (await requestStream.MoveNext(ct).ConfigureAwait(false))
                {
                    if (requestStream.Current.CommandCase == AisClientCommand.CommandOneofCase.UpdateArea)
                    {
                        lock (filterGate)
                        {
                            var update = requestStream.Current.UpdateArea;
                            currentAreas = AreasOf(update.Areas, update.Area);
                        }
                    }
                    else if (requestStream.Current.CommandCase == AisClientCommand.CommandOneofCase.UpdateMmsis)
                    {
                        lock (filterGate)
                        {
                            var update = requestStream.Current.UpdateMmsis;
                            currentMmsis = update.Mmsis.Count > 0 ? new HashSet<uint>(update.Mmsis) : null;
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
                HashSet<uint>? mmsiFilter;
                lock (filterGate)
                {
                    areas = currentAreas;
                    mmsiFilter = currentMmsis;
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
