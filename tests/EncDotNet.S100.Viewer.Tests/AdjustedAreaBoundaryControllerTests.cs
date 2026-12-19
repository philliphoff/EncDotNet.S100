using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Renderers.Mapsui.Avalonia;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Depth;
using Mapsui;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The adjusted-area edge's lifetime on a map that closes.</summary>
public sealed class AdjustedAreaBoundaryControllerTests
{
    [AvaloniaFact]
    public void Closing_the_map_removes_the_edge_before_the_host_is_disposed()
    {
        var map = new Map();
        using var owner = new DatasetProcessorOwner();
        var host = CreateHost(map, owner);
        var controller = Create(host, UiThread.RunOrPost);
        Assert.Contains(map.Layers, layer => layer.Name == AdjustedAreaBoundaryController.LayerName);

        // As MapView.Dispose does: the controller, then its host.
        controller.Dispose();
        Assert.DoesNotContain(map.Layers, layer => layer.Name == AdjustedAreaBoundaryController.LayerName);
        host.Dispose();

        // Work left on the dispatcher would reach the disposed session and throw.
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void A_layer_still_waiting_to_be_added_is_not_added_once_disposed()
    {
        var map = new Map();
        using var owner = new DatasetProcessorOwner();
        using var host = CreateHost(map, owner);
        var pending = new Queue<Action>();
        var controller = Create(host, pending.Enqueue);

        controller.Dispose();
        while (pending.TryDequeue(out var action))
            action();

        Assert.DoesNotContain(map.Layers, layer => layer.Name == AdjustedAreaBoundaryController.LayerName);
    }

    private static MapsuiMapHost CreateHost(Map map, DatasetProcessorOwner owner) => new(
        new CaptureSynchronizedMapControl { Map = map },
        owner,
        new MapsuiDatasetRenderer(new ProjNetCrsTransformFactory()),
        new InteroperabilityAuthorityProvider(new InteroperabilityAuthority()),
        planner: null);

    private static AdjustedAreaBoundaryController Create(MapsuiMapHost host, Action<Action> marshal)
    {
        var time = TestTime.PinnedAt(ChartWaterLevelAdjustmentServiceTests.T0);
        var state = new ChartWaterLevelAdjustmentService(
            new ChartWaterLevelAdjustmentServiceTests.Settings(),
            time.Times,
            new ChartWaterLevelAdjustmentServiceTests.Catalog());
        return new AdjustedAreaBoundaryController(host, state, new MapViewsTests.FakeMapView("map-1").Id, marshal, () => null);
    }
}
