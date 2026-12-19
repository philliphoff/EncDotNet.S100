using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>A recorded sonar session reopens as an ordinary S-102 dataset (#2137).</summary>
public sealed class LiveSonarExportTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("live-sonar-export-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void SimulatedPings_ExportToS102_ThatTheProcessorSamples()
    {
        var start = new GeoPosition(47.62, -122.36);
        var offsets = new SonarTransducerOffsets { DepthBelowWaterlineMetres = 2 };
        var simulator = new ForwardSonarSimulator(
            depthSource: null,
            waterLevelFieldProvider: null,
            offsets,
            new ForwardSonarSimulatorOptions
            {
                MaxRangeMetres = 60,
                HorizontalFieldOfViewDegrees = 60,
                OmitUnchartedReturns = false,
                FallbackDepthMetres = 15,
            });
        using var sonar = new ForwardSonarSource(new ForwardSonarSourceOptions { TransducerOffsets = offsets });
        using var recorder = new LiveBathymetryRecorder(sonar);
        for (var i = 0; i < 5; i++)
        {
            var at = GeodesicHelper.DirectProblem(start.Latitude, start.Longitude, 30, i * 5);
            simulator.EmitPing(sonar, new SonarVesselPose(at, Angle.FromDegrees(30), new DateTimeOffset(2026, 6, 15, 12, 0, i, TimeSpan.Zero)));
        }

        var export = recorder.Export(new LiveBathymetryExportOptions { AllowUnreducedDepths = true });
        var path = Path.Combine(_directory, "102TEST.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(export.Dataset), path);

        using (var file = PureHdfFile.Open(path))
        {
            var read = S102DatasetReader.Read(file);
            Assert.Equal(32610, read.HorizontalCRS);
            Assert.Empty(S102DatasetRules.Validate(read).Findings);
        }

        using var manager = new PortrayalCatalogueManager();
        manager.SetSource("S-102", Specification.CreatePortrayalCatalogueSource("S-102"));
        using var processor = new S102DatasetProcessor(path, manager, TestLuaEngine.Create(), new ProjNetCrsTransformFactory());
        var probe = GeodesicHelper.DirectProblem(start.Latitude, start.Longitude, 30, 40);
        var depth = processor.SampleBaseDepth(probe.Latitude, probe.Longitude);
        Assert.NotNull(depth);
        Assert.Equal(15.0, depth.Value.DepthMetres, 2);
    }
}
