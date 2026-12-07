using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using Mapsui.Layers;
using Mapsui.Rendering;
using NetTopologySuite.Geometries;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Raster checks for <see cref="OverscaleCurtainRenderer"/> drawing the single
/// merged feature <see cref="S100OverscaleCurtainLayer"/> builds (#694):
/// overlapping regions are painted once and holes stay clear.
/// </summary>
public class OverscaleCurtainRendererTests
{
    private static readonly GeometryFactory Gf = new();

    // A 200 × 200 px view of world -100..100 at 1 m/px.
    private static Mapsui.Viewport MakeViewport() => new(0, 0, resolution: 1, rotation: 0, width: 200, height: 200);

    private static Polygon Square(double minX, double minY, double maxX, double maxY, LinearRing? hole = null)
    {
        var shell = Gf.CreateLinearRing(
        [
            new Coordinate(minX, minY),
            new Coordinate(maxX, minY),
            new Coordinate(maxX, maxY),
            new Coordinate(minX, maxY),
            new Coordinate(minX, minY),
        ]);
        return hole is null ? Gf.CreatePolygon(shell) : Gf.CreatePolygon(shell, [hole]);
    }

    // World (x, y) to the pixel it lands on (screen y runs down).
    private static SKColor Pixel(SKSurface surface, double x, double y)
    {
        using var bitmap = new SKBitmap(200, 200);
        surface.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0);
        return bitmap.GetPixel((int)(x + 100), (int)(100 - y));
    }

    [Fact]
    public void Draw_PaintsOverlapsOnceAndLeavesHolesClear()
    {
        // Lines one pixel apart and wider than that, so the curtain is an even
        // translucent fill whose alpha would build up further if drawn twice.
        var style = new OverscaleCurtainStyle
        {
            LineSpacingMm = 0.01,
            LineWidthMm = 1,
            LineColor = new SKColor(0, 0, 0, 0x80),
        };
        var overlay = new S100OverscaleCurtainLayer(style);
        var hole = Square(-70, -10, -50, 10).Shell;
        overlay.Show(
        [
            new OverscaleRegion("A", 2.0, Square(-80, -40, 20, 40, hole)),
            new OverscaleRegion("B", 2.0, Square(-20, -40, 80, 40)),
        ]);
        var feature = Assert.Single(((MemoryLayer)overlay.Layer).Features);

        using var surface = SKSurface.Create(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        surface.Canvas.Clear(SKColors.Transparent);
        Assert.True(OverscaleCurtainRenderer.Instance.Draw(
            surface.Canvas, MakeViewport(), overlay.Layer, feature, style, new RenderService(), 0));
        surface.Canvas.Flush();

        var onlyA = Pixel(surface, -40, 20).Alpha;
        var overlap = Pixel(surface, 0, 0).Alpha;
        var onlyB = Pixel(surface, 50, 0).Alpha;
        Assert.InRange(onlyA, (byte)0x80, (byte)0xF0);
        Assert.Equal(onlyA, overlap);
        Assert.Equal(onlyA, onlyB);
        Assert.Equal(0, Pixel(surface, -60, 0).Alpha);  // the hole in A
        Assert.Equal(0, Pixel(surface, 90, 0).Alpha);   // outside both
    }

    // Screen-space ring through the given corners.
    private static SKPoint[] Ring(params (float X, float Y)[] points) =>
        [.. points.Select(p => new SKPoint(p.X, p.Y))];

    // The (x, top, bottom) of every segment in the path, sorted.
    private static List<(float X, float Top, float Bottom)> Segments(SKPath path)
    {
        var segments = new List<(float, float, float)>();
        using var iterator = path.CreateRawIterator();
        var points = new SKPoint[4];
        SKPoint start = default;
        SKPathVerb verb;
        while ((verb = iterator.Next(points)) != SKPathVerb.Done)
        {
            if (verb == SKPathVerb.Move)
                start = points[0];
            else if (verb == SKPathVerb.Line)
                segments.Add((start.X, Math.Min(start.Y, points[1].Y), Math.Max(start.Y, points[1].Y)));
        }

        segments.Sort();
        return segments;
    }

    [Fact]
    public void CurtainSegments_CutsEachLineToTheRing()
    {
        // A square from x 0..30, y 10..20, lines every 10 px from x = 5.
        using var path = OverscaleCurtainRenderer.CurtainSegments(
            [Ring((0, 10), (30, 10), (30, 20), (0, 20))], anchorX: 5, stepPx: 10);

        Assert.Equal([(5f, 10f, 20f), (15f, 10f, 20f), (25f, 10f, 20f)], Segments(path));
    }

    [Fact]
    public void CurtainSegments_UnionsOverlapsAndSkipsHoles()
    {
        // Two overlapping clockwise squares, and a counter-clockwise hole in
        // the first that the line at x = 5 passes through.
        SKPoint[] first = Ring((0, 0), (20, 0), (20, 40), (0, 40));
        SKPoint[] hole = Ring((2, 10), (2, 20), (8, 20), (8, 10));
        SKPoint[] second = Ring((10, 30), (40, 30), (40, 60), (10, 60));

        using var path = OverscaleCurtainRenderer.CurtainSegments([first, hole, second], anchorX: 5, stepPx: 10);

        Assert.Equal(
            [
                (5f, 0f, 10f), (5f, 20f, 40f),   // around the hole
                (15f, 0f, 60f),                  // through the overlap, once
                (25f, 30f, 60f), (35f, 30f, 60f),
            ],
            Segments(path));
    }

    [Fact]
    public void CurtainSegments_LineThroughAVertexCountsOnce()
    {
        // A diamond whose top and bottom vertices lie on the line at x = 10.
        using var path = OverscaleCurtainRenderer.CurtainSegments(
            [Ring((0, 10), (10, 0), (20, 10), (10, 20))], anchorX: 0, stepPx: 10);

        Assert.Equal([(10f, 0f, 20f)], Segments(path));
    }
}
