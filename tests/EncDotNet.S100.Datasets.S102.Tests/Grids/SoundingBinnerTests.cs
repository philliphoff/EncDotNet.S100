using EncDotNet.S100.Datasets.S102.Grids;

namespace EncDotNet.S100.Datasets.S102.Tests.Grids;

/// <summary>
/// <see cref="SoundingBinner"/> snaps cell centres to multiples of the cell
/// size, applies the statistic per cell and leaves empty cells without a
/// depth (#1846).
/// </summary>
public sealed class SoundingBinnerTests
{
    // Three soundings in the cell centred on (10, 20) and one in the cell
    // centred on (20, 20); cell size 10.
    private static readonly Sounding[] Soundings =
    [
        new(8, 18, 5.0f, 0.3f),
        new(12, 22, 3.0f, 0.2f),
        new(14.9, 24.9, 7.0f, 0.5f),
        new(21, 19, -1.5f, 0.1f),
    ];

    [Theory]
    [InlineData(SoundingStatistic.Shoalest, 3.0f, 0.2f)]
    [InlineData(SoundingStatistic.Mean, 5.0f, 0.5f)]
    [InlineData(SoundingStatistic.Deepest, 7.0f, 0.5f)]
    public void Statistic_PicksTheCellDepthAndUncertainty(SoundingStatistic statistic, float depth, float uncertainty)
    {
        var grid = SoundingBinner.Bin(Soundings, 10, statistic);

        Assert.Equal(1, grid.Rows);
        Assert.Equal(2, grid.Columns);
        Assert.Equal(statistic, grid.Statistic);
        Assert.Equal(4, grid.PointCount);
        Assert.Equal(depth, grid.Depth[0], 5);
        Assert.Equal(-1.5f, grid.Depth[1]);
        Assert.NotNull(grid.Uncertainty);
        Assert.Equal(uncertainty, grid.Uncertainty[0]);
        Assert.Equal(0.1f, grid.Uncertainty[1]);
    }

    [Fact]
    public void Shoalest_IsTheLeastDepth_SoADryingHeightWins()
    {
        // A drying height (-0.5 m depth) is shoaler than any positive depth.
        var grid = SoundingBinner.Bin([new(0, 0, 2f), new(1, 1, -0.5f), new(2, 2, 0.5f)], 10, SoundingStatistic.Shoalest);

        Assert.Equal([-0.5f], grid.Depth);
    }

    [Fact]
    public void Origin_IsSnappedToAMultipleOfTheCellSize()
    {
        var binner = SoundingBinner.Create(103, 207, 131, 214, 10, SoundingStatistic.Shoalest);

        // 103 rounds to the cell centred on 100; 131 to 130; 207 to 210; 214 to 210.
        Assert.Equal(100, binner.OriginX);
        Assert.Equal(210, binner.OriginY);
        Assert.Equal(4, binner.Columns);
        Assert.Equal(1, binner.Rows);
    }

    [Fact]
    public void HalfwayBetweenCentres_GoesToTheCellAbove()
    {
        Assert.Equal(1, SoundingBinner.CellIndex(5, 10));
        Assert.Equal(0, SoundingBinner.CellIndex(4.999, 10));
        Assert.Equal(0, SoundingBinner.CellIndex(-5, 10));
        Assert.Equal(-1, SoundingBinner.CellIndex(-5.001, 10));
    }

    [Fact]
    public void EmptyCells_HaveNoDepth()
    {
        var grid = SoundingBinner.Bin([new(0, 0, 1f), new(20, 20, 2f)], 10, SoundingStatistic.Mean);

        Assert.Equal(3, grid.Rows);
        Assert.Equal(3, grid.Columns);
        Assert.Equal(1f, grid.Depth[0]);
        Assert.Equal(2f, grid.Depth[8]);
        Assert.Equal(7, grid.Depth.Count(float.IsNaN));
        Assert.Null(grid.Uncertainty);
        Assert.Equal(2, grid.CellsWithDepth);
    }

    [Fact]
    public void ShoalestTie_KeepsTheLargerUncertainty()
    {
        var grid = SoundingBinner.Bin([new(0, 0, 4f, 0.2f), new(1, 1, 4f, 0.6f), new(2, 2, 4f, 0.4f)], 10, SoundingStatistic.Shoalest);

        Assert.NotNull(grid.Uncertainty);
        Assert.Equal([0.6f], grid.Uncertainty);
    }

    [Fact]
    public void NaNDepths_AreIgnored()
    {
        var grid = SoundingBinner.Bin([new(0, 0, float.NaN), new(10, 0, 2f)], 10, SoundingStatistic.Shoalest);

        Assert.Equal(1, grid.Columns);
        Assert.Equal(10, grid.OriginX);
        Assert.Equal(1, grid.PointCount);
    }

    [Fact]
    public void SoundingOutsideTheGrid_IsRefused()
    {
        var binner = SoundingBinner.Create(0, 0, 10, 10, 10, SoundingStatistic.Shoalest);

        Assert.Throws<ArgumentOutOfRangeException>(() => binner.Add(30, 0, 1f));
    }

    [Fact]
    public void TooManyCells_IsRefused()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => SoundingBinner.Create(0, 0, 1_000_000, 1_000_000, 0.01, SoundingStatistic.Shoalest));

        Assert.Equal("cellSize", ex.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void InvalidCellSize_IsRefused(double cellSize) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SoundingBinner.Create(0, 0, 1, 1, cellSize, SoundingStatistic.Shoalest));

    [Fact]
    public void NoSoundings_IsRefused() =>
        Assert.Throws<ArgumentException>(() => SoundingBinner.Bin([], 1, SoundingStatistic.Shoalest));

    [Fact]
    public void AfterToGrid_AddIsRefused()
    {
        var binner = SoundingBinner.Create(0, 0, 1, 1, 1, SoundingStatistic.Shoalest);
        binner.ToGrid();

        Assert.Throws<InvalidOperationException>(() => binner.Add(0, 0, 1f));
    }
}
