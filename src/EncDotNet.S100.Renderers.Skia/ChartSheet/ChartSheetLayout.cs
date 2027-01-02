using System.Globalization;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Rendering.Scene;
using SkiaSharp;

namespace EncDotNet.S100.Renderers.Skia.ChartSheet;

/// <summary>
/// Computed geometry and Mercator graticule ticks for a traditional nautical
/// paper-chart surround (<see cref="ChartSheetRenderer"/>).
/// </summary>
/// <remarks>
/// Latitude and longitude tick offsets are projected through
/// <see cref="WebMercator.FromLonLat(double, double)"/> so every neatline
/// graduation aligns exactly with the pixels painted by
/// <see cref="Scene.SkiaDisplayListRenderer"/> and <see cref="WorldToScreen"/>.
/// </remarks>
public sealed class ChartSheetLayout
{
    /// <summary>International nautical mile in metres (IHO S-4 / BIPM).</summary>
    public const double MetresPerNauticalMile = 1852.0;

    /// <summary>Metres per inch (<c>0.0254 m</c>), used for DPI-to-scale conversion.</summary>
    private const double MetresPerInch = 0.0254;

    private const double DegToRad = Math.PI / 180.0;

    // Clean INT 1 DMS graduation intervals (degrees) paired with their default
    // alternating border block subdivision count.
    private static readonly (double StepDegrees, int Subdivisions)[] GraduationCandidates =
    [
        (1.0 / 3600.0, 2),
        (2.0 / 3600.0, 2),
        (5.0 / 3600.0, 5),
        (10.0 / 3600.0, 5),
        (15.0 / 3600.0, 3),
        (30.0 / 3600.0, 6),
        (1.0 / 60.0, 6),
        (2.0 / 60.0, 4),
        (5.0 / 60.0, 5),
        (10.0 / 60.0, 5),
        (15.0 / 60.0, 3),
        (30.0 / 60.0, 6),
        (1.0, 6),
        (2.0, 4),
        (5.0, 5),
        (10.0, 5),
        (15.0, 3),
        (30.0, 6),
        (45.0, 3),
        (60.0, 4),
    ];

    private ChartSheetLayout(
        int width,
        int height,
        float dpi,
        float horizontalMargin,
        float verticalMargin,
        float outerBorderThickness,
        float outerBorderGap,
        float graduatedBandWidth,
        SKRect outerFrameRect,
        SKRectI innerMapRect,
        Viewport viewport,
        double effectiveScaleDenominator,
        double groundMetresPerPixel,
        double longitudeStepDegrees,
        double latitudeStepDegrees,
        double longitudeSubdivisionDegrees,
        double latitudeSubdivisionDegrees,
        IReadOnlyList<ChartSheetTick> longitudeTicks,
        IReadOnlyList<ChartSheetTick> latitudeTicks)
    {
        Width = width;
        Height = height;
        Dpi = dpi;
        HorizontalMargin = horizontalMargin;
        VerticalMargin = verticalMargin;
        OuterBorderThickness = outerBorderThickness;
        OuterBorderGap = outerBorderGap;
        GraduatedBandWidth = graduatedBandWidth;
        OuterFrameRect = outerFrameRect;
        InnerMapRect = innerMapRect;
        Viewport = viewport;
        EffectiveScaleDenominator = effectiveScaleDenominator;
        GroundMetresPerPixel = groundMetresPerPixel;
        LongitudeStepDegrees = longitudeStepDegrees;
        LatitudeStepDegrees = latitudeStepDegrees;
        LongitudeSubdivisionDegrees = longitudeSubdivisionDegrees;
        LatitudeSubdivisionDegrees = latitudeSubdivisionDegrees;
        LongitudeTicks = longitudeTicks;
        LatitudeTicks = latitudeTicks;
    }

    /// <summary>Total outer sheet width in pixels.</summary>
    public int Width { get; }

    /// <summary>Total outer sheet height in pixels.</summary>
    public int Height { get; }

    /// <summary>Target print resolution in dots per inch.</summary>
    public float Dpi { get; }

    /// <summary>Outer paper margin on the left and right sides (outside <see cref="OuterFrameRect"/>), in pixels.</summary>
    public float HorizontalMargin { get; }

    /// <summary>Outer paper margin on the top and bottom sides (outside <see cref="OuterFrameRect"/>), in pixels.</summary>
    public float VerticalMargin { get; }

    /// <summary>Stroke thickness of the heavy outer INT 1 frame border, in pixels.</summary>
    public float OuterBorderThickness { get; }

    /// <summary>White gap between the heavy outer frame and the graduated border band, in pixels.</summary>
    public float OuterBorderGap { get; }

    /// <summary>Width of the alternating dark/light graduated lat/lon border band, in pixels.</summary>
    public float GraduatedBandWidth { get; }

    /// <summary>Rectangle of the heavy outer INT 1 neatline frame, in sheet pixels.</summary>
    public SKRect OuterFrameRect { get; }

    /// <summary>Integer pixel rectangle of the inner chart body, in sheet pixels.</summary>
    public SKRectI InnerMapRect { get; }

    /// <summary>Geographic viewport aligned to <see cref="InnerMapRect"/>.</summary>
    public Viewport Viewport { get; }

    /// <summary>
    /// Natural scale denominator shown in the title block (from
    /// <see cref="ChartSheetOptions.ScaleDenominator"/> when supplied, or
    /// computed from <see cref="Viewport"/> at mid-latitude and <see cref="Dpi"/>).
    /// </summary>
    public double EffectiveScaleDenominator { get; }

    /// <summary>
    /// Ground distance per pixel at the inner viewport's mid-latitude, in
    /// metres per pixel.
    /// </summary>
    public double GroundMetresPerPixel { get; }

    /// <summary>Major longitude graduation interval in degrees.</summary>
    public double LongitudeStepDegrees { get; }

    /// <summary>Major latitude graduation interval in degrees.</summary>
    public double LatitudeStepDegrees { get; }

    /// <summary>Alternating block subdivision interval along the longitude border, in degrees.</summary>
    public double LongitudeSubdivisionDegrees { get; }

    /// <summary>Alternating block subdivision interval along the latitude border, in degrees.</summary>
    public double LatitudeSubdivisionDegrees { get; }

    /// <summary>
    /// Longitude ticks along the top and bottom neatlines, ordered west-to-east
    /// (monotonically increasing <see cref="ChartSheetTick.PixelOffset"/>).
    /// </summary>
    public IReadOnlyList<ChartSheetTick> LongitudeTicks { get; }

    /// <summary>
    /// Latitude ticks along the left and right neatlines, ordered north-to-south
    /// (monotonically increasing <see cref="ChartSheetTick.PixelOffset"/>).
    /// </summary>
    public IReadOnlyList<ChartSheetTick> LatitudeTicks { get; }

    /// <summary>
    /// Computes the integer pixel rectangle reserved for the inner chart map
    /// inside a <paramref name="sheetWidth"/> × <paramref name="sheetHeight"/>
    /// sheet. Callers can pass these dimensions to viewport auto-fit before
    /// invoking <see cref="Compute"/> so the rendered map fills the neatline
    /// with zero resampling.
    /// </summary>
    /// <param name="sheetWidth">Outer sheet width in pixels (must be positive).</param>
    /// <param name="sheetHeight">Outer sheet height in pixels (must be positive).</param>
    /// <param name="options">Optional sheet options; defaults when <see langword="null"/>.</param>
    /// <returns>The inner map rectangle in sheet pixel coordinates.</returns>
    public static SKRectI ComputeInnerMapRect(int sheetWidth, int sheetHeight, ChartSheetOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sheetWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sheetHeight);

        options ??= new ChartSheetOptions();
        if (!options.ShowNeatline)
            return new SKRectI(0, 0, sheetWidth, sheetHeight);

        ComputeFrameMetrics(
            sheetWidth,
            sheetHeight,
            out _,
            out _,
            out _,
            out _,
            out _,
            out _,
            out var innerMapRect);
        return innerMapRect;
    }

    /// <summary>
    /// Computes the full <see cref="ChartSheetLayout"/> for a
    /// <paramref name="sheetWidth"/> × <paramref name="sheetHeight"/> sheet and
    /// an inner geographic <paramref name="innerViewport"/>.
    /// </summary>
    /// <param name="sheetWidth">Outer sheet width in pixels (must be positive).</param>
    /// <param name="sheetHeight">Outer sheet height in pixels (must be positive).</param>
    /// <param name="innerViewport">
    /// Geographic bounds rendered inside the inner neatline. Its geographic
    /// corners map to <see cref="InnerMapRect"/> via Spherical Web Mercator.
    /// </param>
    /// <param name="options">Optional sheet configuration; defaults when <see langword="null"/>.</param>
    /// <returns>The computed sheet layout.</returns>
    public static ChartSheetLayout Compute(
        int sheetWidth,
        int sheetHeight,
        Viewport innerViewport,
        ChartSheetOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sheetWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sheetHeight);
        ArgumentNullException.ThrowIfNull(innerViewport);

        options ??= new ChartSheetOptions();
        float dpi = float.IsFinite(options.Dpi) && options.Dpi > 0f ? options.Dpi : 150f;

        float horizontalMargin;
        float verticalMargin;
        float outerBorderThickness;
        float outerBorderGap;
        float graduatedBandWidth;
        SKRect outerFrameRect;
        SKRectI innerMapRect;

        if (options.ShowNeatline)
        {
            ComputeFrameMetrics(
                sheetWidth,
                sheetHeight,
                out horizontalMargin,
                out verticalMargin,
                out outerBorderThickness,
                out outerBorderGap,
                out graduatedBandWidth,
                out outerFrameRect,
                out innerMapRect);
        }
        else
        {
            horizontalMargin = 0f;
            verticalMargin = 0f;
            outerBorderThickness = 0f;
            outerBorderGap = 0f;
            graduatedBandWidth = 0f;
            innerMapRect = new SKRectI(0, 0, sheetWidth, sheetHeight);
            outerFrameRect = new SKRect(0, 0, sheetWidth, sheetHeight);
        }

        var normalizedViewport = innerViewport with
        {
            WidthPixels = innerMapRect.Width,
            HeightPixels = innerMapRect.Height,
        };

        var (minX, minY) = WebMercator.FromLonLat(normalizedViewport.MinLongitude, ClampLatitude(normalizedViewport.MinLatitude));
        var (maxX, maxY) = WebMercator.FromLonLat(normalizedViewport.MaxLongitude, ClampLatitude(normalizedViewport.MaxLatitude));

        double spanX = Math.Abs(maxX - minX);
        double midLat = ClampLatitude((normalizedViewport.MinLatitude + normalizedViewport.MaxLatitude) * 0.5);
        double cosMidLat = Math.Max(0.01, Math.Cos(midLat * DegToRad));
        double groundMetresPerPixel = spanX > 0 && innerMapRect.Width > 0
            ? (spanX / innerMapRect.Width) * cosMidLat
            : 1.0;

        double effectiveScale;
        if (options.ScaleDenominator is { } explicitScale && double.IsFinite(explicitScale) && explicitScale > 0)
        {
            effectiveScale = explicitScale;
        }
        else
        {
            double paperMetresPerPixel = MetresPerInch / dpi;
            double computed = groundMetresPerPixel / paperMetresPerPixel;
            effectiveScale = double.IsFinite(computed) && computed > 0 ? computed : 1.0;
        }

        double lonSpan = normalizedViewport.MaxLongitude - normalizedViewport.MinLongitude;
        double latSpan = ClampLatitude(normalizedViewport.MaxLatitude) - ClampLatitude(normalizedViewport.MinLatitude);

        var (lonStep, lonSubStep) = ChooseGraduationStep(lonSpan, innerMapRect.Width, minMajorSpacingPx: 115f, maxMajorSpacingPx: 260f);
        var (latStep, latSubStep) = ChooseGraduationStep(latSpan, innerMapRect.Height, minMajorSpacingPx: 85f, maxMajorSpacingPx: 220f);

        var lonTicks = BuildLongitudeTicks(
            normalizedViewport.MinLongitude,
            normalizedViewport.MaxLongitude,
            minX,
            maxX,
            innerMapRect.Width,
            lonStep);

        var latTicks = BuildLatitudeTicks(
            ClampLatitude(normalizedViewport.MinLatitude),
            ClampLatitude(normalizedViewport.MaxLatitude),
            minY,
            maxY,
            innerMapRect.Height,
            latStep);

        return new ChartSheetLayout(
            width: sheetWidth,
            height: sheetHeight,
            dpi: dpi,
            horizontalMargin: horizontalMargin,
            verticalMargin: verticalMargin,
            outerBorderThickness: outerBorderThickness,
            outerBorderGap: outerBorderGap,
            graduatedBandWidth: graduatedBandWidth,
            outerFrameRect: outerFrameRect,
            innerMapRect: innerMapRect,
            viewport: normalizedViewport,
            effectiveScaleDenominator: effectiveScale,
            groundMetresPerPixel: groundMetresPerPixel,
            longitudeStepDegrees: lonStep,
            latitudeStepDegrees: latStep,
            longitudeSubdivisionDegrees: lonSubStep,
            latitudeSubdivisionDegrees: latSubStep,
            longitudeTicks: lonTicks,
            latitudeTicks: latTicks);
    }

    /// <summary>
    /// Formats a WGS-84 latitude or longitude in traditional nautical
    /// degrees–minutes–seconds form (e.g. <c>47°36'N</c>, <c>122°20'W</c>,
    /// <c>47°36'30"N</c>). Precision adapts to <paramref name="stepDegrees"/>.
    /// </summary>
    /// <param name="degrees">Coordinate value in decimal degrees.</param>
    /// <param name="isLatitude">
    /// <see langword="true"/> for latitude (<c>N</c>/<c>S</c>);
    /// <see langword="false"/> for longitude (<c>E</c>/<c>W</c>), wrapped into
    /// <c>[-180, 180]</c>.
    /// </param>
    /// <param name="stepDegrees">
    /// Graduation interval in degrees controlling whether whole degrees,
    /// degrees + minutes, or degrees + minutes + seconds are shown.
    /// </param>
    /// <returns>The formatted coordinate label.</returns>
    public static string FormatDms(double degrees, bool isLatitude, double stepDegrees = 1.0 / 60.0)
    {
        double value = isLatitude
            ? Math.Clamp(degrees, -90.0, 90.0)
            : NormalizeLongitude(degrees);

        const double zeroEps = 1e-7;
        double abs = Math.Abs(value);

        string hemisphere;
        if (abs < zeroEps)
        {
            hemisphere = string.Empty;
        }
        else if (isLatitude)
        {
            hemisphere = value > 0 ? "N" : "S";
        }
        else
        {
            hemisphere = Math.Abs(abs - 180.0) < zeroEps
                ? string.Empty
                : (value > 0 ? "E" : "W");
        }

        // Whole-degree steps (1°, 2°, 5°, ...): omit minutes/seconds.
        if (stepDegrees >= 1.0 - 1e-9)
        {
            long wholeDeg = (long)Math.Round(abs, MidpointRounding.AwayFromZero);
            if (wholeDeg == 0 || (!isLatitude && wholeDeg == 180))
                hemisphere = string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{wholeDeg}°{hemisphere}");
        }

        // Whole-minute steps (1', 2', 5', ...): format as DD°MM'H.
        if (stepDegrees >= (1.0 / 60.0) - 1e-9)
        {
            long totalMinutes = (long)Math.Round(abs * 60.0, MidpointRounding.AwayFromZero);
            long d = totalMinutes / 60;
            long m = totalMinutes % 60;
            if (totalMinutes == 0 || (!isLatitude && d == 180 && m == 0))
                hemisphere = string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"{d}°{m:00}'{hemisphere}");
        }

        // Sub-minute steps (5", 10", 15", 30", ...): format as DD°MM'SS"H.
        long totalSeconds = (long)Math.Round(abs * 3600.0, MidpointRounding.AwayFromZero);
        long deg = totalSeconds / 3600;
        long min = (totalSeconds % 3600) / 60;
        long sec = totalSeconds % 60;
        if (totalSeconds == 0 || (!isLatitude && deg == 180 && min == 0 && sec == 0))
            hemisphere = string.Empty;
        return string.Create(CultureInfo.InvariantCulture, $"{deg}°{min:00}'{sec:00}\"{hemisphere}");
    }

    /// <summary>
    /// Computes clean INT 1 linear scale bar specifications in both Nautical
    /// Miles and Metres/Kilometres for the given ground resolution and maximum
    /// pixel width.
    /// </summary>
    /// <param name="groundMetresPerPixel">Ground metres per pixel at the map's mid-latitude.</param>
    /// <param name="maxBarWidthPx">Maximum total width allowed for the scale bar, in pixels.</param>
    /// <returns>
    /// A pair of <see cref="ChartSheetScaleBarSpec"/> records: <c>NauticalMiles</c>
    /// and <c>Metric</c>.
    /// </returns>
    public static (ChartSheetScaleBarSpec NauticalMiles, ChartSheetScaleBarSpec Metric) ComputeScaleBar(
        double groundMetresPerPixel,
        float maxBarWidthPx)
    {
        if (!double.IsFinite(groundMetresPerPixel) || groundMetresPerPixel <= 0)
            throw new ArgumentOutOfRangeException(nameof(groundMetresPerPixel), groundMetresPerPixel, "Ground metres per pixel must be positive and finite.");
        if (!float.IsFinite(maxBarWidthPx) || maxBarWidthPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBarWidthPx), maxBarWidthPx, "Maximum bar width must be positive and finite.");

        var nm = ComputeSingleScaleBar(
            metresPerUnit: MetresPerNauticalMile,
            groundMetresPerPixel: groundMetresPerPixel,
            maxBarWidthPx: maxBarWidthPx,
            unitName: "NM");

        var metricRaw = ComputeSingleScaleBar(
            metresPerUnit: 1.0,
            groundMetresPerPixel: groundMetresPerPixel,
            maxBarWidthPx: maxBarWidthPx,
            unitName: "m");

        // Promote large metric bars to kilometres for concise labels.
        var metric = metricRaw.PrimaryStep >= 1000.0
            || (metricRaw.PrimaryStep >= 500.0 && metricRaw.PrimaryStep * metricRaw.PrimaryCount >= 2000.0)
            ? metricRaw with { PrimaryStep = metricRaw.PrimaryStep / 1000.0, Unit = "km" }
            : metricRaw;

        return (nm, metric);
    }

    /// <summary>
    /// Projects a longitude in degrees to its X pixel offset relative to
    /// <see cref="InnerMapRect"/>'s left edge.
    /// </summary>
    internal float LongitudeToInnerX(double longitude)
    {
        var (minX, _) = WebMercator.FromLonLat(Viewport.MinLongitude, 0);
        var (maxX, _) = WebMercator.FromLonLat(Viewport.MaxLongitude, 0);
        double spanX = maxX - minX;
        if (spanX == 0)
            return 0f;
        var (x, _) = WebMercator.FromLonLat(longitude, 0);
        return (float)((x - minX) / spanX * InnerMapRect.Width);
    }

    /// <summary>
    /// Projects a latitude in degrees to its Y pixel offset relative to
    /// <see cref="InnerMapRect"/>'s top edge using Spherical Web Mercator.
    /// </summary>
    internal float LatitudeToInnerY(double latitude)
    {
        var (_, minY) = WebMercator.FromLonLat(0, ClampLatitude(Viewport.MinLatitude));
        var (_, maxY) = WebMercator.FromLonLat(0, ClampLatitude(Viewport.MaxLatitude));
        double spanY = maxY - minY;
        if (spanY == 0)
            return 0f;
        var (_, y) = WebMercator.FromLonLat(0, ClampLatitude(latitude));
        return (float)((maxY - y) / spanY * InnerMapRect.Height);
    }

    private static void ComputeFrameMetrics(
        int sheetWidth,
        int sheetHeight,
        out float horizontalMargin,
        out float verticalMargin,
        out float outerBorderThickness,
        out float outerBorderGap,
        out float graduatedBandWidth,
        out SKRect outerFrameRect,
        out SKRectI innerMapRect)
    {
        // Scale frame metrics proportionally to the smaller sheet dimension so
        // 640x480 previews and 3200x2400 print sheets both look crisp and balanced.
        float minDim = Math.Min(sheetWidth, sheetHeight);
        float scale = Math.Clamp(minDim / 1200f, 0.42f, 2.5f);

        outerBorderThickness = Math.Clamp(3.2f * scale, 1.5f, 8f);
        outerBorderGap = Math.Clamp(3.0f * scale, 1.5f, 7f);
        graduatedBandWidth = Math.Clamp(10.0f * scale, 5.5f, 24f);

        // Horizontal margins accommodate upright DMS latitude labels (e.g. 47°36'N),
        // while vertical margins accommodate longitude labels above/below the frame.
        float desiredHorizontalMargin = Math.Clamp(72f * scale, 36f, 170f);
        float desiredVerticalMargin = Math.Clamp(44f * scale, 24f, 110f);

        // Guarantee at least 60% of each sheet axis remains for the chart body.
        float frameBandTotal = outerBorderThickness + outerBorderGap + graduatedBandWidth;
        float maxInsetX = Math.Max(0f, (sheetWidth * 0.20f) - frameBandTotal);
        float maxInsetY = Math.Max(0f, (sheetHeight * 0.20f) - frameBandTotal);

        horizontalMargin = Math.Min(desiredHorizontalMargin, maxInsetX);
        verticalMargin = Math.Min(desiredVerticalMargin, maxInsetY);

        int insetX = (int)Math.Ceiling(horizontalMargin + frameBandTotal);
        int insetY = (int)Math.Ceiling(verticalMargin + frameBandTotal);

        // Never collapse the inner map rectangle even on tiny sheets.
        if (sheetWidth - (2 * insetX) < 16)
            insetX = Math.Max(0, (sheetWidth - 16) / 2);
        if (sheetHeight - (2 * insetY) < 16)
            insetY = Math.Max(0, (sheetHeight - 16) / 2);

        innerMapRect = new SKRectI(insetX, insetY, sheetWidth - insetX, sheetHeight - insetY);

        float bandOuterInset = graduatedBandWidth + outerBorderGap + (outerBorderThickness * 0.5f);
        outerFrameRect = new SKRect(
            innerMapRect.Left - bandOuterInset,
            innerMapRect.Top - bandOuterInset,
            innerMapRect.Right + bandOuterInset,
            innerMapRect.Bottom + bandOuterInset);
    }

    private static (double StepDegrees, double SubdivisionDegrees) ChooseGraduationStep(
        double spanDegrees,
        int axisPixels,
        float minMajorSpacingPx,
        float maxMajorSpacingPx)
    {
        if (!double.IsFinite(spanDegrees) || spanDegrees <= 0 || axisPixels <= 0)
            return (1.0, 0.25);

        float targetMinPx = Math.Clamp(axisPixels / 7.0f, minMajorSpacingPx * 0.75f, maxMajorSpacingPx);

        double chosenStep = GraduationCandidates[^1].StepDegrees;
        int chosenSub = GraduationCandidates[^1].Subdivisions;

        foreach (var (step, sub) in GraduationCandidates)
        {
            double pxPerStep = axisPixels * (step / spanDegrees);
            if (pxPerStep >= targetMinPx)
            {
                chosenStep = step;
                chosenSub = sub;
                break;
            }
        }

        // Keep alternating border blocks readable (>= 8 px each).
        double blockPx = axisPixels * ((chosenStep / chosenSub) / spanDegrees);
        while (chosenSub > 2 && blockPx < 8.0)
        {
            chosenSub = chosenSub % 2 == 0 ? chosenSub / 2 : 2;
            blockPx = axisPixels * ((chosenStep / chosenSub) / spanDegrees);
        }

        return (chosenStep, chosenStep / chosenSub);
    }

    private static List<ChartSheetTick> BuildLongitudeTicks(
        double minLon,
        double maxLon,
        double minX,
        double maxX,
        int innerWidth,
        double stepDegrees)
    {
        var ticks = new List<ChartSheetTick>();
        double spanX = maxX - minX;
        if (spanX <= 0 || stepDegrees <= 0 || innerWidth <= 0)
            return ticks;

        long firstIndex = (long)Math.Ceiling((minLon / stepDegrees) - 1e-9);
        long lastIndex = (long)Math.Floor((maxLon / stepDegrees) + 1e-9);

        // Guard against pathological spans.
        if (lastIndex - firstIndex > 500)
            return ticks;

        for (long idx = firstIndex; idx <= lastIndex; idx++)
        {
            double lon = idx * stepDegrees;
            var (worldX, _) = WebMercator.FromLonLat(lon, 0);
            float px = (float)((worldX - minX) / spanX * innerWidth);
            if (px < -0.5f || px > innerWidth + 0.5f)
                continue;

            px = Math.Clamp(px, 0f, innerWidth);
            ticks.Add(new ChartSheetTick(lon, px, FormatDms(lon, isLatitude: false, stepDegrees), IsMajor: true));
        }

        return ticks;
    }

    private static List<ChartSheetTick> BuildLatitudeTicks(
        double minLat,
        double maxLat,
        double minY,
        double maxY,
        int innerHeight,
        double stepDegrees)
    {
        var ticks = new List<ChartSheetTick>();
        double spanY = maxY - minY;
        if (spanY <= 0 || stepDegrees <= 0 || innerHeight <= 0)
            return ticks;

        long firstIndex = (long)Math.Ceiling((minLat / stepDegrees) - 1e-9);
        long lastIndex = (long)Math.Floor((maxLat / stepDegrees) + 1e-9);

        if (lastIndex - firstIndex > 500)
            return ticks;

        // Iterate from north (highest latitude) to south so PixelOffset increases monotonically from top (0) to bottom.
        for (long idx = lastIndex; idx >= firstIndex; idx--)
        {
            double lat = idx * stepDegrees;
            var (_, worldY) = WebMercator.FromLonLat(0, ClampLatitude(lat));
            float px = (float)((maxY - worldY) / spanY * innerHeight);
            if (px < -0.5f || px > innerHeight + 0.5f)
                continue;

            px = Math.Clamp(px, 0f, innerHeight);
            ticks.Add(new ChartSheetTick(lat, px, FormatDms(lat, isLatitude: true, stepDegrees), IsMajor: true));
        }

        return ticks;
    }

    private static ChartSheetScaleBarSpec ComputeSingleScaleBar(
        double metresPerUnit,
        double groundMetresPerPixel,
        float maxBarWidthPx,
        string unitName)
    {
        double pixelsPerUnit = metresPerUnit / groundMetresPerPixel;
        double maxTotalUnits = maxBarWidthPx / pixelsPerUnit;

        // Target a primary step whose total bar ((primaryCount + 1) * step, with
        // 1 unit left of zero for tenths) fills 55%..100% of maxBarWidthPx.
        double idealPrimaryStep = maxTotalUnits / 4.0;
        double exponent = Math.Floor(Math.Log10(Math.Max(idealPrimaryStep, 1e-9)));

        ReadOnlySpan<double> mantissas = [1.0, 2.0, 5.0];
        double bestStep = Math.Pow(10.0, exponent);
        int bestCount = 2;
        float bestWidth = 0f;

        for (int expOffset = -1; expOffset <= 2; expOffset++)
        {
            double mag = Math.Pow(10.0, exponent + expOffset);
            foreach (double mantissa in mantissas)
            {
                double step = mantissa * mag;
                float stepPx = (float)(step * pixelsPerUnit);
                if (stepPx < 24f)
                    continue;

                // Try primary counts 4, 3, 2, 1 right of zero (plus 1 left of zero).
                for (int count = 4; count >= 1; count--)
                {
                    float totalPx = (count + 1) * stepPx;
                    if (totalPx <= maxBarWidthPx + 0.5f && totalPx > bestWidth)
                    {
                        bestWidth = totalPx;
                        bestStep = step;
                        bestCount = count;
                    }
                }
            }
        }

        float finalStepPx = (float)(bestStep * pixelsPerUnit);
        if (bestWidth <= 0f)
        {
            // Fallback for extreme aspect/zoom ratios: fit 1 + 1 step to maxBarWidthPx.
            double fallbackStep = Math.Pow(10.0, Math.Floor(Math.Log10(Math.Max(maxTotalUnits * 0.5, 1e-9))));
            bestStep = fallbackStep;
            bestCount = 1;
            finalStepPx = Math.Clamp((float)(bestStep * pixelsPerUnit), 16f, maxBarWidthPx * 0.5f);
            bestWidth = 2f * finalStepPx;
        }

        int subdivisions = finalStepPx >= 72f ? 10 : finalStepPx >= 36f ? 5 : 2;
        return new ChartSheetScaleBarSpec(
            PrimaryStep: bestStep,
            PrimaryCount: bestCount,
            PrimaryStepPixels: finalStepPx,
            SubdivisionCount: subdivisions,
            Unit: unitName,
            TotalPixels: bestWidth);
    }

    private static double ClampLatitude(double latitude) =>
        Math.Clamp(latitude, -WebMercator.MaxLatitude, WebMercator.MaxLatitude);

    private static double NormalizeLongitude(double longitude)
    {
        double normalized = longitude % 360.0;
        if (normalized > 180.0)
            normalized -= 360.0;
        else if (normalized < -180.0)
            normalized += 360.0;
        return normalized;
    }
}
