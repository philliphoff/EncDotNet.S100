using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using Grpc.Core;
using ProtoWaterLevel = EncDotNet.S100.Addins.Protocol.Host.V1.WaterLevel;
using ProtoWaterLevelSourceKind = EncDotNet.S100.Addins.Protocol.Host.V1.WaterLevelSourceKind;
using ProtoWaterLevelStatus = EncDotNet.S100.Addins.Protocol.Host.V1.WaterLevelStatus;

namespace EncDotNet.S100.Addins.Host.HostServices;

/// <summary>Serves <c>host.environment.v1</c> from an <see cref="IHostEnvironmentSource"/>.</summary>
internal sealed class HostEnvironmentService : HostEnvironment.HostEnvironmentBase
{
    /// <summary>The most points one <c>SampleDepth</c> call takes.</summary>
    internal const int MaxPoints = 1000;

    private readonly IHostEnvironmentSource _source;

    public HostEnvironmentService(IHostEnvironmentSource source) => _source = source;

    public override async Task<SampleDepthResponse> SampleDepth(SampleDepthRequest request, ServerCallContext context)
    {
        if (request.Points.Count is 0 or > MaxPoints)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Give from 1 to {MaxPoints} points; {request.Points.Count} were given."));
        }

        var points = new GeoPosition[request.Points.Count];
        for (var i = 0; i < points.Length; i++)
        {
            var point = request.Points[i];
            if (!(point.Latitude is >= -90 and <= 90) || !(point.Longitude is >= -180 and <= 180))
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"Point {i} isn't a WGS 84 position: latitude must be from -90 to 90 and longitude from -180 to 180."));
            }

            points[i] = new GeoPosition(point.Latitude, point.Longitude);
        }

        DateTimeOffset? time = request.HasTimeUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(request.TimeUnixMs) : null;
        var samples = await _source.SampleDepthAsync(points, time, context.CancellationToken).ConfigureAwait(false);
        var response = new SampleDepthResponse();
        foreach (var sample in samples.Samples)
        {
            response.Samples.Add(ToSample(sample));
        }

        response.DatasetsNotRead.AddRange(samples.DatasetsNotRead);
        return response;
    }

    internal static DepthSample ToSample(HostDepthSample sample)
    {
        var result = new DepthSample
        {
            Point = new GeoPoint { Latitude = sample.Position.Latitude, Longitude = sample.Position.Longitude },
            WaterMask = sample.WaterMask switch
            {
                WaterMaskClass.Water => WaterMask.Water,
                WaterMaskClass.Land => WaterMask.Land,
                _ => WaterMask.Uncharted,
            },
        };
        foreach (var value in sample.Values)
        {
            result.Values.Add(ToValue(value));
        }

        return result;
    }

    internal static DepthValue ToValue(HostDepthValue value)
    {
        var depth = value.Depth;
        var result = new DepthValue
        {
            Kind = depth.Kind switch
            {
                ChartedDepthKind.Bathymetry => DepthKind.Bathymetry,
                ChartedDepthKind.DredgedArea => DepthKind.DredgedArea,
                ChartedDepthKind.DepthArea => DepthKind.DepthArea,
                ChartedDepthKind.Sounding => DepthKind.Sounding,
                ChartedDepthKind.LiveSonar => DepthKind.LiveSonar,
                _ => DepthKind.Unspecified,
            },
            DepthMetres = depth.DepthMeters,
            DepthReference = value.IsBelowWaterline ? DepthReference.Waterline : DepthReference.VerticalDatum,
            Product = value.Product ?? string.Empty,
            DatasetId = depth.DatasetId ?? string.Empty,
            Reference = depth.Reference ?? string.Empty,
            Preferred = value.IsPreferred,
            SonarMode = value.SonarMode switch
            {
                HostSonarMode.Live => SonarMode.Live,
                HostSonarMode.Simulated => SonarMode.Simulated,
                HostSonarMode.Recorded => SonarMode.Recorded,
                _ => SonarMode.Unspecified,
            },
            SourceName = value.SourceName ?? string.Empty,
        };

        if (depth.DepthRangeMaximumMeters is { } maximum)
        {
            result.MaximumDepthMetres = maximum;
        }

        if (depth.VerticalDatum is { } datum)
        {
            result.VerticalDatum = datum;
        }

        if (depth.UncertaintyMeters is { } uncertainty)
        {
            result.UncertaintyMetres = uncertainty;
        }

        if (depth.SoundingDistanceMeters is { } distance)
        {
            result.SoundingDistanceMetres = distance;
        }

        if (value.ObservedAt is { } observed)
        {
            result.ObservedUnixMs = observed.ToUnixTimeMilliseconds();
        }

        if (value.WaterLevel is { } level)
        {
            result.WaterLevel = ToWaterLevel(level);
            if (level is { Status: Navigation.WaterLevelStatus.Applied, Sample: { } applied })
            {
                result.DepthWithWaterLevelMetres = depth.DepthMeters + applied.HeightMeters;
            }
        }

        return result;
    }

    private static ProtoWaterLevel ToWaterLevel(WaterLevelAtPoint level)
    {
        var result = new ProtoWaterLevel
        {
            Status = level.Status switch
            {
                Navigation.WaterLevelStatus.Applied => ProtoWaterLevelStatus.Applied,
                Navigation.WaterLevelStatus.NoCoverage => ProtoWaterLevelStatus.NoCoverage,
                Navigation.WaterLevelStatus.BeforeStart => ProtoWaterLevelStatus.BeforeStart,
                Navigation.WaterLevelStatus.AfterEnd => ProtoWaterLevelStatus.AfterEnd,
                Navigation.WaterLevelStatus.NoData => ProtoWaterLevelStatus.NoData,
                Navigation.WaterLevelStatus.DatumMismatch => ProtoWaterLevelStatus.DatumMismatch,
                _ => ProtoWaterLevelStatus.Unspecified,
            },
        };

        if (level.Source is { } source)
        {
            result.SourceKind = source.Kind switch
            {
                Navigation.WaterLevelSourceKind.Grid => ProtoWaterLevelSourceKind.Grid,
                Navigation.WaterLevelSourceKind.Station => ProtoWaterLevelSourceKind.Station,
                Navigation.WaterLevelSourceKind.Prediction => ProtoWaterLevelSourceKind.Prediction,
                _ => ProtoWaterLevelSourceKind.Unspecified,
            };
            result.DatasetId = source.DatasetId;
            result.StationId = source.StationId ?? string.Empty;
            result.StationName = source.StationName ?? string.Empty;
            if (source.VerticalDatum is { } datum)
            {
                result.VerticalDatum = datum;
            }
        }

        if (level.Sample is { } sample)
        {
            result.HeightMetres = sample.HeightMeters;
            if (sample.UncertaintyMeters is { } uncertainty)
            {
                result.UncertaintyMetres = uncertainty;
            }

            result.StepTimeUnixMs = new DateTimeOffset(DateTime.SpecifyKind(sample.StepTime, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        }

        return result;
    }
}
