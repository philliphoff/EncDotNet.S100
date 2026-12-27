using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Mcp;
using EncDotNet.S100.Mcp.Fleet;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The fleet and voyage tools (#2153): the Vessels panel's fleets, their routes and what lies ahead of them.</summary>
internal sealed class FleetMcpToolGroup : IViewerMcpToolGroup
{
    private readonly IFleetHost _host;

    public FleetMcpToolGroup(IFleetHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Fleet;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() => McpToolsets.AssignDefault(Toolset, FleetMcpTools.Create(_host));
}

/// <summary>
/// SoundCharts' fleets as the fleet tools read and change them:
/// <see cref="FleetState"/>, the voyages of <see cref="VoyageBindingService"/>
/// and the last checks of <see cref="VoyageRiskService"/>. All of them belong
/// to the UI thread, so everything runs there.
/// </summary>
internal sealed class ViewerFleetHost : IFleetHost
{
    private readonly VoyageBindingService _voyages;
    private readonly VoyageRiskService _risks;
    private readonly Func<AggregatedAisFeatureSource?> _ais;
    private readonly Func<Action, Task> _invoke;
    private readonly IFleetAlertService? _alerts;

    /// <summary>Creates the adapter.</summary>
    /// <param name="voyages">The fleet vessels' voyages.</param>
    /// <param name="risks">What lies ahead of them.</param>
    /// <param name="ais">The AIS source on the map, or <see langword="null"/> when AIS is off.</param>
    /// <param name="invoke">Runs an action on the UI thread.</param>
    /// <param name="alerts">Optional proactive fleet alert service.</param>
    public ViewerFleetHost(
        VoyageBindingService voyages,
        VoyageRiskService risks,
        Func<AggregatedAisFeatureSource?> ais,
        Func<Action, Task> invoke,
        IFleetAlertService? alerts = null)
    {
        ArgumentNullException.ThrowIfNull(voyages);
        ArgumentNullException.ThrowIfNull(risks);
        ArgumentNullException.ThrowIfNull(ais);
        ArgumentNullException.ThrowIfNull(invoke);
        _voyages = voyages;
        _risks = risks;
        _ais = ais;
        _invoke = invoke;
        _alerts = alerts;
    }

    private FleetState Fleets => _voyages.Fleets;

    /// <inheritdoc />
    public Task<FleetHostSnapshot> ReadAsync(CancellationToken ct = default) => OnUiThread(Read, ct);

    /// <inheritdoc />
    public Task<FleetDefinition> SaveFleetAsync(FleetChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        return OnUiThread(
            () =>
            {
                var fleet = change.Id is { } id && Fleets.Fleets.FirstOrDefault(f => f.Id == id) is { } existing
                    ? Fleets.UpdateFleet(id, change.Name, change.ShortLabel, FleetState.ColourOf(existing))
                    : Fleets.CreateFleet(change.Name, change.ShortLabel);
                return change.Vessels is { } vessels ? Fleets.SetVessels(fleet.Id, vessels) : fleet;
            },
            ct);
    }

    /// <inheritdoc />
    public Task<FleetDefinition> SaveVesselAsync(string fleetId, VesselProfile vessel, CancellationToken ct = default) =>
        OnUiThread(() => Fleets.AddOrUpdateVessel(fleetId, vessel), ct);

    /// <inheritdoc />
    public async Task<ToolResult<FleetVoyage?>> AssignVoyageAsync(VesselKey vessel, string? route, CancellationToken ct = default)
    {
        var error = await OnUiThread<ToolError?>(
            () =>
            {
                if (route is null)
                {
                    _voyages.Unassign(vessel);
                    return null;
                }

                if (_voyages.OpenRoutes.FirstOrDefault(r => r.Id == route) is not { } open)
                    return new RouteNotFound(route);
                if (open.Legs.Count == 0)
                    return new InvalidArgument("route", $"route '{route}' has no leg");
                _voyages.Assign(vessel, open);
                _voyages.EvaluateNow();
                return null;
            },
            ct).ConfigureAwait(false);
        if (error is not null)
            return ToolResult<FleetVoyage?>.Err(error);

        // The evaluation is published by a post of its own, so read the voyage after it.
        return ToolResult<FleetVoyage?>.Ok(await OnUiThread(
            () => _voyages.BindingOf(vessel) is { } binding ? Voyage(binding) : null, ct).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<FleetVesselRisk>> CheckRisksAsync(IReadOnlyList<VesselKey> vessels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(vessels);
        return OnUiThread<IReadOnlyList<FleetVesselRisk>>(() => [.. vessels.Select(Risk)], ct);
    }

    /// <inheritdoc />
    public Task<FleetAlertSnapshot> GetFleetAlertsAsync(CancellationToken ct = default) =>
        OnUiThread(() => _alerts?.Current ?? FleetAlertSnapshot.Empty, ct);

    /// <inheritdoc />
    public Task<ToolResult<FleetAlertAcknowledgeOutcome>> AcknowledgeFleetAlertAsync(string alertId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alertId);
        return OnUiThread(
            () =>
            {
                if (_alerts is null)
                    return ToolResult<FleetAlertAcknowledgeOutcome>.Err(new FleetAlertNotFound(alertId));
                var changed = _alerts.Acknowledge(alertId);
                var alert = _alerts.Current.Alerts.FirstOrDefault(a => string.Equals(a.AlertId, alertId, StringComparison.Ordinal));
                return alert is null
                    ? ToolResult<FleetAlertAcknowledgeOutcome>.Err(new FleetAlertNotFound(alertId))
                    : ToolResult<FleetAlertAcknowledgeOutcome>.Ok(new FleetAlertAcknowledgeOutcome(alert, changed));
            },
            ct);
    }

    private FleetHostSnapshot Read()
    {
        var ais = _ais();
        var now = Fleets.Time.GetUtcNow();
        var names = new Dictionary<uint, string>();
        foreach (var data in ais?.GetStaticVoyageData() ?? [])
        {
            if (!string.IsNullOrWhiteSpace(data.VesselName))
                names[data.Mmsi] = data.VesselName;
        }

        return new FleetHostSnapshot
        {
            Time = now,
            Sources = [.. (ais?.ProviderStatuses ?? []).Select(p => p.ProviderId)],
            Fleets = Fleets.GetSnapshots(ais?.Tracker, now),
            ReportedNames = names,
            Voyages = [.. _voyages.Bindings.Select(Voyage)],
            Alerts = _alerts?.Current ?? FleetAlertSnapshot.Empty,
        };
    }

    private FleetVoyage Voyage(VoyageBinding binding)
    {
        // A received route gets a new id each time it's opened.
        var route = _voyages.RouteOf(binding.Vessel);
        return new FleetVoyage(
            binding.Vessel,
            route?.Id ?? binding.RouteId,
            route?.Name ?? binding.RouteName,
            route is null ? null : _voyages.AssessmentOf(binding.Vessel));
    }

    private FleetVesselRisk Risk(VesselKey vessel)
    {
        if (_voyages.BindingOf(vessel) is null)
            return new FleetVesselRisk(vessel, FleetRiskState.NoVoyage);
        if (_voyages.AssessmentOf(vessel) is { Status: VoyageStatus.Arrived })
            return new FleetVesselRisk(vessel, FleetRiskState.Arrived);
        if (_risks.ErrorOf(vessel) is { } error)
            return new FleetVesselRisk(vessel, FleetRiskState.Failed) { Error = error };
        if (_risks.RiskOf(vessel) is not { } risk)
            return new FleetVesselRisk(vessel, FleetRiskState.NotChecked);
        return new FleetVesselRisk(vessel, FleetRiskState.Checked)
        {
            CheckedAt = risk.EvaluatedAt,
            Delta = risk.Delta,
            Start = StartsWithRoute(risk, _voyages.RouteOf(vessel)) ? FleetRiskStart.RouteStart : FleetRiskStart.Position,
        };
    }

    private static bool StartsWithRoute(VoyageRisk risk, Route? route)
    {
        var plan = risk.Delta.CurrentReport.Plan;
        return route is { Waypoints.Count: > 0 }
            && plan is { FirstLegIndex: 0, Legs.Count: > 0 }
            && plan.Legs[0].Points[0] == route.Waypoints[0].Position;
    }

    private async Task<T> OnUiThread<T>(Func<T> read, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        T? result = default;
        await _invoke(() => result = read()).ConfigureAwait(false);
        return result!;
    }
}
