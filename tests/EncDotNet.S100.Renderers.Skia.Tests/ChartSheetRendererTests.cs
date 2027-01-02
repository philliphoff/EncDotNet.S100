using System.Text;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Portrayals.Themes;
using EncDotNet.S100.Renderers.Skia.ChartSheet;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Scene;
using EncDotNet.S100.Scripting.LuaCSharp;
using EncDotNet.S100.Specifications;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia.Tests;

/// <summary>
/// Unit and end-to-end rendering tests for <see cref="ChartSheetLayout"/> and
/// <see cref="ChartSheetRenderer"/>.
/// </summary>
public sealed class ChartSheetRendererTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Theory]
    [InlineData(47.6, true, 1.0 / 60.0, "47°36'N")]
    [InlineData(-122.3333333333, false, 1.0 / 60.0, "122°20'W")]
    [InlineData(-33.5, true, 1.0 / 60.0, "33°30'S")]
    [InlineData(151.25, false, 1.0 / 60.0, "151°15'E")]
    [InlineData(48.0, true, 1.0, "48°N")]
    [InlineData(-123.0, false, 2.0, "123°W")]
    [InlineData(0.0, true, 1.0 / 60.0, "0°00'")]
    [InlineData(0.0, false, 1.0, "0°")]
    [InlineData(180.0, false, 1.0, "180°")]
    [InlineData(181.0, false, 1.0, "179°W")]
    [InlineData(-181.0, false, 1.0, "179°E")]
    [InlineData(47.6083333333, true, 30.0 / 3600.0, "47°36'30\"N")]
    [InlineData(-122.3375, false, 15.0 / 3600.0, "122°20'15\"W")]
    public void FormatDms_formats_coordinates_to_nautical_conventions(
        double degrees,
        bool isLatitude,
        double stepDegrees,
        string expected)
    {
        string actual = ChartSheetLayout.FormatDms(degrees, isLatitude, stepDegrees);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Compute_mercator_ticks_are_monotonic_and_match_web_mercator_projection()
    {
        // High-latitude span where Mercator non-linearity is pronounced (60°N..70°N).
        var viewport = new Viewport
        {
            MinLongitude = 10.0,
            MaxLongitude = 20.0,
            MinLatitude = 60.0,
            MaxLatitude = 70.0,
            WidthPixels = 1000,
            HeightPixels = 1000,
            ScaleDenominator = 2_000_000,
        };

        var layout = ChartSheetLayout.Compute(1200, 1200, viewport, new ChartSheetOptions());

        Assert.NotEmpty(layout.LongitudeTicks);
        Assert.NotEmpty(layout.LatitudeTicks);

        // Longitude ticks increase monotonically west -> east.
        for (int i = 1; i < layout.LongitudeTicks.Count; i++)
        {
            Assert.True(layout.LongitudeTicks[i].ValueDegrees > layout.LongitudeTicks[i - 1].ValueDegrees);
            Assert.True(layout.LongitudeTicks[i].PixelOffset > layout.LongitudeTicks[i - 1].PixelOffset);
        }

        // Latitude ticks decrease north -> south while PixelOffset increases top -> bottom.
        var (_, minY) = WebMercator.FromLonLat(0, viewport.MinLatitude);
        var (_, maxY) = WebMercator.FromLonLat(0, viewport.MaxLatitude);

        for (int i = 0; i < layout.LatitudeTicks.Count; i++)
        {
            var tick = layout.LatitudeTicks[i];
            var (_, worldY) = WebMercator.FromLonLat(0, tick.ValueDegrees);
            float expectedY = (float)((maxY - worldY) / (maxY - minY) * layout.InnerMapRect.Height);
            Assert.InRange(Math.Abs(tick.PixelOffset - expectedY), 0f, 0.05f);

            if (i > 0)
            {
                Assert.True(tick.ValueDegrees < layout.LatitudeTicks[i - 1].ValueDegrees);
                Assert.True(tick.PixelOffset > layout.LatitudeTicks[i - 1].PixelOffset);
            }
        }

        // Verify Mercator stretching: northernmost latitude interval must occupy
        // strictly more vertical pixels than the southernmost equal-degree interval.
        if (layout.LatitudeTicks.Count >= 3)
        {
            float northGap = layout.LatitudeTicks[1].PixelOffset - layout.LatitudeTicks[0].PixelOffset;
            float southGap = layout.LatitudeTicks[^1].PixelOffset - layout.LatitudeTicks[^2].PixelOffset;
            Assert.True(northGap > southGap, $"Expected northern Mercator interval ({northGap:F2} px) > southern ({southGap:F2} px).");
        }
    }

    [Theory]
    [InlineData(1.2, 320f, "m")]      // Harbor scale (~1:5,000)
    [InlineData(12.0, 320f, "km")]    // Coastal scale (~1:50,000)
    [InlineData(250.0, 320f, "km")]   // General / ocean scale (~1:1,000,000)
    public void ComputeScaleBar_returns_clean_nice_numbers_within_max_width(
        double groundMetresPerPixel,
        float maxBarWidthPx,
        string expectedMetricUnit)
    {
        var (nm, metric) = ChartSheetLayout.ComputeScaleBar(groundMetresPerPixel, maxBarWidthPx);

        Assert.Equal("NM", nm.Unit);
        Assert.Equal(expectedMetricUnit, metric.Unit);
        Assert.InRange(nm.TotalPixels, 32f, maxBarWidthPx + 1f);
        Assert.InRange(metric.TotalPixels, 32f, maxBarWidthPx + 1f);
        Assert.True(nm.PrimaryCount >= 1);
        Assert.True(metric.PrimaryCount >= 1);
        Assert.True(nm.SubdivisionCount is 2 or 5 or 10);
        Assert.True(metric.SubdivisionCount is 2 or 5 or 10);

        // Verify exact ground distance relationship for NM bar (1 NM = 1852 m).
        double expectedNmStepPx = (nm.PrimaryStep * ChartSheetLayout.MetresPerNauticalMile) / groundMetresPerPixel;
        Assert.InRange(Math.Abs(nm.PrimaryStepPixels - expectedNmStepPx), 0.0, 0.5);

        // Primary step mantissa must be 1, 2, or 5.
        AssertNiceMantissa(nm.PrimaryStep);
        AssertNiceMantissa(metric.PrimaryStep);
    }

    [Theory]
    [InlineData(1600, 1200)] // 4:3 print landscape
    [InlineData(1920, 1080)] // 16:9 widescreen
    [InlineData(900, 1200)]  // 3:4 portrait
    [InlineData(800, 800)]   // 1:1 square
    [InlineData(320, 240)]   // compact preview
    public void Compute_layout_geometry_is_well_formed_across_aspect_ratios(int width, int height)
    {
        var viewport = new Viewport
        {
            MinLongitude = -122.45,
            MaxLongitude = -122.25,
            MinLatitude = 47.55,
            MaxLatitude = 47.68,
            WidthPixels = width,
            HeightPixels = height,
            ScaleDenominator = 25_000,
        };

        var options = new ChartSheetOptions { Dpi = 150f };
        var innerOnly = ChartSheetLayout.ComputeInnerMapRect(width, height, options);
        var layout = ChartSheetLayout.Compute(width, height, viewport, options);

        Assert.Equal(innerOnly, layout.InnerMapRect);
        Assert.Equal(width, layout.Width);
        Assert.Equal(height, layout.Height);
        Assert.True(layout.InnerMapRect.Left > 0);
        Assert.True(layout.InnerMapRect.Top > 0);
        Assert.True(layout.InnerMapRect.Right < width);
        Assert.True(layout.InnerMapRect.Bottom < height);
        Assert.True(layout.InnerMapRect.Width >= width * 0.55);
        Assert.True(layout.InnerMapRect.Height >= height * 0.55);
        Assert.True(layout.OuterFrameRect.Left < layout.InnerMapRect.Left);
        Assert.True(layout.OuterFrameRect.Top < layout.InnerMapRect.Top);
        Assert.True(layout.OuterFrameRect.Right > layout.InnerMapRect.Right);
        Assert.True(layout.OuterFrameRect.Bottom > layout.InnerMapRect.Bottom);
        Assert.True(layout.EffectiveScaleDenominator > 0);
    }

    [Fact]
    public void Compute_with_show_neatline_false_uses_full_sheet_for_inner_map()
    {
        var viewport = new Viewport
        {
            MinLongitude = -122.4,
            MaxLongitude = -122.3,
            MinLatitude = 47.55,
            MaxLatitude = 47.65,
            WidthPixels = 800,
            HeightPixels = 600,
            ScaleDenominator = 20_000,
        };

        var options = new ChartSheetOptions { ShowNeatline = false };
        var layout = ChartSheetLayout.Compute(800, 600, viewport, options);

        Assert.Equal(new SKRectI(0, 0, 800, 600), layout.InnerMapRect);
    }

    [Fact]
    public void Render_adapts_surround_colors_for_day_dusk_and_night_palettes()
    {
        var viewport = new Viewport
        {
            MinLongitude = -122.45,
            MaxLongitude = -122.25,
            MinLatitude = 47.55,
            MaxLatitude = 47.68,
            WidthPixels = 800,
            HeightPixels = 600,
            ScaleDenominator = 25_000,
        };

        SKColor CornerMarginPixel(PaletteType palette)
        {
            var opts = new ChartSheetOptions
            {
                Title = "Test Chart",
                Palette = palette,
                MagneticVariationDegrees = 15.17,
                MagneticVariationYear = 2025,
                MagneticAnnualChangeArcMinutes = -6.0,
            };
            var layout = ChartSheetLayout.Compute(800, 600, viewport, opts);
            using var bmp = ChartSheetRenderer.RenderToBitmap(layout, opts, (canvas, rect) =>
            {
                using var fill = new SKPaint { Color = new SKColor(0xD8, 0xEC, 0xF8) };
                canvas.DrawRect(rect, fill);
            });
            return bmp.GetPixel(4, 4);
        }

        var dayMargin = CornerMarginPixel(PaletteType.Day);
        var duskMargin = CornerMarginPixel(PaletteType.Dusk);
        var nightMargin = CornerMarginPixel(PaletteType.Night);

        // Day paper is bright (> 230), Dusk is mid-dark (< 70), Night is very dark (< 30).
        Assert.True(Luminance(dayMargin) > 230, $"Expected bright Day paper, got {dayMargin}.");
        Assert.True(Luminance(duskMargin) < 70 && Luminance(duskMargin) > Luminance(nightMargin),
            $"Expected Dusk ({duskMargin}) darker than Day and brighter than Night ({nightMargin}).");
        Assert.True(Luminance(nightMargin) < 30, $"Expected very dark Night paper, got {nightMargin}.");
    }

    [Fact]
    public void Formatting_helpers_format_scale_and_magnetic_variation()
    {
        Assert.Equal("SCALE 1 : 20,000", ChartSheetRenderer.FormatNaturalScale(20_000));
        Assert.Equal("VAR 15°10'E (2025)", ChartSheetRenderer.FormatMagneticVariation(15.0 + (10.0 / 60.0), 2025));
        Assert.Equal("VAR 12°30'W", ChartSheetRenderer.FormatMagneticVariation(-12.5, null));
        Assert.Equal("ANNUAL CHANGE 6'W", ChartSheetRenderer.FormatAnnualChange(-6.0));
        Assert.Equal("ANNUAL CHANGE 3.5'E", ChartSheetRenderer.FormatAnnualChange(3.5));
        Assert.Equal("NO ANNUAL CHANGE", ChartSheetRenderer.FormatAnnualChange(0.0));
    }

    [Fact]
    public async Task EndToEnd_renders_s101_paper_chart_fixture_to_png_and_pdf()
    {
        string? fixture = FindRepoDataset("S101", "S-101", "DATASET_FILES", "101AA00DS0022.000");
        Assert.SkipWhen(fixture is null, "S-101 test fixture 101AA00DS0022.000 not found.");

        const int sheetW = 1200;
        const int sheetH = 900;

        var sheetOptions = new ChartSheetOptions
        {
            Title = "IHO S-101 TEST CELL",
            Subtitle = "Paper-Chart Surround Test",
            ChartNumber = "101AA00DS0022",
            VerticalDatum = "Lowest astronomical tide",
            SourceNote = "EncDotNet.S100 Paper-Chart Renderer Test",
            MagneticVariationDegrees = 15.17,
            MagneticVariationYear = 2025,
            MagneticAnnualChangeArcMinutes = -6.0,
            Dpi = 150f,
            Palette = PaletteType.Day,
        };

        var innerRect = ChartSheetLayout.ComputeInnerMapRect(sheetW, sheetH, sheetOptions);

        using var catalogueManager = new PortrayalCatalogueManager();
        var pcSource = ChartThemeOverlay.Apply(Specification.CreatePortrayalCatalogueSource("S-101"), ChartTheme.PaperChart);
        catalogueManager.SetSource("S-101", pcSource);
        var fcManager = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
        var editions = new CatalogueEditions(fcManager, catalogueManager, CatalogueEditionBundle.ForTheme(ChartTheme.PaperChart));
        var factory = new DatasetPipelineFactory(
            catalogueManager,
            new LuaCSharpLuaEngine(),
            new ProjNetCrsTransformFactory(),
            fcManager,
            new DisplayPlaneAuthorityProvider(),
            catalogueEditions: editions);

        var processor = factory.CreateProcessor(fixture!);
        using var processorLifetime = processor as IDisposable;

        var renderContext = new RenderContext
        {
            Palette = PaletteType.Day,
            Mariner = MarinerSettings.Default,
        };

        var compositor = new ChartCompositor(
            new ProjNetCrsTransformFactory(),
            new InteroperabilityAuthority(ProductRegistry.Default.DisplayPlanes));
        var ct = TestContext.Current.CancellationToken;
        var inputs = await ChartRenderer.PortrayAsync([new ChartPortrayalRequest(processor, renderContext)], cancellationToken: ct);
        var composition = await compositor.PrepareAsync(
            inputs,
            new ChartCompositeOptions
            {
                Width = innerRect.Width,
                Height = innerRect.Height,
                Background = new RgbaColor(0xFA, 0xF8, 0xF2, 255),
            },
            cancellationToken: ct);

        var innerViewport = composition.FitViewport(innerRect.Width, innerRect.Height);
        var layout = ChartSheetLayout.Compute(sheetW, sheetH, innerViewport, sheetOptions);

        void DrawMap(SKCanvas canvas, SKRectI rect)
        {
            using var bg = new SKPaint { Color = new SKColor(0xFA, 0xF8, 0xF2) };
            canvas.DrawRect(rect, bg);
            canvas.Save();
            canvas.Translate(rect.Left, rect.Top);
            composition.Draw(canvas, innerViewport, []);
            canvas.Restore();
        }

        // 1. PNG output
        byte[] pngBytes = ChartSheetRenderer.RenderToPng(layout, sheetOptions, DrawMap);
        Assert.True(pngBytes.Length > PngSignature.Length);
        Assert.Equal(PngSignature, pngBytes[..PngSignature.Length]);

        using var decoded = SKBitmap.Decode(pngBytes);
        Assert.NotNull(decoded);
        Assert.Equal(sheetW, decoded.Width);
        Assert.Equal(sheetH, decoded.Height);

        // Verify non-empty neatline border (dark ink pixels along the outer frame)
        // and magenta compass rose pixels inside the top-right quadrant.
        bool hasDarkBorderPixel = false;
        int outerTopY = (int)Math.Round(layout.OuterFrameRect.Top);
        for (int x = layout.InnerMapRect.Left; x < layout.InnerMapRect.Right; x++)
        {
            if (Luminance(decoded.GetPixel(x, outerTopY)) < 60)
            {
                hasDarkBorderPixel = true;
                break;
            }
        }
        Assert.True(hasDarkBorderPixel, "Expected dark INT 1 outer frame border pixels along top neatline.");

        bool hasMagentaCompassPixel = false;
        for (int y = layout.InnerMapRect.Top; y < layout.InnerMapRect.Top + (layout.InnerMapRect.Height / 2); y++)
        {
            for (int x = layout.InnerMapRect.Left + (layout.InnerMapRect.Width / 2); x < layout.InnerMapRect.Right; x++)
            {
                var px = decoded.GetPixel(x, y);
                if (px.Red > 150 && px.Blue > 100 && px.Green < 95)
                {
                    hasMagentaCompassPixel = true;
                    break;
                }
            }
            if (hasMagentaCompassPixel)
                break;
        }
        Assert.True(hasMagentaCompassPixel, "Expected INT 1 magenta compass rose pixels in the top-right quadrant.");

        // 2. Vector PDF output
        byte[] pdfBytes = ChartSheetRenderer.RenderToPdfBytes(layout, sheetOptions, DrawMap);
        Assert.True(pdfBytes.Length > 1024, $"Expected substantial PDF payload, got {pdfBytes.Length} bytes.");
        string header = Encoding.ASCII.GetString(pdfBytes, 0, 5);
        Assert.Equal("%PDF-", header);
    }

    private static void AssertNiceMantissa(double value)
    {
        double exponent = Math.Floor(Math.Log10(value));
        double mantissa = value / Math.Pow(10.0, exponent);
        bool isNice = Math.Abs(mantissa - 1.0) < 1e-6
            || Math.Abs(mantissa - 2.0) < 1e-6
            || Math.Abs(mantissa - 5.0) < 1e-6;
        Assert.True(isNice, $"Expected nice mantissa (1, 2, or 5) for {value}, got {mantissa:F4}.");
    }

    private static double Luminance(SKColor color) =>
        (0.299 * color.Red) + (0.587 * color.Green) + (0.114 * color.Blue);

    private static string? FindRepoDataset(params string[] segments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine([dir.FullName, "tests", "datasets", .. segments]);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
