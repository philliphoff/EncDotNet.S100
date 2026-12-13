using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// <see cref="GridMetadata.CellExtent"/>: the area a regular grid's points
/// represent, half a spacing outside the outer points (S-104 and S-111
/// Ed 2.0.0 §7.9, S-102 Ed 3.0.0 §4.2.1.1.6; #1849).
/// </summary>
public sealed class GridCellExtentTests
{
    [Fact]
    public void GeographicGrid_RunsHalfASpacingOutsideTheOuterPoints()
    {
        // Points at 50.0, 50.25, 50.5 N and 1.5, 1.375, 1.25, 1.125 W.
        var grid = Grid(originLatitude: 50.0, originLongitude: -1.5, spacingLatitudinal: 0.25, spacingLongitudinal: 0.125, rows: 3, columns: 4);

        AssertBox(grid.CellExtent, south: 49.875, west: -1.5625, north: 50.625, east: -1.0625);
    }

    [Fact]
    public void ProjectedGrid_IsInNativeMetres()
    {
        var grid = Grid(originLatitude: 5_750_000, originLongitude: 592_000, spacingLatitudinal: 100, spacingLongitudinal: 50, rows: 10, columns: 20);

        AssertBox(grid.CellExtent, south: 5_749_950, west: 591_975, north: 5_750_950, east: 592_975);
    }

    [Fact]
    public void NegativeSpacing_StillRunsSouthToNorthAndWestToEast()
    {
        // A top-down grid: the origin is the north-east point.
        var grid = Grid(originLatitude: 10.0, originLongitude: 20.5, spacingLatitudinal: -1.0, spacingLongitudinal: -0.5, rows: 3, columns: 4);

        AssertBox(grid.CellExtent, south: 7.5, west: 18.75, north: 10.5, east: 20.75);
    }

    [Fact]
    public void SinglePoint_IsOneCellAroundIt()
    {
        var grid = Grid(originLatitude: 0, originLongitude: 0, spacingLatitudinal: 2, spacingLongitudinal: 4, rows: 1, columns: 1);

        AssertBox(grid.CellExtent, south: -1, west: -2, north: 1, east: 2);
    }

    [Fact]
    public void StaticForm_MatchesTheProperty()
    {
        var grid = Grid(originLatitude: 50.0, originLongitude: -1.5, spacingLatitudinal: 0.25, spacingLongitudinal: 0.125, rows: 3, columns: 4);

        Assert.Equal(grid.CellExtent, GridMetadata.GetCellExtent(50.0, -1.5, 0.25, 0.125, 3, 4));
    }

    [Fact]
    public void ViewportRegion_UsesTheSameFootprint()
    {
        // A viewport that only covers the outer half cell east of the last
        // column still samples that column; one just past it samples nothing.
        var grid = Grid(originLatitude: 0, originLongitude: 0, spacingLatitudinal: 1, spacingLongitudinal: 1, rows: 4, columns: 4);

        var inside = GridRegion.FromViewport(Viewport(south: 1, west: 3.2, north: 2, east: 3.4), grid);
        var outside = GridRegion.FromViewport(Viewport(south: 1, west: 3.6, north: 2, east: 3.8), grid);

        Assert.Equal(3, inside.ColStart);
        Assert.Equal(4, inside.ColEnd);
        Assert.Equal(outside.ColStart, outside.ColEnd);
    }

    private static GridMetadata Grid(
        double originLatitude, double originLongitude,
        double spacingLatitudinal, double spacingLongitudinal,
        int rows, int columns) => new()
        {
            NumRows = rows,
            NumColumns = columns,
            OriginLatitude = originLatitude,
            OriginLongitude = originLongitude,
            SpacingLatitudinal = spacingLatitudinal,
            SpacingLongitudinal = spacingLongitudinal,
        };

    private static Viewport Viewport(double south, double west, double north, double east) => new()
    {
        MinLatitude = south,
        MaxLatitude = north,
        MinLongitude = west,
        MaxLongitude = east,
        WidthPixels = 100,
        HeightPixels = 100,
        ScaleDenominator = 50_000,
    };

    private static void AssertBox(BoundingBox box, double south, double west, double north, double east)
    {
        Assert.Equal(south, box.SouthLatitude, 9);
        Assert.Equal(west, box.WestLongitude, 9);
        Assert.Equal(north, box.NorthLatitude, 9);
        Assert.Equal(east, box.EastLongitude, 9);
    }
}
