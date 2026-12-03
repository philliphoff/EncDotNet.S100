using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Features;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The catalog chart source passes the route's Safety Height (air draft plus
/// required air gap) to the S-101 portrayal and reads a span's charted
/// vertical clearance (design note <c>catalogue-versions-ux.md</c> D17, D18;
/// S-101 FC 2.1.0 <c>verticalClearanceFixed</c>).
/// </summary>
public sealed class RouteChartSpanTests : IDisposable
{
    private static readonly GeoPosition[] Corridor =
        [new(49.99, -0.01), new(49.99, 0.11), new(50.01, 0.11), new(50.01, -0.01), new(49.99, -0.01)];

    private static readonly BoundingBox Extent = new(49.99, -0.01, 50.01, 0.11);

    private readonly string _root = Directory.CreateTempSubdirectory("route-chart-span-").FullName;
    private readonly FeatureCatalogueManager _features = new(Specification.TryOpenFeatureCatalogue);
    private readonly PortrayalCatalogueManager _portrayals = new();

    public RouteChartSpanTests()
    {
        _portrayals.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
    }

    public void Dispose()
    {
        _portrayals.Dispose();
        _features.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_span_reads_its_charted_clearance_and_alerts_at_or_below_the_safety_height()
    {
        var charts = Charts(Span(clearance: 19.5));

        var low = Assert.Single(charts.FeaturesInCorridor(Corridor, Extent, new RouteChartQuery(SafetyHeightMeters: 20)), f => f.FeatureType == "SpanFixed");
        Assert.Equal(19.5, low.VerticalClearanceMeters);
        Assert.Contains(low.Alerts, a => a.Alert == RouteFindingAlert.NavHazard);

        var high = charts.FeaturesInCorridor(Corridor, Extent, new RouteChartQuery(SafetyHeightMeters: 15));
        Assert.DoesNotContain(high, f => f.FeatureType == "SpanFixed" && f.Alerts.Any(a => a.Alert == RouteFindingAlert.NavHazard));
    }

    [Fact]
    public void Without_a_safety_height_every_span_alerts()
    {
        var charts = Charts(Span(clearance: 45));

        var span = Assert.Single(charts.FeaturesInCorridor(Corridor, Extent, new RouteChartQuery()), f => f.FeatureType == "SpanFixed");
        Assert.Equal(45, span.VerticalClearanceMeters);
        Assert.Contains(span.Alerts, a => a.Alert == RouteFindingAlert.NavHazard);
    }

    private static FeatureAttribute Span(double clearance) =>
        new("verticalClearanceFixed", string.Empty, [FeatureAttribute.Number("verticalClearanceValue", clearance)]);

    private IRouteChartSource Charts(FeatureAttribute clearance)
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        builder.AddCurve("SpanFixed", [new GeoPosition(49.995, 0.05), new GeoPosition(50.005, 0.05)], clearance);
        var name = $"101AA00S{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}.000";
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.1.0",
            ApplicationProfile = "1",
            DatasetName = name,
            DatasetTitle = "Synthetic span cell",
            DatasetReferenceDate = "20260101",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });
        var path = Path.Combine(_root, name);
        S101DocumentWriter.WriteToFile(path, document);
        var processor = new S101DatasetProcessor(path, _portrayals, TestLuaEngine.Create(), _features);
        var dataset = LoadedDatasetProjector.Project(new DatasetId("span"), processor);
        Assert.NotNull(dataset);
        var sources = CatalogRouteCheckSources.FromDatasets([dataset], new ProjNetCrsTransformFactory());
        Assert.NotNull(sources.Charts);
        return sources.Charts;
    }
}
