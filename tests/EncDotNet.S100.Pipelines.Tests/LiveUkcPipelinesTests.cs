using System.Diagnostics;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Features;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing.Scenarios.Writers;
using EncDotNet.S100.TestSupport;
using static EncDotNet.S100.Testing.Scenarios.Writers.S101DocumentBuilder;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// End-to-end integration tests for <see cref="ChartLookAheadEvaluator"/> and
/// <see cref="LiveUkcMonitor"/> backed by synthetic S-101, S-102, and S-104
/// datasets through <see cref="CatalogRouteCheckSources.FromDatasets"/>.
/// </summary>
public sealed class LiveUkcPipelinesTests : IDisposable
{
    private const int Lat = 23;
    private const int Mllw = 12;
    private const double South = 50.0;
    private const double West = 0.0;
    private const double Step = 0.005;
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("live-ukc-pipelines-").FullName;
    private readonly FeatureCatalogueManager _features = new(Specification.TryOpenFeatureCatalogue);
    private readonly PortrayalCatalogueManager _portrayals = new();

    public LiveUkcPipelinesTests()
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
    public void Synthetic_S101_S102_S104_end_to_end_live_ukc_and_corridor_hazards()
    {
        var sources = BuildSources(s104Datum: Lat, waterLevelHeight: 1.5f);
        var evaluator = new ChartLookAheadEvaluator(sources);

        // Vessel at (50.005, 0.005) heading East (90°) at 10 kn (~5.14 m/s -> ~1543 m corridor = ~0.0216° E).
        // S-102 depth under hull is 12.0 m + S-104 +1.5 m = 13.5 m water depth.
        // With draft 10.0 m -> under-hull UKC = 3.5 m (Meets).
        // Ahead at lon ~0.012: S-102 shoal cell (9.0 m + 1.5 m = 10.5 m -> UKC 0.5 m < 1.0 m -> LookAheadUkcBreach).
        // Ahead at lon 0.014: S-101 Wreck (6.0 m -> LookAheadHazard Critical).
        // Ahead at lon 0.018..0.020: S-101 LandArea (-> LookAheadLand Critical).
        var vessel = new LiveUkcVessel
        {
            Id = "ownship",
            Position = new GeoPosition(50.005, 0.005),
            ReportedAt = T0,
            Draft = Depth.FromMetres(10.0),
            Heading = Angle.FromDegrees(90),
            CourseOverGround = Angle.FromDegrees(90),
            SpeedOverGround = Speed.FromKnots(10.0),
            Beam = Length.FromMetres(24),
            SafetyContour = Depth.FromMetres(15.0),
        };

        var assessment = evaluator.Evaluate(vessel, T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.Adjusted, assessment.UnderHull.Basis);
        Assert.Equal(ChartedDepthKind.Bathymetry, assessment.UnderHull.ChartedDepth?.Kind);
        Assert.Equal(13.5, assessment.UnderHull.WaterDepth!.Value.TotalMetres, 2);
        Assert.Equal(3.5, assessment.UnderHull.Clearance!.Value.TotalMetres, 2);
        Assert.Equal(ClearanceBand.Meets, assessment.UnderHull.Band);
        Assert.NotNull(assessment.Corridor);

        Assert.Contains(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadUkcBreach);
        Assert.Contains(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadHazard && f.Severity == LiveUkcSeverity.Critical && f.FeatureType == "Wreck");
        Assert.Contains(assessment.Findings, f => f.Kind == LiveUkcFindingKind.LookAheadLand && f.Severity == LiveUkcSeverity.Critical);
        Assert.Equal(LiveUkcSeverity.Critical, assessment.WorstSeverity);
    }

    [Fact]
    public void Mismatched_S104_datum_falls_back_conservatively_to_S102_charted_depth()
    {
        var sources = BuildSources(s104Datum: Mllw, waterLevelHeight: 3.0f);
        var evaluator = new ChartLookAheadEvaluator(sources);

        // S-102 is 12.0 m on LAT, S-104 is +3.0 m on MLLW -> must stay DatumUnverified at 12.0 m!
        var vessel = new LiveUkcVessel
        {
            Id = "ownship",
            Position = new GeoPosition(50.005, 0.005),
            ReportedAt = T0,
            Draft = Depth.FromMetres(11.5),
        };

        var assessment = evaluator.Evaluate(vessel, T0, TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.Equal(LiveUkcBasis.DatumUnverified, assessment.UnderHull.Basis);
        Assert.Equal(DatumAgreement.Different, assessment.UnderHull.DatumAgreement);
        Assert.Equal(12.0, assessment.UnderHull.WaterDepth!.Value.TotalMetres, 2);
        Assert.Equal(0.5, assessment.UnderHull.Clearance!.Value.TotalMetres, 2);
        Assert.Single(assessment.Findings, f => f.Kind == LiveUkcFindingKind.UnderHullUkcBreach);
    }

    [Fact]
    public void Monitor_evaluates_200_vessels_within_interactive_budget_and_caches_steady_batch()
    {
        var sources = BuildSources(s104Datum: Lat, waterLevelHeight: 1.0f);
        var monitor = new LiveUkcMonitor(sources, new LiveUkcOptions
        {
            DwellToRaise = TimeSpan.FromSeconds(15),
        });

        var vessels = new List<LiveUkcVessel>(200);
        for (var i = 0; i < 200; i++)
        {
            var row = i / 20;
            var col = i % 20;
            vessels.Add(new LiveUkcVessel
            {
                Id = $"vessel-{i:000}",
                Position = new GeoPosition(50.001 + (row * 0.0015), 0.001 + (col * 0.0008)),
                ReportedAt = T0,
                Draft = Depth.FromMetres(8.0 + (i % 4)),
                Heading = Angle.FromDegrees(90),
                CourseOverGround = Angle.FromDegrees(90),
                SpeedOverGround = Speed.FromKnots(8.0),
                Beam = Length.FromMetres(20),
            });
        }

        // Cold batch: all 200 vessels evaluated against real S-101 + S-102 + S-104 sources.
        var coldWatch = Stopwatch.StartNew();
        var cold = monitor.Update(T0, vessels, TestContext.Current.CancellationToken);
        coldWatch.Stop();

        Assert.Equal(200, cold.Count);
        Assert.True(coldWatch.Elapsed < TimeSpan.FromSeconds(10), $"Cold 200-vessel batch took {coldWatch.Elapsed.TotalMilliseconds:0} ms.");

        // Warm cached batch 5 seconds later with unchanged vessel states.
        var warmVessels = vessels.Select(v => v with { ReportedAt = T0.AddSeconds(5) }).ToArray();
        var warmWatch = Stopwatch.StartNew();
        var warm = monitor.Update(T0.AddSeconds(5), warmVessels, TestContext.Current.CancellationToken);
        warmWatch.Stop();

        Assert.Equal(200, warm.Count);
        Assert.True(warmWatch.Elapsed < TimeSpan.FromSeconds(1), $"Warm cached 200-vessel batch took {warmWatch.Elapsed.TotalMilliseconds:0} ms.");
    }

    private RouteCheckSources BuildSources(int s104Datum, float waterLevelHeight)
    {
        var s101 = LoadS101();
        var s102 = LoadS102();
        var s104 = LoadS104(s104Datum, waterLevelHeight);
        return CatalogRouteCheckSources.FromDatasets([s101, s102, s104], new ProjNetCrsTransformFactory());
    }

    private LoadedDataset LoadS101()
    {
        var builder = new S101DocumentBuilder(agency: 550, subdivision: 1);
        IReadOnlyList<GeoPosition> cell =
        [
            new(49.995, -0.005),
            new(50.025, -0.005),
            new(50.025, 0.030),
            new(49.995, 0.030),
            new(49.995, -0.005),
        ];

        builder.AddSurface("SoundingDatum", cell, [], FeatureAttribute.Number("verticalDatum", Lat));
        builder.AddSurface(
            "DepthArea",
            cell,
            [],
            FeatureAttribute.Number("depthRangeMinimumValue", 10.0),
            FeatureAttribute.Number("depthRangeMaximumValue", 20.0));

        // Land island ahead at lon 0.018..0.022, lat 50.002..50.008.
        IReadOnlyList<GeoPosition> land =
        [
            new(50.002, 0.018),
            new(50.008, 0.018),
            new(50.008, 0.022),
            new(50.002, 0.022),
            new(50.002, 0.018),
        ];
        builder.AddSurface("LandArea", land, []);

        // Wreck at (50.005, 0.014) with 6.0 m least depth.
        builder.AddPoint(
            "Wreck",
            new GeoPosition(50.005, 0.014),
            FeatureAttribute.Number("valueOfSounding", 6.0),
            FeatureAttribute.Number("waterLevelEffect", 3));

        var name = $"101AA00L{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}.000";
        var document = builder.Build(new S101DatasetIdentification
        {
            RecordName = 10,
            RecordId = 1,
            EncodingSpecification = "S-100 Part 10a",
            EncodingSpecificationEdition = "5.2",
            ProductSpecification = "INT.IHO.S-101.2.0",
            ProductSpecificationEdition = "2.0.0",
            ApplicationProfile = "1",
            DatasetName = name,
            DatasetTitle = "Synthetic Live UKC Cell",
            DatasetReferenceDate = "20260601",
            DatasetLanguage = "eng",
            DatasetAbstract = "SYNTHETIC test data. Not for navigation.",
            DatasetEdition = "1",
        });

        var path = Path.Combine(_root, name);
        S101DocumentWriter.WriteToFile(path, document);

        var processor = new S101DatasetProcessor(path, _portrayals, TestLuaEngine.Create(), _features);
        var dataset = LoadedDatasetProjector.Project(new DatasetId(name), processor);
        Assert.NotNull(dataset);
        return dataset;
    }

    private LoadedDataset LoadS102()
    {
        // 5x5 grid covering lat 50.000..50.020, lon 0.000..0.020 (step 0.005).
        // Default depth 12.0 m, with a 9.0 m shoal patch at col 2 (lon 0.010, ~357 m east of 0.005).
        var values = new BathymetryValue[25];
        for (var r = 0; r < 5; r++)
        {
            for (var c = 0; c < 5; c++)
            {
                var depth = c == 2 ? 9.0f : 12.0f;
                values[(r * 5) + c] = new BathymetryValue(depth, 0.25f);
            }
        }

        var dataset = new S102Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = Lat,
            IssueDate = "20260601",
            Coverages =
            [
                new BathymetryCoverage
                {
                    OriginLatitude = South,
                    OriginLongitude = West,
                    SpacingLatitudinal = Step,
                    SpacingLongitudinal = Step,
                    NumPointsLatitudinal = 5,
                    NumPointsLongitudinal = 5,
                    Values = values,
                },
            ],
        };

        var path = Path.Combine(_root, $"s102-{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        var read = S102DatasetReader.Read(file);
        var source = new S102CoverageSource(read);
        return new LoadedDataset(
            new DatasetId("102LIVEUKC"),
            new SpecRef("S-102", new SpecVersion(3, 0, 0)),
            source.Metadata.NativeExtent,
            null,
            new S102CoverageData(source));
    }

    private LoadedDataset LoadS104(int datum, float height)
    {
        var values = Enumerable.Repeat(new WaterLevelValue(height, 3), 25).ToArray();
        var dataset = new S104Dataset
        {
            HorizontalCRS = 4326,
            VerticalDatum = datum,
            IssueDate = "20260601",
            IssueTime = "110000Z",
            MethodWaterLevelProduct = "Synthetic",
            DataDynamicity = 5,
            WaterLevelTrendThreshold = 0.2,
            Coverages =
            [
                new WaterLevelCoverage
                {
                    OriginLatitude = South,
                    OriginLongitude = West,
                    SpacingLatitudinal = Step,
                    SpacingLongitudinal = Step,
                    NumPointsLatitudinal = 5,
                    NumPointsLongitudinal = 5,
                    TimePoint = T0.UtcDateTime.AddHours(-1),
                    Values = values,
                },
                new WaterLevelCoverage
                {
                    OriginLatitude = South,
                    OriginLongitude = West,
                    SpacingLatitudinal = Step,
                    SpacingLongitudinal = Step,
                    NumPointsLatitudinal = 5,
                    NumPointsLongitudinal = 5,
                    TimePoint = T0.UtcDateTime.AddHours(1),
                    Values = values,
                },
            ],
        };

        var path = Path.Combine(_root, $"s104-{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(S104GriddedWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        var read = S104DatasetReader.Read(file);
        var source = new S104CoverageSource(read);
        return new LoadedDataset(
            new DatasetId("104LIVEUKC"),
            new SpecRef("S-104", new SpecVersion(2, 0, 0)),
            source.Metadata.NativeExtent,
            null,
            new S104CoverageData(source));
    }
}
