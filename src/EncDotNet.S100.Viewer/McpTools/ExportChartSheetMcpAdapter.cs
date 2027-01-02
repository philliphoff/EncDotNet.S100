using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.MutableTools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>
/// Wraps <see cref="ExportChartSheetTool"/> as an <see cref="McpServerTool"/>.
/// When <c>outputPath</c> is omitted for PNG, returns an
/// <see cref="ImageContentBlock"/> alongside JSON metadata; when
/// <c>outputPath</c> is given (PNG or PDF), writes the file and returns the
/// JSON metadata block.
/// </summary>
internal static class ExportChartSheetMcpAdapter
{
    private static readonly JsonSerializerOptions JsonOptions = McpAdapterShared.Options;

    private const string Description =
        "Exports SoundCharts' active map view (or a named split map) as a framed IHO S-4 / INT 1 nautical "
        + "paper-chart sheet with a graduated Mercator lat/lon neatline border, dual-ring magenta compass rose, "
        + "nautical-mile/metric scale bar, and chart title block. Supports 'png' (default; returned inline as an "
        + "MCP image block when outputPath is omitted, or saved to outputPath) and vector 'pdf' (requires "
        + "outputPath). Uses the viewer's current chart theme (ecdis or paper) and palette (day/dusk/night).";

    /// <summary>Creates the <see cref="McpServerTool"/>.</summary>
    public static McpServerTool Create(ExportChartSheetTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);

        var del = (
            [Description("Output file path (.pdf or .png). Required for 'pdf'; omit for an inline PNG image block.")] string? outputPath = null,
            [Description("Output format: 'png' or 'pdf'. Inferred from outputPath when omitted; defaults to 'png'.")] string? format = null,
            [Description("Outer sheet width in pixels (600–8192, default 1600).")] int width = 1600,
            [Description("Outer sheet height in pixels (450–8192, default 1200).")] int height = 1200,
            [Description("Target print resolution in DPI (72–600, default 150).")] float dpi = 150f,
            [Description("Chart title shown in the title block. Defaults to the primary loaded chart's title.")] string? title = null,
            [Description("Magnetic variation in degrees (east positive, west negative, e.g. -14.25). Defaults to chart metadata.")] double? magneticVariation = null,
            [Description("Include the INT 1 compass rose (default true).")] bool showCompassRose = true,
            [Description("Include the linear scale bar (default true).")] bool showScaleBar = true,
            [Description("Include the title and metadata block (default true).")] bool showTitleBlock = true,
            [Description("With the map split: map id from list_maps. Omit for the active map.")] string? map = null,
            CancellationToken ct = default) =>
            DispatchAsync(() => inner.InvokeAsync(
                new ExportChartSheetToolRequest(
                    outputPath, format, width, height, dpi, title, magneticVariation,
                    showCompassRose, showScaleBar, showTitleBlock, map),
                ct));

        return McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = ExportChartSheetTool.Name,
            Description = Description,
            SerializerOptions = JsonOptions,
        });
    }

    private static async Task<CallToolResult> DispatchAsync(
        Func<Task<ToolResult<ExportChartSheetToolResult>>> resultFactory)
    {
        try
        {
            var result = await resultFactory().ConfigureAwait(false);
            return TranslateResult(result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ToolErrorPayload.InternalError(ex, JsonOptions);
        }
    }

    internal static CallToolResult TranslateResult(ToolResult<ExportChartSheetToolResult> result)
    {
        if (result.TryGetValue(out var value))
            return Success(value!);

        result.TryGetError(out var err);
        return ToolErrorPayload.AsCallToolResult(err!, JsonOptions);
    }

    private static CallToolResult Success(ExportChartSheetToolResult value)
    {
        var metadata = new JsonObject
        {
            ["format"] = value.Format,
            ["byteLength"] = value.ByteLength,
            ["width"] = value.Width,
            ["height"] = value.Height,
            ["dpi"] = value.Dpi,
            ["scaleDenominator"] = value.ScaleDenominator,
            ["title"] = value.Title,
            ["chartTheme"] = value.ChartTheme,
            ["palette"] = value.Palette,
            ["bounds"] = new JsonObject
            {
                ["minLon"] = value.MinLongitude,
                ["minLat"] = value.MinLatitude,
                ["maxLon"] = value.MaxLongitude,
                ["maxLat"] = value.MaxLatitude,
            },
        };
        if (value.OutputPath is { } path)
            metadata["outputPath"] = path;
        if (value.Map is { } map)
            metadata["map"] = map;

        var content = new List<ContentBlock>();
        if (value.InlineImageBytes is { Length: > 0 } pngBytes)
            content.Add(ImageContentBlock.FromBytes(pngBytes, "image/png"));
        content.Add(new TextContentBlock { Text = metadata.ToJsonString(JsonOptions) });

        return new CallToolResult
        {
            Content = content,
            IsError = false,
        };
    }
}
