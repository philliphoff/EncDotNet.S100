using EncDotNet.S100.Datasets.S102.Grids;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary>
/// <see cref="XyzReader"/> parses XYZ lines, detects points on a lattice and
/// bins scattered soundings (#1846).
/// </summary>
public sealed class XyzReaderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xyz-reader-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void PointsOnALattice_AreReadAsAGrid_InAnyOrder_WithGaps()
    {
        // A 3 x 2 lattice, 5 m apart, one node missing, lines shuffled.
        var scan = Scan("""
            320010 4500005 12
            320000 4500000 10
            320005 4500005 11.5
            320000 4500005 11
            320010 4500000 10.5
            """);

        Assert.Equal(5, scan.PointCount);
        Assert.Equal(new XyzLattice(320_000, 4_500_000, 5, 5, 3, 2), scan.Lattice);

        var grid = scan.ToSurveyGrid(ZPositive.Down, cellSize: null, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, grid.Rows);
        Assert.Equal(3, grid.Columns);
        Assert.Equal(320_000, grid.OriginX);
        Assert.Equal(4_500_000, grid.OriginY);
        Assert.Equal([10f, float.NaN, 10.5f, 11f, 11.5f, 12f], grid.Depth);
        Assert.Null(grid.Statistic);
        Assert.Equal(5, grid.PointCount);
    }

    [Fact]
    public void LatticeWithPrintingNoise_IsStillALattice()
    {
        // 1/1200 degree spacing printed to 7 decimals.
        var lines = new List<string>();
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                lines.Add($"{(-70 + (column / 1200.0)).ToString("F7", System.Globalization.CultureInfo.InvariantCulture)} {(41 + (row / 1200.0)).ToString("F7", System.Globalization.CultureInfo.InvariantCulture)} {row + column}");
            }
        }

        var lattice = Scan(string.Join('\n', lines)).Lattice;

        Assert.NotNull(lattice);
        Assert.Equal(4, lattice.Columns);
        Assert.Equal(3, lattice.Rows);
        Assert.Equal(1 / 1200.0, lattice.SpacingX, 7);
    }

    [Fact]
    public void ScatteredPoints_AreNotALattice_AndNeedACellSize()
    {
        var scan = Scan("0 0 1\n3.3 7.1 2\n9.2 1.7 3\n");

        Assert.Null(scan.Lattice);
        var ex = Assert.Throws<InvalidOperationException>(() => scan.ToSurveyGrid(ZPositive.Down, cellSize: null, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("cell size", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SparseLattice_IsNotALattice()
    {
        // Two points 100 apart on a 1 m lattice: 1 point in 50 nodes.
        Assert.Null(Scan("0 0 1\n1 1 1\n100 100 2\n").Lattice);
    }

    [Fact]
    public void OneColumn_IsNotALattice() => Assert.Null(Scan("0 0 1\n0 1 2\n0 2 3\n").Lattice);

    [Fact]
    public void TwoPointsOnOneNode_AreNotAGrid_ButCanBeBinned()
    {
        // 4 nodes, 4 points, but two share (1, 1) and (0, 1) is empty.
        var scan = Scan("0 0 1\n1 0 2\n1 1 3\n1 1 4\n");
        Assert.NotNull(scan.Lattice);

        Assert.Throws<InvalidOperationException>(() => scan.ReadGrid(ZPositive.Down, TestContext.Current.CancellationToken));

        var grid = scan.ToSurveyGrid(ZPositive.Down, cellSize: 1, SoundingStatistic.Deepest, TestContext.Current.CancellationToken);
        Assert.Equal(SoundingStatistic.Deepest, grid.Statistic);
        Assert.Equal([1f, 2f, float.NaN, 4f], grid.Depth);
    }

    [Fact]
    public void CellSizeEqualToTheLatticeSpacing_ReadsTheLatticeUnshifted()
    {
        // Nodes at 2.5, 7.5: binning with 5 m cells would move them to 5, 10.
        var scan = Scan("2.5 2.5 1\n7.5 2.5 2\n2.5 7.5 3\n7.5 7.5 4\n");

        var grid = scan.ToSurveyGrid(ZPositive.Down, cellSize: 5, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(grid.Statistic);
        Assert.Equal(2.5, grid.OriginX);
        Assert.Equal(2.5, grid.OriginY);
    }

    [Fact]
    public void CellSizeOtherThanTheLatticeSpacing_Bins()
    {
        var scan = Scan("0 0 1\n1 0 2\n0 1 3\n1 1 4\n");

        var grid = scan.ToSurveyGrid(ZPositive.Down, cellSize: 4, SoundingStatistic.Mean, TestContext.Current.CancellationToken);

        Assert.Equal(SoundingStatistic.Mean, grid.Statistic);
        Assert.Equal([2.5f], grid.Depth);
        Assert.Equal(0, grid.OriginX);
    }

    [Theory]
    [InlineData(ZPositive.Up, SoundingStatistic.Shoalest, -4f)]
    [InlineData(ZPositive.Up, SoundingStatistic.Deepest, 3f)]
    [InlineData(ZPositive.Down, SoundingStatistic.Shoalest, -3f)]
    [InlineData(ZPositive.Down, SoundingStatistic.Deepest, 4f)]
    public void Binning_AppliesTheSignBeforeTheStatistic(ZPositive positive, SoundingStatistic statistic, float depth)
    {
        // z = 4 and z = -3 in one cell. Up: depths -4 and 3; down: 4 and -3.
        var scan = Scan("0.1 0.1 4\n0.2 0.3 -3\n");

        var grid = scan.Bin(positive, 1, statistic, TestContext.Current.CancellationToken);

        Assert.Equal([depth], grid.Depth);
    }

    [Fact]
    public void Separators_Comments_AndAHeader_AreAccepted()
    {
        var scan = Scan("""
            # survey 42
            Easting,Northing,Depth

            0,0,1.5
            1 ,  0 ,2.5
            # a comment between points
            0;1;3.5
            1	1	4.5
            """);

        Assert.Equal(4, scan.PointCount);
        var grid = scan.ReadGrid(ZPositive.Down, TestContext.Current.CancellationToken);
        Assert.Equal([1.5f, 2.5f, 3.5f, 4.5f], grid.Depth);
    }

    [Fact]
    public void FourthColumn_IsTheUncertainty()
    {
        var scan = Scan("0 0 1 0.25\n1 0 2 0.5\n");

        Assert.True(scan.HasUncertainty);
        Assert.Null(scan.Lattice); // One row.
        var grid = scan.Bin(ZPositive.Down, 1, SoundingStatistic.Shoalest, TestContext.Current.CancellationToken);
        Assert.NotNull(grid.Uncertainty);
        Assert.Equal([0.25f, 0.5f], grid.Uncertainty);
    }

    [Fact]
    public void NaNDepths_AreSkipped()
    {
        var scan = Scan("0 0 nan\n0 0 1\n1 0 2\n0 1 3\n1 1 NaN\n");

        Assert.Equal(3, scan.PointCount);
    }

    [Theory]
    [InlineData("0 0 1\n1 1 2 3\n", "has 4 values; the lines before it have 3", 2)]
    [InlineData("0 0 1\n1 1\n", "has 2 values", 2)]
    [InlineData("0 0 1 2 3\n", "has 5 values", 1)]
    [InlineData("0 0 1\nx y z\n", "isn't all numbers", 2)]
    [InlineData("x y z\na b c\n", "isn't all numbers", 2)]
    [InlineData("0 0 Infinity\n", "isn't a finite number", 1)]
    public void MalformedLine_IsRefused(string text, string message, long line)
    {
        var ex = Assert.Throws<GridFileFormatException>(() => Scan(text));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
        Assert.Equal(line, ex.LineNumber);
        Assert.Equal("XYZ", ex.Format);
    }

    [Fact]
    public void NoPoints_IsRefused() =>
        Assert.Throws<GridFileFormatException>(() => Scan("# nothing here\nx y z\n"));

    [Fact]
    public void Path_ReadsTheSidecarPrj()
    {
        var path = Path.Combine(_directory, "points.xyz");
        File.WriteAllText(path, "0 0 1\n1 0 2\n0 1 3\n1 1 4\n");
        File.WriteAllText(Path.Combine(_directory, "points.prj"), "EPSG:4326");

        var scan = XyzReader.Scan(path, TestContext.Current.CancellationToken);
        var grid = scan.ReadGrid(ZPositive.Up, TestContext.Current.CancellationToken);

        Assert.Equal(4326, scan.HorizontalCrs);
        Assert.Equal(4326, grid.HorizontalCrs);
        Assert.Equal("EPSG:4326", grid.HorizontalReferenceSystem);
        Assert.Equal([-1f, -2f, -3f, -4f], grid.Depth);
    }

    [Fact]
    public void LargeScatteredFile_IsBinnedFromAStream()
    {
        // 300,000 pseudo-random soundings in a 100 m square, 10 m cells.
        var path = Path.Combine(_directory, "large.xyz");
        var random = new Random(1846);
        using (var writer = File.CreateText(path))
        {
            for (int i = 0; i < 300_000; i++)
            {
                double x = random.NextDouble() * 100;
                double y = random.NextDouble() * 100;
                writer.WriteLine(FormattableString.Invariant($"{x:F3} {y:F3} {10 + (x / 10):F2}"));
            }
        }

        var scan = XyzReader.Scan(path, TestContext.Current.CancellationToken);
        Assert.Null(scan.Lattice);
        var grid = scan.Bin(ZPositive.Down, 10, SoundingStatistic.Shoalest, TestContext.Current.CancellationToken);

        Assert.Equal(300_000, grid.PointCount);
        Assert.Equal(11, grid.Columns);
        Assert.Equal(11, grid.Rows);
        Assert.Equal(0, grid.OriginX);
        // The shoalest sounding in column 0 (x < 5) is close to 10 m.
        Assert.InRange(grid.Depth[0], 10f, 10.05f);
    }

    private static XyzScan Scan(string text) =>
        XyzReader.Scan(() => new StringReader(text), TestContext.Current.CancellationToken);
}
