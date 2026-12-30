using System.Diagnostics;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using NetTopologySuite.Geometries;
using SkiaSharp;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Chart tiles (map rendering slice 8): one raster per slot over every layer
/// of a <see cref="ChartStack"/>, keyed by the slot's stack slice, with the
/// finer-coverage clip, opacity and S-98 suppression applied while
/// rasterising, and the old tile kept on screen while a changed slot
/// re-rasters.
/// </summary>
[Collection(ChartSessionOptionsCollection.Name)]
public sealed class ChartTileTests
{
    private const int Band = 10;
    private const int ViewportDip = 256;
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(60);
    private static readonly RgbaColor Blue = new(40, 120, 220, 255);
    private static readonly RgbaColor Green = new(30, 200, 60, 255);
    private static readonly RgbaColor Red = new(230, 30, 30, 255);

    [Fact]
    public void OneLayerStack_DrawsTheSamePixelsAsThePerLayerTile()
    {
        var view = MakeView();
        var cell = BindSource([Square(Blue, 0.25, "a")]);
        using var legacy = RenderSettled(cell, view);

        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(cell));
        using var composite = RenderSettled(chart, view);

        Assert.Equal(Pixels(legacy), Pixels(composite));
    }

    [Fact]
    public void FinerCoverage_ClipsTheCoarserLayerInsideTheRaster()
    {
        var view = MakeView();
        var coarse = BindSource([Square(Blue, 0.5, "coarse")]);
        var fine = BindSource([Square(Green, 0.2, "fine")]);
        var fineCoverage = Box(view, 0.2);

        var chart = new object();
        Publish(
            chart,
            1,
            new ChartStackEntry(coarse) { Finer = [new FinerCoverage(fineCoverage, double.MaxValue)] },
            new ChartStackEntry(fine));
        using var frame = RenderSettled(chart, view);

        // The centre shows the finer cell; the coarser one only outside it.
        Assert.Equal(Green, PixelAt(frame, ViewportDip / 2, ViewportDip / 2));
        Assert.Equal(Blue, PixelAt(frame, ViewportDip / 2, ViewportDip / 2 + (int)(ViewportDip * 0.35)));
    }

    [Fact]
    public void Opacity_IsAStackSetting()
    {
        var view = MakeView();
        var cell = BindSource([Square(Blue, 0.5, "a")]);
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(cell) { Opacity = 0.5 });

        using var frame = RenderSettled(chart, view);

        var pixel = PixelAt(frame, ViewportDip / 2, ViewportDip / 2);
        Assert.InRange(pixel.A, 120, 135);
    }

    [Fact]
    public void SuppressedFeatures_AreLeftOutOfTheRaster()
    {
        var view = MakeView();
        var cell = BindSource([Square(Blue, 0.5, "keep"), Square(Red, 0.2, "drop")]);
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(cell) { SuppressedFeatures = new HashSet<string> { "drop" } });

        using var frame = RenderSettled(chart, view);

        Assert.Equal(Blue, PixelAt(frame, ViewportDip / 2, ViewportDip / 2));
    }

    [Fact]
    public void PlanMemo_ReusesPlansAcrossSmoothZoomWithinCutoffInterval_AndRebuildsOnCrossing()
    {
        var baseView = MakeView();
        var baseRes = baseView.Resolution;
        var finerCutoff = baseRes * 1.15;

        var coarse = BindSource([Square(Blue, 0.5, "coarse")]);
        var fine = BindSource([Square(Green, 0.2, "fine")]);
        var fineCoverage = Box(baseView, 0.2);

        var chart = new object();
        var session = new ChartSession(new ChartSessionOptions
        {
            TileDiskCacheEnabled = false,
            TilePredictionEnabled = false,
            TileCrossBandPrewarmEnabled = false,
        });
        session.Publish(
            chart,
            new ChartStack(
                1,
                [
                    new ChartStackEntry(coarse)
                    {
                        MinVisibleResolution = baseRes * 0.5,
                        MaxVisibleResolution = baseRes * 4.0,
                        Finer = [new FinerCoverage(fineCoverage, finerCutoff)],
                    },
                    new ChartStackEntry(fine)
                    {
                        MinVisibleResolution = baseRes * 0.5,
                        MaxVisibleResolution = finerCutoff,
                    },
                ]));

        // Prime at the coarsest resolution inside (baseRes * 0.5, finerCutoff) so
        // zooming in keeps the visible slot set a subset of the primed slots.
        var resStart = baseRes * 1.10;
        using (var initial = RenderSettled(chart, baseView with { Resolution = resStart }))
        {
            Assert.Equal(Green, PixelAt(initial, ViewportDip / 2, ViewportDip / 2));
        }

        var buildsAfterPrime = S100VectorTileRenderer.PlanBuildCountForTest(chart);
        Assert.True(buildsAfterPrime > 0);

        // Smooth zoom in across 10 distinct resolutions strictly inside the same
        // cutoff interval (and same band) must reuse every memoized slot plan.
        for (var i = 1; i <= 10; i++)
        {
            var r = baseRes * (1.10 - i * 0.015);
            Assert.True(r > baseRes * 0.5 && r < finerCutoff);
            using (RenderFrame(chart, baseView with { Resolution = r }))
            {
            }
        }

        Assert.Equal(buildsAfterPrime, S100VectorTileRenderer.PlanBuildCountForTest(chart));

        // Crossing above finerCutoff invalidates the interval, rebuilds plans,
        // and drops the finer layer/clip so the centre now shows the coarse blue.
        var resOutside = finerCutoff * 1.05;
        using (var zoomedOut = RenderSettled(chart, baseView with { Resolution = resOutside }))
        {
            Assert.True(S100VectorTileRenderer.PlanBuildCountForTest(chart) > buildsAfterPrime);
            Assert.Equal(Blue, PixelAt(zoomedOut, ViewportDip / 2, ViewportDip / 2));
        }
    }

    [Fact]
    public void ChangedSlot_KeepsItsOldTileUntilTheNewOneLands()
    {
        var view = MakeView();
        var first = BindSource([Square(Blue, 0.5, "first")]);
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(first));
        using (RenderSettled(chart, view))
        {
        }

        var before = S100VectorTileRenderer.CurrentVisibleForTest(chart);

        var second = BindSource([Square(Red, 0.1, "second")]);
        Publish(chart, 2, new ChartStackEntry(first), new ChartStackEntry(second));

        // The new stack changes the slot's slice; its first frame has no tile
        // of its own yet, so it shows the old one rather than nothing.
        using (var frame = RenderFrame(chart, view))
        {
            Assert.Equal(Blue, PixelAt(frame, ViewportDip / 2, ViewportDip / 2 + (int)(ViewportDip * 0.2)));
        }

        var after = S100VectorTileRenderer.CurrentVisibleForTest(chart);
        Assert.NotEqual(before.Select(k => k.Slice).Order(), after.Select(k => k.Slice).Order());

        using var settled = RenderSettled(chart, view);
        Assert.Equal(Red, PixelAt(settled, ViewportDip / 2, ViewportDip / 2));
    }

    [Fact]
    public void UntouchedSlot_KeepsItsKeyWhenAnotherCellLands()
    {
        var view = MakeView();
        var first = BindSource([Square(Blue, 0.5, "first")]);
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(first));
        using (RenderSettled(chart, view))
        {
        }

        var before = S100VectorTileRenderer.CurrentVisibleForTest(chart).ToHashSet();

        // A cell far away from the view touches none of its slots.
        var far = BindSource([SquareAt(view.CenterX + 50 * view.Resolution * ViewportDip, view.CenterY, view.Resolution * 10, Red, "far")]);
        Publish(chart, 2, new ChartStackEntry(first), new ChartStackEntry(far));
        using (RenderFrame(chart, view))
        {
        }

        Assert.Equal(before, S100VectorTileRenderer.CurrentVisibleForTest(chart).ToHashSet());
    }

    [Fact]
    public void LandingLayersSymbols_WaitForItsBase()
    {
        var view = MakeView();
        var first = BindSource([Square(Blue, 0.5, "first")]);
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(first));
        using (RenderSettled(chart, view))
        {
        }

        var second = BindSource([Square(Green, 0.1, "second"), Point(Red)]);
        Publish(chart, 2, new ChartStackEntry(first), new ChartStackEntry(second));

        // The slot shows its old tile, which doesn't hold the new cell yet,
        // so the new cell's symbol waits with its fills.
        using (var frame = RenderFrame(chart, view))
        {
            Assert.Equal(0, Count(frame, Red));
        }

        using var settled = RenderSettled(chart, view);
        Assert.True(Count(settled, Red) > 0);
        Assert.True(Count(settled, Green) > 0);
    }

    [Fact]
    public void ShownLayersSymbols_StayWhileAnotherLayerLands()
    {
        var view = MakeView();
        var first = BindSource([Square(Blue, 0.5, "first"), Point(Red)]);
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(first));
        using (RenderSettled(chart, view))
        {
        }

        var second = BindSource([Square(Green, 0.1, "second")]);
        Publish(chart, 2, new ChartStackEntry(first), new ChartStackEntry(second));

        // The slot's old tile holds the first cell, so its symbol stays.
        using var frame = RenderFrame(chart, view);
        Assert.True(Count(frame, Red) > 0);
    }

    [Fact]
    public void LiveLayerOverTheVertexBudget_KeepsItsSymbolsThroughAnUpdate()
    {
        // AIS in a busy port: too many vertices to draw live, and a new scene
        // on a new source every second. Its symbols blinked at each update.
        var view = MakeView();
        var chart = new object();
        Publish(chart, 1, new ChartStackEntry(BindDenseLiveSource()));
        using (RenderSettled(chart, view))
        {
        }

        Publish(chart, 2, new ChartStackEntry(BindDenseLiveSource()));

        using var frame = RenderFrame(chart, view);
        Assert.True(Count(frame, Red) > 0);
    }

    [Fact]
    public void LiveLayerOverTheVertexBudget_DrawsItsSymbolsBeforeItsTiles()
    {
        // The same layer on the map by itself, outside a chart stack.
        using var frame = RenderFrame(BindDenseLiveSource(), MakeView());

        Assert.True(Count(frame, Red) > 0);
    }

    [Fact]
    public void SameStackInAnotherSession_HasTheSameSlices()
    {
        var view = MakeView();
        var cell = new object();
        S100VectorTileRenderer.BindScene(cell, new VectorScene([Square(Blue, 0.5, "a")]), "chart-tile-tests", "style");

        var one = new object();
        var two = new object();
        new ChartSession(new ChartSessionOptions { TileDiskCacheEnabled = false }).Publish(one, new ChartStack(1, [new ChartStackEntry(cell)]));
        new ChartSession(new ChartSessionOptions { TileDiskCacheEnabled = false }).Publish(two, new ChartStack(7, [new ChartStackEntry(cell)]));
        using (RenderFrame(one, view))
        using (RenderFrame(two, view))
        {
        }

        var a = S100VectorTileRenderer.CurrentVisibleForTest(one);
        Assert.NotEmpty(a);
        Assert.Equal(a.ToHashSet(), S100VectorTileRenderer.CurrentVisibleForTest(two).ToHashSet());
        Assert.All(a, key => Assert.NotEqual(UInt128.Zero, key.Slice));
    }

    [Fact]
    public void StacksThatDifferByOneCell_ShareTheKeysOfEverySlotTheCellDoesntTouch()
    {
        // Split map step 2 §1.3: a pane that hides a cell draws a stack that
        // differs from the other pane's by that cell. Only the slots it draws
        // in change key; every other slot keeps one key in both panes, so
        // their tiles stay shared. A hidden cell is keyed as an absent one.
        var view = new ViewState(MakeView().CenterX, MakeView().CenterY, MakeView().Resolution, 0, 4 * ViewportDip, 4 * ViewportDip);
        var wide = new object();
        S100VectorTileRenderer.BindScene(
            wide,
            new VectorScene([SquareAt(view.CenterX, view.CenterY, view.Resolution * ViewportDip * 4, Blue, "wide")]),
            "split-map-tile-tests",
            "style");
        var smallHalf = view.Resolution * 10;
        var small = new object();
        S100VectorTileRenderer.BindScene(
            small,
            new VectorScene([SquareAt(view.CenterX, view.CenterY, smallHalf, Red, "small")]),
            "split-map-tile-tests",
            "style");

        var shows = new object();
        var hides = new object();
        var lacks = new object();
        var options = new ChartSessionOptions { TileDiskCacheEnabled = false };
        new ChartSession(options).Publish(shows, new ChartStack(1, [new ChartStackEntry(wide), new ChartStackEntry(small)]));
        new ChartSession(options).Publish(hides, new ChartStack(1, [new ChartStackEntry(wide), new ChartStackEntry(small) { Visible = false }]));
        new ChartSession(options).Publish(lacks, new ChartStack(1, [new ChartStackEntry(wide)]));
        foreach (var owner in new[] { shows, hides, lacks })
        {
            using var surface = SKSurface.Create(new SKImageInfo((int)view.Width, (int)view.Height));
            S100VectorTileRenderer.Render(surface.Canvas, view, new LayerFrame(owner, "chart", 1.0, null));
        }

        var shown = S100VectorTileRenderer.CurrentVisibleForTest(shows).ToDictionary(key => key.Slot);
        var hidden = S100VectorTileRenderer.CurrentVisibleForTest(hides).ToDictionary(key => key.Slot);
        Assert.Equal(shown.Keys.ToHashSet(), hidden.Keys.ToHashSet());
        Assert.Equal(hidden.Values.ToHashSet(), S100VectorTileRenderer.CurrentVisibleForTest(lacks).ToHashSet());

        bool Touches((int Band, int X, int Y) slot)
        {
            var (minX, minY, maxX, maxY) = TileGrid.TileWorldBounds(new TileKey(slot.Band, slot.X, slot.Y));
            return minX < view.CenterX + smallHalf && maxX > view.CenterX - smallHalf
                && minY < view.CenterY + smallHalf && maxY > view.CenterY - smallHalf;
        }

        var touched = shown.Keys.Where(Touches).ToArray();
        var untouched = shown.Keys.Where(slot => !Touches(slot)).ToArray();
        Assert.NotEmpty(touched);
        Assert.True(untouched.Length >= 8, $"Only {untouched.Length} slots the cell doesn't touch.");
        Assert.All(untouched, slot => Assert.Equal(shown[slot], hidden[slot]));
        Assert.All(touched, slot => Assert.NotEqual(shown[slot].Slice, hidden[slot].Slice));
    }

    [Fact]
    public void AnotherMapShowingTheSameStack_AdoptsItsTiles()
    {
        var view = MakeView();
        var cell = BindSource([Square(Blue, 0.5, "a")]);
        var one = new object();
        var two = new object();
        Publish(one, 1, new ChartStackEntry(cell));
        Publish(two, 1, new ChartStackEntry(cell));
        using var first = RenderSettled(one, view);

        // The second map's first frame finds every visible tile already
        // rasterised by the first map: nothing is queued, and both maps hold
        // the same images.
        using var second = RenderFrame(two, view);
        var px = S100VectorTileRenderer.TilePixelSize(1f);
        Assert.True(S100VectorTileRenderer.IsVisibleSettledForTest(two, px));
        Assert.False(S100VectorTileRenderer.HasVisibleTileWorkForTest(two));
        Assert.Equal(Pixels(first), Pixels(second));
        var keys = S100VectorTileRenderer.CurrentVisibleForTest(two);
        Assert.NotEmpty(keys);
        Assert.All(keys, key => Assert.Same(
            S100VectorTileRenderer.CachedTileForTest(one, key),
            S100VectorTileRenderer.CachedTileForTest(two, key)));
    }

    // -----------------------------------------------------------------

    private static void Publish(object chart, long version, params ChartStackEntry[] entries) =>
        new ChartSession(new ChartSessionOptions { TileDiskCacheEnabled = false })
            .Publish(chart, new ChartStack(version, entries));

    /// <summary>A source with no disk namespace, so nothing touches the shared warm cache.</summary>
    private static object BindSource(List<PaintOp> ops)
    {
        var source = new object();
        S100VectorTileRenderer.BindScene(source, new VectorScene(ops), productLayerSet: null, styleStateHash: null);
        return source;
    }

    /// <summary>A source that hints live drawing but has too many vertices for it, with one point symbol.</summary>
    private static object BindDenseLiveSource()
    {
        var view = MakeView();
        var half = view.Resolution * ViewportDip * 0.4;
        const int count = S100VectorTileRenderer.LiveBaseMaxVertices + 1;
        var line = new LinePaintOp
        {
            FeatureReference = "vectors",
            World = [.. Enumerable.Range(0, count).Select(i => (view.CenterX - half + (2 * half * i / count), view.CenterY + (half / 2)))],
            Color = Green,
            WidthPx = 2,
        };
        var source = new object();
        S100VectorTileRenderer.BindScene(source, new VectorScene([line, Point(Red)]) { PreferLiveDrawing = true });
        Assert.True(S100VectorTileRenderer.CanJoinChart(source));
        return source;
    }

    private static SKSurface RenderFrame(object owner, ViewState view)
    {
        var surface = SKSurface.Create(new SKImageInfo(ViewportDip, ViewportDip));
        surface.Canvas.Clear(SKColors.Transparent);
        S100VectorTileRenderer.Render(surface.Canvas, view, new LayerFrame(owner, "chart", 1.0, null));
        return surface;
    }

    private static SKSurface RenderSettled(object owner, ViewState view)
    {
        var px = S100VectorTileRenderer.TilePixelSize(1f);
        var sw = Stopwatch.StartNew();
        while (true)
        {
            using (RenderFrame(owner, view))
            {
            }

            if (S100VectorTileRenderer.IsVisibleSettledForTest(owner, px))
            {
                return RenderFrame(owner, view);
            }

            if (sw.Elapsed > SettleTimeout)
            {
                Assert.Fail("Tiles did not settle: " + S100VectorTileRenderer.DescribeTileWorkForTest(owner));
            }

            Thread.Sleep(20);
        }
    }

    private static ViewState MakeView()
    {
        var (minX, minY, maxX, maxY) = TileGrid.TileWorldBounds(new TileKey(Band, 512, 512));
        return new ViewState(
            (minX + maxX) * 0.5,
            (minY + maxY) * 0.5,
            TileGrid.ResolutionForBand(Band),
            0,
            ViewportDip,
            ViewportDip);
    }

    private static Polygon Box(ViewState view, double fraction)
    {
        var half = view.Resolution * ViewportDip * fraction;
        return new GeometryFactory().CreatePolygon(
        [
            new Coordinate(view.CenterX - half, view.CenterY - half),
            new Coordinate(view.CenterX + half, view.CenterY - half),
            new Coordinate(view.CenterX + half, view.CenterY + half),
            new Coordinate(view.CenterX - half, view.CenterY + half),
            new Coordinate(view.CenterX - half, view.CenterY - half),
        ]);
    }

    /// <summary>A filled square of half-size <paramref name="fraction"/> of the view, centred.</summary>
    private static AreaPaintOp Square(RgbaColor fill, double fraction, string reference)
    {
        var view = MakeView();
        return SquareAt(view.CenterX, view.CenterY, view.Resolution * ViewportDip * fraction, fill, reference);
    }

    private static AreaPaintOp SquareAt(double cx, double cy, double half, RgbaColor fill, string reference) => new()
    {
        FeatureReference = reference,
        WorldShell =
        [
            (cx - half, cy - half),
            (cx + half, cy - half),
            (cx + half, cy + half),
            (cx - half, cy + half),
            (cx - half, cy - half),
        ],
        Fill = fill,
    };

    private static PointPaintOp Point(RgbaColor color)
    {
        var view = MakeView();
        var offset = view.Resolution * ViewportDip * 0.4;
        return new PointPaintOp
        {
            FeatureReference = "point",
            World = (view.CenterX - offset, view.CenterY + offset),
            FallbackColor = color,
            FallbackScale = 2,
        };
    }

    private static SKColor[] Pixels(SKSurface surface)
    {
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.Pixels;
    }

    private static RgbaColor PixelAt(SKSurface surface, int x, int y)
    {
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var p = bitmap.GetPixel(x, y);
        return new RgbaColor(p.Red, p.Green, p.Blue, p.Alpha);
    }

    private static long Count(SKSurface surface, RgbaColor color)
    {
        long count = 0;
        foreach (var pixel in Pixels(surface))
        {
            if (pixel.Alpha > 200
                && Math.Abs(pixel.Red - color.R) < 24
                && Math.Abs(pixel.Green - color.G) < 24
                && Math.Abs(pixel.Blue - color.B) < 24)
            {
                count++;
            }
        }

        return count;
    }
}
