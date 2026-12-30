using EncDotNet.S100.Mcp;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Liveness;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The viewer's own state: the Timeline (<c>get_timeline_state</c>,
/// <c>set_view_time</c>, <c>step_time</c>, <c>set_time_link</c>, <c>set_timeline_view</c>), dataset
/// state, selection and validation groups, notifications, and own ship (<c>get_own_ship</c>,
/// <c>set_own_ship</c>, <c>show_own_ship</c>, <c>helm_vessel</c>, <c>release_vessel</c>), and whether
/// the situation is happening now (<c>get_live_status</c>).</summary>
internal sealed class ViewerStateMcpToolGroup : IViewerMcpToolGroup
{
    private readonly IViewerTimelineController _timeline;
    private readonly IViewerDatasetStateController _datasetState;
    private readonly IViewerNotificationController _notifications;
    private readonly OwnShipMcpServices _ownShip;
    private readonly LiveStatusService _liveStatus;

    public ViewerStateMcpToolGroup(
        IViewerTimelineController timeline,
        IViewerDatasetStateController datasetState,
        IViewerNotificationController notifications,
        OwnShipMcpServices ownShip,
        LiveStatusService liveStatus)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(datasetState);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(ownShip);
        ArgumentNullException.ThrowIfNull(liveStatus);

        _timeline = timeline;
        _datasetState = datasetState;
        _notifications = notifications;
        _ownShip = ownShip;
        _liveStatus = liveStatus;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Map;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() => McpToolsets.AssignDefault(Toolset, CreateGroupTools());

    private IEnumerable<McpServerTool> CreateGroupTools()
    {
        yield return ViewerStateMcpAdapters.Create(new GetTimelineStateTool(_timeline));
        yield return ViewerStateMcpAdapters.Create(new SetViewTimeTool(_timeline));
        yield return ViewerStateMcpAdapters.Create(new StepTimeTool(_timeline));
        yield return ViewerStateMcpAdapters.Create(new SetTimeLinkTool(_timeline));
        yield return ViewerStateMcpAdapters.Create(new SetTimelineViewTool(_timeline));
        yield return ViewerStateMcpAdapters.Create(new SetDatasetStateTool(_datasetState));
        yield return ViewerStateMcpAdapters.Create(new SelectDatasetTool(_datasetState));
        yield return ViewerStateMcpAdapters.Create(new GetValidationGroupsTool(_datasetState));
        yield return ViewerStateMcpAdapters.Create(new ListNotificationsTool(_notifications));
        yield return ViewerStateMcpAdapters.Create(new DismissNotificationTool(_notifications));
        yield return new GetLiveStatusTool(_liveStatus).ToServerTool();
        yield return OwnShipMcpAdapters.Create(new GetOwnShipTool(_ownShip));
        yield return OwnShipMcpAdapters.Create(new SetOwnShipTool(_ownShip));
        yield return OwnShipMcpAdapters.Create(new ShowOwnShipTool(_ownShip));
        yield return OwnShipMcpAdapters.Create(new HelmVesselTool(_ownShip));
        yield return OwnShipMcpAdapters.Create(new ReleaseVesselTool(_ownShip));
    }
}
