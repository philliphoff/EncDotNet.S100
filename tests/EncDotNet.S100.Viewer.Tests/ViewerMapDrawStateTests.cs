using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.DynamicSources;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Mcp.Tools;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="ViewerMapDrawState"/> (#1354): identify and pick in SoundCharts
/// leave out the S-124 parts the map hides, and have no time while the
/// Timeline is inactive.
/// </summary>
public class ViewerMapDrawStateTests
{
    private static readonly string Fixture = Path.Combine("TestData", "S124", "navwarn_point.gml");

    [Fact]
    public async Task Identify_LeavesOutTheEntrysHiddenParts()
    {
        Assert.SkipUnless(File.Exists(Fixture), $"Missing fixture {Fixture}");

        var loader = new FakeDatasetLoaderService();
        using var catalog = new ViewerDatasetCatalog(loader);
        var entry = new DatasetEntry(Fixture, "S-124");
        loader.RaiseLoaded(entry);
        var drawState = new ViewerMapDrawState(new TestTime().Times, catalog, map: null);
        var identify = new IdentifyFeaturesTool(catalog, drawState);
        // Part f1 is a point at 36.95N 76.0133W.
        var request = new IdentifyFeaturesRequest(36.95, -76.0133, RadiusMeters: 100);

        Assert.Null(drawState.Time);
        Assert.Contains("f1", await Ids(identify, request));

        entry.HiddenFeatures = new HashSet<string>(StringComparer.Ordinal) { "f1" };

        Assert.Equal(["f1"], drawState.HiddenFeatures(Assert.Single(catalog.Datasets)));
        Assert.DoesNotContain("f1", await Ids(identify, request));
    }

    [Fact]
    public async Task Identify_FindsALiveSourcesFeatures()
    {
        var source = new TestFeatureSource();
        var processor = new DynamicSourceProcessor(source, VesselPortrayal.Ais, new SpecRef(SpecName.Ais, default));
        var entry = DatasetEntry.ForSource(new SourceRegistration
        {
            Id = "ais.test",
            DisplayName = "AIS targets",
            Spec = "AIS",
            Create = _ => processor,
        });
        var loader = new FakeDatasetLoaderService { Processors = new Dictionary<DatasetEntry, IDatasetProcessor> { [entry] = processor } };
        using var catalog = new ViewerDatasetCatalog(loader);
        var identify = new IdentifyFeaturesTool(catalog, new ViewerMapDrawState(new TestTime().Times, catalog, map: null));

        loader.RaiseLoaded(entry);
        // A vessel that arrives after the load is found too: the catalog reads the source on each query.
        source.Publish(new DynamicFeature
        {
            Id = "ais:366123456",
            Kind = "vessel.ais.cargo",
            GeometryType = GeometryType.Point,
            Coordinates = [new GeoPosition(47.587, -122.346)],
            LastUpdated = DateTimeOffset.UtcNow,
        });

        Assert.Equal("AIS targets", Assert.Single(catalog.Datasets).Id.Value);
        Assert.Equal(["ais:366123456"], await Ids(identify, new IdentifyFeaturesRequest(47.587, -122.346, RadiusMeters: 50)));
    }

    private sealed class TestFeatureSource : IDynamicFeatureSource
    {
        private readonly List<DynamicFeature> _features = [];

        public string Id => "ais.test";

        public DynamicSourceMetadata Metadata { get; } = new() { DisplayName = "AIS targets" };

        public IReadOnlyList<DynamicFeature> CurrentFeatures => [.. _features];

        public event EventHandler<DynamicFeaturesChanged>? Changed { add { } remove { } }

        public void Publish(DynamicFeature feature) => _features.Add(feature);
    }

    private static async Task<IReadOnlyList<string>> Ids(IdentifyFeaturesTool identify, IdentifyFeaturesRequest request)
    {
        var result = await identify.InvokeAsync(request, TestContext.Current.CancellationToken);
        Assert.True(result.TryGetValue(out var value));
        return [.. value.Features.Select(f => f.FeatureId)];
    }
}
