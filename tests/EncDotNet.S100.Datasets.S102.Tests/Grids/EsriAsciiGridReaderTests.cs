using EncDotNet.S100.Datasets.S102.Grids;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary>
/// <see cref="EsriAsciiGridReader"/> reads header variants, flips the
/// north-first rows and moves a corner origin to the south-west cell centre
/// (#1846).
/// </summary>
public sealed class EsriAsciiGridReaderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("esri-ascii-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void CornerOrigin_MovesHalfACellIn_AndRowsAreFlipped()
    {
        var grid = Read("""
            ncols 3
            nrows 2
            xllcorner 1000
            yllcorner 2000
            cellsize 10
            NODATA_value -9999
            1 2 3
            4 5 -9999
            """, ZPositive.Down);

        Assert.Equal(2, grid.Rows);
        Assert.Equal(3, grid.Columns);
        Assert.Equal(1005, grid.OriginX);
        Assert.Equal(2005, grid.OriginY);
        Assert.Equal(10, grid.SpacingX);
        Assert.Equal(10, grid.SpacingY);
        // Row 0 is the file's last (southern) row.
        Assert.Equal([4f, 5f, float.NaN, 1f, 2f, 3f], grid.Depth);
        Assert.Null(grid.Uncertainty);
        Assert.Null(grid.HorizontalCrs);
        Assert.Null(grid.Statistic);
        Assert.Equal(5, grid.CellsWithDepth);
    }

    [Fact]
    public void CentreOrigin_AndUppercaseKeys_AndDxDy()
    {
        var grid = Read("""
            NCOLS 2
            NROWS 2
            XLLCENTER -70.5
            YLLCENTER 41.25
            DX 0.001
            DY 0.0005
            1 2
            3 4
            """, ZPositive.Down);

        Assert.Equal(-70.5, grid.OriginX);
        Assert.Equal(41.25, grid.OriginY);
        Assert.Equal(0.001, grid.SpacingX);
        Assert.Equal(0.0005, grid.SpacingY);
        Assert.Equal([3f, 4f, 1f, 2f], grid.Depth);
    }

    [Fact]
    public void PositiveUp_NegatesElevations()
    {
        var grid = Read("""
            ncols 2
            nrows 1
            xllcorner 0
            yllcorner 0
            cellsize 1
            -12.5 3
            """, ZPositive.Up);

        Assert.Equal([12.5f, -3f], grid.Depth);
    }

    [Fact]
    public void ValuesMayWrapAcrossLines_AndNaNHasNoDepth()
    {
        var grid = Read("ncols 3\nnrows 2\nxllcorner 0\nyllcorner 0\ncellsize 1\n\n1 2\n3 4 nan\n6\n", ZPositive.Down);

        Assert.Equal([4f, float.NaN, 6f, 1f, 2f, 3f], grid.Depth);
    }

    [Fact]
    public void WithoutNoData_EveryValueIsADepth()
    {
        var grid = Read("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n-9999\n", ZPositive.Down);

        Assert.Equal([-9999f], grid.Depth);
    }

    [Fact]
    public void ManyValuesOnOneLine_AreAllRead()
    {
        int columns = 200;
        var values = string.Join(' ', Enumerable.Range(0, columns));
        var grid = Read($"ncols {columns}\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n{values}\n", ZPositive.Down);

        Assert.Equal(Enumerable.Range(0, columns).Select(v => (float)v), grid.Depth);
    }

    [Fact]
    public void PrjFile_IdentifiesTheCrs()
    {
        var path = Path.Combine(_directory, "grid.asc");
        File.WriteAllText(path, "ncols 1\nnrows 1\nxllcorner 500000\nyllcorner 4000000\ncellsize 2\n5\n");
        File.WriteAllText(Path.ChangeExtension(path, ".prj"), EsriUtm18NWkt);

        var grid = EsriAsciiGridReader.Read(path, ZPositive.Down, TestContext.Current.CancellationToken);

        Assert.Equal(32618, grid.HorizontalCrs);
        Assert.Equal(EsriUtm18NWkt, grid.HorizontalReferenceSystem);
        Assert.Equal(500_001, grid.OriginX);
    }

    [Fact]
    public void UnidentifiedPrj_KeepsItsTextWithoutACode()
    {
        var path = Path.Combine(_directory, "grid.asc");
        File.WriteAllText(path, "ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 2\n5\n");
        File.WriteAllText(Path.ChangeExtension(path, ".prj"), "Projection UTM\nZone 18\n");

        var grid = EsriAsciiGridReader.Read(path, ZPositive.Down, TestContext.Current.CancellationToken);

        Assert.Null(grid.HorizontalCrs);
        Assert.StartsWith("Projection UTM", grid.HorizontalReferenceSystem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1\n", "no ncols")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nxllcenter 0\nyllcorner 0\ncellsize 1\n1\n", "exactly one of xllcorner and xllcenter")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\n1\n", "cellsize, or dx and dy")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\ndx 1\ndy 1\n1\n", "cellsize, or dx and dy")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize -1\n1\n", "must be positive")]
    [InlineData("ncols 1.5\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1\n", "positive whole number")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\nbyteorder 1\n1\n", "'byteorder' isn't an ESRI ASCII grid header key")]
    [InlineData("ncols 1\nncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1\n", "ncols twice")]
    [InlineData("ncols 2\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1\n", "has 1 values")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1 2\n", "more than the 1 values")]
    [InlineData("ncols 2\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1 x\n", "'x' isn't a number")]
    [InlineData("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n", "header but no values")]
    public void MalformedFile_IsRefused(string text, string message)
    {
        var ex = Assert.Throws<GridFileFormatException>(() => Read(text, ZPositive.Down));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
        Assert.Equal("ESRI ASCII grid", ex.Format);
    }

    [Fact]
    public void ToS102Dataset_NeedsACrs()
    {
        var grid = Read("ncols 1\nnrows 1\nxllcorner 0\nyllcorner 0\ncellsize 1\n1\n", ZPositive.Down);

        var ex = Assert.Throws<InvalidOperationException>(() => grid.ToS102Dataset(new SurveyGridConversionOptions { VerticalDatum = 12, IssueDate = "20240101" }));
        Assert.Contains("HorizontalCrs", ex.Message, StringComparison.Ordinal);
    }

    // ESRI-flavoured WKT 1, as ArcGIS writes it: no AUTHORITY, D_ datum names.
    internal const string EsriUtm18NWkt =
        "PROJCS[\"WGS_1984_UTM_Zone_18N\",GEOGCS[\"GCS_WGS_1984\",DATUM[\"D_WGS_1984\",SPHEROID[\"WGS_1984\",6378137.0,298.257223563]]," +
        "PRIMEM[\"Greenwich\",0.0],UNIT[\"Degree\",0.0174532925199433]],PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"False_Easting\",500000.0]," +
        "PARAMETER[\"False_Northing\",0.0],PARAMETER[\"Central_Meridian\",-75.0],PARAMETER[\"Scale_Factor\",0.9996],PARAMETER[\"Latitude_Of_Origin\",0.0]," +
        "UNIT[\"Meter\",1.0]]";

    private static SurveyGrid Read(string text, ZPositive positive) =>
        EsriAsciiGridReader.Read(new StringReader(text), positive, TestContext.Current.CancellationToken);
}
