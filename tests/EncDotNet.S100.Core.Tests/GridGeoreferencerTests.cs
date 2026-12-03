using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// <see cref="GridGeoreferencer"/> treats grid positions as cell centres, as
/// the coverage renderers do: <see cref="GridGeoreferencer.ToGrid"/> finds
/// the cell whose position is nearest, not the one whose corner is below
/// (#1849).
/// </summary>
public sealed class GridGeoreferencerTests
{
    private static readonly GridGeoreferencer Georeferencer = new(
        new GridMetadata
        {
            NumRows = 3,
            NumColumns = 4,
            OriginLatitude = 10.0,
            OriginLongitude = 20.0,
            SpacingLatitudinal = 1.0,
            SpacingLongitudinal = 2.0,
        },
        "EPSG:4326");

    [Theory]
    [InlineData(20.0, 10.0, 0, 0)]
    [InlineData(19.1, 9.6, 0, 0)]
    [InlineData(20.9, 10.4, 0, 0)]
    [InlineData(21.1, 10.6, 1, 1)]
    [InlineData(18.9, 9.4, -1, -1)]
    [InlineData(26.0, 12.0, 2, 3)]
    public void ToGrid_FindsTheCellCentredOnTheNearestGridPosition(double x, double y, int row, int column)
    {
        Assert.Equal((row, column), Georeferencer.ToGrid(x, y));
    }

    [Fact]
    public void ToGrid_InvertsToNative()
    {
        var (x, y) = Georeferencer.ToNative(2, 3);

        Assert.Equal((2, 3), Georeferencer.ToGrid(x, y));
    }
}
