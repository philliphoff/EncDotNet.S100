using System.ComponentModel;
using EncDotNet.S100.Mcp.Tools.Fleet;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Mcp.Fleet;

/// <summary>
/// The fleet and voyage tools a host registers (#2153, #2223): <c>list_fleets</c>,
/// <c>upsert_fleet</c>, <c>add_fleet_vessel</c>, <c>get_fleet_status</c>,
/// <c>assign_voyage</c>, <c>get_voyage_status</c>, <c>check_fleet_risks</c>,
/// <c>get_fleet_alerts</c> and <c>acknowledge_fleet_alert</c>, the same in
/// SoundCharts and <c>s100 mcp serve</c>.
/// </summary>
public static class FleetMcpTools
{
    /// <summary>Creates the fleet tools.</summary>
    /// <param name="host">The host's fleets.</param>
    /// <param name="allowChanges">Whether to include the tools that change fleets, acknowledge alerts, and read route files.</param>
    /// <returns>The tools, in the <c>fleet</c> toolset.</returns>
    public static IReadOnlyList<McpServerTool> Create(IFleetHost host, bool allowChanges = true)
    {
        ArgumentNullException.ThrowIfNull(host);
        var tools = new List<McpServerTool>
        {
            Create(new ListFleetsTool(host)),
            Create(new GetFleetStatusTool(host)),
            Create(new GetVoyageStatusTool(host)),
            Create(new CheckFleetRisksTool(host)),
            Create(new GetFleetAlertsTool(host)),
        };
        if (allowChanges)
        {
            tools.Add(Create(new UpsertFleetTool(host)));
            tools.Add(Create(new AddFleetVesselTool(host)));
            tools.Add(Create(new AssignVoyageTool(host)));
            tools.Add(Create(new AcknowledgeFleetAlertTool(host)));
        }

        return McpToolsets.Assign(McpToolsets.Fleet, tools);
    }

    /// <summary>Creates <c>list_fleets</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(ListFleetsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (CancellationToken ct = default) => McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(ct));
        return Tool(del, ListFleetsTool.Name,
            "Lists the fleets and their vessels' profiles: each fleet's id and name, and each vessel's key, name, IMO number, "
            + "MMSI, dimensions, draft, clearances and weather limits. Use get_fleet_status for where they are. Read-only.");
    }

    /// <summary>Creates <c>upsert_fleet</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(UpsertFleetTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The fleet to change; omit to create one.")] string? fleetId = null,
            [Description("The fleet's name. Needed for a new fleet.")] string? name = null,
            [Description("A short label for the map; empty for one made from the name.")] string? shortLabel = null,
            [Description("All the fleet's vessels: those left out are removed. Omit to leave them as they are.")] FleetVesselArgument[]? vessels = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(fleetId, name, shortLabel, vessels, ct));
        return Tool(del, UpsertFleetTool.Name,
            "Creates a fleet, or changes the one with fleetId. vessels replaces the whole list; use add_fleet_vessel to add or "
            + "change one. Each vessel needs an IMO number, an MMSI or both. SoundCharts saves the fleet; s100 mcp serve keeps it "
            + "for the session. Returns the fleet.");
    }

    /// <summary>Creates <c>add_fleet_vessel</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(AddFleetVesselTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The fleet's id, from list_fleets or upsert_fleet.")] string fleetId,
            [Description("The vessel. Give imo, mmsi or both; values left out keep what the vessel already has.")] FleetVesselArgument vessel,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(fleetId, vessel, ct));
        return Tool(del, AddFleetVesselTool.Name,
            "Adds a vessel to a fleet, or changes the one with the same IMO number or MMSI. Its draft, clearances and weather "
            + "limits are used by check_fleet_risks where its route has none. Returns the vessel and its key.");
    }

    /// <summary>Creates <c>get_fleet_status</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(GetFleetStatusTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("One fleet's id; omit for every fleet.")] string? fleetId = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(fleetId, ct));
        return Tool(del, GetFleetStatusTool.Name,
            "Reports every fleet vessel's AIS status, heard or not: presence (live, stale, silent, unheard), the last known "
            + "position, speed and course and when, whether its MMSI is known or changed, the draught it reports against its "
            + "profile's, and flags for what needs attention. sources lists the AIS sources listened to; it's empty when AIS is "
            + "off in SoundCharts or s100 mcp serve was started without --fleet-source. Read-only.");
    }

    /// <summary>Creates <c>assign_voyage</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(AssignVoyageTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The fleet vessel: its key, IMO number, MMSI or name.")] string vessel,
            [Description("The route. In SoundCharts an open route's id, from list_routes; in s100 mcp serve the path of an RTZ or S-421 file.")] string? route = null,
            [Description("True to take the vessel off its route instead.")] bool? clear = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(vessel, route, clear, ct));
        return Tool(del, AssignVoyageTool.Name,
            "Puts a fleet vessel on a route, in place of the one it was on, so get_voyage_status follows it and "
            + "check_fleet_risks checks what lies ahead. The vessel must be in a fleet. Returns the voyage.");
    }

    /// <summary>Creates <c>get_voyage_status</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(GetVoyageStatusTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("One fleet's id; omit for every fleet.")] string? fleetId = null,
            [Description("One vessel: its key, IMO number, MMSI or name; omit for all of them.")] string? vessel = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(fleetId, vessel, ct));
        return Tool(del, GetVoyageStatusTool.Name,
            "Reports where fleet vessels are on their routes: status (before_start, on_track, off_track, diverted, arrived, "
            + "signal_lost, not_followed), leg, distance off the track, distance to go, ETA and how far behind the plan. "
            + "notOnARoute lists the others. Read-only.");
    }

    /// <summary>Creates <c>check_fleet_risks</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(CheckFleetRisksTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("One fleet's id; omit for every fleet.")] string? fleetId = null,
            [Description("One vessel: its key, IMO number, MMSI or name; omit for all of them.")] string? vessel = null,
            [Description("True to list info findings too; default false.")] bool? includeInfo = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(fleetId, vessel, includeInfo, ct));
        return Tool(del, CheckFleetRisksTool.Name,
            "Reports what lies ahead of fleet vessels on the rest of their routes, from where they are and at the times they'll "
            + "get there: restricted and protected areas, S-124 warnings, under-keel clearance and weather from the loaded "
            + "datasets. Findings have check_route's codes; changes says what is new, worse or gone. s100 mcp serve checks when "
            + "called and compares with the call before. SoundCharts checks by itself every 10 minutes and when data changes, so "
            + "this returns its last result, compared with when the findings were last reviewed. Land and charted dangers aren't "
            + "checked: use check_route for those. Not for navigation.");
    }

    /// <summary>Creates <c>get_fleet_alerts</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(GetFleetAlertsTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("One fleet's id; omit for every fleet.")] string? fleetId = null,
            [Description("One vessel: its key, IMO number, MMSI or name; omit for all of them.")] string? vessel = null,
            [Description("True to return only unacknowledged ('new') alerts; default false.")] bool? unacknowledgedOnly = null,
            [Description("Minimum severity: 'info', 'warning' or 'critical'. Omit for all severities.")] string? minSeverity = null,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(fleetId, vessel, unacknowledgedOnly, minSeverity, ct));
        return Tool(del, GetFleetAlertsTool.Name,
            "Lists active proactive fleet and voyage alerts, worst severity first then newest first: voyage diversions, off-track "
            + "deviations, signal loss, new or worsened passage risks, MMSI re-bindings, and any enabled opt-in triggers. Each "
            + "alert carries an alertId for acknowledge_fleet_alert. Read-only.");
    }

    /// <summary>Creates <c>acknowledge_fleet_alert</c>.</summary>
    /// <param name="inner">The tool.</param>
    public static McpServerTool Create(AcknowledgeFleetAlertTool inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        var del = (
            [Description("The alert's id, from get_fleet_alerts.")] string alertId,
            CancellationToken ct = default) =>
            McpToolDispatch.DispatchAsync(() => inner.InvokeAsync(alertId, ct));
        return Tool(del, AcknowledgeFleetAlertTool.Name,
            "Acknowledges an active fleet or voyage alert so it stops appearing as unacknowledged unless the underlying condition "
            + "escalates. Returns the alert and whether its state changed.");
    }

    private static McpServerTool Tool(Delegate del, string name, string description) =>
        McpServerTool.Create(del, new McpServerToolCreateOptions
        {
            Name = name,
            Description = description,
            SerializerOptions = McpJson.Options,
        });
}
