using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Renderers.Skia.ChartSheet;
using SkiaSharp;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>Output file format for <see cref="IChartSheetExportService"/>.</summary>
internal enum ChartSheetExportFormat
{
    /// <summary>Single-page vector PDF with embedded high-resolution chart body.</summary>
    Pdf,

    /// <summary>Raster PNG image.</summary>
    Png,
}

/// <summary>
/// Parameters for exporting the viewer's current map view as a traditional
/// nautical paper-chart sheet with neatline, compass rose, scale bar, and
/// title block.
/// </summary>
internal sealed record ChartSheetExportRequest(
    ChartSheetExportFormat Format = ChartSheetExportFormat.Png,
    int Width = 1600,
    int Height = 1200,
    float Dpi = 150f,
    string? Title = null,
    string? Subtitle = null,
    string? ChartNumber = null,
    double? MagneticVariationDegrees = null,
    int? MagneticVariationYear = null,
    double? MagneticAnnualChangeArcMinutes = null,
    bool ShowCompassRose = true,
    bool ShowScaleBar = true,
    bool ShowTitleBlock = true,
    string? MapId = null);

/// <summary>
/// Auto-detected chart-sheet metadata inferred from the viewer's loaded
/// S-101 / S-57 datasets.
/// </summary>
internal sealed record ChartSheetDefaults(
    string SuggestedTitle,
    string? ChartNumber,
    string? Subtitle,
    string? VerticalDatum,
    double? MagneticVariationDegrees,
    int? MagneticVariationYear,
    double? MagneticAnnualChangeArcMinutes,
    string SuggestedFileNameBase);

/// <summary>Result of a successful chart-sheet export.</summary>
internal sealed record ChartSheetExportResult(
    ChartSheetExportFormat Format,
    byte[] Bytes,
    int Width,
    int Height,
    float Dpi,
    double ScaleDenominator,
    BoundingBox Bounds,
    string Title,
    ChartTheme ChartTheme,
    PaletteType Palette,
    string? MapId);

/// <summary>
/// Exports the live SoundCharts map view as a framed IHO S-4 / INT 1 nautical
/// chart sheet (PNG or PDF), shared by the desktop Export Chart Sheet dialog
/// and the <c>export_chart_sheet</c> MCP tool.
/// </summary>
internal interface IChartSheetExportService
{
    /// <summary>
    /// Suggests default title, chart number, datum, magnetic variation, and
    /// file name from the currently loaded datasets (preferring datasets that
    /// intersect the target map's viewport).
    /// </summary>
    /// <param name="mapId">Optional split-map id; <see langword="null"/> uses the active map.</param>
    ChartSheetDefaults SuggestDefaults(string? mapId = null);

    /// <summary>
    /// Captures the live map at the inner neatline dimensions and composes the
    /// complete framed chart sheet in PNG or PDF format.
    /// </summary>
    Task<ToolResult<ChartSheetExportResult>> ExportAsync(
        ChartSheetExportRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default <see cref="IChartSheetExportService"/> backed by the live map's
/// <see cref="IImageRenderer"/> and <see cref="IMapCoordinateConverter"/>
/// capabilities and <see cref="ChartSheetRenderer"/>.
/// </summary>
internal sealed class ChartSheetExportService : IChartSheetExportService
{
    /// <summary>Minimum allowed sheet width in pixels.</summary>
    public const int MinWidth = 600;

    /// <summary>Minimum allowed sheet height in pixels.</summary>
    public const int MinHeight = 450;

    /// <summary>Maximum allowed sheet dimension per axis in pixels.</summary>
    public const int MaxDimension = 8192;

    /// <summary>Minimum allowed DPI.</summary>
    public const float MinDpi = 72f;

    /// <summary>Maximum allowed DPI.</summary>
    public const float MaxDpi = 600f;

    private readonly ICapabilityAccessor<IImageRenderer> _rendererAccessor;
    private readonly ICapabilityAccessor<IMapCoordinateConverter> _coordinateAccessor;
    private readonly IDatasetCatalog _catalog;
    private readonly Func<PaletteType> _getPalette;
    private readonly Func<ChartTheme> _getChartTheme;

    /// <summary>Creates the export service.</summary>
    public ChartSheetExportService(
        ICapabilityAccessor<IImageRenderer> rendererAccessor,
        ICapabilityAccessor<IMapCoordinateConverter> coordinateAccessor,
        IDatasetCatalog catalog,
        Func<PaletteType> getPalette,
        Func<ChartTheme> getChartTheme)
    {
        ArgumentNullException.ThrowIfNull(rendererAccessor);
        ArgumentNullException.ThrowIfNull(coordinateAccessor);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(getPalette);
        ArgumentNullException.ThrowIfNull(getChartTheme);

        _rendererAccessor = rendererAccessor;
        _coordinateAccessor = coordinateAccessor;
        _catalog = catalog;
        _getPalette = getPalette;
        _getChartTheme = getChartTheme;
    }

    /// <inheritdoc />
    public ChartSheetDefaults SuggestDefaults(string? mapId = null)
    {
        BoundingBox? viewBounds = TryGetCurrentViewBounds(mapId);
        return ExtractDefaults(_catalog.Datasets, viewBounds);
    }

    /// <inheritdoc />
    public async Task<ToolResult<ChartSheetExportResult>> ExportAsync(
        ChartSheetExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Width < MinWidth || request.Width > MaxDimension)
        {
            return ToolResult<ChartSheetExportResult>.Err(new InvalidArgument(
                "width", $"width must be between {MinWidth} and {MaxDimension} pixels (got {request.Width})"));
        }

        if (request.Height < MinHeight || request.Height > MaxDimension)
        {
            return ToolResult<ChartSheetExportResult>.Err(new InvalidArgument(
                "height", $"height must be between {MinHeight} and {MaxDimension} pixels (got {request.Height})"));
        }

        if (!float.IsFinite(request.Dpi) || request.Dpi < MinDpi || request.Dpi > MaxDpi)
        {
            return ToolResult<ChartSheetExportResult>.Err(new InvalidArgument(
                "dpi", $"dpi must be between {MinDpi:0} and {MaxDpi:0} (got {request.Dpi})"));
        }

        if (request.MagneticVariationDegrees is { } mv && (!double.IsFinite(mv) || mv < -180.0 || mv > 180.0))
        {
            return ToolResult<ChartSheetExportResult>.Err(new InvalidArgument(
                "magneticVariation", "magneticVariation must be between -180 and 180 degrees"));
        }

        var (renderer, coordinates, resolveError) = ResolveMapCapabilities(request.MapId);
        if (resolveError is not null)
            return ToolResult<ChartSheetExportResult>.Err(resolveError);

        var palette = _getPalette();
        var chartTheme = _getChartTheme();
        var previewOptions = new ChartSheetOptions
        {
            ShowNeatline = true,
            ShowCompassRose = request.ShowCompassRose,
            ShowScaleBar = request.ShowScaleBar,
            ShowTitleBlock = request.ShowTitleBlock,
            Dpi = request.Dpi,
            Palette = palette,
        };

        var innerRect = ChartSheetLayout.ComputeInnerMapRect(request.Width, request.Height, previewOptions);
        if (innerRect.Width <= 0 || innerRect.Height <= 0)
        {
            return ToolResult<ChartSheetExportResult>.Err(new InvalidArgument(
                "width", "sheet dimensions are too small for the chart neatline"));
        }

        // Capture the live map at the exact inner neatline pixel size and read
        // its exact corner WGS-84 coordinates using the same snapshot projection.
        var nw = coordinates!.TryImagePixelToWgs84(0, 0, innerRect.Width, innerRect.Height);
        var se = coordinates.TryImagePixelToWgs84(innerRect.Width, innerRect.Height, innerRect.Width, innerRect.Height);
        if (nw is null || se is null)
        {
            return ToolResult<ChartSheetExportResult>.Err(
                new HostNotReady("the map viewport is not laid out yet"));
        }

        var minLon = Math.Min(nw.Value.Longitude, se.Value.Longitude);
        var maxLon = Math.Max(nw.Value.Longitude, se.Value.Longitude);
        var minLat = Math.Min(nw.Value.Latitude, se.Value.Latitude);
        var maxLat = Math.Max(nw.Value.Latitude, se.Value.Latitude);
        if (!double.IsFinite(minLon) || !double.IsFinite(maxLon)
            || !double.IsFinite(minLat) || !double.IsFinite(maxLat)
            || maxLon <= minLon || maxLat <= minLat)
        {
            return ToolResult<ChartSheetExportResult>.Err(
                new HostNotReady("the map viewport does not have a valid geographic extent"));
        }

        var bounds = new BoundingBox(minLat, minLon, maxLat, maxLon);
        var defaults = ExtractDefaults(_catalog.Datasets, bounds);

        var title = !string.IsNullOrWhiteSpace(request.Title)
            ? request.Title.Trim()
            : defaults.SuggestedTitle;
        var chartNumber = !string.IsNullOrWhiteSpace(request.ChartNumber)
            ? request.ChartNumber.Trim()
            : defaults.ChartNumber;
        if (string.Equals(chartNumber, title, StringComparison.OrdinalIgnoreCase))
            chartNumber = null;

        var subtitle = !string.IsNullOrWhiteSpace(request.Subtitle)
            ? request.Subtitle.Trim()
            : defaults.Subtitle;

        double? magVar = request.MagneticVariationDegrees ?? defaults.MagneticVariationDegrees;
        int? magYear = request.MagneticVariationDegrees is null
            ? (request.MagneticVariationYear ?? defaults.MagneticVariationYear)
            : request.MagneticVariationYear;
        double? magAnnual = request.MagneticVariationDegrees is null
            ? (request.MagneticAnnualChangeArcMinutes ?? defaults.MagneticAnnualChangeArcMinutes)
            : request.MagneticAnnualChangeArcMinutes;

        var specs = _catalog.Datasets
            .Select(d => d.Spec.Name)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var sourceNote = specs.Length > 0
            ? $"Generated by SoundCharts ({string.Join(", ", specs)})"
            : "Generated by SoundCharts";

        var options = new ChartSheetOptions
        {
            Title = title,
            Subtitle = subtitle,
            ChartNumber = chartNumber,
            VerticalDatum = defaults.VerticalDatum,
            SourceNote = sourceNote,
            MagneticVariationDegrees = magVar,
            MagneticVariationYear = magYear,
            MagneticAnnualChangeArcMinutes = magAnnual,
            ShowNeatline = true,
            ShowCompassRose = request.ShowCompassRose,
            ShowScaleBar = request.ShowScaleBar,
            ShowTitleBlock = request.ShowTitleBlock,
            Dpi = request.Dpi,
            Palette = palette,
        };

        var innerPng = await renderer!
            .RenderToPngAsync(innerRect.Width, innerRect.Height, pixelDensity: 1.0, cancellationToken)
            .ConfigureAwait(false);
        if (innerPng is null || innerPng.Length == 0)
        {
            return ToolResult<ChartSheetExportResult>.Err(
                new HostNotReady("the map renderer could not capture the current view"));
        }

        using var innerBitmap = SKBitmap.Decode(innerPng);
        if (innerBitmap is null)
        {
            return ToolResult<ChartSheetExportResult>.Err(
                new InvalidArgument("format", "could not decode the captured map image"));
        }

        var viewport = new Viewport
        {
            MinLongitude = bounds.WestLongitude,
            MinLatitude = bounds.SouthLatitude,
            MaxLongitude = bounds.EastLongitude,
            MaxLatitude = bounds.NorthLatitude,
            WidthPixels = innerRect.Width,
            HeightPixels = innerRect.Height,
            ScaleDenominator = 1.0,
        };

        var layout = ChartSheetLayout.Compute(request.Width, request.Height, viewport, options);
        byte[] outputBytes;
        if (request.Format == ChartSheetExportFormat.Pdf)
        {
            using var ms = new MemoryStream();
            using var innerImage = SKImage.FromBitmap(innerBitmap);
            ChartSheetRenderer.RenderToPdf(ms, layout, options, (canvas, rect) =>
            {
                var dest = new SKRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
                canvas.DrawImage(innerImage, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            });
            outputBytes = ms.ToArray();
        }
        else
        {
            outputBytes = ChartSheetRenderer.RenderToPng(layout, options, innerBitmap);
        }

        return ToolResult<ChartSheetExportResult>.Ok(new ChartSheetExportResult(
            request.Format,
            outputBytes,
            layout.Width,
            layout.Height,
            layout.Dpi,
            layout.EffectiveScaleDenominator,
            bounds,
            title,
            chartTheme,
            palette,
            request.MapId));
    }

    private (IImageRenderer? Renderer, IMapCoordinateConverter? Coordinates, ToolError? Error) ResolveMapCapabilities(string? mapId)
    {
        if (!string.IsNullOrWhiteSpace(mapId))
        {
            var trimmed = mapId.Trim();
            if (_rendererAccessor is IMapCapabilityAccessor<IImageRenderer> mapRenderers
                && _coordinateAccessor is IMapCapabilityAccessor<IMapCoordinateConverter> mapCoordinates)
            {
                var renderer = mapRenderers.Get(trimmed);
                var coords = mapCoordinates.Get(trimmed);
                if (renderer is not null && coords is not null)
                    return (renderer, coords, null);
                return (null, null, new MapNotFound(trimmed, mapRenderers.Maps));
            }

            return (null, null, new MapNotFound(trimmed, []));
        }

        var activeRenderer = _rendererAccessor.Current;
        var activeCoords = _coordinateAccessor.Current;
        if (activeRenderer is null || activeCoords is null)
            return (null, null, new HostNotReady("the map is not ready yet"));

        return (activeRenderer, activeCoords, null);
    }

    private BoundingBox? TryGetCurrentViewBounds(string? mapId)
    {
        var (_, coords, error) = ResolveMapCapabilities(mapId);
        if (error is not null || coords is null)
            return null;

        var nw = coords.TryImagePixelToWgs84(0, 0, 1000, 750);
        var se = coords.TryImagePixelToWgs84(1000, 750, 1000, 750);
        if (nw is null || se is null)
            return null;

        var minLon = Math.Min(nw.Value.Longitude, se.Value.Longitude);
        var maxLon = Math.Max(nw.Value.Longitude, se.Value.Longitude);
        var minLat = Math.Min(nw.Value.Latitude, se.Value.Latitude);
        var maxLat = Math.Max(nw.Value.Latitude, se.Value.Latitude);
        return maxLon > minLon && maxLat > minLat
            ? new BoundingBox(minLat, minLon, maxLat, maxLon)
            : null;
    }

    internal static ChartSheetDefaults ExtractDefaults(
        IReadOnlyList<LoadedDataset> datasets,
        BoundingBox? viewBounds)
    {
        // Prefer datasets that intersect the active viewport, with S-101/S-57 first.
        var ordered = datasets
            .OrderByDescending(d => viewBounds is { } vb && Intersects(d.Bounds, vb))
            .ThenByDescending(d => d.Data is S101DatasetData)
            .ToList();

        string? datasetTitle = null;
        string? chartNumber = null;
        string? subtitle = null;
        string? verticalDatum = null;
        double? magneticVariation = null;
        int? magneticYear = null;
        double? magneticAnnualChange = null;

        foreach (var dataset in ordered)
        {
            if (dataset.Data is S101DatasetData s101)
            {
                var doc = s101.Dataset.Document;
                var id = doc.Identification;

                if (string.IsNullOrWhiteSpace(datasetTitle) && !string.IsNullOrWhiteSpace(id.DatasetTitle))
                    datasetTitle = id.DatasetTitle.Trim();

                if (string.IsNullOrWhiteSpace(chartNumber) && !string.IsNullOrWhiteSpace(id.DatasetName))
                    chartNumber = StripCellExtension(id.DatasetName.Trim());

                if (verticalDatum is null && doc.SoundingVerticalDatum is { } vd)
                {
                    if (vd.FeatureCatalogueCode is { } vdCode && VerticalDatums.TryGetLabel(vdCode, out var datumLabel))
                        verticalDatum = datumLabel;
                    else if (!string.IsNullOrWhiteSpace(vd.Name))
                        verticalDatum = vd.Name.Trim();
                }

                if (subtitle is null && id.EditionNumber is { } editionNum)
                {
                    subtitle = FormatEditionSubtitle(dataset.Spec.Name, editionNum, id.UpdateNumber, id.DatasetReferenceDate);
                }

                if (magneticVariation is null
                    && TryReadMagneticVariation(doc, out var magVal, out var magYr, out var magChg))
                {
                    magneticVariation = magVal;
                    magneticYear = magYr;
                    magneticAnnualChange = magChg;
                }
            }
        }

        string title = !string.IsNullOrWhiteSpace(datasetTitle)
            ? datasetTitle
            : !string.IsNullOrWhiteSpace(chartNumber)
                ? chartNumber
                : ordered.FirstOrDefault() is { } first
                    ? StripCellExtension(first.Id.Value)
                    : "Nautical Chart";

        if (string.Equals(chartNumber, title, StringComparison.OrdinalIgnoreCase))
            chartNumber = null;

        string fileBase = SanitizeFileName(chartNumber ?? title);
        return new ChartSheetDefaults(
            title,
            chartNumber,
            subtitle,
            verticalDatum,
            magneticVariation,
            magneticYear,
            magneticAnnualChange,
            fileBase);
    }

    internal static bool TryReadMagneticVariation(
        S101Document document,
        out double variationDegrees,
        out int? referenceYear,
        out double? annualChangeArcMinutes)
    {
        variationDegrees = 0;
        referenceYear = null;
        annualChangeArcMinutes = null;

        ushort? featureCode = FindCode(document.FeatureTypeCatalogue, "MagneticVariation");
        if (featureCode is null)
            return false;

        ushort? valMagCode = FindCode(document.AttributeTypeCatalogue, "valueOfMagneticVariation");
        if (valMagCode is null)
            return false;

        ushort? yearCode = FindCode(document.AttributeTypeCatalogue, "referenceYearForMagneticVariation");
        ushort? changeCode = FindCode(document.AttributeTypeCatalogue, "valueOfAnnualChangeInMagneticVariation");

        foreach (var feature in document.Features)
        {
            if (feature.FeatureTypeCode != featureCode.Value)
                continue;

            double? foundVal = null;
            int? foundYear = null;
            double? foundChange = null;

            foreach (var attr in feature.Attributes)
            {
                if (attr.NumericCode == valMagCode.Value
                    && double.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedVal)
                    && double.IsFinite(parsedVal))
                {
                    foundVal = parsedVal;
                }
                else if (yearCode is { } yc && attr.NumericCode == yc)
                {
                    var trimmed = attr.Value.Trim();
                    var yearSpan = trimmed.Length >= 4 ? trimmed.AsSpan(0, 4) : trimmed.AsSpan();
                    if (int.TryParse(yearSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedYear)
                        && parsedYear is >= 1900 and <= 2200)
                    {
                        foundYear = parsedYear;
                    }
                }
                else if (changeCode is { } cc && attr.NumericCode == cc
                    && double.TryParse(attr.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedChange)
                    && double.IsFinite(parsedChange))
                {
                    foundChange = parsedChange;
                }
            }

            if (foundVal is { } val)
            {
                variationDegrees = val;
                referenceYear = foundYear;
                annualChangeArcMinutes = foundChange;
                return true;
            }
        }

        return false;
    }

    private static bool Intersects(BoundingBox a, BoundingBox b) =>
        a.WestLongitude <= b.EastLongitude && a.EastLongitude >= b.WestLongitude
        && a.SouthLatitude <= b.NorthLatitude && a.NorthLatitude >= b.SouthLatitude;

    private static ushort? FindCode(IReadOnlyDictionary<ushort, string> catalogue, string name)
    {
        foreach (var (code, label) in catalogue)
        {
            if (string.Equals(label, name, StringComparison.Ordinal))
                return code;
        }

        return null;
    }

    private static string StripCellExtension(string name)
    {
        int dot = name.LastIndexOf('.');
        if (dot > 0 && name.Length - dot == 4 && name[(dot + 1)..].All(char.IsAsciiDigit))
            return name[..dot];
        return name;
    }

    private static string FormatEditionSubtitle(string specName, int editionNumber, int? updateNumber, string referenceDate)
    {
        string ed = updateNumber is > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{specName} · Edition {editionNumber}, Update {updateNumber}")
            : string.Create(CultureInfo.InvariantCulture, $"{specName} · Edition {editionNumber}");

        if (!string.IsNullOrWhiteSpace(referenceDate))
        {
            var date = referenceDate.Trim();
            if (date.Length == 8 && date.All(char.IsAsciiDigit))
                date = $"{date[..4]}-{date[4..6]}-{date[6..8]}";
            return $"{ed} ({date})";
        }

        return ed;
    }

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '-' : c).ToArray();
        var cleaned = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(cleaned) ? "chart-sheet" : cleaned;
    }
}
