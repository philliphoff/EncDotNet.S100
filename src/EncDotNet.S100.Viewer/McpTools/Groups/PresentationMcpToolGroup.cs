using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.McpCapabilities;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The shared, renderer-neutral mutating tools the viewer backs: presentation
/// (<c>set_palette</c>, <c>set_display_category</c>, <c>set_display_mode</c>), time
/// (<c>set_time_step</c>), <c>render_to_image</c>, and the dataset catalog
/// (<c>open_dataset</c>, <c>close_dataset</c>, <c>close_all_datasets</c>),
/// <c>set_catalogue_version</c>, and <c>set_chart_theme</c>, bound
/// to the viewer's services through capability adapters.</summary>
internal sealed class PresentationMcpToolGroup : IViewerMcpToolGroup
{
    private readonly IRenderStateControllerAccessor _renderState;
    private readonly MapPresentationStateProjection _presentationProjection;
    private readonly MapTimes _times;
    private readonly ICapabilityAccessor<IImageRenderer> _imageRenderer;
    private readonly IDatasetLoadGateway _loadGateway;
    private readonly IDatasetCatalog _catalog;
    private readonly EncDotNet.S100.Maps.ICatalogueEditionController? _catalogueEditions;
    private readonly EncDotNet.S100.Maps.IChartThemeController? _chartTheme;
    private readonly IChartSheetExportService? _chartSheetExporter;

    public PresentationMcpToolGroup(
        IRenderStateControllerAccessor renderState,
        MapPresentationStateProjection presentationProjection,
        MapTimes times,
        ICapabilityAccessor<IImageRenderer> imageRenderer,
        IDatasetLoadGateway loadGateway,
        IDatasetCatalog catalog,
        EncDotNet.S100.Maps.ICatalogueEditionController? catalogueEditions = null,
        EncDotNet.S100.Maps.IChartThemeController? chartTheme = null,
        IChartSheetExportService? chartSheetExporter = null)
    {
        ArgumentNullException.ThrowIfNull(renderState);
        ArgumentNullException.ThrowIfNull(presentationProjection);
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(imageRenderer);
        ArgumentNullException.ThrowIfNull(loadGateway);
        ArgumentNullException.ThrowIfNull(catalog);

        _renderState = renderState;
        _presentationProjection = presentationProjection;
        _times = times;
        _imageRenderer = imageRenderer;
        _loadGateway = loadGateway;
        _catalog = catalog;
        _catalogueEditions = catalogueEditions;
        _chartTheme = chartTheme;
        _chartSheetExporter = chartSheetExporter;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Presentation;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() => McpToolsets.AssignDefault(Toolset, CreateGroupTools());

    private IEnumerable<McpServerTool> CreateGroupTools()
    {
        var presentation = new DelegatingCapabilityAccessor<IPresentationController>(() =>
            _renderState.Current is { } controller
                ? new ViewerPresentationController(controller, _presentationProjection.CreateSnapshot)
                : null);
        var time = new StaticCapabilityAccessor<ITimeController>(
            new ViewerTimeController(_times, UiThread.InvokeAsync));

        // open_dataset / close_dataset / close_all_datasets: the viewer's
        // read-only catalog plus its UI-thread load gateway, presented as the
        // shared mutable-catalog seam. Readiness of the load path is handled
        // inside the adapter.
        var catalog = new ViewerMutableDatasetCatalog(_catalog, _loadGateway);

        var tools = EncDotNet.S100.Mcp.MutableTools.S100MutableTools.Create(
            presentation: presentation, time: time, renderer: _imageRenderer, catalog: catalog,
            catalogueEditions: _catalogueEditions is { } editions
                ? new StaticCapabilityAccessor<EncDotNet.S100.Maps.ICatalogueEditionController>(editions)
                : null,
            chartTheme: _chartTheme is { } theme
                ? new StaticCapabilityAccessor<EncDotNet.S100.Maps.IChartThemeController>(theme)
                : null);

        if (_chartSheetExporter is { } exporter)
            return tools.Append(ExportChartSheetMcpAdapter.Create(new ExportChartSheetTool(exporter)));

        return tools;
    }
}
