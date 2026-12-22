using System.Diagnostics;
using System.Text.Json.Nodes;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Rendering.Engine.Prediction;
using EncDotNet.S100.Viewer.McpTools.Groups;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Fakes for the split-map MCP tests (#1735): maps that record what the map
/// tools do to them, a split over them, and an MCP server to call.
/// </summary>
internal static class SplitMapMcpTestKit
{
    /// <summary>An empty registry of maps.</summary>
    public static MapViews NewViews() => new(
        new MapCapabilityAccessor<IMapViewportController>(),
        new MapCapabilityAccessor<IMapCoordinateConverter>(),
        new MapCapabilityAccessor<IImageRenderer>(),
        new DemandPlannerSet());

    /// <summary>A viewport snapshot around a centre.</summary>
    public static MapViewportSnapshot Viewport(double latitude, double longitude, double halfDegrees = 0.5) => new()
    {
        MinLatitude = latitude - halfDegrees,
        MaxLatitude = latitude + halfDegrees,
        MinLongitude = longitude - halfDegrees,
        MaxLongitude = longitude + halfDegrees,
        MercatorResolution = 10,
    };

    /// <summary>The JSON a successful tool call returned.</summary>
    public static JsonNode Json(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(result.Content.First(c => c is TextContentBlock)).Text;
        Assert.False(result.IsError == true, text);
        return JsonNode.Parse(text)!;
    }

    /// <summary>The error code a failed tool call returned.</summary>
    public static string ErrorCode(CallToolResult result)
    {
        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(result.Content.First(c => c is TextContentBlock)).Text;
        return JsonNode.Parse(text)!["code"]!.GetValue<string>();
    }
}

/// <summary>A map that records what the map tools do to it.</summary>
internal sealed class TestMap : IMapViewCapabilities, IMapViewDiagnostics
{
    public TestMap(string id)
    {
        Id = new MapViewId(id);
    }

    public MapViewId Id { get; }

    public TestMapHost Host { get; } = new();

    public MapViewsTests.FakeNotifier Notifier { get; } = new();

    public FakeMapDatasetSession Session { get; } = new();

    public FakeRenderActivity Activity { get; } = new();

    /// <summary>What <see cref="EvaluateSettle"/> returns; unpainted by default.</summary>
    public Func<TileSettleState> Settle { get; set; } = () => new TileSettleState(1, 1, 0, 0, 0, 0);

    public int Redraws { get; private set; }

    public IMapViewportController ViewportController => Host;

    public IMapCoordinateConverter CoordinateConverter => Host;

    public IImageRenderer ImageRenderer => Host;

    public IMapViewportNotifier Viewport => Notifier;

    public DemandPlanner Planner { get; } = new();

    public IMapDatasetSession DatasetSession => Session;

    public IRenderActivityMonitor? RenderActivity => Activity;

    public TileSettleState EvaluateSettle() => Settle();

    public void RefreshGraphics() => Redraws++;

    /// <summary>A settled state painted now.</summary>
    public static TileSettleState SettledNow() => new(1, 0, 0, 0, 0, Stopwatch.GetTimestamp());
}

/// <summary>A map host that records the viewport calls and renders a stub image.</summary>
internal sealed class TestMapHost : IMapViewportController, IMapCoordinateConverter, IImageRenderer
{
    public List<string> Calls { get; } = [];

    public GeoPosition ScreenPoint { get; set; } = new(0, 0);

    public void ZoomToExtent(MRect extent) => Calls.Add("ZoomToExtent");

    public void SetViewportToExtent(MRect mercatorExtent) => Calls.Add("SetViewportToExtent");

    public void SetViewportToCenterAndResolution(MPoint mercatorCenter, double resolution) =>
        Calls.Add("SetViewportToCenterAndResolution");

    public void SetRotation(double degrees) => Calls.Add($"SetRotation({degrees})");

    public void CenterOn(double latitudeWgs84, double longitudeWgs84, long durationMs = 300) => Calls.Add("CenterOn");

    public GeoPosition? TryGetViewportCenterWgs84() => null;

    public (double CenterX, double CenterY, double Resolution)? Fling(double velocityX, double velocityY)
    {
        Calls.Add($"Fling({velocityX},{velocityY})");
        return (0, 0, 10);
    }

    public (double Width, double Height)? TryGetViewportSizePx() => (800, 600);

    public GeoPosition? TryScreenToWgs84(double xPx, double yPx) => ScreenPoint;

    public GeoPosition? TryImagePixelToWgs84(double xPx, double yPx, int imageWidthPx, int imageHeightPx) => ScreenPoint;

    public Task<byte[]?> RenderToPngAsync(int widthPx, int heightPx, double pixelDensity, CancellationToken cancellationToken = default)
    {
        Calls.Add($"Render({widthPx}x{heightPx})");
        return Task.FromResult<byte[]?>([0x89, 0x50, 0x4E, 0x47]);
    }
}

/// <summary>A render-activity monitor that records the waits and reports set stats.</summary>
internal sealed class FakeRenderActivity : IRenderActivityMonitor
{
    public int Waits { get; private set; }

    public long PaintCount { get; set; }

    public RenderStatsSnapshot? LatestStats { get; set; }

    public Func<bool>? BusyProbe { get; set; }

    public Task<RenderIdleResult> WaitForIdleAsync(TimeSpan quietPeriod, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Waits++;
        return Task.FromResult(new RenderIdleResult(true, false, 1, PaintCount, quietPeriod.TotalMilliseconds));
    }

    public RenderWindowStats GetWindowStats() => RenderWindowStats.Empty;

    public void ResetWindow()
    {
    }
}

/// <summary>Lays panes out over <see cref="TestMap"/>s.</summary>
internal sealed class TestPaneHost(MapViews views) : IMapPaneHost
{
    public Dictionary<string, TestMap> Maps { get; } = [];

    public IMapViewCapabilities OpenPane(MapViewId id, MapPaneViewport? viewport)
    {
        var map = new TestMap(id.Value);
        Maps[id.Value] = map;
        views.Add(map);
        return map;
    }

    public void ClosePane(IMapViewCapabilities view)
    {
        Maps.Remove(view.Id.Value);
        views.Remove(view);
    }

    public MapPaneViewport? GetViewport(IMapViewCapabilities view) => null;
}

/// <summary>A tool group serving the tools it's given.</summary>
internal sealed class TestToolGroup(params McpServerTool[] tools) : IViewerMcpToolGroup
{
    public string Toolset => EncDotNet.S100.Mcp.McpToolsets.Map;

    public IEnumerable<McpServerTool> CreateTools() => EncDotNet.S100.Mcp.McpToolsets.AssignDefault(Toolset, tools);
}

/// <summary>
/// A window's split over <see cref="TestMap"/>s with its MCP tools served by
/// a real <see cref="McpServerHost"/>, and a client connected to it.
/// </summary>
internal sealed class SplitMapMcpFixture : IAsyncDisposable
{
    private readonly McpServerHost _host;
    private readonly string _dir;
    private McpClient? _client;

    /// <summary>The fixture clock's start: five hours into <see cref="Run"/>'s samples.</summary>
    public static readonly DateTime Run = new(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);

    public SplitMapMcpFixture(
        EncDotNet.S100.Datasets.Pipelines.Catalog.IDatasetCatalog? catalog = null,
        EncDotNet.S100.Viewer.Services.Tides.ViewTideStation? station = null)
    {
        ViewportAccessor = new MapCapabilityAccessor<IMapViewportController>();
        ConverterAccessor = new MapCapabilityAccessor<IMapCoordinateConverter>();
        RendererAccessor = new MapCapabilityAccessor<IImageRenderer>();
        Views = new MapViews(ViewportAccessor, ConverterAccessor, RendererAccessor, new DemandPlannerSet());
        Clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(Run.AddHours(5)));
        Range = new TimelineRange { Clock = Clock };
        // Each map's time, seeded as the maps open (step 3 §2.1).
        Times = new MapTimes(Views, Range, Clock, action => action());
        Panes = new TestPaneHost(Views);
        Split = new MapSplitViewModel(Views, Panes, () => { });
        Split.Restore(saved: null, restoreViews: true);
        // A new pane starts from the active pane's datasets (step 2 §2.2).
        Visibility = new MapDatasetVisibility(Views, Datasets);
        ControllerAccessor = new MapSplitControllerAccessor
        {
            Current = new MapSplitController(Split, Views, Datasets, Times, Immediate),
        };
        WindowActivity = new FakeRenderActivity();
        Settle = new EncDotNet.S100.Viewer.Diagnostics.ViewSettleMonitor(_ => { });
        DrawCatalog = new ViewerDatasetCatalog(new FakeDatasetLoaderService());
        var drawStates = new ViewerMapDrawStates(Times, DrawCatalog);
        Catalog = catalog ?? new EmptyCatalog();
        View = new ActiveViewTime(Times, Clock);
        Timeline = new TimelineViewModel(View, null, action => action(), refresher: null, progress: null, scope: null, library: null);
        TimelinePanes = new TimelinePanes(Split, Datasets);
        Timeline.AttachPanes(TimelinePanes);
        var timelineController = new ViewerTimelineController(
            View, Timeline, Datasets, new FixedTidePredictions(EncDotNet.S100.Viewer.Services.Depth.TidePredictionsInView.None, station), Clock, Immediate);
        var timeTools = new TestToolGroup(
            McpTools.ViewerStateMcpAdapters.Create(new McpTools.GetTimelineStateTool(timelineController)),
            McpTools.ViewerStateMcpAdapters.Create(new McpTools.SetViewTimeTool(timelineController)),
            McpTools.ViewerStateMcpAdapters.Create(new McpTools.StepTimeTool(timelineController)),
            McpTools.ViewerStateMcpAdapters.Create(new McpTools.SetTimeLinkTool(timelineController)));

        var mapGroup = new MapViewMcpToolGroup(
            ViewportAccessor,
            ConverterAccessor,
            Catalog,
            drawStates,
            Presenter,
            Settle,
            ControllerAccessor);
        var diagnostics = new TestToolGroup(
            McpTools.AwaitRenderIdleMcpAdapter.Create(new McpTools.AwaitRenderIdleTool(WindowActivity, Views)),
            McpTools.GetRenderStatsMcpAdapter.Create(new McpTools.GetRenderStatsTool(WindowActivity, Views)),
            McpTools.PerfHarnessMcpAdapters.Create(new McpTools.AwaitSettledTool(Settle, Views)),
            McpTools.PerfHarnessMcpAdapters.Create(new McpTools.FlingTool(ViewportAccessor, Settle.MarkTrigger, ControllerAccessor)));
        var presentation = new TestToolGroup(
            [.. EncDotNet.S100.Mcp.MutableTools.S100MutableTools.Create(renderer: RendererAccessor)]);
        var datasetState = new TestToolGroup(
            McpTools.ViewerStateMcpAdapters.Create(new McpTools.SetDatasetStateTool(
                new ViewerDatasetStateController(Datasets, ControllerAccessor, Immediate))));

        _dir = Path.Combine(Path.GetTempPath(), "EncDotNet.S100.Viewer.Tests", $"split-mcp-{Guid.NewGuid():N}");
        var settings = new ViewerSettings
        {
            SettingsFilePath = Path.Combine(_dir, "settings.json"),
            McpEnabled = true,
            McpPort = 0,
            McpConfiguredFromCommandLine = true,
        };
        _host = TestMcpServerHost.Create(
            Catalog, settings, drawStates, new ViewerDatasetMapPresence(ControllerAccessor), [mapGroup, diagnostics, presentation, datasetState, timeTools]);
    }

    /// <summary>The clock: <see cref="Run"/> + 5 h.</summary>
    public Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock { get; }

    /// <summary>The loaded range; empty until <see cref="LoadHourlySamples"/>.</summary>
    public TimelineRange Range { get; }

    /// <summary>Each map's time.</summary>
    public MapTimes Times { get; }

    /// <summary>The active map's time, which the Timeline follows.</summary>
    public ActiveViewTime View { get; }

    /// <summary>The Timeline the time tools drive.</summary>
    public TimelineViewModel Timeline { get; }

    /// <summary>The panes as the Timeline sees them.</summary>
    public TimelinePanes TimelinePanes { get; }

    /// <summary>The datasets the draw states read hidden features from (none loaded).</summary>
    public ViewerDatasetCatalog DrawCatalog { get; }

    /// <summary>Loads 48 hourly samples from <see cref="Run"/>, so every map has a view time (at <see cref="Run"/>).</summary>
    public void LoadHourlySamples()
    {
        var samples = Enumerable.Range(0, 49).Select(h => Run.AddHours(h)).ToArray();
        Range.ApplySnapshot(new EncDotNet.S100.Renderers.Mapsui.MapsuiMapTimeSnapshot
        {
            Minimum = samples[0],
            Maximum = samples[^1],
            Current = samples[0],
            Samples = samples,
            CoverageSegments = [new EncDotNet.S100.Renderers.Mapsui.MapsuiMapTimeSegment(samples[0], samples[^1])],
            Datasets = [new EncDotNet.S100.Renderers.Mapsui.MapsuiMapTimedDataset("111US00_currents", samples[0], samples[^1])
            {
                DatasetId = "currents.h5",
                ProductSpec = "S-111",
                Samples = samples,
            }],
        });
    }

    /// <summary>The Datasets list: which datasets each map draws.</summary>
    public DatasetsViewModel Datasets { get; } = new(new FakeDatasetLoaderService());

    /// <summary>Seeds a new pane's visibility from the active pane's, as the window does.</summary>
    public MapDatasetVisibility Visibility { get; }

    public MapCapabilityAccessor<IMapViewportController> ViewportAccessor { get; }

    /// <summary>What pick_features with select asked the viewer to show.</summary>
    public RecordingPresenter Presenter { get; } = new();

    public MapCapabilityAccessor<IMapCoordinateConverter> ConverterAccessor { get; }

    public MapCapabilityAccessor<IImageRenderer> RendererAccessor { get; }

    public MapViews Views { get; }

    public TestPaneHost Panes { get; }

    public MapSplitViewModel Split { get; }

    public MapSplitControllerAccessor ControllerAccessor { get; }

    public FakeRenderActivity WindowActivity { get; }

    public EncDotNet.S100.Viewer.Diagnostics.ViewSettleMonitor Settle { get; }

    public EncDotNet.S100.Datasets.Pipelines.Catalog.IDatasetCatalog Catalog { get; }

    public TestMap Map(string id) => Panes.Maps[id];

    /// <summary>Starts the server and connects a client.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        await _host.Apply(ct);
        _client = await McpClient.CreateAsync(
            new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = _host.Server!.Endpoint!,
                TransportMode = HttpTransportMode.StreamableHttp,
            }),
            cancellationToken: ct);
    }

    /// <summary>Calls a tool.</summary>
    public Task<CallToolResult> CallAsync(string tool, Dictionary<string, object?>? arguments, CancellationToken ct) =>
        _client!.CallToolAsync(tool, arguments ?? [], cancellationToken: ct).AsTask();

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
            await _client.DisposeAsync();
        await _host.DisposeAsync();
        TimelinePanes.Dispose();
        View.Dispose();
        Times.Dispose();
        DrawCatalog.Dispose();
        Visibility.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static Task Immediate(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private sealed class EmptyCatalog : EncDotNet.S100.Datasets.Pipelines.Catalog.IDatasetCatalog
    {
        public IReadOnlyList<EncDotNet.S100.Datasets.Pipelines.Catalog.LoadedDataset> Datasets => [];

        public event EventHandler<EncDotNet.S100.Datasets.Pipelines.Catalog.DatasetCatalogChangedEventArgs>? Changed { add { } remove { } }
    }

    /// <summary>Records the picks pick_features shows in the viewer.</summary>
    internal sealed class RecordingPresenter : IGeographicPickPresenter
    {
        public List<(IReadOnlyList<GeographicPickFeature> Features, MapViewId? Map)> Presented { get; } = [];

        public IReadOnlyList<PickHit> Present(double latitude, double longitude, IReadOnlyList<GeographicPickFeature> features, MapViewId? map)
        {
            Presented.Add((features, map));
            return [];
        }
    }
}
