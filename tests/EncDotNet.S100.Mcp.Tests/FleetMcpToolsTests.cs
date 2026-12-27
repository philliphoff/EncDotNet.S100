using System.Net;
using System.Text.Json;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Fleet;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using ModelContextProtocol.Protocol;

namespace EncDotNet.S100.Mcp.Tests;

/// <summary>The fleet and voyage tools (#2153) over MCP: arguments in, JSON out.</summary>
public class FleetMcpToolsTests
{
    [Fact]
    public async Task A_fleet_round_trips_from_nested_vessel_arguments_to_its_status()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(FleetMcpTools.Create(new Host()));
        await using var client = await McpTestClient.ConnectAsync(server, ct);

        var saved = await client.CallToolAsync("upsert_fleet", new Dictionary<string, object?>
        {
            ["name"] = "Pacific",
            ["vessels"] = new object[] { new { imo = "9074729", name = "MV AURORA", draftMetres = 7.5 }, new { mmsi = 235000001 } },
        }, cancellationToken: ct);
        var status = await client.CallToolAsync("get_fleet_status", cancellationToken: ct);
        var risks = await client.CallToolAsync("check_fleet_risks", new Dictionary<string, object?> { ["vessel"] = "MV AURORA" }, cancellationToken: ct);

        Assert.False(saved.IsError, Text(saved));
        using (var json = JsonDocument.Parse(Text(saved)))
        {
            Assert.True(json.RootElement.GetProperty("created").GetBoolean());
            Assert.Equal(7.5, json.RootElement.GetProperty("fleet").GetProperty("vessels")[0].GetProperty("draftMetres").GetDouble());
        }

        Assert.False(status.IsError, Text(status));
        using (var json = JsonDocument.Parse(Text(status)))
            Assert.Equal(2, json.RootElement.GetProperty("fleets")[0].GetProperty("unheard").GetInt32());
        Assert.False(risks.IsError, Text(risks));
        using (var json = JsonDocument.Parse(Text(risks)))
            Assert.Equal("no_voyage", json.RootElement.GetProperty("vessels")[0].GetProperty("state").GetString());
    }

    [Theory]
    [InlineData(9074729)]
    [InlineData("9074729")]
    public async Task An_imo_number_is_taken_as_it_is_returned_or_as_text(object imo)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(FleetMcpTools.Create(new Host()));
        await using var client = await McpTestClient.ConnectAsync(server, ct);

        var saved = await client.CallToolAsync("upsert_fleet", new Dictionary<string, object?>
        {
            ["name"] = "Pacific",
            ["vessels"] = new object[] { new { imo } },
        }, cancellationToken: ct);

        Assert.False(saved.IsError, Text(saved));
        using var json = JsonDocument.Parse(Text(saved));
        Assert.Equal(9074729, json.RootElement.GetProperty("fleet").GetProperty("vessels")[0].GetProperty("imo").GetInt32());
    }

    [Fact]
    public async Task An_unknown_fleet_or_vessel_is_an_error_with_its_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(FleetMcpTools.Create(new Host()));
        await using var client = await McpTestClient.ConnectAsync(server, ct);

        var fleet = await client.CallToolAsync("get_fleet_status", new Dictionary<string, object?> { ["fleetId"] = "nope" }, cancellationToken: ct);
        var vessel = await client.CallToolAsync("assign_voyage", new Dictionary<string, object?> { ["vessel"] = "nope", ["route"] = "r" }, cancellationToken: ct);

        Assert.True(fleet.IsError);
        Assert.Contains("fleet_not_found", Text(fleet), StringComparison.Ordinal);
        Assert.True(vessel.IsError);
        Assert.Contains("fleet_vessel_not_found", Text(vessel), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_changes_only_the_reading_tools_are_served()
    {
        var names = FleetMcpTools.Create(new Host(), allowChanges: false).Select(t => t.ProtocolTool.Name);

        Assert.Equal(["list_fleets", "get_fleet_status", "get_voyage_status", "check_fleet_risks", "get_fleet_alerts"], names);
    }

    [Fact]
    public async Task Fleet_alerts_round_trip_and_acknowledge_over_mcp()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = new Host();
        await using var server = await StartAsync(FleetMcpTools.Create(host));
        await using var client = await McpTestClient.ConnectAsync(server, ct);

        await client.CallToolAsync("upsert_fleet", new Dictionary<string, object?>
        {
            ["name"] = "Pacific",
            ["vessels"] = new object[] { new { imo = 9074729, name = "MV AURORA" } },
        }, cancellationToken: ct);
        host.SetAlert(new FleetAlert
        {
            AlertId = "imo:9074729:VoyageDiverted:r1",
            VesselKey = VesselKey.ForImo(new ImoNumber(9074729)),
            VesselName = "MV AURORA",
            FleetIds = ["fleet-1"],
            Kind = FleetAlertKind.VoyageDiverted,
            Severity = FleetAlertSeverity.Critical,
            State = FleetAlertState.New,
            Title = "Voyage diverted",
            Summary = "MV AURORA diverted",
            RaisedAt = DateTimeOffset.UnixEpoch,
            UpdatedAt = DateTimeOffset.UnixEpoch,
        });

        var alerts = await client.CallToolAsync("get_fleet_alerts", new Dictionary<string, object?> { ["unacknowledgedOnly"] = true }, cancellationToken: ct);
        Assert.False(alerts.IsError, Text(alerts));
        using (var json = JsonDocument.Parse(Text(alerts)))
        {
            Assert.Equal(1, json.RootElement.GetProperty("unacknowledgedCount").GetInt32());
            Assert.Equal("voyage_diverted", json.RootElement.GetProperty("alerts")[0].GetProperty("kind").GetString());
        }

        var ack = await client.CallToolAsync("acknowledge_fleet_alert", new Dictionary<string, object?> { ["alertId"] = "imo:9074729:VoyageDiverted:r1" }, cancellationToken: ct);
        Assert.False(ack.IsError, Text(ack));
        using (var json = JsonDocument.Parse(Text(ack)))
        {
            Assert.True(json.RootElement.GetProperty("acknowledged").GetBoolean());
            Assert.Equal("acknowledged", json.RootElement.GetProperty("alert").GetProperty("state").GetString());
        }

        var missing = await client.CallToolAsync("acknowledge_fleet_alert", new Dictionary<string, object?> { ["alertId"] = "nope" }, cancellationToken: ct);
        Assert.True(missing.IsError);
        Assert.Contains("fleet_alert_not_found", Text(missing), StringComparison.Ordinal);
    }

    private static async Task<S100McpServer> StartAsync(IReadOnlyList<ModelContextProtocol.Server.McpServerTool> tools)
    {
        var server = new S100McpServer(McpTestHelpers.NewCatalog(), new S100McpServerOptions
        {
            BindAddress = IPAddress.Loopback,
            Port = 0,
            AdditionalTools = tools,
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        return server;
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(b => b.Text));

    private sealed class Host : IFleetHost
    {
        private readonly FleetMonitor _monitor = new(new InMemoryVesselLastKnownStore());
        private readonly TargetTracker _tracker = new();
        private FleetAlertSnapshot _alerts = FleetAlertSnapshot.Empty;

        public void SetAlert(FleetAlert alert) => _alerts = new FleetAlertSnapshot([alert], DateTimeOffset.UnixEpoch);

        public Task<FleetHostSnapshot> ReadAsync(CancellationToken ct = default) => Task.FromResult(new FleetHostSnapshot
        {
            Time = DateTimeOffset.UnixEpoch,
            Fleets = _monitor.Evaluate(_tracker, DateTimeOffset.UnixEpoch),
            Alerts = _alerts,
        });

        public Task<FleetDefinition> SaveFleetAsync(FleetChange change, CancellationToken ct = default)
        {
            var fleet = new FleetDefinition { Id = change.Id ?? "fleet-1", Name = change.Name, ShortLabel = change.ShortLabel, Vessels = change.Vessels ?? [] };
            _monitor.AddOrUpdateFleet(fleet);
            return Task.FromResult(fleet);
        }

        public Task<FleetDefinition> SaveVesselAsync(string fleetId, VesselProfile vessel, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ToolResult<FleetVoyage?>> AssignVoyageAsync(VesselKey vessel, string? route, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FleetVesselRisk>> CheckRisksAsync(IReadOnlyList<VesselKey> vessels, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<FleetVesselRisk>>([.. vessels.Select(v => new FleetVesselRisk(v, FleetRiskState.NoVoyage))]);

        public Task<FleetAlertSnapshot> GetFleetAlertsAsync(CancellationToken ct = default) =>
            Task.FromResult(_alerts);

        public Task<ToolResult<FleetAlertAcknowledgeOutcome>> AcknowledgeFleetAlertAsync(string alertId, CancellationToken ct = default)
        {
            var existing = _alerts.Alerts.FirstOrDefault(a => a.AlertId == alertId);
            if (existing is null)
                return Task.FromResult(ToolResult<FleetAlertAcknowledgeOutcome>.Err(new FleetAlertNotFound(alertId)));
            var updated = new FleetAlert
            {
                AlertId = existing.AlertId,
                VesselKey = existing.VesselKey,
                VesselName = existing.VesselName,
                FleetIds = existing.FleetIds,
                Kind = existing.Kind,
                SubjectKey = existing.SubjectKey,
                Severity = existing.Severity,
                State = FleetAlertState.Acknowledged,
                Title = existing.Title,
                Summary = existing.Summary,
                RaisedAt = existing.RaisedAt,
                UpdatedAt = DateTimeOffset.UnixEpoch,
                AcknowledgedAt = DateTimeOffset.UnixEpoch,
            };
            _alerts = new FleetAlertSnapshot([.. _alerts.Alerts.Select(a => a.AlertId == alertId ? updated : a)], DateTimeOffset.UnixEpoch);
            return Task.FromResult(ToolResult<FleetAlertAcknowledgeOutcome>.Ok(new FleetAlertAcknowledgeOutcome(updated, existing.State != FleetAlertState.Acknowledged)));
        }
    }
}
