using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.NetCdf;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Conversion;
using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;
using SkiaSharp;
using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="NetCdfCurrentConverter"/> (#1845) on curvilinear grids and
/// meshes: S-111 data coding format 3 (ungeorectified grid) at the model's
/// own points, which the reader, the processor's rules and its portrayal take.
/// </summary>
public sealed class NetCdfCurrentPointConverterTests : IDisposable
{
    private const double MetresPerSecondToKnots = 3600.0 / 1852.0;

    private readonly string _directory = Directory.CreateTempSubdirectory("s111-netcdf-points-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string PathFor(string name) => Path.Combine(_directory, name);

    private static double Knots(double east, double north) => Math.Sqrt(east * east + north * north) * MetresPerSecondToKnots;

    private static double Toward(double east, double north) => (Math.Atan2(east, north) * 180 / Math.PI + 360) % 360;

    [Fact]
    public async Task A_ROMS_grid_converts_to_format_3_that_reads_validates_and_draws()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteCurvilinearCurrentNetCdf4(PathFor("roms.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { SourceName = "roms.nc" }, Ct);

        Assert.Equal(3, result.DataCodingFormat);
        Assert.Equal(NetCdfGridGeometry.Curvilinear, result.Geometry);
        Assert.Null(result.Grid);
        Assert.Equal(11, result.NodeCount);
        Assert.Equal(0f, result.SurfaceCurrentDepth);
        var points = Assert.IsType<S111DatasetData.StationSeries>(result.Dataset).Dataset;
        Assert.Equal(3, points.DataCodingFormat);
        Assert.Contains("at the curvilinear grid's own points (lat_rho, lon_rho; u and v averaged from their staggered points), not interpolated", points.MethodCurrentsProduct);
        Assert.Contains("velocity along the grid's axes, turned to east and north by the grid angle", points.MethodCurrentsProduct);

        var path = PathFor("roms.h5");
        PureHdfWriter.Write(result.Encode(), path);
        using (var file = PureHdfFile.Open(path))
        {
            var read = Assert.IsType<S111DatasetData.StationSeries>(S111DatasetReader.ReadAny(file)).Dataset;
            Assert.Equal(3, read.DataCodingFormat);
            Assert.Equal(11, read.Stations.Count);
            Assert.Equal(PointHours.Select(h => Run.AddHours(h)), Enumerable.Range(0, PointHours.Length).Select(read.Stations[0].TimeAt));

            // The first node is rho point (1, 1); the land point (2, 2) is left out.
            var (latitude, longitude) = RhoPosition(1, 1, 30);
            Assert.Equal(latitude, read.Stations[0].Latitude, 9);
            Assert.Equal(longitude, read.Stations[0].Longitude, 9);
            var (east, north) = RhoCurrent(1, 1, 2);
            Assert.Equal(Math.Round(Knots(east, north), 2), read.Stations[0].SpeedsKnots[2], 4);
            Assert.Equal(Toward(east, north), read.Stations[0].DirectionsDegreesTrue[2], 1);
            var (landLatitude, landLongitude) = RhoPosition(2, 2, 30);
            Assert.DoesNotContain(read.Stations, s => Math.Abs(s.Latitude - landLatitude) < 1e-9 && Math.Abs(s.Longitude - landLongitude) < 1e-9);
        }

        using var catalogues = S111TestCatalogues.Create();
        using var processor = new S111DatasetProcessor(path, catalogues, new ProjNetCrsTransformFactory());
        var report = Assert.IsType<ValidationReport>(processor.Validate());
        Assert.Empty(report.Findings);
        Assert.Equal(PointHours.Select(h => Run.AddHours(h)), processor.AvailableTimes);

        using var bitmap = await processor.RenderHeadlessAsync(
            256, 256, new RenderContext { TimeStep = processor.AvailableTimes[1] }, cancellationToken: Ct);
        Assert.Contains(
            Enumerable.Range(0, bitmap.Width).SelectMany(x => Enumerable.Range(0, bitmap.Height).Select(y => bitmap.GetPixel(x, y))),
            color => color != SKColors.White);
    }

    [Fact]
    public void An_FVCOM_mesh_converts_its_element_centres_and_leaves_out_a_dry_one()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteFvcomCurrentNetCdf4(PathFor("fvcom.nc")), new NetCdfCurrentGridOptions { Depth = 0 });

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions(), Ct);

        Assert.Equal(3, result.DataCodingFormat);
        Assert.Equal(NetCdfGridGeometry.Unstructured, result.Geometry);
        Assert.Equal(MeshElements.Length - 1, result.NodeCount);
        var points = Assert.IsType<S111DatasetData.StationSeries>(result.Dataset).Dataset;
        Assert.Contains("at the mesh's own points (latc, lonc), not interpolated", points.MethodCurrentsProduct);
        Assert.Equal(["Node_001", "Node_002", "Node_003", "Node_004"], points.Stations.Select(s => s.Identifier));
        Assert.Equal(MeshElements[4].Latitude, points.Stations[3].Latitude, 5);
        var (east, north) = MeshCurrent(4, 0);
        Assert.Equal(Math.Round(Knots(east, north), 2), points.Stations[3].SpeedsKnots[0], 4);

        var path = PathFor("fvcom.h5");
        PureHdfWriter.Write(result.Encode(), path);
        using var catalogues = S111TestCatalogues.Create();
        using var processor = new S111DatasetProcessor(path, catalogues, new ProjNetCrsTransformFactory());
        Assert.Empty(Assert.IsType<ValidationReport>(processor.Validate()).Findings);
    }

    [Fact]
    public void A_bounding_box_keeps_the_points_inside_it()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteUgridCurrentNetCdf3(PathFor("ugrid.nc")));

        var result = NetCdfCurrentConverter.Convert(
            grid, new S111ConversionOptions { Bounds = new BoundingBox(50.0, -1.5, 50.2, -1.2) }, Ct);

        var points = Assert.IsType<S111DatasetData.StationSeries>(result.Dataset).Dataset;
        Assert.Equal(3, result.NodeCount);
        Assert.Equal(MeshElements.Take(3).Select(e => e.Latitude), points.Stations.Select(s => Math.Round(s.Latitude, 5)));
    }

    [Fact]
    public void A_bounding_box_with_no_point_is_refused_with_the_points_extent()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteUgridCurrentNetCdf3(PathFor("ugrid.nc")));

        var error = Assert.Throws<GridConversionException>(() => NetCdfCurrentConverter.Convert(
            grid, new S111ConversionOptions { Bounds = new BoundingBox(51, 2, 52, 3) }, Ct));

        Assert.Equal(GridConversionError.NoNodeInBounds, error.Error);
        Assert.Contains("holds no point", error.Message);
        Assert.Contains("the file's 5 points span -1.45,50.05,-1.1,50.4 (west,south,east,north)", error.Message);
    }

    [Fact]
    public void Times_and_steps_are_chosen_as_for_a_grid()
    {
        using var grid = NetCdfCurrentGrid.Open(WriteUgridCurrentNetCdf3(PathFor("ugrid.nc")));

        var result = NetCdfCurrentConverter.Convert(grid, new S111ConversionOptions { Step = TimeSpan.FromHours(2) }, Ct);

        Assert.Equal([Run, Run.AddHours(2)], result.Times);
        var points = Assert.IsType<S111DatasetData.StationSeries>(result.Dataset).Dataset;
        Assert.All(points.Stations, s => Assert.Equal(2, s.NumberOfTimes));
        var (east, north) = MeshCurrent(1, 2);
        Assert.Equal(Math.Round(Knots(east, north), 2), points.Stations[1].SpeedsKnots[1], 4);
    }
}
