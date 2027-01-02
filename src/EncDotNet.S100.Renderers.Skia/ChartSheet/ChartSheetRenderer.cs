using System.Globalization;
using EncDotNet.S100.Renderers.Skia.Scene;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Renders a traditional IHO S-4 / INT 1 nautical paper-chart surround onto an
/// <see cref="SKCanvas"/>, bitmap, PNG, or vector PDF: double-line graduated
/// latitude/longitude neatline border with DMS labels, dual-ring magenta
/// compass rose (True and Magnetic North), linear scale bar in nautical miles
/// and metres/kilometres, and framed chart title and metadata block.
/// </summary>
public static class ChartSheetRenderer
{
    private const float PointsPerInch = 72f;

    /// <summary>
    /// Renders the complete chart sheet onto <paramref name="canvas"/>, invoking
    /// <paramref name="drawMap"/> inside the clipped
    /// <see cref="ChartSheetLayout.InnerMapRect"/> before painting the surround.
    /// Supports both raster canvases and vector <see cref="SKDocument.CreatePdf(Stream, SKDocumentPdfMetadata)"/>
    /// page canvases.
    /// </summary>
    /// <param name="canvas">Target canvas sized to at least <see cref="ChartSheetLayout.Width"/> × <see cref="ChartSheetLayout.Height"/>.</param>
    /// <param name="layout">Precomputed sheet geometry and Mercator neatline ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="drawMap">
    /// Callback that paints the chart body inside the supplied
    /// <see cref="SKRectI"/>. The canvas is already clipped to
    /// <see cref="ChartSheetLayout.InnerMapRect"/> when the callback runs.
    /// </param>
    public static void Render(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        Action<SKCanvas, SKRectI> drawMap)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(drawMap);

        var palette = ChartSheetPalette.For(options.Palette);
        float uiScale = Math.Clamp(Math.Min(layout.Width, layout.Height) / 1200f, 0.55f, 2.2f);

        // 1. Fill full paper sheet background.
        using (var bgPaint = new SKPaint { Color = palette.PaperBackground, Style = SKPaintStyle.Fill })
        {
            canvas.DrawRect(new SKRect(0, 0, layout.Width, layout.Height), bgPaint);
        }

        // 2. Render the inner chart body strictly clipped to InnerMapRect.
        canvas.Save();
        canvas.ClipRect(new SKRect(
            layout.InnerMapRect.Left,
            layout.InnerMapRect.Top,
            layout.InnerMapRect.Right,
            layout.InnerMapRect.Bottom));
        drawMap(canvas, layout.InnerMapRect);

        // 3. Subtle inner graticule ticks and intersection crosshairs.
        if (options.ShowNeatline)
            DrawInnerGraticuleTicks(canvas, layout, palette, uiScale);
        canvas.Restore();

        // 4. Double-line INT 1 graduated neatline border and DMS margin labels.
        if (options.ShowNeatline)
            DrawNeatlineBorder(canvas, layout, palette, uiScale);

        // Resolve non-overlapping corners for title block, compass rose, and scale bar.
        ResolveCorners(
            options,
            out var titleCorner,
            out var compassCorner,
            out var scaleCorner);

        // 5. INT 1 dual-ring magenta compass rose.
        if (options.ShowCompassRose)
            DrawCompassRose(canvas, layout, options, palette, compassCorner, uiScale);

        // 6. INT 1 linear scale bar (NM and m/km).
        if (options.ShowScaleBar)
            DrawScaleBar(canvas, layout, options, palette, scaleCorner, uiScale);

        // 7. Framed nautical chart title and metadata block.
        if (options.ShowTitleBlock)
            DrawTitleBlock(canvas, layout, options, palette, titleCorner, uiScale);
    }

    /// <summary>
    /// Renders the complete chart sheet onto <paramref name="canvas"/> using a
    /// pre-rendered <paramref name="innerMap"/> image placed into
    /// <see cref="ChartSheetLayout.InnerMapRect"/>.
    /// </summary>
    /// <param name="canvas">Target canvas.</param>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="innerMap">Pre-rendered inner chart image.</param>
    public static void Render(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        SKImage innerMap)
    {
        ArgumentNullException.ThrowIfNull(innerMap);
        Render(canvas, layout, options, (c, rect) =>
        {
            var dest = new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
            c.DrawImage(innerMap, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        });
    }

    /// <summary>
    /// Renders the complete chart sheet onto <paramref name="canvas"/> using a
    /// pre-rendered <paramref name="innerMap"/> bitmap placed into
    /// <see cref="ChartSheetLayout.InnerMapRect"/>.
    /// </summary>
    /// <param name="canvas">Target canvas.</param>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="innerMap">Pre-rendered inner chart bitmap.</param>
    public static void Render(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        SKBitmap innerMap)
    {
        ArgumentNullException.ThrowIfNull(innerMap);
        using var image = SKImage.FromBitmap(innerMap);
        Render(canvas, layout, options, image);
    }

    /// <summary>
    /// Renders the complete chart sheet into a newly allocated
    /// <see cref="SKBitmap"/> owned by the caller.
    /// </summary>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="drawMap">Callback that paints the chart inside <see cref="ChartSheetLayout.InnerMapRect"/>.</param>
    /// <returns>The rendered chart sheet bitmap.</returns>
    public static SKBitmap RenderToBitmap(
        ChartSheetLayout layout,
        ChartSheetOptions options,
        Action<SKCanvas, SKRectI> drawMap)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(drawMap);

        var bitmap = new SKBitmap(layout.Width, layout.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        Render(canvas, layout, options, drawMap);
        canvas.Flush();
        return bitmap;
    }

    /// <summary>
    /// Renders the complete chart sheet into a newly allocated
    /// <see cref="SKBitmap"/> using a pre-rendered inner chart bitmap.
    /// </summary>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="innerMap">Pre-rendered inner chart bitmap.</param>
    /// <returns>The rendered chart sheet bitmap.</returns>
    public static SKBitmap RenderToBitmap(
        ChartSheetLayout layout,
        ChartSheetOptions options,
        SKBitmap innerMap)
    {
        ArgumentNullException.ThrowIfNull(innerMap);
        using var image = SKImage.FromBitmap(innerMap);
        return RenderToBitmap(layout, options, (c, rect) =>
        {
            var dest = new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
            c.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        });
    }

    /// <summary>
    /// Renders the complete chart sheet and encodes it as PNG bytes.
    /// </summary>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="drawMap">Callback that paints the chart inside <see cref="ChartSheetLayout.InnerMapRect"/>.</param>
    /// <returns>PNG-encoded image bytes.</returns>
    public static byte[] RenderToPng(
        ChartSheetLayout layout,
        ChartSheetOptions options,
        Action<SKCanvas, SKRectI> drawMap)
    {
        using var bitmap = RenderToBitmap(layout, options, drawMap);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new NotSupportedException("SkiaSharp could not encode the chart sheet as PNG.");
        return data.ToArray();
    }

    /// <summary>
    /// Renders the complete chart sheet using a pre-rendered inner chart bitmap
    /// and encodes it as PNG bytes.
    /// </summary>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="innerMap">Pre-rendered inner chart bitmap.</param>
    /// <returns>PNG-encoded image bytes.</returns>
    public static byte[] RenderToPng(
        ChartSheetLayout layout,
        ChartSheetOptions options,
        SKBitmap innerMap)
    {
        using var bitmap = RenderToBitmap(layout, options, innerMap);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new NotSupportedException("SkiaSharp could not encode the chart sheet as PNG.");
        return data.ToArray();
    }

    /// <summary>
    /// Renders the complete chart sheet as a single-page vector PDF written to
    /// <paramref name="output"/> via <see cref="SKDocument.CreatePdf(Stream, SKDocumentPdfMetadata)"/>.
    /// Page dimensions are scaled from <see cref="ChartSheetLayout.Width"/> ×
    /// <see cref="ChartSheetLayout.Height"/> at <see cref="ChartSheetLayout.Dpi"/>.
    /// </summary>
    /// <param name="output">Writable destination stream for the PDF document.</param>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="drawMap">Callback that paints the chart inside <see cref="ChartSheetLayout.InnerMapRect"/>.</param>
    public static void RenderToPdf(
        Stream output,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        Action<SKCanvas, SKRectI> drawMap)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(drawMap);

        float scale = PointsPerInch / layout.Dpi;
        float pageWidthPt = layout.Width * scale;
        float pageHeightPt = layout.Height * scale;

        var metadata = new SKDocumentPdfMetadata
        {
            Title = ResolveDisplayTitle(options),
            Creator = "EncDotNet.S100",
            Producer = "EncDotNet.S100.Renderers.Skia",
            RasterDpi = layout.Dpi,
        };

        using var document = SKDocument.CreatePdf(output, metadata)
            ?? throw new NotSupportedException("SkiaSharp could not create a PDF document on this platform.");
        using var pageCanvas = document.BeginPage(pageWidthPt, pageHeightPt);
        pageCanvas.Scale(scale, scale);
        Render(pageCanvas, layout, options, drawMap);
        document.EndPage();
        document.Close();
    }

    /// <summary>
    /// Renders the complete chart sheet as a single-page vector PDF written to
    /// <paramref name="output"/> using a pre-rendered inner chart bitmap.
    /// </summary>
    /// <param name="output">Writable destination stream for the PDF document.</param>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="innerMap">Pre-rendered inner chart bitmap.</param>
    public static void RenderToPdf(
        Stream output,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        SKBitmap innerMap)
    {
        ArgumentNullException.ThrowIfNull(innerMap);
        using var image = SKImage.FromBitmap(innerMap);
        RenderToPdf(output, layout, options, (c, rect) =>
        {
            var dest = new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
            c.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        });
    }

    /// <summary>
    /// Renders the complete chart sheet as a single-page vector PDF and returns
    /// the raw PDF bytes.
    /// </summary>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="drawMap">Callback that paints the chart inside <see cref="ChartSheetLayout.InnerMapRect"/>.</param>
    /// <returns>The encoded PDF document bytes.</returns>
    public static byte[] RenderToPdfBytes(
        ChartSheetLayout layout,
        ChartSheetOptions options,
        Action<SKCanvas, SKRectI> drawMap)
    {
        using var stream = new MemoryStream();
        RenderToPdf(stream, layout, options, drawMap);
        return stream.ToArray();
    }

    /// <summary>
    /// Renders the complete chart sheet as a single-page vector PDF using a
    /// pre-rendered inner chart bitmap and returns the raw PDF bytes.
    /// </summary>
    /// <param name="layout">Precomputed sheet geometry and Mercator ticks.</param>
    /// <param name="options">Surround styling and metadata options.</param>
    /// <param name="innerMap">Pre-rendered inner chart bitmap.</param>
    /// <returns>The encoded PDF document bytes.</returns>
    public static byte[] RenderToPdfBytes(
        ChartSheetLayout layout,
        ChartSheetOptions options,
        SKBitmap innerMap)
    {
        using var stream = new MemoryStream();
        RenderToPdf(stream, layout, options, innerMap);
        return stream.ToArray();
    }

    private enum ResolvedCorner
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    private static void ResolveCorners(
        ChartSheetOptions options,
        out ResolvedCorner titleCorner,
        out ResolvedCorner compassCorner,
        out ResolvedCorner scaleCorner)
    {
        bool titleAuto = options.TitleBlockPosition == TitleBlockPosition.Auto;
        bool compassAuto = options.CompassRosePosition == CompassRosePosition.Auto;

        titleCorner = options.TitleBlockPosition switch
        {
            TitleBlockPosition.TopRight => ResolvedCorner.TopRight,
            TitleBlockPosition.BottomLeft => ResolvedCorner.BottomLeft,
            TitleBlockPosition.BottomRight => ResolvedCorner.BottomRight,
            _ => ResolvedCorner.TopLeft,
        };

        compassCorner = options.CompassRosePosition switch
        {
            CompassRosePosition.TopLeft => ResolvedCorner.TopLeft,
            CompassRosePosition.BottomRight => ResolvedCorner.BottomRight,
            CompassRosePosition.BottomLeft => ResolvedCorner.BottomLeft,
            _ => ResolvedCorner.TopRight,
        };

        if (compassAuto && options.ShowTitleBlock && titleCorner == compassCorner)
            compassCorner = ResolvedCorner.BottomRight;

        if (titleAuto && options.ShowCompassRose && compassCorner == titleCorner)
            titleCorner = ResolvedCorner.BottomLeft;

        // Place scale bar in BottomLeft unless occupied, preferring BottomRight then TopRight.
        var resolvedTitle = titleCorner;
        var resolvedCompass = compassCorner;
        scaleCorner = ResolvedCorner.BottomLeft;
        bool IsOccupied(ResolvedCorner corner) =>
            (options.ShowTitleBlock && resolvedTitle == corner)
            || (options.ShowCompassRose && resolvedCompass == corner);

        if (IsOccupied(scaleCorner))
        {
            if (!IsOccupied(ResolvedCorner.BottomRight))
                scaleCorner = ResolvedCorner.BottomRight;
            else if (!IsOccupied(ResolvedCorner.TopLeft))
                scaleCorner = ResolvedCorner.TopLeft;
            else if (!IsOccupied(ResolvedCorner.TopRight))
                scaleCorner = ResolvedCorner.TopRight;
        }
    }

    private static void DrawInnerGraticuleTicks(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetPalette palette,
        float uiScale)
    {
        var inner = layout.InnerMapRect;
        float tickLen = 6f * uiScale;
        float crossHalf = 5f * uiScale;

        using var tickPaint = new SKPaint
        {
            Color = palette.InkPrimary.WithAlpha(0x88),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.8f, 1.0f * uiScale),
            IsAntialias = true,
        };

        using var crossPaint = new SKPaint
        {
            Color = palette.GraticuleHairline,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.6f, 0.8f * uiScale),
            IsAntialias = true,
        };

        foreach (var lon in layout.LongitudeTicks)
        {
            float x = inner.Left + lon.PixelOffset;
            if (x <= inner.Left + 2f || x >= inner.Right - 2f)
                continue;
            canvas.DrawLine(x, inner.Top, x, inner.Top + tickLen, tickPaint);
            canvas.DrawLine(x, inner.Bottom, x, inner.Bottom - tickLen, tickPaint);
        }

        foreach (var lat in layout.LatitudeTicks)
        {
            float y = inner.Top + lat.PixelOffset;
            if (y <= inner.Top + 2f || y >= inner.Bottom - 2f)
                continue;
            canvas.DrawLine(inner.Left, y, inner.Left + tickLen, y, tickPaint);
            canvas.DrawLine(inner.Right, y, inner.Right - tickLen, y, tickPaint);
        }

        // Subtle internal graticule crosshairs (+) at major lat/lon intersections.
        foreach (var lon in layout.LongitudeTicks)
        {
            float x = inner.Left + lon.PixelOffset;
            if (x <= inner.Left + (crossHalf * 2f) || x >= inner.Right - (crossHalf * 2f))
                continue;

            foreach (var lat in layout.LatitudeTicks)
            {
                float y = inner.Top + lat.PixelOffset;
                if (y <= inner.Top + (crossHalf * 2f) || y >= inner.Bottom - (crossHalf * 2f))
                    continue;

                canvas.DrawLine(x - crossHalf, y, x + crossHalf, y, crossPaint);
                canvas.DrawLine(x, y - crossHalf, x, y + crossHalf, crossPaint);
            }
        }
    }

    private static void DrawNeatlineBorder(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetPalette palette,
        float uiScale)
    {
        var inner = layout.InnerMapRect;
        float bandW = layout.GraduatedBandWidth;
        var bandRect = new SKRect(
            inner.Left - bandW,
            inner.Top - bandW,
            inner.Right + bandW,
            inner.Bottom + bandW);

        using var lightFill = new SKPaint { Color = palette.GraduatedLight, Style = SKPaintStyle.Fill };
        using var darkFill = new SKPaint { Color = palette.GraduatedDark, Style = SKPaintStyle.Fill };
        using var hairline = new SKPaint
        {
            Color = palette.InkPrimary,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.8f, 1.05f * uiScale),
            IsAntialias = true,
        };
        using var outerFramePaint = new SKPaint
        {
            Color = palette.InkPrimary,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = layout.OuterBorderThickness,
            StrokeJoin = SKStrokeJoin.Miter,
            IsAntialias = true,
        };

        // Fill the 4 graduated strips with the light tone first.
        canvas.DrawRect(new SKRect(bandRect.Left, bandRect.Top, bandRect.Right, inner.Top), lightFill);
        canvas.DrawRect(new SKRect(bandRect.Left, inner.Bottom, bandRect.Right, bandRect.Bottom), lightFill);
        canvas.DrawRect(new SKRect(bandRect.Left, inner.Top, inner.Left, inner.Bottom), lightFill);
        canvas.DrawRect(new SKRect(inner.Right, inner.Top, bandRect.Right, inner.Bottom), lightFill);

        // Alternating longitude blocks along top and bottom bands.
        double lonSub = layout.LongitudeSubdivisionDegrees;
        if (lonSub > 0)
        {
            long firstLonIdx = (long)Math.Floor(layout.Viewport.MinLongitude / lonSub);
            long lastLonIdx = (long)Math.Ceiling(layout.Viewport.MaxLongitude / lonSub);
            if (lastLonIdx - firstLonIdx <= 1000)
            {
                for (long idx = firstLonIdx; idx < lastLonIdx; idx++)
                {
                    if ((idx & 1) != 0)
                        continue;

                    float x0 = inner.Left + layout.LongitudeToInnerX(idx * lonSub);
                    float x1 = inner.Left + layout.LongitudeToInnerX((idx + 1) * lonSub);
                    float left = Math.Clamp(Math.Min(x0, x1), inner.Left, inner.Right);
                    float right = Math.Clamp(Math.Max(x0, x1), inner.Left, inner.Right);
                    if (right - left < 0.25f)
                        continue;

                    canvas.DrawRect(new SKRect(left, bandRect.Top, right, inner.Top), darkFill);
                    canvas.DrawRect(new SKRect(left, inner.Bottom, right, bandRect.Bottom), darkFill);
                }
            }
        }

        // Alternating latitude blocks along left and right bands.
        double latSub = layout.LatitudeSubdivisionDegrees;
        if (latSub > 0)
        {
            long firstLatIdx = (long)Math.Floor(layout.Viewport.MinLatitude / latSub);
            long lastLatIdx = (long)Math.Ceiling(layout.Viewport.MaxLatitude / latSub);
            if (lastLatIdx - firstLatIdx <= 1000)
            {
                for (long idx = firstLatIdx; idx < lastLatIdx; idx++)
                {
                    if ((idx & 1) != 0)
                        continue;

                    float yA = inner.Top + layout.LatitudeToInnerY(idx * latSub);
                    float yB = inner.Top + layout.LatitudeToInnerY((idx + 1) * latSub);
                    float top = Math.Clamp(Math.Min(yA, yB), inner.Top, inner.Bottom);
                    float bottom = Math.Clamp(Math.Max(yA, yB), inner.Top, inner.Bottom);
                    if (bottom - top < 0.25f)
                        continue;

                    canvas.DrawRect(new SKRect(bandRect.Left, top, inner.Left, bottom), darkFill);
                    canvas.DrawRect(new SKRect(inner.Right, top, bandRect.Right, bottom), darkFill);
                }
            }
        }

        // Crisp INT 1 corner squares.
        SKRect[] corners =
        [
            new(bandRect.Left, bandRect.Top, inner.Left, inner.Top),
            new(inner.Right, bandRect.Top, bandRect.Right, inner.Top),
            new(bandRect.Left, inner.Bottom, inner.Left, bandRect.Bottom),
            new(inner.Right, inner.Bottom, bandRect.Right, bandRect.Bottom),
        ];
        foreach (var corner in corners)
        {
            canvas.DrawRect(corner, lightFill);
            canvas.DrawRect(corner, hairline);
        }

        // Inner neatline hairline, outer graduated band hairline, and heavy outer frame.
        canvas.DrawRect(new SKRect(inner.Left, inner.Top, inner.Right, inner.Bottom), hairline);
        canvas.DrawRect(bandRect, hairline);
        canvas.DrawRect(layout.OuterFrameRect, outerFramePaint);

        // DMS coordinate ticks and labels outside the heavy outer frame.
        DrawCoordinateLabels(canvas, layout, palette, uiScale, hairline);
    }

    private static void DrawCoordinateLabels(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetPalette palette,
        float uiScale,
        SKPaint tickPaint)
    {
        var inner = layout.InnerMapRect;
        var outer = layout.OuterFrameRect;
        float halfOuterStroke = layout.OuterBorderThickness * 0.5f;
        float tickOut = Math.Clamp(5.0f * uiScale, 2.5f, 10f);
        float labelGap = Math.Clamp(4.5f * uiScale, 2.5f, 9f);

        float baseFontSize = Math.Clamp(11.5f * uiScale, 8.0f, 22f);
        var typeface = RendererFonts.Default;
        using var font = new SKFont(typeface, baseFontSize) { Subpixel = true };
        using var textPaint = new SKPaint
        {
            Color = palette.InkPrimary,
            IsAntialias = true,
        };

        // Top and bottom longitude labels.
        float topEdge = outer.Top - halfOuterStroke;
        float bottomEdge = outer.Bottom + halfOuterStroke;
        float topBaseline = topEdge - tickOut - labelGap - font.Metrics.Descent;
        float bottomBaseline = bottomEdge + tickOut + labelGap - font.Metrics.Ascent;

        float lastLonLabelRight = float.NegativeInfinity;
        float minHorizontalGap = 10f * uiScale;
        float sheetPad = 4f * uiScale;

        foreach (var tick in layout.LongitudeTicks)
        {
            float x = inner.Left + tick.PixelOffset;

            // Always draw the crisp outward graduation tick on top and bottom frames.
            canvas.DrawLine(x, topEdge, x, topEdge - tickOut, tickPaint);
            canvas.DrawLine(x, bottomEdge, x, bottomEdge + tickOut, tickPaint);

            float width = FallbackText.Measure(tick.Label, font);
            float left = x - (width * 0.5f);
            float right = x + (width * 0.5f);

            if (left < sheetPad || right > layout.Width - sheetPad)
                continue;
            if (left < lastLonLabelRight + minHorizontalGap)
                continue;

            if (topBaseline + font.Metrics.Ascent >= 1f)
                FallbackText.Draw(canvas, tick.Label, x, topBaseline, SKTextAlign.Center, font, textPaint);
            if (bottomBaseline + font.Metrics.Descent <= layout.Height - 1f)
                FallbackText.Draw(canvas, tick.Label, x, bottomBaseline, SKTextAlign.Center, font, textPaint);

            lastLonLabelRight = right;
        }

        // Left and right latitude labels (upright horizontal; shrink slightly if needed to fit margin).
        float leftEdge = outer.Left - halfOuterStroke;
        float rightEdge = outer.Right + halfOuterStroke;
        float availableSideWidth = Math.Max(12f, leftEdge - tickOut - labelGap - sheetPad);

        float latFontSize = baseFontSize;
        if (layout.LatitudeTicks.Count > 0)
        {
            float maxLabelWidth = 0f;
            foreach (var tick in layout.LatitudeTicks)
                maxLabelWidth = Math.Max(maxLabelWidth, FallbackText.Measure(tick.Label, font));

            if (maxLabelWidth > availableSideWidth && maxLabelWidth > 0f)
                latFontSize = Math.Max(6.5f, baseFontSize * (availableSideWidth / maxLabelWidth));
        }

        using var latFont = new SKFont(typeface, latFontSize) { Subpixel = true };
        float latLineHeight = latFont.Metrics.Descent - latFont.Metrics.Ascent;
        float latMidOffset = (latFont.Metrics.Ascent + latFont.Metrics.Descent) * 0.5f;
        float lastLatLabelBottom = float.NegativeInfinity;
        float minVerticalGap = 6f * uiScale;

        foreach (var tick in layout.LatitudeTicks)
        {
            float y = inner.Top + tick.PixelOffset;

            canvas.DrawLine(leftEdge, y, leftEdge - tickOut, y, tickPaint);
            canvas.DrawLine(rightEdge, y, rightEdge + tickOut, y, tickPaint);

            float top = y - (latLineHeight * 0.5f);
            float bottom = y + (latLineHeight * 0.5f);
            if (top < sheetPad || bottom > layout.Height - sheetPad)
                continue;
            if (top < lastLatLabelBottom + minVerticalGap)
                continue;

            float baseline = y - latMidOffset;
            FallbackText.Draw(canvas, tick.Label, leftEdge - tickOut - labelGap, baseline, SKTextAlign.Right, latFont, textPaint);
            FallbackText.Draw(canvas, tick.Label, rightEdge + tickOut + labelGap, baseline, SKTextAlign.Left, latFont, textPaint);

            lastLatLabelBottom = bottom;
        }
    }

    private static void DrawCompassRose(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        ChartSheetPalette palette,
        ResolvedCorner corner,
        float uiScale)
    {
        var inner = layout.InnerMapRect;
        float minInner = Math.Min(inner.Width, inner.Height);
        if (minInner < 110f)
            return;

        float outerRadius = Math.Clamp(minInner * 0.105f, 44f, 132f);
        float margin = Math.Clamp(16f * uiScale, 10f, 34f);
        float clearance = (outerRadius * 1.24f) + margin;

        float cx = corner is ResolvedCorner.TopLeft or ResolvedCorner.BottomLeft
            ? inner.Left + clearance
            : inner.Right - clearance;
        float cy = corner is ResolvedCorner.TopLeft or ResolvedCorner.TopRight
            ? inner.Top + clearance
            : inner.Bottom - clearance;

        using var haloPaint = new SKPaint
        {
            Color = palette.CompassHalo,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
        };
        using var strokeThin = new SKPaint
        {
            Color = palette.CompassMagenta,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.55f, 0.7f * uiScale),
            IsAntialias = true,
        };
        using var strokeMed = new SKPaint
        {
            Color = palette.CompassMagenta,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.9f, 1.15f * uiScale),
            IsAntialias = true,
        };
        using var strokeBold = new SKPaint
        {
            Color = palette.CompassMagenta,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1.25f, 1.55f * uiScale),
            IsAntialias = true,
        };
        using var fillMagenta = new SKPaint
        {
            Color = palette.CompassMagenta,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
        };

        // Subtle translucent paper halo behind the outer ring and center so the
        // magenta graduations remain legible over land or dense soundings.
        canvas.DrawCircle(cx, cy, outerRadius * 1.19f, haloPaint);

        // Outer True North graduated circles.
        float innerTickCircleR = outerRadius * 0.89f;
        canvas.DrawCircle(cx, cy, outerRadius, strokeBold);
        canvas.DrawCircle(cx, cy, innerTickCircleR, strokeThin);

        // 0°..359° True North graduation ticks (1°, 5°, 10°).
        for (int deg = 0; deg < 360; deg++)
        {
            double rad = (deg - 90.0) * (Math.PI / 180.0);
            float cos = (float)Math.Cos(rad);
            float sin = (float)Math.Sin(rad);

            float r0;
            SKPaint paint;
            if (deg % 10 == 0)
            {
                r0 = outerRadius * 0.83f;
                paint = strokeMed;
            }
            else if (deg % 5 == 0)
            {
                r0 = outerRadius * 0.88f;
                paint = strokeMed;
            }
            else
            {
                r0 = outerRadius * 0.935f;
                paint = strokeThin;
            }

            canvas.DrawLine(
                cx + (cos * r0),
                cy + (sin * r0),
                cx + (cos * outerRadius),
                cy + (sin * outerRadius),
                paint);
        }

        // Outer 30° True North numerals + classic INT 1 True North Star at 0°.
        float outerNumSize = Math.Clamp(outerRadius * 0.115f, 6.8f, 13.5f);
        using var outerNumFont = new SKFont(RendererFonts.Default, outerNumSize) { Subpixel = true };

        DrawNorthStar(canvas, cx, cy - (outerRadius * 1.105f), outerRadius * 0.105f, fillMagenta, strokeThin);

        for (int deg = 30; deg < 360; deg += 30)
        {
            string label = deg.ToString(CultureInfo.InvariantCulture);
            canvas.Save();
            canvas.Translate(cx, cy);
            canvas.RotateDegrees(deg);
            float baseline = -(outerRadius * 1.045f);
            FallbackText.Draw(canvas, label, 0f, baseline, SKTextAlign.Center, outerNumFont, fillMagenta);
            canvas.Restore();
        }

        // Inner Magnetic North ring (when variation is supplied) or True cardinal core.
        float innerRadius = outerRadius * 0.65f;

        if (options.MagneticVariationDegrees is { } variation && double.IsFinite(variation))
        {

            canvas.Save();
            canvas.Translate(cx, cy);
            canvas.RotateDegrees((float)variation);

            canvas.DrawCircle(0f, 0f, innerRadius, strokeMed);
            canvas.DrawCircle(0f, 0f, innerRadius * 0.90f, strokeThin);

            for (int deg = 0; deg < 360; deg += 5)
            {
                double rad = (deg - 90.0) * (Math.PI / 180.0);
                float cos = (float)Math.Cos(rad);
                float sin = (float)Math.Sin(rad);

                float r0 = deg % 30 == 0
                    ? innerRadius * 0.79f
                    : deg % 10 == 0
                        ? innerRadius * 0.85f
                        : innerRadius * 0.91f;
                var paint = deg % 10 == 0 ? strokeMed : strokeThin;

                canvas.DrawLine(
                    cos * r0,
                    sin * r0,
                    cos * innerRadius,
                    sin * innerRadius,
                    paint);
            }

            // Inner magnetic numerals (every 30° on full roses, every 90° on compact ones).
            int labelStep = outerRadius >= 72f ? 30 : 90;
            float innerNumSize = Math.Clamp(outerRadius * 0.085f, 5.5f, 10f);
            using var innerNumFont = new SKFont(RendererFonts.Default, innerNumSize) { Subpixel = true };

            for (int deg = labelStep; deg < 360; deg += labelStep)
            {
                string label = deg.ToString(CultureInfo.InvariantCulture);
                canvas.Save();
                canvas.RotateDegrees(deg);
                float baseline = -(innerRadius * 0.73f);
                FallbackText.Draw(canvas, label, 0f, baseline, SKTextAlign.Center, innerNumFont, fillMagenta);
                canvas.Restore();
            }

            // INT 1 Magnetic North pointer (slender shaft + half-barb arrow head).
            float shaftStart = innerRadius * 0.24f;
            canvas.DrawLine(0f, -shaftStart, 0f, -innerRadius, strokeMed);
            canvas.DrawLine(0f, shaftStart, 0f, innerRadius * 0.80f, strokeThin);
            canvas.DrawLine(-innerRadius * 0.80f, 0f, -innerRadius * 0.24f, 0f, strokeThin);
            canvas.DrawLine(innerRadius * 0.24f, 0f, innerRadius * 0.80f, 0f, strokeThin);

            using (var barb = new SKPath())
            {
                float tipY = -innerRadius;
                float barbLen = innerRadius * 0.24f;
                float barbHalfW = innerRadius * 0.085f;
                barb.MoveTo(0f, tipY);
                barb.LineTo(barbHalfW, tipY + barbLen);
                barb.LineTo(0f, tipY + (barbLen * 0.72f));
                barb.Close();
                canvas.DrawPath(barb, fillMagenta);
            }

            canvas.Restore();

            // Subtle true north reference tick line from inner ring to outer 0°.
            canvas.DrawLine(cx, cy - innerRadius - (2f * uiScale), cx, cy - (outerRadius * 0.84f), strokeMed);

            // Draw small center pivot ring beneath the variation label pill.
            canvas.DrawCircle(cx, cy, Math.Clamp(outerRadius * 0.03f, 2f, 4f), strokeThin);

            // Central variation text (upright horizontal inside the inner ring).
            string varLine = FormatMagneticVariation(variation, options.MagneticVariationYear);
            string? changeLine = options.MagneticAnnualChangeArcMinutes is { } annChange && double.IsFinite(annChange)
                ? FormatAnnualChange(annChange)
                : null;

            DrawCompassCenterText(canvas, cx, cy, innerRadius, varLine, changeLine, palette, fillMagenta);
        }
        else
        {
            // True-only rose: inner reference ring, cardinal crosshairs, and TRUE label.
            canvas.DrawCircle(cx, cy, innerRadius * 0.92f, strokeThin);
            float gap = innerRadius * 0.28f;
            canvas.DrawLine(cx, cy - (outerRadius * 0.83f), cx, cy - gap, strokeMed);
            canvas.DrawLine(cx, cy + gap, cx, cy + (innerRadius * 0.86f), strokeThin);
            canvas.DrawLine(cx - (innerRadius * 0.86f), cy, cx - gap, cy, strokeThin);
            canvas.DrawLine(cx + gap, cy, cx + (innerRadius * 0.86f), cy, strokeThin);

            DrawCompassCenterText(canvas, cx, cy, innerRadius, "TRUE", null, palette, fillMagenta);
        }
    }

    private static void DrawNorthStar(
        SKCanvas canvas,
        float cx,
        float cy,
        float radius,
        SKPaint fillPaint,
        SKPaint strokePaint)
    {
        using var star = new SKPath();
        const int points = 5;
        float innerR = radius * 0.38f;
        for (int i = 0; i < points * 2; i++)
        {
            double angle = (-90.0 + (i * 180.0 / points)) * (Math.PI / 180.0);
            float r = (i % 2 == 0) ? radius : innerR;
            float x = cx + (float)(Math.Cos(angle) * r);
            float y = cy + (float)(Math.Sin(angle) * r);
            if (i == 0)
                star.MoveTo(x, y);
            else
                star.LineTo(x, y);
        }
        star.Close();
        canvas.DrawPath(star, fillPaint);
        canvas.DrawPath(star, strokePaint);
    }

    private static void DrawCompassCenterText(
        SKCanvas canvas,
        float cx,
        float cy,
        float innerRadius,
        string primaryLine,
        string? secondaryLine,
        ChartSheetPalette palette,
        SKPaint textPaint)
    {
        float maxTextWidth = innerRadius * 1.48f;
        float baseSize = Math.Clamp(innerRadius * 0.175f, 6.2f, 11.5f);

        using var measureFont = new SKFont(RendererFonts.Default, baseSize) { Embolden = true, Subpixel = true };
        float primaryW = FallbackText.Measure(primaryLine, measureFont);
        float fitSize = primaryW > maxTextWidth && primaryW > 0f
            ? Math.Max(5.2f, baseSize * (maxTextWidth / primaryW))
            : baseSize;

        using var primaryFont = new SKFont(RendererFonts.Default, fitSize) { Embolden = true, Subpixel = true };
        using var secondaryFont = new SKFont(RendererFonts.Default, Math.Max(5.0f, fitSize * 0.84f)) { Subpixel = true };

        float pHeight = primaryFont.Metrics.Descent - primaryFont.Metrics.Ascent;
        float sHeight = secondaryLine is not null ? secondaryFont.Metrics.Descent - secondaryFont.Metrics.Ascent : 0f;
        float gap = secondaryLine is not null ? fitSize * 0.25f : 0f;
        float totalH = pHeight + gap + sHeight;

        float pWidth = FallbackText.Measure(primaryLine, primaryFont);
        float sWidth = secondaryLine is not null ? FallbackText.Measure(secondaryLine, secondaryFont) : 0f;
        float boxW = Math.Max(pWidth, sWidth) + (fitSize * 0.9f);
        float boxH = totalH + (fitSize * 0.6f);

        using var pillPaint = new SKPaint
        {
            Color = palette.CardFill.WithAlpha(0xDC),
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
        };
        canvas.DrawRoundRect(
            new SKRect(cx - (boxW * 0.5f), cy - (boxH * 0.5f), cx + (boxW * 0.5f), cy + (boxH * 0.5f)),
            3f,
            3f,
            pillPaint);

        float topY = cy - (totalH * 0.5f);
        float pBaseline = topY - primaryFont.Metrics.Ascent;
        FallbackText.Draw(canvas, primaryLine, cx, pBaseline, SKTextAlign.Center, primaryFont, textPaint);

        if (secondaryLine is not null)
        {
            float sBaseline = topY + pHeight + gap - secondaryFont.Metrics.Ascent;
            FallbackText.Draw(canvas, secondaryLine, cx, sBaseline, SKTextAlign.Center, secondaryFont, textPaint);
        }
    }

    private static void DrawScaleBar(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        ChartSheetPalette palette,
        ResolvedCorner corner,
        float uiScale)
    {
        var inner = layout.InnerMapRect;
        if (inner.Width < 180 || inner.Height < 120)
            return;

        float maxBarWidth = Math.Clamp(inner.Width * 0.28f, 130f, 360f * uiScale);
        var (nmSpec, metricSpec) = ChartSheetLayout.ComputeScaleBar(layout.GroundMetresPerPixel, maxBarWidth);

        float padX = Math.Clamp(12f * uiScale, 8f, 22f);
        float padY = Math.Clamp(9f * uiScale, 6f, 18f);
        float barHeight = Math.Clamp(7.0f * uiScale, 4.5f, 13f);
        float labelFontSize = Math.Clamp(9.5f * uiScale, 7.0f, 16f);
        float unitFontSize = Math.Clamp(9.5f * uiScale, 7.0f, 16f);
        float sectionGap = Math.Clamp(11f * uiScale, 7f, 20f);

        using var labelFont = new SKFont(RendererFonts.Default, labelFontSize) { Subpixel = true };
        using var unitFont = new SKFont(RendererFonts.Default, unitFontSize) { Embolden = true, Subpixel = true };

        float labelLineH = labelFont.Metrics.Descent - labelFont.Metrics.Ascent;
        float nmUnitWidth = FallbackText.Measure(nmSpec.Unit, unitFont) + (8f * uiScale);
        float metricUnitWidth = FallbackText.Measure(metricSpec.Unit, unitFont) + (8f * uiScale);

        float contentWidth = Math.Max(
            nmSpec.TotalPixels + nmUnitWidth,
            metricSpec.TotalPixels + metricUnitWidth);

        // Extra horizontal room for left-most tick label overhang.
        float leftOverhang = Math.Max(
            FallbackText.Measure(FormatScaleNumber(nmSpec.PrimaryStep), labelFont),
            FallbackText.Measure(FormatScaleNumber(metricSpec.PrimaryStep), labelFont)) * 0.5f;

        float rowHeight = labelLineH + (3f * uiScale) + barHeight;
        float cardWidth = contentWidth + leftOverhang + (padX * 2f);
        float cardHeight = (rowHeight * 2f) + sectionGap + (padY * 2f);

        float inset = Math.Clamp(16f * uiScale, 8f, 32f);
        float cardLeft = corner is ResolvedCorner.TopLeft or ResolvedCorner.BottomLeft
            ? inner.Left + inset
            : inner.Right - inset - cardWidth;
        float cardTop = corner is ResolvedCorner.TopLeft or ResolvedCorner.TopRight
            ? inner.Top + inset
            : inner.Bottom - inset - cardHeight;

        var cardRect = new SKRect(cardLeft, cardTop, cardLeft + cardWidth, cardTop + cardHeight);
        DrawFramedCard(canvas, cardRect, palette, uiScale);

        float barLeft = cardLeft + padX + leftOverhang;
        float topRowY = cardTop + padY;
        DrawSingleScaleBarRow(canvas, barLeft, topRowY, barHeight, nmSpec, labelFont, unitFont, palette, uiScale);

        float bottomRowY = topRowY + rowHeight + sectionGap;
        DrawSingleScaleBarRow(canvas, barLeft, bottomRowY, barHeight, metricSpec, labelFont, unitFont, palette, uiScale);
    }

    private static void DrawSingleScaleBarRow(
        SKCanvas canvas,
        float barLeft,
        float rowTop,
        float barHeight,
        ChartSheetScaleBarSpec spec,
        SKFont labelFont,
        SKFont unitFont,
        ChartSheetPalette palette,
        float uiScale)
    {
        float labelHeight = labelFont.Metrics.Descent - labelFont.Metrics.Ascent;
        float labelBaseline = rowTop - labelFont.Metrics.Ascent;
        float barTop = rowTop + labelHeight + (3f * uiScale);
        float barBottom = barTop + barHeight;

        using var lightPaint = new SKPaint { Color = palette.ScaleBarLight, Style = SKPaintStyle.Fill };
        using var darkPaint = new SKPaint { Color = palette.ScaleBarDark, Style = SKPaintStyle.Fill };
        using var strokePaint = new SKPaint
        {
            Color = palette.InkPrimary,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.8f, 1.0f * uiScale),
            IsAntialias = true,
        };
        using var textPaint = new SKPaint { Color = palette.InkPrimary, IsAntialias = true };

        // Left of zero: 1 primary step subdivided into alternating tenths/fifths.
        float subWidth = spec.PrimaryStepPixels / spec.SubdivisionCount;
        for (int s = 0; s < spec.SubdivisionCount; s++)
        {
            float x0 = barLeft + (s * subWidth);
            float x1 = x0 + subWidth;
            canvas.DrawRect(new SKRect(x0, barTop, x1, barBottom), (s % 2 == 0) ? darkPaint : lightPaint);
        }

        // Right of zero: primary alternating blocks.
        float zeroX = barLeft + spec.PrimaryStepPixels;
        for (int p = 0; p < spec.PrimaryCount; p++)
        {
            float x0 = zeroX + (p * spec.PrimaryStepPixels);
            float x1 = x0 + spec.PrimaryStepPixels;
            canvas.DrawRect(new SKRect(x0, barTop, x1, barBottom), (p % 2 == 0) ? lightPaint : darkPaint);
        }

        // Crisp outer bar frame + division tick lines.
        var fullBar = new SKRect(barLeft, barTop, barLeft + spec.TotalPixels, barBottom);
        canvas.DrawRect(fullBar, strokePaint);
        canvas.DrawLine(zeroX, barTop - (2f * uiScale), zeroX, barBottom, strokePaint);

        for (int p = 1; p <= spec.PrimaryCount; p++)
        {
            float x = zeroX + (p * spec.PrimaryStepPixels);
            canvas.DrawLine(x, barTop - (2f * uiScale), x, barBottom, strokePaint);
        }

        // Labels above bar: left extension value, 0, and primary values.
        FallbackText.Draw(canvas, FormatScaleNumber(spec.PrimaryStep), barLeft, labelBaseline, SKTextAlign.Center, labelFont, textPaint);
        FallbackText.Draw(canvas, "0", zeroX, labelBaseline, SKTextAlign.Center, labelFont, textPaint);

        float lastLabelRight = zeroX + (FallbackText.Measure("0", labelFont) * 0.5f);
        for (int p = 1; p <= spec.PrimaryCount; p++)
        {
            float x = zeroX + (p * spec.PrimaryStepPixels);
            string text = FormatScaleNumber(spec.PrimaryStep * p);
            float w = FallbackText.Measure(text, labelFont);
            if (x - (w * 0.5f) > lastLabelRight + (4f * uiScale) || p == spec.PrimaryCount)
            {
                FallbackText.Draw(canvas, text, x, labelBaseline, SKTextAlign.Center, labelFont, textPaint);
                lastLabelRight = x + (w * 0.5f);
            }
        }

        // Unit label cleanly aligned to the right of the bar.
        float unitBaseline = barBottom - ((barHeight - (unitFont.Metrics.Descent - unitFont.Metrics.Ascent)) * 0.5f) - unitFont.Metrics.Descent;
        FallbackText.Draw(canvas, spec.Unit, barLeft + spec.TotalPixels + (7f * uiScale), unitBaseline, SKTextAlign.Left, unitFont, textPaint);
    }

    private static void DrawTitleBlock(
        SKCanvas canvas,
        ChartSheetLayout layout,
        ChartSheetOptions options,
        ChartSheetPalette palette,
        ResolvedCorner corner,
        float uiScale)
    {
        var inner = layout.InnerMapRect;
        if (inner.Width < 200 || inner.Height < 140)
            return;

        float padX = Math.Clamp(14f * uiScale, 9f, 26f);
        float padY = Math.Clamp(12f * uiScale, 8f, 22f);
        float maxCardWidth = Math.Clamp(inner.Width * 0.28f, 185f, 380f * uiScale);
        float maxTextWidth = Math.Max(100f, maxCardWidth - (padX * 2f));

        var typeface = RendererFonts.Default;
        using var chartNumFont = new SKFont(typeface, Math.Clamp(9.5f * uiScale, 7.0f, 16f)) { Embolden = true, Subpixel = true };
        using var titleFont = new SKFont(typeface, Math.Clamp(15.5f * uiScale, 10.5f, 28f)) { Embolden = true, Subpixel = true };
        using var subtitleFont = new SKFont(typeface, Math.Clamp(10.5f * uiScale, 7.5f, 18f)) { Subpixel = true };
        using var scaleFont = new SKFont(typeface, Math.Clamp(11.5f * uiScale, 8.0f, 19f)) { Embolden = true, Subpixel = true };
        using var metaFont = new SKFont(typeface, Math.Clamp(9.5f * uiScale, 7.0f, 16f)) { Subpixel = true };
        using var noteFont = new SKFont(typeface, Math.Clamp(8.5f * uiScale, 6.5f, 14f)) { Subpixel = true };

        using var primaryPaint = new SKPaint { Color = palette.InkPrimary, IsAntialias = true };
        using var secondaryPaint = new SKPaint { Color = palette.InkSecondary, IsAntialias = true };
        using var rulePaint = new SKPaint
        {
            Color = palette.CardInnerBorder,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.8f, 1.0f * uiScale),
            IsAntialias = true,
        };

        var lines = new List<(string Text, SKFont Font, SKPaint Paint, float ExtraGapAfter, bool IsRule)>();
        float lineGap = Math.Clamp(3.5f * uiScale, 2f, 7f);

        if (!string.IsNullOrWhiteSpace(options.ChartNumber))
        {
            string chartNumText = $"CHART {options.ChartNumber.Trim()}";
            foreach (var wrapped in WrapText(chartNumText, chartNumFont, maxTextWidth, maxLines: 2))
                lines.Add((wrapped, chartNumFont, secondaryPaint, lineGap, false));
        }

        string titleText = ResolveDisplayTitle(options);
        var titleLines = WrapText(titleText, titleFont, maxTextWidth, maxLines: 3);
        for (int i = 0; i < titleLines.Count; i++)
            lines.Add((titleLines[i], titleFont, primaryPaint, i == titleLines.Count - 1 ? lineGap * 1.3f : lineGap * 0.7f, false));

        if (!string.IsNullOrWhiteSpace(options.Subtitle))
        {
            var subLines = WrapText(options.Subtitle.Trim(), subtitleFont, maxTextWidth, maxLines: 2);
            for (int i = 0; i < subLines.Count; i++)
                lines.Add((subLines[i], subtitleFont, secondaryPaint, i == subLines.Count - 1 ? lineGap * 1.2f : lineGap * 0.6f, false));
        }

        // Divider rule between title header and scale/datum block.
        lines.Add((string.Empty, metaFont, secondaryPaint, lineGap * 1.6f, true));

        // Natural scale line.
        string scaleText = FormatNaturalScale(layout.EffectiveScaleDenominator);
        lines.Add((scaleText, scaleFont, primaryPaint, lineGap * 1.3f, false));

        // Cartographic metadata lines.
        if (!string.IsNullOrWhiteSpace(options.ProjectionLabel))
            AddWrappedMetadata(lines, $"Projection: {options.ProjectionLabel.Trim()}", metaFont, secondaryPaint, maxTextWidth, lineGap);

        if (!string.IsNullOrWhiteSpace(options.HorizontalDatum))
            AddWrappedMetadata(lines, $"Horizontal Datum: {options.HorizontalDatum.Trim()}", metaFont, secondaryPaint, maxTextWidth, lineGap);

        if (!string.IsNullOrWhiteSpace(options.VerticalDatum))
            AddWrappedMetadata(lines, $"Vertical Datum: {options.VerticalDatum.Trim()}", metaFont, secondaryPaint, maxTextWidth, lineGap);

        if (!string.IsNullOrWhiteSpace(options.DepthUnit))
            AddWrappedMetadata(lines, $"Depths in {options.DepthUnit.Trim()}", metaFont, secondaryPaint, maxTextWidth, lineGap);

        if (!string.IsNullOrWhiteSpace(options.SourceNote))
        {
            lines.Add((string.Empty, noteFont, secondaryPaint, lineGap * 1.3f, true));
            foreach (var wrapped in WrapText(options.SourceNote.Trim(), noteFont, maxTextWidth, maxLines: 3))
                lines.Add((wrapped, noteFont, secondaryPaint, lineGap * 0.7f, false));
        }

        // Measure exact card size from laid-out lines.
        float measuredMaxWidth = 0f;
        float totalHeight = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            var entry = lines[i];
            if (entry.IsRule)
            {
                totalHeight += (2f * uiScale) + entry.ExtraGapAfter;
            }
            else
            {
                measuredMaxWidth = Math.Max(measuredMaxWidth, FallbackText.Measure(entry.Text, entry.Font));
                float lh = entry.Font.Metrics.Descent - entry.Font.Metrics.Ascent;
                totalHeight += lh + (i < lines.Count - 1 ? entry.ExtraGapAfter : 0f);
            }
        }

        float cardWidth = Math.Min(maxCardWidth, Math.Max(measuredMaxWidth + (padX * 2f), 160f * uiScale));
        float cardHeight = totalHeight + (padY * 2f);

        float inset = Math.Clamp(16f * uiScale, 8f, 32f);
        float cardLeft = corner is ResolvedCorner.TopLeft or ResolvedCorner.BottomLeft
            ? inner.Left + inset
            : inner.Right - inset - cardWidth;
        float cardTop = corner is ResolvedCorner.TopLeft or ResolvedCorner.TopRight
            ? inner.Top + inset
            : inner.Bottom - inset - cardHeight;

        var cardRect = new SKRect(cardLeft, cardTop, cardLeft + cardWidth, cardTop + cardHeight);
        DrawFramedCard(canvas, cardRect, palette, uiScale);

        // Draw centered header + left-aligned metadata inside the card.
        float y = cardTop + padY;
        float contentLeft = cardLeft + padX;
        float contentRight = cardLeft + cardWidth - padX;
        float contentCenterX = cardLeft + (cardWidth * 0.5f);
        bool inHeader = true;

        for (int i = 0; i < lines.Count; i++)
        {
            var entry = lines[i];
            if (entry.IsRule)
            {
                float ruleY = y + (1f * uiScale);
                canvas.DrawLine(contentLeft, ruleY, contentRight, ruleY, rulePaint);
                y += (2f * uiScale) + entry.ExtraGapAfter;
                inHeader = false;
                continue;
            }

            float lh = entry.Font.Metrics.Descent - entry.Font.Metrics.Ascent;
            float baseline = y - entry.Font.Metrics.Ascent;

            if (inHeader || ReferenceEquals(entry.Font, scaleFont))
                FallbackText.Draw(canvas, entry.Text, contentCenterX, baseline, SKTextAlign.Center, entry.Font, entry.Paint);
            else
                FallbackText.Draw(canvas, entry.Text, contentLeft, baseline, SKTextAlign.Left, entry.Font, entry.Paint);

            y += lh + (i < lines.Count - 1 ? entry.ExtraGapAfter : 0f);
        }
    }

    private static void DrawFramedCard(SKCanvas canvas, SKRect rect, ChartSheetPalette palette, float uiScale)
    {
        using var fill = new SKPaint { Color = palette.CardFill, Style = SKPaintStyle.Fill };
        using var outerBorder = new SKPaint
        {
            Color = palette.CardOuterBorder,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1.0f, 1.5f * uiScale),
            IsAntialias = true,
        };
        using var innerBorder = new SKPaint
        {
            Color = palette.CardInnerBorder,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(0.6f, 0.8f * uiScale),
            IsAntialias = true,
        };

        canvas.DrawRect(rect, fill);
        canvas.DrawRect(rect, outerBorder);

        float inset = Math.Clamp(3.2f * uiScale, 2f, 6f);
        if (rect.Width > inset * 4f && rect.Height > inset * 4f)
        {
            canvas.DrawRect(
                new SKRect(rect.Left + inset, rect.Top + inset, rect.Right - inset, rect.Bottom - inset),
                innerBorder);
        }
    }

    private static void AddWrappedMetadata(
        List<(string Text, SKFont Font, SKPaint Paint, float ExtraGapAfter, bool IsRule)> lines,
        string text,
        SKFont font,
        SKPaint paint,
        float maxWidth,
        float gap)
    {
        foreach (var wrapped in WrapText(text, font, maxWidth, maxLines: 2))
            lines.Add((wrapped, font, paint, gap, false));
    }

    private static List<string> WrapText(string text, SKFont font, float maxWidth, int maxLines)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return result;

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return result;

        string current = words[0];
        for (int i = 1; i < words.Length; i++)
        {
            string candidate = $"{current} {words[i]}";
            if (FallbackText.Measure(candidate, font) <= maxWidth)
            {
                current = candidate;
            }
            else
            {
                result.Add(current);
                if (result.Count >= maxLines - 1)
                {
                    // Combine remaining words on the final line and truncate cleanly if needed.
                    current = string.Join(' ', words[i..]);
                    break;
                }
                current = words[i];
            }
        }

        if (FallbackText.Measure(current, font) > maxWidth)
            current = Ellipsize(current, font, maxWidth);

        result.Add(current);
        return result;
    }

    private static string Ellipsize(string text, SKFont font, float maxWidth)
    {
        const string ellipsis = "...";
        if (FallbackText.Measure(text, font) <= maxWidth)
            return text;

        int end = text.Length;
        while (end > 1 && FallbackText.Measure(string.Concat(text.AsSpan(0, end), ellipsis), font) > maxWidth)
            end--;

        return string.Concat(text.AsSpan(0, Math.Max(1, end)).TrimEnd(), ellipsis);
    }

    private static string ResolveDisplayTitle(ChartSheetOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.Title))
            return options.Title.Trim();
        if (!string.IsNullOrWhiteSpace(options.ChartNumber))
            return options.ChartNumber.Trim();
        return "NAUTICAL CHART";
    }

    internal static string FormatNaturalScale(double scaleDenominator)
    {
        double rounded = scaleDenominator switch
        {
            >= 100_000 => Math.Round(scaleDenominator / 1000.0) * 1000.0,
            >= 10_000 => Math.Round(scaleDenominator / 500.0) * 500.0,
            >= 1_000 => Math.Round(scaleDenominator / 100.0) * 100.0,
            _ => Math.Max(1.0, Math.Round(scaleDenominator)),
        };

        return string.Create(CultureInfo.InvariantCulture, $"SCALE 1 : {rounded:N0}");
    }

    internal static string FormatMagneticVariation(double variationDegrees, int? year)
    {
        double abs = Math.Abs(variationDegrees);
        long totalMinutes = (long)Math.Round(abs * 60.0, MidpointRounding.AwayFromZero);
        long deg = totalMinutes / 60;
        long min = totalMinutes % 60;
        string hemi = totalMinutes == 0 ? string.Empty : (variationDegrees > 0 ? "E" : "W");

        string value = string.Create(CultureInfo.InvariantCulture, $"VAR {deg}°{min:00}'{hemi}");
        return year is { } y
            ? string.Create(CultureInfo.InvariantCulture, $"{value} ({y})")
            : value;
    }

    internal static string FormatAnnualChange(double annualChangeArcMinutes)
    {
        double abs = Math.Abs(annualChangeArcMinutes);
        if (abs < 0.05)
            return "NO ANNUAL CHANGE";

        string hemi = annualChangeArcMinutes > 0 ? "E" : "W";
        bool isWhole = Math.Abs(abs - Math.Round(abs)) < 0.05;
        return isWhole
            ? string.Create(CultureInfo.InvariantCulture, $"ANNUAL CHANGE {Math.Round(abs):0}'{hemi}")
            : string.Create(CultureInfo.InvariantCulture, $"ANNUAL CHANGE {abs:0.0}'{hemi}");
    }

    private static string FormatScaleNumber(double value)
    {
        if (Math.Abs(value - Math.Round(value)) < 1e-6)
            return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);

        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
