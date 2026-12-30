using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Geometry;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services.Sonar;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>
/// The water at given points as SoundCharts' loaded data describes it, for
/// <c>host.environment.v1</c>: every charted depth, the water level on each
/// at a time, and the sonar's depth.
/// </summary>
/// <remarks>
/// The depths and water levels come from the route check's sources
/// (<see cref="RouteCheckSourceCache"/>), as the MCP <c>sample</c> tool's do,
/// so an add-in reads what the route check and the pick report read. The
/// services are resolved when an add-in first samples, as
/// <see cref="ViewerOwnShipHostSource"/>'s are: sonar inputs depend on the
/// add-in host.
/// </remarks>
internal sealed class ViewerEnvironmentHostSource : IHostEnvironmentSource
{
    private readonly Lazy<Parts> _parts;

    /// <summary>Creates the source.</summary>
    /// <param name="services">The viewer's services, resolved when an add-in first samples.</param>
    public ViewerEnvironmentHostSource(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _parts = new Lazy<Parts>(() =>
        {
            var sonar = services.GetService<SonarService>();
            return new Parts(
                services.GetRequiredService<ViewerDatasetCatalog>(),
                services.GetRequiredService<RouteCheckSourceCache>(),
                sonar is null ? null : position => ReadSonar(sonar, position));
        });
    }

    /// <summary>Creates the source over its parts directly.</summary>
    /// <param name="catalog">The loaded datasets.</param>
    /// <param name="sources">The route check's sources over them.</param>
    /// <param name="sonar">Reads the sonar's depth at a point, or <see langword="null"/> without a sonar.</param>
    internal ViewerEnvironmentHostSource(IDatasetCatalog catalog, RouteCheckSourceCache sources, Func<GeoPosition, HostDepthValue?>? sonar)
    {
        _parts = new Lazy<Parts>(new Parts(catalog, sources, sonar));
    }

    /// <inheritdoc />
    public async Task<HostDepthSamples> SampleDepthAsync(
        IReadOnlyList<GeoPosition> points,
        DateTimeOffset? time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(points);

        // Off the gRPC thread: a first sample builds the chart indexes.
        return await Task.Run(
            async () =>
            {
                // The charts round the points may not have been read yet.
                var parts = _parts.Value;
                var reader = new CatalogAreaReader(parts.Catalog);
                IReadOnlyList<GeoBoundingBox> area = [.. points.Select(p => GeoBoundingBox.Around(new GeoPoint(p.Latitude, p.Longitude), CatalogAreaReader.MarginMeters))];
                if (time is null)
                    await reader.ReadAsync(area, null, cancellationToken).ConfigureAwait(false);
                else
                    await reader.ReadWithStationsAsync(area, parts.Sources, cancellationToken).ConfigureAwait(false);
                return new HostDepthSamples(Sample(parts, points, time, cancellationToken), reader.Unread);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private static HostDepthSample[] Sample(Parts parts, IReadOnlyList<GeoPosition> points, DateTimeOffset? time, CancellationToken cancellationToken)
    {
        var datasets = parts.Catalog.Datasets;
        var sources = parts.Sources.Get(datasets);
        var products = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var dataset in datasets)
        {
            products.TryAdd(dataset.Id.Value, dataset.Spec.Name);
        }

        var result = new HostDepthSample[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var position = points[i];
            var mask = sources.WaterMask?.Classify(position) ?? WaterMaskClass.Uncharted;
            var values = new List<HostDepthValue>();
            if (sources.Depth is { } depth)
            {
                var preferred = depth.Sample(position);
                var series = time is null ? [] : sources.WaterLevel?.Locate(position) ?? [];
                foreach (var value in depth.SampleAll(position))
                {
                    var isPreferred = preferred is not null && value == preferred;
                    if (isPreferred)
                    {
                        // Only the first of two equal values is the one used.
                        preferred = null;
                    }

                    values.Add(new HostDepthValue(value)
                    {
                        Product = value.DatasetId is { } id && products.TryGetValue(id, out var product) ? product : null,
                        IsPreferred = isPreferred,
                        WaterLevel = time is { } at ? WaterLevelSnapshot.Resolve(series, at.UtcDateTime, value.VerticalDatum) : null,
                    });
                }
            }

            if (parts.Sonar?.Invoke(position) is { } sonar)
            {
                values.Add(sonar);
            }

            result[i] = new HostDepthSample(position, mask, values);
        }

        return result;
    }

    /// <summary>The sonar's confirmed depth at a point, or <see langword="null"/> where it has none.</summary>
    private static HostDepthValue? ReadSonar(SonarService sonar, GeoPosition position)
    {
        var now = sonar.Current;
        if (!now.IsOn || sonar.ReadAt(position) is not { TrustedDepth: { } trusted } reading)
        {
            return null;
        }

        var sample = reading.Sample;
        var onDatum = sample.VerticalReference == DynamicCoverageVerticalReferenceKind.VerticalDatum;
        var used = now.Inputs.Where(static i => i.Input.IsOn).Select(static i => i.Input).ToArray();
        return new HostDepthValue(new ChartedDepth(
            trusted.TotalMetres,
            ChartedDepthKind.LiveSonar,
            float.IsFinite(sample.Uncertainty) ? sample.Uncertainty : null,
            onDatum ? sample.VerticalDatumCode : null,
            used.Length == 1 ? used[0].Id : null))
        {
            IsBelowWaterline = !onDatum,
            SonarMode = now.SourceKind switch
            {
                DynamicSourceKind.Simulated => HostSonarMode.Simulated,
                DynamicSourceKind.Replayed => HostSonarMode.Recorded,
                _ => HostSonarMode.Live,
            },
            SourceName = used.Length == 0 ? null : string.Join(", ", used.Select(static i => i.DisplayName)),
            ObservedAt = sample.LastObservedUtc,
        };
    }

    private sealed record Parts(IDatasetCatalog Catalog, RouteCheckSourceCache Sources, Func<GeoPosition, HostDepthValue?>? Sonar);
}
