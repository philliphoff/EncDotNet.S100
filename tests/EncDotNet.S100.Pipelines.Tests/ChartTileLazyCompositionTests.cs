using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Renderers.Skia.Scene;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The engine seams <c>s100 tiles serve</c> composes part of its datasets per
/// block with (issue #1933): world copies decided by the host, extents of
/// datasets composed elsewhere, and a scene's spatial index shared by every
/// layer drawing it.
/// </summary>
public class ChartTileLazyCompositionTests
{
    private const int Zoom = 8;

    private static readonly ChartCompositeOptions TileCompositeOptions = new()
    {
        HonorScaleVisibility = true,
        EnableSeamWrap = false,
        KeepAreaSymbolsInView = false,
    };

    [Fact]
    public void WorldCopies_draws_the_copies_the_scene_alone_would_not()
    {
        // A wide label anchored just west of 180°: it runs past the edge, but
        // the scene's own extent (its anchor) doesn't, so it draws no copies alone.
        var scene = Prepare(Label("wide", 179.98, 0.1, "A LABEL WIDE ENOUGH TO CROSS THE ANTIMERIDIAN"));
        var block = new TileBlock(Zoom, 0, (XyzTileGrid.TilesPerAxis(Zoom) / 2) - 1, 1, 1);

        Assert.True(Render(new ChartTileRenderer(scene), block).IsEmpty);
        Assert.False(Render(new ChartTileRenderer(scene, new ChartTileOptions { WorldCopies = true }), block).IsEmpty);
    }

    [Fact]
    public void ExtentBoxes_widen_the_composition_extent()
    {
        var compositor = Compositor();
        var empty = compositor.Prepare([], TileCompositeOptions);
        Assert.False(empty.TryGetWorldBounds(out _, out _, out _, out _));

        var framed = compositor.Prepare([], new ChartCompositeOptions { ExtentBoxes = [(10.0, 50.0, 11.0, 51.0)] });
        Assert.True(framed.TryGetWorldBounds(out double minX, out double minY, out double maxX, out double maxY));
        var (west, south) = WebMercator.ToLonLat(minX, minY);
        var (east, north) = WebMercator.ToLonLat(maxX, maxY);
        Assert.Equal(10.0, west, 6);
        Assert.Equal(50.0, south, 6);
        Assert.Equal(11.0, east, 6);
        Assert.Equal(51.0, north, 6);
    }

    [Fact]
    public void BuildIndex_indexes_the_scene_once_for_every_layer_drawing_it()
    {
        var labels = Enumerable.Range(0, 100)
            .Select(i => Label("l" + i, 0.05 + (i % 10 * 0.1), 0.05 + (i / 10 * 0.1), "L" + i))
            .ToArray();
        var input = Labels(labels);
        var first = Compositor().Prepare([input], TileCompositeOptions);
        var second = Compositor().Prepare([input], TileCompositeOptions);
        var layer = Assert.IsType<VectorCompositeLayer>(Assert.Single(first.Layers));
        var other = Assert.IsType<VectorCompositeLayer>(Assert.Single(second.Layers));
        Assert.Same(layer.Scene, other.Scene);

        layer.BuildIndex();

        var block = new TileBlock(Zoom, XyzTileGrid.TilesPerAxis(Zoom) / 2, (XyzTileGrid.TilesPerAxis(Zoom) / 2) - 1, 1, 1);
        using var indexed = Render(new ChartTileRenderer(first), block);
        using var drawn = Render(new ChartTileRenderer(second), block);
        Assert.False(indexed.IsEmpty);
        Assert.Equal(indexed.Bitmap.Bytes, drawn.Bitmap.Bytes);
    }

    private static ChartTile Render(ChartTileRenderer renderer, TileBlock block) => Assert.Single(renderer.Render(block));

    private static ChartCompositor Compositor() =>
        new(new ProjNetCrsTransformFactory(), new InteroperabilityAuthority(ProductRegistry.Default.DisplayPlanes));

    private static ChartComposition Prepare(params LabelSpec[] labels) => Compositor().Prepare([Labels(labels)], TileCompositeOptions);

    private static LabelSpec Label(string id, double lon, double lat, string text) => new(id, lon, lat, text);

    private static ChartCompositeInput Labels(params LabelSpec[] labels)
    {
        const string token = "CHBLK";
        var sub = new VectorSubLayer
        {
            LayerKey = "a.000.text",
            LayerName = "a.000",
            Instructions = [.. labels.Select(l => new TextInstruction { FeatureReference = l.Id, Text = l.Text, FontSize = 12, FontColor = token, DrawingPriority = 10 })],
            Plane = S98DisplayPlane.BaseChartOver,
            SourceFeatureType = "text",
        };

        return ChartCompositeInput.ForVector(new VectorPortrayalResult
        {
            SubLayers = [sub],
            Palette = new ColorPalette("test", new Dictionary<string, string> { [token] = "#000000" }),
            GeometryProvider = new PointGeometryProvider(labels),
            Product = "S-101",
            Spec = new SpecRef("S-101", default),
            SourceDatasetId = "a.000",
            Summary = new PortrayalSummary(),
        });
    }

    private sealed record LabelSpec(string Id, double Lon, double Lat, string Text);

    private sealed class PointGeometryProvider(IReadOnlyList<LabelSpec> labels) : IFeatureGeometryProvider
    {
        public FeatureGeometry? GetGeometry(string featureReference) =>
            labels.FirstOrDefault(l => l.Id == featureReference) is { } label
                ? new FeatureGeometry { Type = GeometryType.Point, Coordinates = [new GeoPosition(label.Lat, label.Lon)] }
                : null;
    }
}
