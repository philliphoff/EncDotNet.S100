using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Mutable;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Mcp.MutableTools;

/// <summary>
/// Builds the <b>mutating</b> S-100 MCP tool set from host capabilities,
/// independent of transport. The companion to <see cref="S100McpTools"/> (the
/// read-only set): a host that wants a stateful session appends these to the
/// read-only tools.
/// </summary>
/// <remarks>
/// <para>
/// Each capability is optional and supplied via an
/// <see cref="ICapabilityAccessor{TCapability}"/>, so a host contributes only
/// the tools it can back. Tools whose capability is present are added; the rest
/// are omitted from the returned set entirely (rather than surfaced and then
/// failing). Late attachment is handled per-invocation: when an accessor's
/// <c>Current</c> is still <see langword="null"/> at call time, the tool returns
/// a <c>host_not_ready</c> error.
/// </para>
/// <para>
/// The tools returned here are transport-agnostic <see cref="McpServerTool"/>
/// instances, shared by the Streamable-HTTP server and the stdio host, and — once
/// the desktop viewer is re-pointed at this factory — by the viewer as well.
/// </para>
/// </remarks>
public static class S100MutableTools
{
    private static JsonSerializerOptions JsonOptions => McpJson.Options;

    /// <summary>
    /// Creates the mutating tools backed by the supplied capabilities. A
    /// <see langword="null"/> accessor omits that capability's tools.
    /// </summary>
    /// <param name="presentation">
    /// Accessor for the presentation controller, backing <c>set_palette</c>,
    /// <c>set_display_category</c>, and <c>set_display_mode</c>. When
    /// <see langword="null"/>, none of those tools are created.
    /// </param>
    /// <param name="time">
    /// Accessor for the time controller, backing <c>set_time_step</c>. When
    /// <see langword="null"/>, that tool is not created.
    /// </param>
    /// <param name="renderer">
    /// Accessor for the image renderer, backing <c>render_to_image</c>. When
    /// <see langword="null"/>, that tool is not created.
    /// </param>
    /// <param name="catalog">
    /// The mutable dataset catalog, backing <c>open_dataset</c>,
    /// <c>close_dataset</c>, and <c>close_all_datasets</c>. Passed directly (not
    /// via an accessor) because the catalog exists for the whole session. When
    /// <see langword="null"/>, none of those tools are created.
    /// </param>
    /// <param name="viewport">
    /// Accessor for the viewport controller, backing <c>set_viewport</c>. When
    /// <see langword="null"/>, that tool is not created.
    /// </param>
    /// <returns>The mutating tools in a stable order.</returns>
    /// <param name="liveSources">The host's live sources (data source design note D9); <see langword="null"/> leaves out list_data_sources and add_data_source.</param>
    /// <param name="catalogueEditions">
    /// Accessor for the catalogue edition controller, backing
    /// <c>set_catalogue_version</c>. When <see langword="null"/>, that tool is
    /// not created.
    /// </param>
    /// <param name="chartTheme">
    /// Accessor for the chart-theme controller, backing <c>set_chart_theme</c>.
    /// When <see langword="null"/>, that tool is not created.
    /// </param>
    public static IReadOnlyList<McpServerTool> Create(
        ICapabilityAccessor<IPresentationController>? presentation = null,
        ICapabilityAccessor<ITimeController>? time = null,
        ICapabilityAccessor<IImageRenderer>? renderer = null,
        IMutableDatasetCatalog? catalog = null,
        ICapabilityAccessor<IViewportController>? viewport = null,
        ILiveSourceHost? liveSources = null,
        ICapabilityAccessor<ICatalogueEditionController>? catalogueEditions = null,
        ICapabilityAccessor<IChartThemeController>? chartTheme = null)
    {
        var tools = new List<McpServerTool>();

        if (catalog is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Datasets, CreateOpenDataset(new OpenDatasetTool(catalog))));
            tools.Add(McpToolsets.Assign(McpToolsets.Datasets, CreateCloseDataset(new CloseDatasetTool(catalog))));
            tools.Add(McpToolsets.Assign(McpToolsets.Datasets, CreateCloseAllDatasets(new CloseAllDatasetsTool(catalog))));
        }

        // Data source design note D9: live sources, added like datasets.
        if (liveSources is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Datasets, CreateListDataSources(new ListDataSourcesTool(liveSources))));
            tools.Add(McpToolsets.Assign(McpToolsets.Datasets, CreateAddDataSource(new AddDataSourceTool(liveSources))));
        }

        if (presentation is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetPalette(new SetPaletteTool(presentation))));
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetDisplayCategory(new SetDisplayCategoryTool(presentation))));
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetDisplayMode(new SetDisplayModeTool(presentation))));
        }

        if (catalogueEditions is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetCatalogueVersion(new SetCatalogueVersionTool(catalogueEditions))));
        }

        if (chartTheme is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetChartTheme(new SetChartThemeTool(chartTheme))));
        }

        if (time is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetTimeStep(new SetTimeStepTool(time))));
        }

        if (viewport is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateSetViewport(new SetViewportTool(viewport))));
        }

        if (renderer is not null)
        {
            tools.Add(McpToolsets.Assign(McpToolsets.Presentation, CreateRenderToImage(new RenderToImageTool(renderer))));
        }

        return tools;
    }

    private const string SetPaletteDescription =
        "Sets the map-wide colour palette (Day / Dusk / Night). Returns the palette now applied and "
        + "the previous one. MUTATING.";

    private static McpServerTool CreateSetPalette(SetPaletteTool inner) =>
        McpServerTool.Create(
            ([Description("Colour palette to apply: 'Day', 'Dusk', or 'Night' (case-insensitive).")] string palette,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new SetPaletteRequest(palette), ct),
                    v => new JsonObject { ["palette"] = v.Palette, ["previous"] = v.Previous }),
            new McpServerToolCreateOptions
            {
                Name = SetPaletteTool.Name,
                Description = SetPaletteDescription,
                SerializerOptions = JsonOptions,
            });

    private const string SetCatalogueVersionDescription =
        "Sets which bundled catalogue edition draws a product's charts (S-101 is bundled at 2.0.0 and "
        + "2.1.0): 'latest' (default; older charts are converted forward), 'match' (each chart's own "
        + "major.minor when bundled, else latest) or a bundled version such as '2.0.0' (drawn as-is; a "
        + "newer chart isn't converted back). The product's open charts are redrawn. Returns the value "
        + "now applied, the previous one, the bundled versions newest first, and each open chart with "
        + "the edition that draws it. MUTATING.";

    private static McpServerTool CreateSetCatalogueVersion(SetCatalogueVersionTool inner) =>
        McpServerTool.Create(
            ([Description("'latest', 'match' or a bundled version such as '2.0.0' (case-insensitive).")] string catalogueVersion,
             [Description("Product whose catalogue edition is set; defaults to 'S-101'. Accepts a string or the {\"name\",\"edition\"} spec object the tools return.")] JsonElement? spec = null,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new SetCatalogueVersionRequest(catalogueVersion, SpecArgumentReader.ReadText(spec)), ct),
                    v => new JsonObject
                    {
                        ["spec"] = v.Spec,
                        ["catalogueVersion"] = v.CatalogueVersion,
                        ["previous"] = v.Previous,
                        ["bundled"] = new JsonArray([.. v.Bundled.Select(b => (JsonNode?)b)]),
                        ["datasets"] = new JsonArray([.. v.Datasets.Select(d => (JsonNode?)DescribeEdition(v.Spec, d, v.CatalogueVersion))]),
                    }),
            new McpServerToolCreateOptions
            {
                Name = SetCatalogueVersionTool.Name,
                Description = SetCatalogueVersionDescription,
                SerializerOptions = JsonOptions,
            });

    // One open chart: the edition that draws it, the one it declares, why, and
    // the shared report line (design note catalogue-versions-ux.md §6).
    private static JsonObject DescribeEdition(string spec, CatalogueEditionInUse use, string catalogueVersion)
    {
        var choice = use.Choice;
        _ = CatalogueEditionPolicy.TryParse(catalogueVersion, out var policy);
        return new JsonObject
        {
            ["id"] = use.DatasetId,
            ["drawnWith"] = choice.Edition?.ToString(),
            ["declared"] = choice.Declared?.ToString(),
            ["reason"] = JsonNamingPolicy.CamelCase.ConvertName(choice.Reason.ToString()),
            ["converted"] = choice.IsConverted,
            ["olderThanChart"] = choice.IsOlderThanChart,
            ["valuesNotInEdition"] = use.ValuesNotInEdition,
            ["description"] = choice.Describe(spec, policy),
        };
    }

    private const string SetChartThemeDescription =
        "Sets the visual portrayal theme for S-101 and S-57 charts: 'ecdis' (default IHO S-101 / S-52) "
        + "or 'paper' ('paper-chart', non-invasive IHO S-4 / INT 1 paper-chart overlay over the active "
        + "S-101 portrayal catalogue). Open S-101 and S-57 charts are redrawn. Returns the theme now "
        + "applied, the previous one, and the open chart dataset ids. MUTATING.";

    private static McpServerTool CreateSetChartTheme(SetChartThemeTool inner) =>
        McpServerTool.Create(
            ([Description("Chart theme to apply: 'ecdis' or 'paper' ('paper-chart', case-insensitive).")] string chartTheme,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new SetChartThemeRequest(chartTheme), ct),
                    v => new JsonObject
                    {
                        ["chartTheme"] = v.ChartTheme,
                        ["previous"] = v.Previous,
                        ["datasets"] = new JsonArray([.. v.Datasets.Select(d => (JsonNode?)d)]),
                    }),
            new McpServerToolCreateOptions
            {
                Name = SetChartThemeTool.Name,
                Description = SetChartThemeDescription,
                SerializerOptions = JsonOptions,
            });

    private const string SetDisplayCategoryDescription =
        "Sets the map-wide ECDIS display category (DisplayBase / Standard / OtherInformation / All). "
        + "Returns the category now applied and the previous one. MUTATING.";

    private static McpServerTool CreateSetDisplayCategory(SetDisplayCategoryTool inner) =>
        McpServerTool.Create(
            ([Description("ECDIS display category: 'DisplayBase', 'Standard', 'OtherInformation', or 'All' (case-insensitive).")] string displayCategory,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new SetDisplayCategoryRequest(displayCategory), ct),
                    v => new JsonObject { ["displayCategory"] = v.DisplayCategory, ["previous"] = v.Previous }),
            new McpServerToolCreateOptions
            {
                Name = SetDisplayCategoryTool.Name,
                Description = SetDisplayCategoryDescription,
                SerializerOptions = JsonOptions,
            });

    private const string SetDisplayModeDescription =
        "Sets an explicit per-spec display mode (S-100 Part 9 11.7). Only S-411 sea ice declares "
        + "selectable modes today: 'ice-concentration' (default), 'ice-sod', or the provisional "
        + "'ice-navigational'. 'spec' defaults to 'S-411'. Returns the mode now applied, the previous "
        + "mode, and whether it is provisional. MUTATING.";

    private static McpServerTool CreateSetDisplayMode(SetDisplayModeTool inner) =>
        McpServerTool.Create(
            ([Description("Display mode token: 'ice-concentration', 'ice-sod', or 'ice-navigational' (or the bare 'concentration'/'sod'/'navigational' aliases), or a raw S-411 mode id.")] string mode,
             [Description("Product spec whose display mode is set; defaults to 'S-411'. Accepts a string or the {\"name\",\"edition\"} spec object the tools return.")] JsonElement? spec = null,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new SetDisplayModeRequest(mode, SpecArgumentReader.ReadText(spec)), ct),
                    v => new JsonObject
                    {
                        ["spec"] = v.Spec,
                        ["mode"] = v.Mode,
                        ["previous"] = v.Previous,
                        ["provisional"] = v.Provisional,
                    }),
            new McpServerToolCreateOptions
            {
                Name = SetDisplayModeTool.Name,
                Description = SetDisplayModeDescription,
                SerializerOptions = JsonOptions,
            });

    private const string SetTimeStepDescription =
        "Sets the map clock over time-aware products (S-104 / S-111 / S-411) to a specific step. "
        + "Supply either 'index' (0-based into the available steps) or 'timestamp' (ISO-8601, snapped "
        + "to the nearest step), not both. Returns the step now applied, its index, the step count, "
        + "and the previous timestamp. MUTATING.";

    private static McpServerTool CreateSetTimeStep(SetTimeStepTool inner) =>
        McpServerTool.Create(
            ([Description("0-based index into the available time steps. Mutually exclusive with 'timestamp'.")] int? index = null,
             [Description("ISO-8601 timestamp, snapped to the nearest available step. Mutually exclusive with 'index'.")] string? timestamp = null,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new SetTimeStepRequest(index, timestamp), ct),
                    v => new JsonObject
                    {
                        ["mode"] = v.Mode,
                        ["index"] = v.Index,
                        ["timestamp"] = v.Timestamp,
                        ["sampleCount"] = v.SampleCount,
                        ["previous"] = v.Previous,
                    }),
            new McpServerToolCreateOptions
            {
                Name = SetTimeStepTool.Name,
                Description = SetTimeStepDescription,
                SerializerOptions = JsonOptions,
            });

    private const string SetViewportDescription =
        "Pins the geographic viewport the session renders. Supply EITHER a centre + scale "
        + "('centerLongitude'/'centerLatitude'/'scaleDenominator', decimal degrees WGS-84 and a positive "
        + "scale denominator) OR a WGS-84 bounding box "
        + "('minLongitude'/'minLatitude'/'maxLongitude'/'maxLatitude'), not both. The viewport is stored "
        + "geographically and re-fit to each render's pixel size. 'rotationDegrees' rotates the "
        + "centre+scale form clockwise about the image centre (labels stay upright); the bounding-box form "
        + "is framed north-up and rejects a non-zero rotation. Latitudes must be within the Web Mercator limit "
        + "(±85.05112878°). Returns the applied viewport and the previous one. MUTATING.";

    private static McpServerTool CreateSetViewport(SetViewportTool inner) =>
        McpServerTool.Create(
            ([Description("Centre longitude in decimal degrees, WGS-84. Pair with centerLatitude and scaleDenominator; mutually exclusive with the bounding-box form.")] double? centerLongitude = null,
             [Description("Centre latitude in decimal degrees, WGS-84. Pair with centerLongitude and scaleDenominator; mutually exclusive with the bounding-box form.")] double? centerLatitude = null,
             [Description("Map scale denominator (e.g. 50000 for 1:50000); positive. Pair with centerLongitude/centerLatitude; mutually exclusive with the bounding-box form.")] double? scaleDenominator = null,
             [Description("Optional clockwise rotation in degrees (0 = north-up, 90 = north to the right); any finite value, normalised to [0, 360). Applies to the centre+scale form only.")] double? rotationDegrees = null,
             [Description("Bounding-box west edge (min longitude), decimal degrees WGS-84. Pair with the other three edges; mutually exclusive with the centre+scale form.")] double? minLongitude = null,
             [Description("Bounding-box south edge (min latitude), decimal degrees WGS-84. Pair with the other three edges; mutually exclusive with the centre+scale form.")] double? minLatitude = null,
             [Description("Bounding-box east edge (max longitude), decimal degrees WGS-84. Pair with the other three edges; mutually exclusive with the centre+scale form.")] double? maxLongitude = null,
             [Description("Bounding-box north edge (max latitude), decimal degrees WGS-84. Pair with the other three edges; mutually exclusive with the centre+scale form.")] double? maxLatitude = null,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(
                        new SetViewportRequest(
                            centerLongitude, centerLatitude, scaleDenominator, rotationDegrees,
                            minLongitude, minLatitude, maxLongitude, maxLatitude),
                        ct),
                    v => new JsonObject
                    {
                        ["mode"] = v.Mode,
                        ["centerLongitude"] = v.CenterLongitude,
                        ["centerLatitude"] = v.CenterLatitude,
                        ["scaleDenominator"] = v.ScaleDenominator,
                        ["rotationDegrees"] = v.RotationDegrees,
                        ["previous"] = v.Previous,
                    }),
            new McpServerToolCreateOptions
            {
                Name = SetViewportTool.Name,
                Description = SetViewportDescription,
                SerializerOptions = JsonOptions,
            });

    private const string OpenDatasetDescription =
        "Loads a dataset file or exchange set into the session's catalog so it becomes queryable and "
        + "renderable. 'path' is a local file (S-101 .000, HDF5 .h5, GML, etc.) OR an exchange set (a "
        + "folder containing a catalogue, or a .zip of one); hosts that support it also take a plain folder of "
        + "datasets, searched recursively. The kind is auto-detected. 'spec' "
        + "optionally forces a product-spec hint for single-file loads. Returns the resulting catalog "
        + "id(s), spec, and bounding box, plus why any catalogued dataset was skipped. A host can open a large exchange "
        + "set without reading it: 'deferred' then counts the datasets it reads on demand, and 'note' says so. MUTATING.";

    private static McpServerTool CreateOpenDataset(OpenDatasetTool inner) =>
        McpServerTool.Create(
            ([Description("Local filesystem path to a dataset file or an exchange set (folder containing a catalogue, or a .zip of one); hosts that support it also take a plain folder of datasets, searched recursively.")] string path,
             [Description("Optional explicit product-spec hint (e.g. \"S-102\") for single-file loads; ignored for exchange sets. Accepts a string or the {\"name\",\"edition\"} spec object the tools return.")] JsonElement? spec = null,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new OpenDatasetRequest(path, SpecArgumentReader.ReadText(spec)), ct),
                    v =>
                    {
                        var datasets = new JsonArray();
                        foreach (var d in v.Datasets)
                        {
                            datasets.Add((JsonNode)new JsonObject
                            {
                                ["id"] = d.Id,
                                ["spec"] = d.Spec,
                                ["southLatitude"] = d.SouthLatitude,
                                ["westLongitude"] = d.WestLongitude,
                                ["northLatitude"] = d.NorthLatitude,
                                ["eastLongitude"] = d.EastLongitude,
                            });
                        }
                        return new JsonObject
                        {
                            ["path"] = v.Path,
                            ["kind"] = v.Kind,
                            ["count"] = v.Count,
                            ["loadDurationMs"] = v.LoadDurationMs,
                            ["timedOut"] = v.TimedOut,
                            ["datasets"] = datasets,
                            ["skipped"] = new JsonArray(v.Skipped.Select(p => (JsonNode?)p).ToArray()),
                            ["deferred"] = v.Deferred,
                            ["note"] = v.Note,
                        };
                    }),
            new McpServerToolCreateOptions
            {
                Name = OpenDatasetTool.Name,
                Description = OpenDatasetDescription,
                SerializerOptions = JsonOptions,
            });

    private const string CloseDatasetDescription =
        "Unloads an open dataset by its catalog id, including a cell of a large exchange set that hasn't been read yet. An unknown or already-removed id "
        + "resolves gracefully as removed:false. Returns the removed dataset metadata. MUTATING.";

    private static McpServerTool CreateCloseDataset(CloseDatasetTool inner) =>
        McpServerTool.Create(
            ([Description("Catalog id of the dataset to unload.")] string id,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new CloseDatasetRequest(id), ct),
                    v => new JsonObject
                    {
                        ["id"] = v.Id,
                        ["removed"] = v.Removed,
                        ["count"] = v.Count,
                        ["removedDatasets"] = RemovedDatasetsJson(v.RemovedDatasets),
                    }),
            new McpServerToolCreateOptions
            {
                Name = CloseDatasetTool.Name,
                Description = CloseDatasetDescription,
                SerializerOptions = JsonOptions,
            });

    private const string CloseAllDatasetsDescription =
        "Unloads every open dataset, including the cells of large exchange sets that haven't been read yet: 'count' includes "
        + "them, 'deferred' counts them, and 'removedDatasets' lists the others. MUTATING.";

    private static McpServerTool CreateCloseAllDatasets(CloseAllDatasetsTool inner) =>
        McpServerTool.Create(
            (CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(ct),
                    v => new JsonObject
                    {
                        ["removed"] = v.Removed,
                        ["count"] = v.Count,
                        ["removedDatasets"] = RemovedDatasetsJson(v.RemovedDatasets),
                        ["deferred"] = v.Deferred,
                    }),
            new McpServerToolCreateOptions
            {
                Name = CloseAllDatasetsTool.Name,
                Description = CloseAllDatasetsDescription,
                SerializerOptions = JsonOptions,
            });

    private static JsonArray RemovedDatasetsJson(IReadOnlyList<RemovedDataset> removed)
    {
        var array = new JsonArray();
        foreach (var d in removed)
        {
            array.Add((JsonNode)new JsonObject { ["id"] = d.Id, ["spec"] = d.Spec, ["deferred"] = d.Deferred });
        }
        return array;
    }

    private const string RenderToImageDescription =
        "Renders the current session state (loaded datasets, palette, time step, viewport) to a PNG "
        + "and returns it as an MCP ImageContentBlock alongside a JSON metadata block. Primary use "
        + "case: headless visual validation — open datasets, set a palette / time step, then render "
        + "and inspect the image. When both width and height are omitted the capture defaults to the "
        + "renderer's live viewport size (when it has one) so it matches the on-screen view instead of "
        + "letterboxing; a headless renderer has none and defaults to 1024x768. Independently, whenever "
        + "the renderer has a live viewport its size is echoed in the metadata as "
        + "'viewportWidth'/'viewportHeight' (even when explicit dimensions are supplied) for "
        + "aspect-matching; for a pixel pick, feed pick_features the rendered image's width/height "
        + "instead, which match viewportWidth/Height only when the capture defaulted to the live size. "
        + "Side-effect free. MUTATING session, but this call mutates nothing.";

    private const string ListDataSourcesDescription =
        "Lists the live data sources this server can add to the catalog, such as NDBC buoy observations ('ndbc.realtime'), "
        + "own-ship weather from NMEA ('nmea.weather') or AIS targets ('ais.openwaters', which needs no key, or 'ais.aisstream'): each one's id, what it shows, the widest "
        + "viewport it runs in, its options, what it still needs (such as a key's environment variable), and the copies already "
        + "added with their status. Add one with add_data_source.";

    private static McpServerTool CreateListDataSources(ListDataSourcesTool inner) =>
        McpServerTool.Create(
            (CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(ct),
                    v => JsonSerializer.SerializeToNode(v, McpToolsJsonContext.Default.ListDataSourcesResult)!.AsObject()),
            new McpServerToolCreateOptions
            {
                Name = ListDataSourcesTool.Name,
                Description = ListDataSourcesDescription,
                SerializerOptions = JsonOptions,
                ReadOnly = true,
            });

    private const string AddDataSourceDescription =
        "Adds a live data source to the catalog (data that changes, not a file), such as 'ndbc.realtime'. Its features then answer "
        + "identify_features and the other query tools as they are when asked, and render_to_image draws them. A source runs for "
        + "the area set with set_viewport, and only while the viewport is narrower than its range (list_data_sources says), so set "
        + "the viewport first and allow a moment for its first data. Options are text by name, such as {\"Input\": \"udp:10110\"}; "
        + "keys are never arguments: set the environment variable list_data_sources names before starting the server. "
        + "Remove it with close_dataset. MUTATING.";

    private static McpServerTool CreateAddDataSource(AddDataSourceTool inner) =>
        McpServerTool.Create(
            ([Description("The source's id, from list_data_sources, such as 'ndbc.realtime'.")] string id,
             [Description("Optional option values by name, as an object of strings, such as {\"Input\": \"udp:10110\"}. Keys (secrets) aren't accepted.")] JsonElement? options = null,
             CancellationToken ct = default) =>
                DispatchAsync(
                    () => inner.InvokeAsync(new AddDataSourceRequest(id, ReadOptions(options)), ct),
                    v => JsonSerializer.SerializeToNode(v, McpToolsJsonContext.Default.AddDataSourceResult)!.AsObject()),
            new McpServerToolCreateOptions
            {
                Name = AddDataSourceTool.Name,
                Description = AddDataSourceDescription,
                SerializerOptions = JsonOptions,
            });

    // An object of option values: strings, or numbers and booleans as written.
    private static Dictionary<string, string>? ReadOptions(JsonElement? options)
    {
        if (options is not { ValueKind: JsonValueKind.Object } value)
        {
            return options is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) }
                ? throw new ArgumentException("options must be an object of option values by name.", nameof(options))
                : null;
        }
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => property.Value.GetRawText(),
                _ => throw new ArgumentException($"Option '{property.Name}' must be a string, number or boolean.", nameof(options)),
            };
        }
        return result;
    }

    private static McpServerTool CreateRenderToImage(RenderToImageTool inner) =>
        McpServerTool.Create(
            ([Description("Output image width in pixels; clamped to [64, 4096]. When both width and height are omitted, defaults to the renderer's live viewport width if it has one, otherwise 1024. Independently, whenever the renderer has a live viewport its width is echoed as viewportWidth — even when explicit dimensions are supplied.")] int? width = null,
             [Description("Output image height in pixels; clamped to [64, 4096]. When both width and height are omitted, defaults to the renderer's live viewport height if it has one, otherwise 768. Independently, whenever the renderer has a live viewport its height is echoed as viewportHeight — even when explicit dimensions are supplied.")] int? height = null,
             [Description("Display pixel-density multiplier (1.0 = device-independent pixels; 2.0 = HiDPI). Null defaults to 1.0. Clamped to [0.5, 3.0].")] double? pixelDensity = null,
             [Description("SoundCharts with its map split: the map to render (an id from list_maps, such as 'map-2'). Omit for the active map; the call doesn't change the active map. A host with one map takes no map id.")] string? map = null,
             CancellationToken ct = default) =>
                DispatchRenderAsync(() => inner.InvokeAsync(
                    new RenderToImageRequest(width, height, pixelDensity, map), ct)),
            new McpServerToolCreateOptions
            {
                Name = RenderToImageTool.Name,
                Description = RenderToImageDescription,
                SerializerOptions = JsonOptions,
            });

    /// <summary>
    /// Render-specific dispatch: a success surfaces the PNG as a first-class
    /// <see cref="ImageContentBlock"/> followed by a JSON metadata block; errors
    /// use the shared error payload.
    /// </summary>
    private static async Task<CallToolResult> DispatchRenderAsync(
        Func<Task<ToolResult<RenderToImageResult>>> invoke)
    {
        try
        {
            var result = await invoke().ConfigureAwait(false);
            if (result.TryGetValue(out var value))
            {
                var metadata = new JsonObject
                {
                    ["width"] = value!.Width,
                    ["height"] = value.Height,
                    ["pixelDensity"] = value.PixelDensity,
                    ["imageFormat"] = value.ImageFormat,
                    ["byteLength"] = value.ImageBytes.Length,
                };
                if (value.Notes is not null)
                {
                    metadata["notes"] = value.Notes;
                }
                if (value.ViewportWidth is { } vw)
                {
                    metadata["viewportWidth"] = vw;
                }
                if (value.ViewportHeight is { } vh)
                {
                    metadata["viewportHeight"] = vh;
                }

                return new CallToolResult
                {
                    Content =
                    [
                        ImageContentBlock.FromBytes(value.ImageBytes, "image/png"),
                        new TextContentBlock { Text = metadata.ToJsonString(JsonOptions) },
                    ],
                    IsError = false,
                };
            }

            result.TryGetError(out var error);
            return ToolErrorPayload.AsCallToolResult(error!, JsonOptions);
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

    /// <summary>
    /// Runs a tool invocation and translates its <see cref="ToolResult{T}"/> into
    /// an MCP <see cref="CallToolResult"/> — success projected to JSON via
    /// <paramref name="success"/>, typed errors and unexpected exceptions to the
    /// shared error payload.
    /// </summary>
    private static async Task<CallToolResult> DispatchAsync<TResult>(
        Func<Task<ToolResult<TResult>>> invoke,
        Func<TResult, JsonObject> success)
    {
        try
        {
            var result = await invoke().ConfigureAwait(false);
            if (result.TryGetValue(out var value))
            {
                return new CallToolResult
                {
                    Content = [new TextContentBlock { Text = success(value!).ToJsonString(JsonOptions) }],
                    IsError = false,
                };
            }

            result.TryGetError(out var error);
            return ToolErrorPayload.AsCallToolResult(error!, JsonOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ArgumentException ex)
        {
            // Malformed caller input (e.g. a spec of the wrong shape) is the
            // caller's to fix, so name the parameter rather than hide it
            // behind internal_error.
            return ToolErrorPayload.AsCallToolResult(
                new InvalidArgument(ex.ParamName ?? string.Empty, ex.Message), JsonOptions);
        }
        catch (Exception ex)
        {
            return ToolErrorPayload.InternalError(ex, JsonOptions);
        }
    }
}
