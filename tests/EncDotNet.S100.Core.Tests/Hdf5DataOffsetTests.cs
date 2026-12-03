using EncDotNet.S100.Hdf5;

namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// <see cref="Hdf5DataOffset.IsReducedCellCentreGrid"/>: <c>dataOffsetCode</c>
/// 5 with a values array one row and one column smaller than the grid points
/// (S-104 Ed 2.0.0 §10.2.2.7 Note, S-111 Ed 2.0.0 §7.9; #1849).
/// </summary>
public sealed class Hdf5DataOffsetTests
{
    [Fact]
    public void Code5_WithReducedTwoDimensionalShape_IsTheCellCentreForm()
    {
        Assert.True(Hdf5DataOffset.IsReducedCellCentreGrid(5, [3UL, 4UL], 4, 5));
    }

    [Fact]
    public void Code5_WithReducedOneDimensionalShape_IsTheCellCentreForm()
    {
        Assert.True(Hdf5DataOffset.IsReducedCellCentreGrid(5, [12UL], 4, 5));
    }

    [Theory]
    [InlineData(5, 4UL, 5UL)] // full size, as the S-164 datasets write it
    [InlineData(5, 3UL, 5UL)] // only the rows reduced
    [InlineData(5, 4UL, 4UL)] // only the columns reduced
    [InlineData(5, 4UL, 3UL)] // transposed
    [InlineData(1, 3UL, 4UL)]
    [InlineData(2, 3UL, 4UL)]
    public void OtherCodesOrShapes_AreNot(int code, ulong rows, ulong columns)
    {
        Assert.False(Hdf5DataOffset.IsReducedCellCentreGrid(code, [rows, columns], 4, 5));
    }

    [Fact]
    public void NoCodeOrUnknownShapeOrNoCells_AreNot()
    {
        Assert.False(Hdf5DataOffset.IsReducedCellCentreGrid(null, [3UL, 4UL], 4, 5));
        Assert.False(Hdf5DataOffset.IsReducedCellCentreGrid(5, null, 4, 5));
        Assert.False(Hdf5DataOffset.IsReducedCellCentreGrid(5, [0UL, 4UL], 1, 5));
        Assert.False(Hdf5DataOffset.IsReducedCellCentreGrid(5, [], 4, 5));
    }
}
