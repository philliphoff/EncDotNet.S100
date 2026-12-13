using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary>
/// <see cref="SurveyGrid.ToS102Dataset"/> maps text-format grids to S-102
/// that the writer writes and the S-102 rules accept (#1846).
/// </summary>
public sealed class SurveyGridTests : IDisposable
{
    private const float Fill = S102DatasetWriter.FillValue;

    private readonly string _directory = Directory.CreateTempSubdirectory("survey-grid-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void ToS102Dataset_FillsCellsWithoutData()
    {
        var grid = new SurveyGrid
        {
            Rows = 1,
            Columns = 3,
            OriginX = 10,
            OriginY = 20,
            SpacingX = 2,
            SpacingY = 3,
            Depth = [5f, float.NaN, 7f],
            Uncertainty = [0.5f, 0.6f, float.NaN],
        };

        var dataset = grid.ToS102Dataset(new SurveyGridConversionOptions { HorizontalCrs = 32618, VerticalDatum = 12, IssueDate = "20240102" });

        var coverage = Assert.Single(dataset.Coverages);
        Assert.Equal([new BathymetryValue(5f, 0.5f), new BathymetryValue(Fill, Fill), new BathymetryValue(7f, Fill)], coverage.Values);
        Assert.Equal(20, coverage.OriginLatitude);
        Assert.Equal(10, coverage.OriginLongitude);
        Assert.Equal(3, coverage.SpacingLatitudinal);
        Assert.Equal(2, coverage.SpacingLongitudinal);
        Assert.Equal("0,0", coverage.StartSequence);
    }

    [Fact]
    public void ToS102Dataset_NeedsAVerticalDatumAndADate()
    {
        var grid = SoundingBinner.Bin([new(0, 0, 1f)], 1, SoundingStatistic.Shoalest);

        Assert.Throws<InvalidOperationException>(() => grid.ToS102Dataset(new SurveyGridConversionOptions { HorizontalCrs = 4326, IssueDate = "20240101" }));
        Assert.Throws<InvalidOperationException>(() => grid.ToS102Dataset(new SurveyGridConversionOptions { HorizontalCrs = 4326, VerticalDatum = 12 }));
    }

    [Fact]
    public void EsriAsciiGrid_OnUtm_WritesS102_ThatPassesTheRules()
    {
        var grid = EsriAsciiGridReader.Read(
            new StringReader("ncols 4\nnrows 3\nxllcorner 320000\nyllcorner 4500000\ncellsize 4\nnodata_value -9999\n" +
                "-10 -11 -12 -13\n-9 -9999 -8 -7\n-5 -4 -3 -2\n"),
            ZPositive.Up,
            TestContext.Current.CancellationToken);

        var read = WriteAndRead(grid.ToS102Dataset(new SurveyGridConversionOptions { HorizontalCrs = 32618, VerticalDatum = 12, IssueDate = "20240615" }));

        var coverage = Assert.Single(read.Coverages);
        Assert.Equal(4_500_002, coverage.OriginLatitude);
        Assert.Equal(320_002, coverage.OriginLongitude);
        Assert.Equal(new BathymetryValue(5f, Fill), coverage.Values[0]);
        Assert.Equal(new BathymetryValue(Fill, Fill), coverage.Values[5]);
        Assert.Equal(new BathymetryValue(13f, Fill), coverage.Values[11]);
        var report = S102DatasetRules.Validate(read, new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() });
        Assert.Empty(report.Findings);
    }

    [Fact]
    public void BinnedGeographicSoundings_WriteS102_ThatPassesTheRules()
    {
        var grid = SoundingBinner.Bin(
            [new(-70.0001, 41.0001, 12f, 0.4f), new(-70.0003, 41.0002, 11f, 0.3f), new(-69.9982, 41.0019, 15f, 0.5f)],
            0.001,
            SoundingStatistic.Shoalest);

        var read = WriteAndRead(grid.ToS102Dataset(new SurveyGridConversionOptions { HorizontalCrs = 4326, VerticalDatum = 12, IssueDate = "20240615" }));

        var coverage = Assert.Single(read.Coverages);
        Assert.Equal(41.0, coverage.OriginLatitude, 9);
        Assert.Equal(-70.0, coverage.OriginLongitude, 9);
        Assert.Equal(new BathymetryValue(11f, 0.3f), coverage.Values[0]);
        Assert.Empty(S102DatasetRules.Validate(read).Findings);
    }

    private S102Dataset WriteAndRead(S102Dataset dataset)
    {
        var path = Path.Combine(_directory, "bathymetry.h5");
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), path);
        using var file = PureHdfFile.Open(path);
        return S102DatasetReader.Read(file);
    }
}
