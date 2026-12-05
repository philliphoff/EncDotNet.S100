using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Rendering.Scene.Tests;

/// <summary>
/// A feature geometry with <see cref="FeatureGeometry.StrokeParts"/> (masked
/// curves left out, S-100 Part 9a §9a-11.2.1) strokes only those parts; its
/// fill is unchanged. <see cref="VectorSceneBuilder"/> and
/// <see cref="LineEdges"/> agree.
/// </summary>
public sealed class MaskedLineTests
{
    private static readonly GeoPosition SW = new(50, -1);
    private static readonly GeoPosition S = new(50, -0.9);
    private static readonly GeoPosition SE = new(50, -0.8);
    private static readonly GeoPosition NE = new(50.1, -0.8);
    private static readonly GeoPosition N = new(50.1, -0.9);
    private static readonly GeoPosition NW = new(50.1, -1);

    /// <summary>
    /// "cut": a square whose east side S–N, on the data limit, is masked;
    /// "hidden": a square whose whole outline is masked; "plain": a square with
    /// no masks, east of "cut" and sharing S–N with it.
    /// </summary>
    private sealed class Squares : IFeatureGeometryProvider
    {
        public FeatureGeometry? GetGeometry(string featureReference) => featureReference switch
        {
            "cut" => new()
            {
                Type = GeometryType.Surface,
                Coordinates = [SW, S, N, NW, SW],
                StrokeParts = [[N, NW, SW, S]],
            },
            "hidden" => new()
            {
                Type = GeometryType.Surface,
                Coordinates = [SW, S, N, NW, SW],
                StrokeParts = [],
            },
            "plain" => new() { Type = GeometryType.Surface, Coordinates = [S, SE, NE, N, S] },
            _ => null,
        };
    }

    private static LineInstruction Line(string feature, int priority = 3, bool suppression = true) => new()
    {
        FeatureReference = feature,
        LineColor = "CHGRD",
        LineWidth = 0.32,
        DrawingPriority = priority,
        Suppression = suppression,
    };

    private static AreaInstruction Fill(string feature) => new() { FeatureReference = feature, FillColor = "DEPDW" };

    private static VectorScene Build(params DrawingInstruction[] instructions) =>
        new VectorSceneBuilder { ResolveColor = static _ => new RgbaColor(0, 0, 0, 255) }.Build(instructions, new Squares());

    private static List<(double X, double Y)> World(params GeoPosition[] positions) =>
        [.. positions.Select(p => WebMercator.FromLonLat(p.Longitude, p.Latitude))];

    [Fact]
    public void MaskedEdge_IsNotStroked_ButTheAreaIsStillFilled()
    {
        var scene = Build(Fill("cut"), Line("cut"));

        var line = Assert.Single(scene.Ops.OfType<LinePaintOp>());
        Assert.Equal(World(N, NW, SW, S), line.World);
        var area = Assert.Single(scene.Ops.OfType<AreaPaintOp>());
        Assert.Equal(5, area.WorldShell.Count);
    }

    [Fact]
    public void FullyMaskedOutline_DrawsNoLine()
    {
        var scene = Build(Fill("hidden"), Line("hidden"));

        Assert.Empty(scene.Ops.OfType<LinePaintOp>());
        Assert.Single(scene.Ops.OfType<AreaPaintOp>());
    }

    [Fact]
    public void UnsuppressedLine_AlsoLeavesTheMaskedEdgeOut()
    {
        var scene = Build(Line("cut", suppression: false), Line("hidden", suppression: false));

        var line = Assert.Single(scene.Ops.OfType<LinePaintOp>());
        Assert.Equal(World(N, NW, SW, S), line.World);
    }

    [Fact]
    public void NeighbourStillDrawsTheSharedEdge_WhenItsOwnSideIsntMasked()
    {
        // "cut" masks S–N; "plain", drawn first, keeps it, and "cut" no longer
        // suppresses it because "cut" doesn't stroke it.
        var cut = Line("cut", priority: 6);
        var plain = Line("plain", priority: 3);

        var edges = LineEdges.Resolve([cut, plain], new Squares());

        Assert.Equal([S, SE, NE, N, S], Assert.Single(edges, e => ReferenceEquals(e.Instruction, plain)).Coordinates);
        Assert.Equal([N, NW, SW, S], Assert.Single(edges, e => ReferenceEquals(e.Instruction, cut)).Coordinates);
    }

    [Fact]
    public void LineEdges_MatchTheScenesLineOps()
    {
        DrawingInstruction[] instructions = [Line("cut", 6), Line("plain", 3), Line("hidden", 4)];

        var sceneLines = Build(instructions).Ops.OfType<LinePaintOp>().Select(o => o.World).ToList();
        var edges = LineEdges.Resolve(instructions, new Squares())
            .Select(e => World([.. e.Coordinates]))
            .ToList();

        Assert.Equal(sceneLines.Count, edges.Count);
        for (int i = 0; i < edges.Count; i++)
            Assert.Equal(sceneLines[i], edges[i]);
    }
}
