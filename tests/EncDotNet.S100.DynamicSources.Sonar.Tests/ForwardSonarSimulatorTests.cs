using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Sonar.Tests;

public sealed class ForwardSonarSimulatorTests
{
    private static readonly GeoPosition Origin = new(47.6200, -122.3600);
    private static readonly DateTimeOffset PingTime = new(2026, 6, 15, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Simulator_RoundTripsChartedDepthThroughTideAndSonarReduction()
    {
        const int mllw = 12;
        const double chartedDepth = 14.0;
        const double tideHeight = 2.5;
        var offsets = new SonarTransducerOffsets
        {
            ForwardMetres = 5.0,
            DepthBelowWaterlineMetres = 2.0,
        };

        var depthSource = new FlatChartedDepthSource(chartedDepth, mllw);
        var waterLevelField = new FlatWaterLevelField(tideHeight, mllw);

        var simulator = new ForwardSonarSimulator(
            depthSource,
            () => waterLevelField,
            offsets,
            new ForwardSonarSimulatorOptions
            {
                MinRangeMetres = 10.0,
                MaxRangeMetres = 60.0,
                BeamCount = 19,
                RangeStepMetres = 1.0,
                HorizontalFieldOfViewDegrees = 60.0,
                NoiseStdDevMetres = 0.0,
            });

        using var source = new ForwardSonarSource(
            new ForwardSonarSourceOptions
            {
                TransducerOffsets = offsets,
                VerticalReductionMode = SonarVerticalReductionMode.ReduceToChartDatum,
                TargetVerticalDatumCode = mllw,
                GridOptions = new LiveBathymetryGridOptions { CellSize = 2.0, TileSize = 64 },
            },
            () => waterLevelField);

        var pose = new SonarVesselPose(Origin, Angle.FromDegrees(0), PingTime);
        var batch = simulator.EmitPing(source, pose);

        Assert.True(batch.CommittedCells > 0);
        // 35 m due north of vessel (30 m ahead of transducer).
        var probe = GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0.0, 35.0);
        var sample = source.Sample(probe);
        Assert.NotNull(sample);
        Assert.Equal((float)chartedDepth, sample.Value.Depth, 2);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.VerticalDatum, sample.Value.VerticalReference);
        Assert.Equal(mllw, sample.Value.VerticalDatumCode);
    }

    [Fact]
    public void Simulator_InjectsUnchartedShoalHazardAndMarksInWaterTarget()
    {
        var hazardPos = GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0.0, 40.0);
        var hazard = new SimulatedSonarHazard(
            hazardPos,
            RadiusMetres: 8.0,
            ShoalDepthMetres: 3.5f,
            Label: "Uncharted pinnacle",
            IsInWaterTarget: true);

        var simulator = new ForwardSonarSimulator(
            new FlatChartedDepthSource(20.0, verticalDatum: null),
            waterLevelFieldProvider: null,
            new SonarTransducerOffsets { DepthBelowWaterlineMetres = 1.0 },
            new ForwardSonarSimulatorOptions
            {
                MinRangeMetres = 10.0,
                MaxRangeMetres = 80.0,
                BeamCount = 31,
                RangeStepMetres = 1.0,
                HorizontalFieldOfViewDegrees = 60.0,
                InjectedHazards = [hazard],
            });

        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            TransducerOffsets = new SonarTransducerOffsets { DepthBelowWaterlineMetres = 1.0 },
            GridOptions = new LiveBathymetryGridOptions { CellSize = 1.5, TileSize = 64 },
        });

        simulator.EmitPing(source, new SonarVesselPose(Origin, Angle.FromDegrees(0), PingTime));

        var hazardSample = source.Sample(hazardPos);
        Assert.NotNull(hazardSample);
        Assert.True(hazardSample.Value.Depth < 5.0f, $"Expected shoal depth < 5 m, got {hazardSample.Value.Depth}");

        var hazardFeatures = source.CurrentFeatures.Where(f => f.Kind == ForwardSonarSource.HazardFeatureKind).ToList();
        Assert.NotEmpty(hazardFeatures);
        Assert.Contains(hazardFeatures, h => h.Attributes["isInWaterTarget"] is true);
    }

    [Fact]
    public void Simulator_IsDeterministicForSameSeedAndUncertaintyGrowsWithRange()
    {
        var opts = new ForwardSonarSimulatorOptions
        {
            MinRangeMetres = 10.0,
            MaxRangeMetres = 100.0,
            BeamCount = 5,
            RangeStepMetres = 10.0,
            NoiseStdDevMetres = 0.25,
            Seed = 12345,
            OmitUnchartedReturns = false,
            FallbackDepthMetres = 12.0,
        };

        var pose = new SonarVesselPose(Origin, Angle.FromDegrees(180), PingTime);
        var pingA = new ForwardSonarSimulator(options: opts).GeneratePing(pose);
        var pingB = new ForwardSonarSimulator(options: opts).GeneratePing(pose);

        Assert.Equal(pingA.Returns.Count, pingB.Returns.Count);
        for (var i = 0; i < pingA.Returns.Count; i++)
        {
            Assert.Equal(pingA.Returns[i], pingB.Returns[i]);
        }

        // Dead-ahead beam (middle beam) near vs far range: uncertainty increases and confidence decreases.
        var nearReturn = pingA.Returns.First(r => Math.Abs(r.StarboardMetres) < 1e-6 && r.ForwardMetres < 15.0);
        var farReturn = pingA.Returns.Last(r => Math.Abs(r.StarboardMetres) < 1e-6 && r.ForwardMetres > 90.0);
        Assert.True(farReturn.UncertaintyMetres > nearReturn.UncertaintyMetres);
        Assert.True(farReturn.Confidence < nearReturn.Confidence);
    }

    private sealed class FlatChartedDepthSource(double depthMeters, int? verticalDatum) : IChartedDepthSource
    {
        public double? FinestGridSpacingMeters(BoundingBox extent) => 1.0;

        public ChartedDepth? Sample(GeoPosition position) =>
            new(depthMeters, ChartedDepthKind.Bathymetry, UncertaintyMeters: 0.2, VerticalDatum: verticalDatum);

        public ChartedDepth? SampleBathymetry(GeoPosition position) => Sample(position);
    }

    private sealed class FlatWaterLevelField(double heightMeters, int verticalDatum) : IWaterLevelField
    {
        private readonly WaterLevelSourceInfo _info = new("flat-s104", WaterLevelSourceKind.Grid, verticalDatum);

        public IReadOnlyList<CoverageArea> Footprint => [];

        public WaterLevelBasis Basis => new(WaterLevelBasisKind.AtTime, PingTime.UtcDateTime, PingTime.UtcDateTime, [_info]);

        public AppliedWaterLevel? Sample(GeoPosition position) =>
            new(heightMeters, 0.1, _info, PingTime.UtcDateTime);

        public WaterLevelAtPoint Resolve(GeoPosition position, int? depthDatum) =>
            new(WaterLevelStatus.Applied, _info, Sample(position), VerticalDatumCheck.Compare(depthDatum, verticalDatum));
    }
}
