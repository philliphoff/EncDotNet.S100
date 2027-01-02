using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>Request payload for <see cref="ExportChartSheetTool"/>.</summary>
internal sealed record ExportChartSheetToolRequest(
    [property: Description("Output file path (.pdf or .png). Required when format is 'pdf'. When omitted for 'png', the PNG is returned inline as an MCP image block.")] string? OutputPath = null,
    [property: Description("Output format: 'png' or 'pdf'. Defaults to the outputPath extension if given, otherwise 'png'.")] string? Format = null,
    [property: Description("Outer sheet width in pixels (600–8192, default 1600).")] int Width = 1600,
    [property: Description("Outer sheet height in pixels (450–8192, default 1200).")] int Height = 1200,
    [property: Description("Target print resolution in DPI (72–600, default 150).")] float Dpi = 150f,
    [property: Description("Chart title shown in the title cartouche. Defaults to the primary loaded chart's title.")] string? Title = null,
    [property: Description("Magnetic variation in decimal degrees (east positive, west negative, e.g. -14.25 for 14°15'W). Defaults to any MagneticVariation feature in the loaded chart.")] double? MagneticVariation = null,
    [property: Description("Include the INT 1 dual-ring magenta compass rose (default true).")] bool ShowCompassRose = true,
    [property: Description("Include the nautical-mile and metric linear scale bar (default true).")] bool ShowScaleBar = true,
    [property: Description("Include the framed chart title and metadata block (default true).")] bool ShowTitleBlock = true,
    [property: Description("With the map split: the map id from list_maps to export. Omit for the active map.")] string? Map = null);

/// <summary>Result payload for <see cref="ExportChartSheetTool"/>.</summary>
internal sealed record ExportChartSheetToolResult(
    string? OutputPath,
    string Format,
    byte[]? InlineImageBytes,
    int ByteLength,
    int Width,
    int Height,
    float Dpi,
    double ScaleDenominator,
    double MinLongitude,
    double MinLatitude,
    double MaxLongitude,
    double MaxLatitude,
    string Title,
    string ChartTheme,
    string Palette,
    string? Map);

/// <summary>
/// SoundCharts MCP tool <c>export_chart_sheet</c>: renders the current map
/// view with a traditional IHO S-4 / INT 1 paper-chart surround (graduated
/// Mercator lat/lon neatline border, dual-ring magenta compass rose,
/// nautical-mile/metric scale bar, and title block) as a PNG image or vector
/// PDF.
/// </summary>
internal sealed class ExportChartSheetTool
{
    /// <summary>The MCP tool name exposed to clients.</summary>
    public const string Name = "export_chart_sheet";

    private readonly IChartSheetExportService _exporter;

    /// <summary>Creates the tool backed by <paramref name="exporter"/>.</summary>
    public ExportChartSheetTool(IChartSheetExportService exporter)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        _exporter = exporter;
    }

    /// <summary>Exports the framed chart sheet to disk or returns an inline PNG.</summary>
    public async Task<ToolResult<ExportChartSheetToolResult>> InvokeAsync(
        ExportChartSheetToolRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var resolvedFormat = ResolveFormat(request.Format, request.OutputPath, out var formatError);
        if (formatError is not null)
            return ToolResult<ExportChartSheetToolResult>.Err(formatError);

        if (resolvedFormat == ChartSheetExportFormat.Pdf && string.IsNullOrWhiteSpace(request.OutputPath))
        {
            return ToolResult<ExportChartSheetToolResult>.Err(new InvalidArgument(
                "outputPath", "outputPath is required when format is 'pdf'"));
        }

        var exportRequest = new ChartSheetExportRequest(
            Format: resolvedFormat,
            Width: request.Width,
            Height: request.Height,
            Dpi: request.Dpi,
            Title: request.Title,
            MagneticVariationDegrees: request.MagneticVariation,
            ShowCompassRose: request.ShowCompassRose,
            ShowScaleBar: request.ShowScaleBar,
            ShowTitleBlock: request.ShowTitleBlock,
            MapId: request.Map);

        var exported = await _exporter.ExportAsync(exportRequest, ct).ConfigureAwait(false);
        if (!exported.TryGetValue(out var sheet))
        {
            exported.TryGetError(out var err);
            return ToolResult<ExportChartSheetToolResult>.Err(err!);
        }

        string? savedPath = null;
        if (!string.IsNullOrWhiteSpace(request.OutputPath))
        {
            savedPath = Path.GetFullPath(request.OutputPath.Trim());
            var directory = Path.GetDirectoryName(savedPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(savedPath, sheet!.Bytes, ct).ConfigureAwait(false);
        }

        var formatToken = sheet!.Format == ChartSheetExportFormat.Pdf ? "pdf" : "png";
        var themeToken = sheet.ChartTheme == EncDotNet.S100.Pipelines.ChartTheme.PaperChart ? "paper" : "ecdis";

        return ToolResult<ExportChartSheetToolResult>.Ok(new ExportChartSheetToolResult(
            OutputPath: savedPath,
            Format: formatToken,
            InlineImageBytes: savedPath is null ? sheet.Bytes : null,
            ByteLength: sheet.Bytes.Length,
            Width: sheet.Width,
            Height: sheet.Height,
            Dpi: sheet.Dpi,
            ScaleDenominator: Math.Round(sheet.ScaleDenominator),
            MinLongitude: sheet.Bounds.WestLongitude,
            MinLatitude: sheet.Bounds.SouthLatitude,
            MaxLongitude: sheet.Bounds.EastLongitude,
            MaxLatitude: sheet.Bounds.NorthLatitude,
            Title: sheet.Title,
            ChartTheme: themeToken,
            Palette: sheet.Palette.ToString().ToLowerInvariant(),
            Map: sheet.MapId));
    }

    private static ChartSheetExportFormat ResolveFormat(string? format, string? outputPath, out ToolError? error)
    {
        error = null;
        if (!string.IsNullOrWhiteSpace(format))
        {
            switch (format.Trim().ToLowerInvariant())
            {
                case "png":
                    return ChartSheetExportFormat.Png;
                case "pdf":
                    return ChartSheetExportFormat.Pdf;
                default:
                    error = new InvalidArgument("format", $"unsupported format '{format}'; use 'png' or 'pdf'");
                    return ChartSheetExportFormat.Png;
            }
        }

        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            var ext = Path.GetExtension(outputPath.Trim());
            if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                return ChartSheetExportFormat.Pdf;
            if (ext.Equals(".png", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(ext))
                return ChartSheetExportFormat.Png;

            error = new InvalidArgument("outputPath", $"unsupported file extension '{ext}'; use '.png' or '.pdf'");
            return ChartSheetExportFormat.Png;
        }

        return ChartSheetExportFormat.Png;
    }
}
