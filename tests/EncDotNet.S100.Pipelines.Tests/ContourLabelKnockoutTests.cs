using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Renderers.Skia.Scene;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Pixel-level tests verifying that inline contour labels with
/// <see cref="TextPaintOp.KnockoutLine"/> break only their own feature's
/// contour stroke behind the label footprint, leaving adjacent depth-area fills
/// and non-contour lines intact across headless, rotated, decluttered, and
/// tiled base-plane + live overlay rendering paths.
/// </summary>
public sealed class ContourLabelKnockoutTests
{
    private static readonly RgbaColor ShallowFill = new(160, 210, 255, 255);
    private static readonly RgbaColor DeepFill = new(245, 250, 255, 255);
    private static readonly RgbaColor ContourColor = new(220, 0, 220, 255);
    private static readonly RgbaColor NonContourColor = new(0, 180, 0, 255);
    private static readonly RgbaColor Transparent = new(0, 0, 0, 0);
    private static readonly RgbaColor DarkText = new(20, 20, 20, 255);

    private const double HalfSpanDeg = 0.02;
    private const int SizePx = 256;

    private static (double X, double Y) Project(double lon, double lat) =>
        WebMercator.FromLonLat(lon, lat);

    private static Viewport CentredViewport(double rotationDegrees = 0) => new()
    {
        MinLongitude = -HalfSpanDeg,
        MaxLongitude = HalfSpanDeg,
        MinLatitude = -HalfSpanDeg,
        MaxLatitude = HalfSpanDeg,
        WidthPixels = SizePx,
        HeightPixels = SizePx,
        ScaleDenominator = 25_000,
        RotationDegrees = rotationDegrees,
    };

    private static VectorScene BuildContourScene(
        bool knockoutLine = true,
        bool includeNonContourLine = false,
        RgbaColor? labelColor = null,
        string labelText = "2000",
        double fontSizePx = 18,
        PaintOp? extraOverlayOp = null)
    {
        var ops = new List<PaintOp>
        {
            new AreaPaintOp
            {
                FeatureReference = "depare-shallow",
                WorldShell =
                [
                    Project(-HalfSpanDeg * 2, 0.0),
                    Project(HalfSpanDeg * 2, 0.0),
                    Project(HalfSpanDeg * 2, HalfSpanDeg * 2),
                    Project(-HalfSpanDeg * 2, HalfSpanDeg * 2),
                ],
                Fill = ShallowFill,
            },
            new AreaPaintOp
            {
                FeatureReference = "depare-deep",
                WorldShell =
                [
                    Project(-HalfSpanDeg * 2, -HalfSpanDeg * 2),
                    Project(HalfSpanDeg * 2, -HalfSpanDeg * 2),
                    Project(HalfSpanDeg * 2, 0.0),
                    Project(-HalfSpanDeg * 2, 0.0),
                ],
                Fill = DeepFill,
            },
            new LinePaintOp
            {
                FeatureReference = "contour-1",
                World = [Project(-HalfSpanDeg * 2, 0.0), Project(HalfSpanDeg * 2, 0.0)],
                Color = ContourColor,
                WidthPx = 4.0,
            },
        };

        if (includeNonContourLine)
        {
            ops.Add(new LinePaintOp
            {
                FeatureReference = "coast-1",
                World = [Project(0.0, -HalfSpanDeg * 2), Project(0.0, HalfSpanDeg * 2)],
                Color = NonContourColor,
                WidthPx = 4.0,
            });
        }

        ops.Add(new TextPaintOp
        {
            FeatureReference = "contour-1",
            World = Project(0.0, 0.0),
            Text = labelText,
            FontSizePx = fontSizePx,
            ForeColor = labelColor ?? Transparent,
            KnockoutLine = knockoutLine,
        });

        if (extraOverlayOp is not null)
            ops.Add(extraOverlayOp);

        return new VectorScene(ops);
    }

    private static bool IsClose(SKColor actual, RgbaColor expected, int tolerance = 12) =>
        Math.Abs(actual.Red - expected.R) <= tolerance
        && Math.Abs(actual.Green - expected.G) <= tolerance
        && Math.Abs(actual.Blue - expected.B) <= tolerance;

    private static bool IsContour(SKColor color) =>
        color.Red > 150 && color.Green < 80 && color.Blue > 150;

    private static bool IsNonContour(SKColor color) =>
        color.Green > 130 && color.Red < 80 && color.Blue < 80;

    // ── Headless single-pass rendering ─────────────────────────────────

    [Fact]
    public void Headless_KnockoutLabel_BreaksContourAndShowsBothDepthAreaFills()
    {
        var scene = BuildContourScene(knockoutLine: true);
        var renderer = new SkiaDisplayListRenderer { HonorScaleVisibility = false };
        using var bitmap = renderer.Render(scene, CentredViewport());

        int cy = SizePx / 2;
        int cx = SizePx / 2;

        // Inside the knockout footprint: contour stroke is gone on the seam.
        for (int dx = -12; dx <= 12; dx++)
        {
            Assert.False(
                IsContour(bitmap.GetPixel(cx + dx, cy)),
                $"Contour pixel leaked inside knockout footprint at x={cx + dx}, y={cy}.");
        }

        // Above and below the seam inside the label footprint: both adjacent fills remain intact.
        Assert.True(IsClose(bitmap.GetPixel(cx, cy - 4), ShallowFill),
            $"Expected shallow fill above contour inside knockout, got {bitmap.GetPixel(cx, cy - 4)}.");
        Assert.True(IsClose(bitmap.GetPixel(cx, cy + 4), DeepFill),
            $"Expected deep fill below contour inside knockout, got {bitmap.GetPixel(cx, cy + 4)}.");

        // Outside the label footprint: contour stroke continues normally on both sides.
        Assert.True(IsContour(bitmap.GetPixel(cx - 80, cy)),
            $"Expected contour stroke left of label, got {bitmap.GetPixel(cx - 80, cy)}.");
        Assert.True(IsContour(bitmap.GetPixel(cx + 80, cy)),
            $"Expected contour stroke right of label, got {bitmap.GetPixel(cx + 80, cy)}.");
    }

    [Fact]
    public void Headless_OpaqueContourLabel_DrawsDigitsWithoutSolidHaloOrContourThroughGap()
    {
        var scene = BuildContourScene(knockoutLine: true, labelColor: DarkText, labelText: "20");
        var renderer = new SkiaDisplayListRenderer { HonorScaleVisibility = false };
        using var bitmap = renderer.Render(scene, CentredViewport());

        int cx = SizePx / 2;
        int cy = SizePx / 2;

        // No magenta contour pixel survives inside the knockout region.
        int darkPixels = 0;
        for (int y = cy - 8; y <= cy + 8; y++)
        {
            for (int x = cx - 10; x <= cx + 10; x++)
            {
                var p = bitmap.GetPixel(x, y);
                Assert.False(IsContour(p), $"Contour pixel leaked at ({x}, {y}): {p}.");
                if (p.Red < 90 && p.Green < 90 && p.Blue < 90)
                    darkPixels++;
            }
        }

        Assert.True(darkPixels > 0, "Expected dark contour label digits to be rendered.");
        Assert.True(IsContour(bitmap.GetPixel(cx - 80, cy)));
        Assert.True(IsContour(bitmap.GetPixel(cx + 80, cy)));
    }

    [Fact]
    public void Headless_KnockoutLabel_DoesNotClipNonContourLine()
    {
        var scene = BuildContourScene(knockoutLine: true, includeNonContourLine: true);
        var renderer = new SkiaDisplayListRenderer { HonorScaleVisibility = false };
        using var bitmap = renderer.Render(scene, CentredViewport());

        int cx = SizePx / 2;
        int cy = SizePx / 2;

        // The contour (feature "contour-1") is knocked out off-centre where the
        // vertical coast line ("coast-1") does not cover it.
        Assert.False(IsContour(bitmap.GetPixel(cx + 10, cy)));
        Assert.False(IsContour(bitmap.GetPixel(cx - 10, cy)));

        // The non-contour green line (feature "coast-1") remains intact straight through the label.
        Assert.True(IsNonContour(bitmap.GetPixel(cx, cy)),
            $"Expected non-contour line to remain intact inside label footprint, got {bitmap.GetPixel(cx, cy)}.");
    }

    [Fact]
    public void Headless_KnockoutFalse_LeavesContourStrokeIntact()
    {
        var scene = BuildContourScene(knockoutLine: false);
        var renderer = new SkiaDisplayListRenderer { HonorScaleVisibility = false };
        using var bitmap = renderer.Render(scene, CentredViewport());

        Assert.True(IsContour(bitmap.GetPixel(SizePx / 2, SizePx / 2)));
    }

    [Fact]
    public void Headless_SuppressedKnockoutLabel_DoesNotPunchGapInContour()
    {
        var scene = BuildContourScene(knockoutLine: true);
        var label = scene.Ops.OfType<TextPaintOp>().Single();
        var renderer = new SkiaDisplayListRenderer { HonorScaleVisibility = false };

        using var bitmap = new SKBitmap(SizePx, SizePx, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        renderer.RenderOnto(canvas, scene, CentredViewport(), new OverlayDrawOptions
        {
            SuppressedText = new HashSet<TextPaintOp> { label },
        });
        canvas.Flush();

        Assert.True(IsContour(bitmap.GetPixel(SizePx / 2, SizePx / 2)),
            "A suppressed contour label must not punch an empty gap in its contour line.");
    }

    // ── Headless rotated viewport ──────────────────────────────────────

    [Fact]
    public void HeadlessRotated90_KnockoutFollowsUprightLabel()
    {
        // Under a 90° rotation, the horizontal contour becomes vertical through
        // (cx, cy), while the upright "2000" label remains horizontal across it
        // (much wider than tall).
        var scene = BuildContourScene(knockoutLine: true);
        var compositor = new HeadlessCompositeRenderer();
        using var bitmap = compositor.Render(
            CentredViewport(rotationDegrees: 90),
            [new VectorCompositeLayer(scene, honorScaleVisibility: false)]);

        int cx = SizePx / 2;
        int cy = SizePx / 2;

        // Vertical contour is knocked out across the upright label centre.
        Assert.False(IsContour(bitmap.GetPixel(cx, cy)),
            $"Expected rotated contour knocked out at centre, got {bitmap.GetPixel(cx, cy)}.");
        // Adjacent fills show cleanly on left and right of the vertical boundary.
        var left = bitmap.GetPixel(cx - 8, cy);
        var right = bitmap.GetPixel(cx + 8, cy);
        Assert.True(
            (IsClose(left, ShallowFill) && IsClose(right, DeepFill))
            || (IsClose(left, DeepFill) && IsClose(right, ShallowFill)),
            $"Expected shallow and deep fills on opposite sides of rotated contour, got {left} and {right}.");

        // Outside the upright label vertically, the rotated contour continues normally.
        Assert.True(IsContour(bitmap.GetPixel(cx, cy - 80)),
            $"Expected rotated contour above upright label, got {bitmap.GetPixel(cx, cy - 80)}.");
        Assert.True(IsContour(bitmap.GetPixel(cx, cy + 80)),
            $"Expected rotated contour below upright label, got {bitmap.GetPixel(cx, cy + 80)}.");
    }

    [Fact]
    public void HeadlessRotated35_KnockoutFollowsUprightHorizontalLabel()
    {
        // Under a 35° rotation, the contour line runs diagonally through
        // (cx, cy) while the upright "2000" label stays horizontal.
        const double angleDeg = 35.0;
        var scene = BuildContourScene(knockoutLine: true);
        var compositor = new HeadlessCompositeRenderer();
        using var bitmap = compositor.Render(
            CentredViewport(rotationDegrees: angleDeg),
            [new VectorCompositeLayer(scene, honorScaleVisibility: false)]);

        int cx = SizePx / 2;
        int cy = SizePx / 2;
        double rad = angleDeg * Math.PI / 180.0;

        // Inside the upright label footprint: contour stroke is knocked out.
        for (int dx = -4; dx <= 4; dx++)
        {
            Assert.False(IsContour(bitmap.GetPixel(cx + dx, cy)),
                $"Expected diagonal contour knocked out at ({cx + dx}, {cy}), got {bitmap.GetPixel(cx + dx, cy)}.");
        }

        // Far along the rotated contour axis in both directions: contour renders normally.
        int outX = (int)Math.Round(80 * Math.Cos(rad));
        int outY = (int)Math.Round(80 * Math.Sin(rad));
        Assert.True(IsContour(bitmap.GetPixel(cx + outX, cy + outY)),
            $"Expected diagonal contour intact at ({cx + outX}, {cy + outY}), got {bitmap.GetPixel(cx + outX, cy + outY)}.");
        Assert.True(IsContour(bitmap.GetPixel(cx - outX, cy - outY)),
            $"Expected diagonal contour intact at ({cx - outX}, {cy - outY}), got {bitmap.GetPixel(cx - outX, cy - outY)}.");
    }

    // ── Tiled base-plane + live overlay (S100VectorTileRenderer) ───────

    private static ViewState TileViewState(double rotationDegrees = 0)
    {
        var (minX, minY) = WebMercator.FromLonLat(-HalfSpanDeg, -HalfSpanDeg);
        var (maxX, maxY) = WebMercator.FromLonLat(HalfSpanDeg, HalfSpanDeg);
        return new ViewState(
            CenterX: 0,
            CenterY: 0,
            Resolution: (maxX - minX) / SizePx,
            Rotation: rotationDegrees,
            Width: SizePx,
            Height: SizePx);
    }

    private static SKBitmap RenderTiledUntilReady(
        object layerOwner,
        ViewState view,
        Func<SKBitmap, bool> isBaseReady)
    {
        var frame = new LayerFrame(layerOwner, "knockout-test", 1.0, Extent: null);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            var bitmap = new SKBitmap(SizePx, SizePx, SKColorType.Rgba8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                S100VectorTileRenderer.Render(canvas, view, frame);
                canvas.Flush();
            }

            if (isBaseReady(bitmap) || DateTime.UtcNow >= deadline)
                return bitmap;

            bitmap.Dispose();
            Thread.Sleep(20);
        }
    }

    [Fact]
    public void Tiled_NorthUp_KnocksOutContourBehindLabel_KeepsFillsAndNonContourLine()
    {
        var layer = new object();
        var scene = BuildContourScene(knockoutLine: true, includeNonContourLine: true);
        S100VectorTileRenderer.BindScene(layer, scene);

        int cx = SizePx / 2;
        int cy = SizePx / 2;
        using var bitmap = RenderTiledUntilReady(
            layer,
            TileViewState(),
            bmp => IsContour(bmp.GetPixel(cx - 80, cy)) && IsContour(bmp.GetPixel(cx + 80, cy)));

        // Base tile is populated outside the label.
        Assert.True(IsContour(bitmap.GetPixel(cx - 80, cy)));
        Assert.True(IsContour(bitmap.GetPixel(cx + 80, cy)));

        // Inside the label footprint, the contour is knocked out while both fills and the green non-contour line remain.
        Assert.False(IsContour(bitmap.GetPixel(cx + 10, cy)),
            $"Expected contour knocked out in tiled render at ({cx + 10}, {cy}), got {bitmap.GetPixel(cx + 10, cy)}.");
        Assert.True(IsClose(bitmap.GetPixel(cx + 10, cy - 4), ShallowFill),
            $"Expected shallow fill above contour in tiled render, got {bitmap.GetPixel(cx + 10, cy - 4)}.");
        Assert.True(IsClose(bitmap.GetPixel(cx + 10, cy + 4), DeepFill),
            $"Expected deep fill below contour in tiled render, got {bitmap.GetPixel(cx + 10, cy + 4)}.");
        Assert.True(IsNonContour(bitmap.GetPixel(cx, cy)),
            $"Expected non-contour line intact in tiled render, got {bitmap.GetPixel(cx, cy)}.");
    }

    [Fact]
    public void Tiled_Rotated90_KnocksOutContourBehindUprightLabel()
    {
        var layer = new object();
        var scene = BuildContourScene(knockoutLine: true);
        S100VectorTileRenderer.BindScene(layer, scene);

        int cx = SizePx / 2;
        int cy = SizePx / 2;
        using var bitmap = RenderTiledUntilReady(
            layer,
            TileViewState(rotationDegrees: 90),
            bmp => IsContour(bmp.GetPixel(cx, cy - 80)) && IsContour(bmp.GetPixel(cx, cy + 80)));

        Assert.True(IsContour(bitmap.GetPixel(cx, cy - 80)));
        Assert.True(IsContour(bitmap.GetPixel(cx, cy + 80)));

        // The vertical contour is knocked out inside the upright horizontal label footprint.
        Assert.False(IsContour(bitmap.GetPixel(cx, cy)),
            $"Expected rotated tiled contour knocked out at centre, got {bitmap.GetPixel(cx, cy)}.");
        var left = bitmap.GetPixel(cx - 8, cy);
        var right = bitmap.GetPixel(cx + 8, cy);
        Assert.True(
            (IsClose(left, ShallowFill) && IsClose(right, DeepFill))
            || (IsClose(left, DeepFill) && IsClose(right, ShallowFill)),
            $"Expected shallow and deep fills on opposite sides of rotated tiled contour, got {left} and {right}.");
    }

    [Fact]
    public void Tiled_Rotated35_KnocksOutContourBehindUprightLabel()
    {
        const double angleDeg = 35.0;
        var layer = new object();
        var scene = BuildContourScene(knockoutLine: true);
        S100VectorTileRenderer.BindScene(layer, scene);

        int cx = SizePx / 2;
        int cy = SizePx / 2;
        double rad = angleDeg * Math.PI / 180.0;
        int outX = (int)Math.Round(80 * Math.Cos(rad));
        int outY = (int)Math.Round(80 * Math.Sin(rad));

        using var bitmap = RenderTiledUntilReady(
            layer,
            TileViewState(rotationDegrees: angleDeg),
            bmp => IsContour(bmp.GetPixel(cx + outX, cy + outY)) && IsContour(bmp.GetPixel(cx - outX, cy - outY)));

        Assert.True(IsContour(bitmap.GetPixel(cx + outX, cy + outY)));
        Assert.True(IsContour(bitmap.GetPixel(cx - outX, cy - outY)));
        for (int dx = -4; dx <= 4; dx++)
        {
            Assert.False(IsContour(bitmap.GetPixel(cx + dx, cy)),
                $"Expected rotated tiled diagonal contour knocked out at ({cx + dx}, {cy}), got {bitmap.GetPixel(cx + dx, cy)}.");
        }
    }

    [Fact]
    public void Tiled_DeclutterSuppressedContourLabel_DoesNotPunchGapInContour()
    {
        // A higher-priority label at the same anchor (later in op order)
        // suppresses the contour label via LabelDeclutterer.
        var blockingLabel = new TextPaintOp
        {
            FeatureReference = "other-label",
            World = Project(0.0, 0.0),
            Text = "BUOY",
            FontSizePx = 18,
            ForeColor = Transparent,
            KnockoutLine = false,
        };

        var layer = new object();
        var scene = BuildContourScene(knockoutLine: true, extraOverlayOp: blockingLabel);
        S100VectorTileRenderer.BindScene(layer, scene);

        int cx = SizePx / 2;
        int cy = SizePx / 2;
        using var bitmap = RenderTiledUntilReady(
            layer,
            TileViewState(),
            bmp => IsContour(bmp.GetPixel(cx - 80, cy)) && IsContour(bmp.GetPixel(cx + 80, cy)));

        Assert.True(IsContour(bitmap.GetPixel(cx, cy)),
            $"A declutter-suppressed contour label must not leave a gap in the tiled contour, got {bitmap.GetPixel(cx, cy)}.");
    }

    [Fact]
    public void TiledChartStack_KnocksOutContourWhileKeepingHigherLayerLineIntact()
    {
        var baseSource = new object();
        var overlaySource = new object();
        var chartOwner = new object();

        var baseScene = BuildContourScene(knockoutLine: true, includeNonContourLine: false);
        var overlayScene = new VectorScene(
        [
            new LinePaintOp
            {
                FeatureReference = "upper-line",
                World = [Project(0.0, -HalfSpanDeg * 2), Project(0.0, HalfSpanDeg * 2)],
                Color = NonContourColor,
                WidthPx = 4.0,
            },
        ]);

        S100VectorTileRenderer.BindScene(baseSource, baseScene);
        S100VectorTileRenderer.BindScene(overlaySource, overlayScene);
        var stack = new ChartStack(1,
        [
            new ChartStackEntry(baseSource),
            new ChartStackEntry(overlaySource),
        ]);
        S100VectorTileRenderer.BindStack(chartOwner, stack, new ChartSessionOptions { TileDiskCacheEnabled = false });

        int cx = SizePx / 2;
        int cy = SizePx / 2;
        using var bitmap = RenderTiledUntilReady(
            chartOwner,
            TileViewState(),
            bmp => IsContour(bmp.GetPixel(cx - 80, cy)) && IsNonContour(bmp.GetPixel(cx, cy - 80)));

        Assert.True(IsContour(bitmap.GetPixel(cx - 80, cy)));
        Assert.False(IsContour(bitmap.GetPixel(cx + 10, cy)),
            $"Expected contour knocked out in chart stack at ({cx + 10}, {cy}), got {bitmap.GetPixel(cx + 10, cy)}.");
        Assert.True(IsClose(bitmap.GetPixel(cx + 10, cy - 4), ShallowFill));
        Assert.True(IsClose(bitmap.GetPixel(cx + 10, cy + 4), DeepFill));
        Assert.True(IsNonContour(bitmap.GetPixel(cx, cy)),
            $"Expected higher chart-stack layer line intact over knockout patch, got {bitmap.GetPixel(cx, cy)}.");
    }
}
