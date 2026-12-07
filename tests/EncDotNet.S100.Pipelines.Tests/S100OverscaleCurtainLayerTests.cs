using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Nts;
using NetTopologySuite.Geometries;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Unit tests for <see cref="S100OverscaleCurtainLayer"/>, the reusable Mapsui
/// overlay that paints the on-chart overscale curtain. No Avalonia / UI thread is
/// involved; the region geometry itself is covered by
/// <see cref="OverscaleCurtainTests"/>.
/// </summary>
public class S100OverscaleCurtainLayerTests
{
    private static readonly GeometryFactory Gf = new();

    private static IEnumerable<IFeature> Features(ILayer layer) =>
        ((MemoryLayer)layer).Features ?? Enumerable.Empty<IFeature>();

    private static Polygon Rect(double minX, double minY, double maxX, double maxY) =>
        Gf.CreatePolygon(Gf.CreateLinearRing(
        [
            new Coordinate(minX, minY),
            new Coordinate(maxX, minY),
            new Coordinate(maxX, maxY),
            new Coordinate(minX, maxY),
            new Coordinate(minX, minY),
        ]));

    private static OverscaleRegion Region(string name, double factor, Geometry geometry) =>
        new(name, factor, geometry);

    [Fact]
    public void Layer_StartsEmptyAndNamed()
    {
        var overlay = new S100OverscaleCurtainLayer();

        Assert.Equal(S100OverscaleCurtainLayer.DefaultLayerName, overlay.Layer.Name);
        Assert.Empty(Features(overlay.Layer));
    }

    [Fact]
    public void Constructor_HonoursCustomName()
    {
        var overlay = new S100OverscaleCurtainLayer(name: "My Curtain");

        Assert.Equal("My Curtain", overlay.Layer.Name);
    }

    [Fact]
    public void Show_WithNoRegions_ClearsFeatures()
    {
        var overlay = new S100OverscaleCurtainLayer();

        overlay.Show(new List<OverscaleRegion>());

        Assert.Empty(Features(overlay.Layer));
    }

    [Fact]
    public void Show_MergesRegionsIntoOneCurtainFeature()
    {
        // One feature, so the renderer clips and draws lines once per frame
        // however many cells are overscaled (#694).
        var style = new OverscaleCurtainStyle { LineSpacingMm = 5.0 };
        var overlay = new S100OverscaleCurtainLayer(style);

        overlay.Show(new[]
        {
            Region("Coastal", 2.0, Rect(0, 0, 100, 100)),
            Region("Harbour", 4.0, Gf.CreateMultiPolygon([Rect(200, 200, 300, 300), Rect(400, 400, 500, 500)])),
        });

        var feature = Assert.IsType<GeometryFeature>(Assert.Single(Features(overlay.Layer)));
        var merged = Assert.IsType<MultiPolygon>(feature.Geometry);
        Assert.Equal(3, merged.NumGeometries);
        Assert.Same(style, Assert.Single(feature.Styles.OfType<OverscaleCurtainStyle>()));
    }

    [Fact]
    public void Show_NormalizesRingOrientation()
    {
        // The renderer fills with the non-zero rule, so every shell must wind
        // one way and every hole the other, whatever the input orientation.
        var overlay = new S100OverscaleCurtainLayer();
        var shell = Gf.CreateLinearRing(
        [
            new Coordinate(0, 0), new Coordinate(0, 100), new Coordinate(100, 100),
            new Coordinate(100, 0), new Coordinate(0, 0),
        ]);
        var hole = Gf.CreateLinearRing(
        [
            new Coordinate(40, 40), new Coordinate(60, 40), new Coordinate(60, 60),
            new Coordinate(40, 60), new Coordinate(40, 40),
        ]);
        var counterClockwise = Rect(200, 0, 300, 100);

        overlay.Show(new[]
        {
            Region("A", 2.0, Gf.CreatePolygon(shell, [hole])),
            Region("B", 3.0, counterClockwise),
        });

        var merged = (MultiPolygon)((GeometryFeature)Features(overlay.Layer).Single()).Geometry!;
        var polygons = merged.Geometries.Cast<Polygon>().ToList();
        var shellOrientations = polygons
            .Select(p => NetTopologySuite.Algorithm.Orientation.IsCCW(p.ExteriorRing.CoordinateSequence))
            .Distinct()
            .ToList();
        var holeIsCcw = NetTopologySuite.Algorithm.Orientation.IsCCW(
            polygons.Single(p => p.NumInteriorRings == 1).GetInteriorRingN(0).CoordinateSequence);
        Assert.NotEqual(Assert.Single(shellOrientations), holeIsCcw);
    }

    [Fact]
    public void Show_SkipsNullOrEmptyRegionGeometry()
    {
        var overlay = new S100OverscaleCurtainLayer();

        overlay.Show(new[]
        {
            Region("Empty", 2.0, Gf.CreatePolygon()),   // empty geometry
            new OverscaleRegion("Null", 3.0, null!),    // absent geometry
            Region("Coastal", 4.0, Rect(0, 0, 10, 10)),
        });

        // Only the non-empty, non-null region reaches the curtain.
        var feature = (GeometryFeature)Assert.Single(Features(overlay.Layer));
        Assert.Equal(1, feature.Geometry!.NumGeometries);
    }

    [Fact]
    public void Show_WithOnlyEmptyRegions_ClearsFeatures()
    {
        var overlay = new S100OverscaleCurtainLayer();
        overlay.Show(new[] { Region("A", 2.0, Rect(0, 0, 10, 10)) });

        overlay.Show(new[] { Region("Empty", 2.0, Gf.CreatePolygon()) });

        Assert.Empty(Features(overlay.Layer));
    }

    [Fact]
    public void Show_ReplacesPreviousContents()
    {
        var overlay = new S100OverscaleCurtainLayer();
        overlay.Show(new[]
        {
            Region("A", 2.0, Rect(0, 0, 10, 10)),
            Region("B", 3.0, Rect(20, 20, 30, 30)),
        });

        var replacement = Rect(40, 40, 50, 50);
        overlay.Show(new[] { Region("C", 4.0, replacement) });

        var feature = (GeometryFeature)Assert.Single(Features(overlay.Layer));
        Assert.True(feature.Geometry!.EqualsExact(Gf.CreateMultiPolygon([(Polygon)replacement.Normalized()])));
    }

    [Fact]
    public void Clear_EmptiesAPopulatedLayer()
    {
        var overlay = new S100OverscaleCurtainLayer();
        overlay.Show(new[] { Region("A", 2.0, Rect(0, 0, 10, 10)) });

        overlay.Clear();

        Assert.Empty(Features(overlay.Layer));
    }

    [Fact]
    public void Show_NullRegions_Throws()
    {
        var overlay = new S100OverscaleCurtainLayer();

        Assert.Throws<ArgumentNullException>(() => overlay.Show(null!));
    }
}
