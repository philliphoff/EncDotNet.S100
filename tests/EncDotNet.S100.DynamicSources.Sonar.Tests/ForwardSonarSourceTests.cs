using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.DynamicSources.Sonar.Tests;

public sealed class ForwardSonarSourceTests
{
    private static readonly GeoPosition PugetSound = new(47.6062, -122.3450);
    private static readonly DateTimeOffset PingTime = new(2026, 6, 15, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TransducerOffsets_FromHullComputesCcrpRelativeLeverArms()
    {
        var vessel = new DynamicVesselGeometry
        {
            LengthMetres = 40.0,
            BeamMetres = 10.0,
            BowOffsetMetres = 25.0,  // CCRP is 25 m aft of bow
            PortOffsetMetres = 4.0,  // CCRP is 4 m starboard of port side (1 m port of centreline)
        };

        var offsets = SonarTransducerOffsets.FromHull(
            vessel,
            aftOfBowMetres: 3.0,
            starboardOfCentrelineMetres: 0.0,
            depthBelowWaterlineMetres: 2.5);

        Assert.Equal(22.0, offsets.ForwardMetres, 6);
        Assert.Equal(1.0, offsets.StarboardMetres, 6);
        Assert.Equal(2.5, offsets.DepthBelowWaterlineMetres, 6);
    }

    [Fact]
    public void IngestPing_InstantaneousModeAppliesTransducerOffsetAndHeave()
    {
        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            TransducerOffsets = new SonarTransducerOffsets
            {
                ForwardMetres = 10.0,
                StarboardMetres = 0.0,
                DepthBelowWaterlineMetres = 2.0,
            },
            VerticalReductionMode = SonarVerticalReductionMode.InstantaneousWaterline,
            GridOptions = new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 64 },
        });

        var coverageEvents = new List<DynamicCoverageChangedEventArgs>();
        var featureEvents = new List<DynamicFeaturesChanged>();
        source.CoverageChanged += (_, e) => coverageEvents.Add(e);
        source.FeaturesChanged += (_, e) => featureEvents.Add(e);

        // Vessel heading due North (0°), heave +0.5 m (vessel lifted 0.5 m above mean waterline).
        var pose = new SonarVesselPose(PugetSound, Angle.FromDegrees(0), PingTime, HeaveMetres: 0.5);
        var ping = new SonarPing(
            pose,
            maxRangeMetres: 100.0,
            horizontalFieldOfViewDegrees: 90.0,
            returns: [new SonarBeamReturn(ForwardMetres: 40.0, StarboardMetres: 0.0, DepthBelowTransducerMetres: 10.5f, UncertaintyMetres: 0.3f)]);

        var result = source.IngestPing(ping);

        Assert.Equal(1, result.CommittedCells);
        Assert.Single(coverageEvents);
        Assert.Single(featureEvents);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, source.CoverageMetadata.VerticalReference);
        Assert.Null(source.CoverageMetadata.VerticalDatumCode);

        // Return is 10 m (transducer lever arm) + 40 m (beam forward) = 50 m due North of CCRP.
        var targetPos = GeodesicHelper.DirectProblem(PugetSound.Latitude, PugetSound.Longitude, 0.0, 50.0);
        var sample = source.Sample(targetPos);
        Assert.NotNull(sample);
        // depth = 10.5 (below transducer) + 2.0 (transducer depth) - 0.5 (heave) = 12.0 m.
        Assert.Equal(12.0f, sample.Value.Depth, 2);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, sample.Value.VerticalReference);
    }

    [Fact]
    public void IngestPing_ReduceToChartDatumSubtractsCompatibleWaterLevelAndCombinesUncertainty()
    {
        const int mllwDatumCode = 12;
        var waterLevelField = new ConstantWaterLevelField(
            WaterLevelStatus.Applied,
            heightMeters: 2.0,
            uncertaintyMeters: 0.4,
            verticalDatumCode: mllwDatumCode);

        using var source = new ForwardSonarSource(
            new ForwardSonarSourceOptions
            {
                TransducerOffsets = new SonarTransducerOffsets { DepthBelowWaterlineMetres = 1.5 },
                VerticalReductionMode = SonarVerticalReductionMode.ReduceToChartDatum,
                TargetVerticalDatumCode = mllwDatumCode,
                GridOptions = new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 64 },
            },
            waterLevelFieldProvider: () => waterLevelField);

        var pose = new SonarVesselPose(PugetSound, Angle.FromDegrees(90), PingTime);
        var ping = new SonarPing(
            pose,
            100.0,
            90.0,
            [new SonarBeamReturn(30.0, 0.0, DepthBelowTransducerMetres: 10.5f, UncertaintyMetres: 0.3f)]);

        source.IngestPing(ping);

        var targetPos = GeodesicHelper.DirectProblem(PugetSound.Latitude, PugetSound.Longitude, 90.0, 30.0);
        var sample = source.Sample(targetPos);
        Assert.NotNull(sample);
        // Instantaneous = 10.5 + 1.5 = 12.0 m; reduced = 12.0 - 2.0 = 10.0 m.
        Assert.Equal(10.0f, sample.Value.Depth, 2);
        // Combined RMS uncertainty = sqrt(0.3^2 + 0.4^2) = 0.5 m.
        Assert.Equal(0.5f, sample.Value.Uncertainty, 3);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.VerticalDatum, sample.Value.VerticalReference);
        Assert.Equal(mllwDatumCode, sample.Value.VerticalDatumCode);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.VerticalDatum, source.CoverageMetadata.VerticalReference);
        Assert.Equal(mllwDatumCode, source.CoverageMetadata.VerticalDatumCode);
    }

    [Fact]
    public void IngestPing_ReduceToChartDatumRefusesIncompatibleDatumAndMarksUnreduced()
    {
        const int mllw = 12;
        const int lat = 23;
        var mismatchedField = new ConstantWaterLevelField(
            WaterLevelStatus.DatumMismatch,
            heightMeters: 3.0,
            uncertaintyMeters: 0.2,
            verticalDatumCode: lat);

        using var source = new ForwardSonarSource(
            new ForwardSonarSourceOptions
            {
                TransducerOffsets = new SonarTransducerOffsets { DepthBelowWaterlineMetres = 1.0 },
                VerticalReductionMode = SonarVerticalReductionMode.ReduceToChartDatum,
                TargetVerticalDatumCode = mllw,
                GridOptions = new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 64 },
            },
            waterLevelFieldProvider: () => mismatchedField);

        var pose = new SonarVesselPose(PugetSound, Angle.FromDegrees(0), PingTime);
        var ping = new SonarPing(
            pose,
            100.0,
            90.0,
            [new SonarBeamReturn(20.0, 0.0, DepthBelowTransducerMetres: 9.0f)]);

        source.IngestPing(ping);

        var targetPos = GeodesicHelper.DirectProblem(PugetSound.Latitude, PugetSound.Longitude, 0.0, 20.0);
        var sample = source.Sample(targetPos);
        Assert.NotNull(sample);
        // Water level must NOT be subtracted; depth remains unreduced (9.0 + 1.0 = 10.0 m).
        Assert.Equal(10.0f, sample.Value.Depth, 2);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.Unreduced, sample.Value.VerticalReference);
        Assert.Null(sample.Value.VerticalDatumCode);
        Assert.Equal(WaterLevelStatus.DatumMismatch, source.LastWaterLevelResolution?.Status);
    }

    [Fact]
    public void IngestPing_PublishesActiveFanPolygonAndHazardFeatures()
    {
        using var source = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            HazardDepthThresholdMetres = 5.0,
            GridOptions = new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 64 },
        });

        var pose = new SonarVesselPose(PugetSound, Angle.FromDegrees(45), PingTime);
        var ping = new SonarPing(
            pose,
            maxRangeMetres: 120.0,
            horizontalFieldOfViewDegrees: 90.0,
            returns:
            [
                new SonarBeamReturn(30.0, 0.0, DepthBelowTransducerMetres: 14.0f),
                new SonarBeamReturn(25.0, 5.0, DepthBelowTransducerMetres: 3.2f, IsInWaterTarget: true),
                new SonarBeamReturn(40.0, -5.0, DepthBelowTransducerMetres: 4.5f),
            ]);

        source.IngestPing(ping);

        var features = source.CurrentFeatures;
        var fan = Assert.Single(features, f => f.Kind == ForwardSonarSource.FanFeatureKind);
        Assert.Equal(GeometryType.Surface, fan.GeometryType);
        Assert.True(fan.Coordinates.Count >= 5);
        Assert.Equal(fan.Coordinates[0], fan.Coordinates[^1]);

        var hazards = features.Where(f => f.Kind == ForwardSonarSource.HazardFeatureKind).ToList();
        Assert.Equal(2, hazards.Count);
        Assert.All(hazards, h => Assert.Equal(GeometryType.Point, h.GeometryType));
        // Sorted shoalest first.
        Assert.Equal(3.2, (double)hazards[0].Attributes["depthMetres"]!, 2);
        Assert.Equal(true, hazards[0].Attributes["isInWaterTarget"]);
    }

    [Fact]
    public void PolarReturn_ConvertsSlantRangeAzimuthAndDepressionAccurately()
    {
        // 100 m slant range, 0° azimuth (dead ahead), 30° depression -> horizontal = 50*sqrt(3) m, depth = 50 m.
        var ret = SonarBeamReturn.FromPolar(100.0, azimuthDegrees: 0.0, depressionDegrees: 30.0);
        Assert.Equal(50.0 * Math.Sqrt(3.0), ret.ForwardMetres, 6);
        Assert.Equal(0.0, ret.StarboardMetres, 6);
        Assert.Equal(50.0f, ret.DepthBelowTransducerMetres, 3);
    }

    private sealed class ConstantWaterLevelField(
        WaterLevelStatus status,
        double heightMeters,
        double? uncertaintyMeters,
        int? verticalDatumCode) : IWaterLevelField
    {
        private readonly WaterLevelSourceInfo _info = new("test-s104", WaterLevelSourceKind.Grid, verticalDatumCode);

        public IReadOnlyList<CoverageArea> Footprint => [];

        public WaterLevelBasis Basis => new(WaterLevelBasisKind.AtTime, PingTime.UtcDateTime, PingTime.UtcDateTime, [_info]);

        public AppliedWaterLevel? Sample(GeoPosition position) =>
            status == WaterLevelStatus.Applied
                ? new AppliedWaterLevel(heightMeters, uncertaintyMeters, _info, PingTime.UtcDateTime)
                : null;

        public WaterLevelAtPoint Resolve(GeoPosition position, int? depthDatum)
        {
            var sample = new AppliedWaterLevel(heightMeters, uncertaintyMeters, _info, PingTime.UtcDateTime);
            var agreement = VerticalDatumCheck.Compare(depthDatum, verticalDatumCode);
            return new WaterLevelAtPoint(status, _info, sample, agreement);
        }
    }
}
