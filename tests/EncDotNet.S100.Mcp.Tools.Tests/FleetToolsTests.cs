using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Mcp.Tools.Tests;

/// <summary>The fleet and voyage tools (#2153) over the <c>Tracking.Fleet</c> types.</summary>
public class FleetToolsTests
{
    private static readonly VesselKey Aurora = VesselKey.ForImo(new ImoNumber(9074729));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Upsert_fleet_creates_a_fleet_then_changes_only_what_is_given()
    {
        var host = new FakeFleetHost();
        var tool = new UpsertFleetTool(host);

        var created = Value(await tool.InvokeAsync(null, "Pacific", "PAC", [new() { Imo = 9074729, Name = "MV AURORA", DraftMetres = 7 }], Ct));
        var renamed = Value(await tool.InvokeAsync(created.Fleet.Id, "Pacific Tankers", null, null, Ct));

        Assert.True(created.Created);
        Assert.False(renamed.Created);
        Assert.Equal(("Pacific Tankers", "PAC"), (renamed.Fleet.Name, renamed.Fleet.ShortLabel));
        var vessel = Assert.Single(renamed.Fleet.Vessels);
        Assert.Equal((Aurora.Value, 9074729, 7.0), (vessel.Key, vessel.Imo, vessel.DraftMetres));
    }

    [Fact]
    public async Task Upsert_fleet_refuses_a_nameless_or_unknown_fleet_and_the_same_vessel_twice()
    {
        var tool = new UpsertFleetTool(new FakeFleetHost());

        Assert.Equal("invalid_argument", Error(await tool.InvokeAsync(null, " ", null, null, Ct)).Code);
        Assert.Equal("fleet_not_found", Error(await tool.InvokeAsync("nope", "A", null, null, Ct)).Code);
        Assert.Equal("invalid_argument", Error(await tool.InvokeAsync(null, "A", null, [new() { Mmsi = 5 }, new() { Mmsi = 5 }], Ct)).Code);
    }

    [Fact]
    public async Task Add_fleet_vessel_keeps_the_key_and_values_of_a_vessel_it_changes()
    {
        var host = await WithAurora();
        var id = host.Fleets[0].Id;
        var tool = new AddFleetVesselTool(host);

        var changed = Value(await tool.InvokeAsync(id, new() { Imo = 9074729, MaxWindKnots = 30 }, Ct));
        var added = Value(await tool.InvokeAsync(id, new() { Mmsi = 235000001 }, Ct));

        Assert.False(changed.Added);
        Assert.Equal(("MV AURORA", 7.0, 30.0, 366100100u), (changed.Vessel.Name, changed.Vessel.DraftMetres, changed.Vessel.MaxWindKnots, changed.Vessel.Mmsi));
        Assert.True(added.Added);
        Assert.Equal("mmsi:235000001", added.Vessel.Key);

        // An IMO number learned later doesn't change the key a voyage is kept by.
        var identified = Value(await tool.InvokeAsync(id, new() { Imo = 9168831, Mmsi = 235000001 }, Ct));
        Assert.Equal(("mmsi:235000001", 9168831, false), (identified.Vessel.Key, identified.Vessel.Imo, identified.Added));
    }

    [Theory]
    [InlineData(9074720, null, null, "imo")]
    [InlineData(null, null, null, "imo")]
    [InlineData(null, 1_000_000_000u, null, "mmsi")]
    [InlineData(null, 5u, -1.0, "draftMetres")]
    [InlineData(null, 5u, double.NaN, "draftMetres")]
    public async Task Add_fleet_vessel_names_the_value_that_is_wrong(int? imo, uint? mmsi, double? draft, string argument)
    {
        var host = await WithAurora();

        var error = Error(await new AddFleetVesselTool(host).InvokeAsync(host.Fleets[0].Id, new() { Imo = imo, Mmsi = mmsi, DraftMetres = draft }, Ct));

        Assert.Equal(argument, Assert.IsType<InvalidArgument>(error).Parameter);
    }

    [Fact]
    public async Task Get_fleet_status_reports_vessels_that_were_never_heard()
    {
        var host = await WithAurora();

        var result = Value(await new GetFleetStatusTool(host).InvokeAsync(null, Ct));

        Assert.Empty(result.Sources);
        var fleet = Assert.Single(result.Fleets);
        Assert.Equal((0, 1), (fleet.Live, fleet.Unheard));
        var vessel = Assert.Single(fleet.Vessels);
        Assert.Equal(("unheard", 366100100u), (vessel.Presence, vessel.Mmsi));
        Assert.Null(vessel.Position);
        Assert.Contains("unheard", vessel.Flags);
        Assert.Equal("fleet_not_found", Error(await new GetFleetStatusTool(host).InvokeAsync("nope", Ct)).Code);
    }

    [Theory]
    [InlineData("imo:9074729")]
    [InlineData("9074729")]
    [InlineData("366100100")]
    [InlineData("mv aurora")]
    public async Task Assign_voyage_finds_the_vessel_by_key_number_or_name(string vessel)
    {
        var host = await WithAurora();

        var result = Value(await new AssignVoyageTool(host).InvokeAsync(vessel, "route-1", null, Ct));

        Assert.Equal((Aurora.Value, "route-1", "not_followed"), (result.Vessel, result.Voyage!.RouteId, result.Voyage.Status));
        Assert.Null(Value(await new AssignVoyageTool(host).InvokeAsync(vessel, null, true, Ct)).Voyage);
        Assert.Empty(host.Voyages);
    }

    [Fact]
    public async Task Assign_voyage_needs_a_route_or_clear_and_a_fleet_vessel()
    {
        var host = await WithAurora();
        var tool = new AssignVoyageTool(host);

        Assert.Equal("invalid_argument", Error(await tool.InvokeAsync("9074729", null, null, Ct)).Code);
        Assert.Equal("invalid_argument", Error(await tool.InvokeAsync("9074729", "route-1", true, Ct)).Code);
        Assert.Equal("fleet_vessel_not_found", Error(await tool.InvokeAsync("BLACK PEARL", "route-1", null, Ct)).Code);
    }

    [Fact]
    public async Task Get_voyage_status_names_the_vessels_without_a_route()
    {
        var host = await WithAurora();
        await new AddFleetVesselTool(host).InvokeAsync(host.Fleets[0].Id, new() { Mmsi = 5 }, Ct);
        await new AssignVoyageTool(host).InvokeAsync("9074729", "route-1", null, Ct);

        var result = Value(await new GetVoyageStatusTool(host).InvokeAsync(null, null, Ct));

        Assert.Equal("MV AURORA", Assert.Single(result.Voyages).VesselName);
        Assert.Equal(["mmsi:5"], result.NotOnARoute);
    }

    [Fact]
    public async Task Check_fleet_risks_says_why_a_vessel_was_not_checked()
    {
        var host = await WithAurora();

        var result = Value(await new CheckFleetRisksTool(host).InvokeAsync(null, null, null, Ct));

        var vessel = Assert.Single(result.Vessels);
        Assert.Equal("no_voyage", vessel.State);
        Assert.Null(vessel.Verdict);
        Assert.NotEmpty(result.Disclaimer);
    }

    [Fact]
    public async Task Get_fleet_alerts_and_acknowledge_fleet_alert_filter_and_update_status_counts()
    {
        var host = await WithAurora();
        var fleetId = host.Fleets[0].Id;
        await new AddFleetVesselTool(host).InvokeAsync(fleetId, new() { Mmsi = 5, Name = "HARBOUR HAWK" }, Ct);

        host.SetAlerts(
            new FleetAlert
            {
                AlertId = "imo:9074729:VoyageDiverted:r1",
                VesselKey = Aurora,
                VesselName = "MV AURORA",
                FleetIds = [fleetId],
                Kind = FleetAlertKind.VoyageDiverted,
                Severity = FleetAlertSeverity.Critical,
                State = FleetAlertState.New,
                Title = "Voyage diverted",
                Summary = "MV AURORA diverted",
                RaisedAt = DateTimeOffset.UnixEpoch,
                UpdatedAt = DateTimeOffset.UnixEpoch,
            },
            new FleetAlert
            {
                AlertId = "mmsi:5:VoyageOffTrack:r2",
                VesselKey = VesselKey.ForMmsi(5),
                VesselName = "HARBOUR HAWK",
                FleetIds = [fleetId],
                Kind = FleetAlertKind.VoyageOffTrack,
                Severity = FleetAlertSeverity.Warning,
                State = FleetAlertState.New,
                Title = "Voyage off track",
                Summary = "HARBOUR HAWK off track",
                RaisedAt = DateTimeOffset.UnixEpoch,
                UpdatedAt = DateTimeOffset.UnixEpoch,
            });

        var status = Value(await new GetFleetStatusTool(host).InvokeAsync(fleetId, Ct));
        Assert.Equal((2, 2), (status.Fleets[0].ActiveAlertCount, status.Fleets[0].UnacknowledgedAlertCount));
        Assert.Equal((1, 1), (status.Fleets[0].Vessels[0].ActiveAlertCount, status.Fleets[0].Vessels[0].UnacknowledgedAlertCount));

        var criticalOnly = Value(await new GetFleetAlertsTool(host).InvokeAsync(fleetId, null, unacknowledgedOnly: true, minSeverity: "critical", Ct));
        var alert = Assert.Single(criticalOnly.Alerts);
        Assert.Equal(("voyage_diverted", "critical", "new"), (alert.Kind, alert.Severity, alert.State));
        Assert.Equal("critical", criticalOnly.WorstUnacknowledgedSeverity);

        Assert.Equal("invalid_argument", Error(await new GetFleetAlertsTool(host).InvokeAsync(null, null, null, "urgent", Ct)).Code);
        Assert.Equal("fleet_not_found", Error(await new GetFleetAlertsTool(host).InvokeAsync("nope", null, null, null, Ct)).Code);

        var ack = Value(await new AcknowledgeFleetAlertTool(host).InvokeAsync(alert.AlertId, Ct));
        Assert.True(ack.Acknowledged);
        Assert.Equal("acknowledged", ack.Alert.State);

        var ackAgain = Value(await new AcknowledgeFleetAlertTool(host).InvokeAsync(alert.AlertId, Ct));
        Assert.False(ackAgain.Acknowledged);

        var unack = Value(await new GetFleetAlertsTool(host).InvokeAsync(null, null, unacknowledgedOnly: true, minSeverity: null, Ct));
        Assert.Single(unack.Alerts);
        Assert.Equal("warning", unack.WorstUnacknowledgedSeverity);

        Assert.Equal("fleet_alert_not_found", Error(await new AcknowledgeFleetAlertTool(host).InvokeAsync("missing", Ct)).Code);
        Assert.Equal("invalid_argument", Error(await new AcknowledgeFleetAlertTool(host).InvokeAsync(" ", Ct)).Code);
    }

    private static async Task<FakeFleetHost> WithAurora()
    {
        var host = new FakeFleetHost();
        Value(await new UpsertFleetTool(host).InvokeAsync(
            null, "Pacific", null, [new() { Imo = 9074729, Mmsi = 366100100, Name = "MV AURORA", DraftMetres = 7 }], Ct));
        return host;
    }

    private static T Value<T>(ToolResult<T> result)
        where T : class
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error?.Message : null);
        return value!;
    }

    private static ToolError Error<T>(ToolResult<T> result)
    {
        Assert.True(result.TryGetError(out var error));
        return error!;
    }

    private sealed class FakeFleetHost : IFleetHost
    {
        private readonly FleetMonitor _monitor = new(new InMemoryVesselLastKnownStore());
        private readonly TargetTracker _tracker = new();

        public IReadOnlyList<FleetDefinition> Fleets => _monitor.GetFleets();

        public Dictionary<VesselKey, FleetVoyage> Voyages { get; } = [];

        public FleetAlertSnapshot Alerts { get; private set; } = FleetAlertSnapshot.Empty;

        public void SetAlerts(params FleetAlert[] alerts) =>
            Alerts = new FleetAlertSnapshot(alerts, DateTimeOffset.UnixEpoch);

        public Task<FleetHostSnapshot> ReadAsync(CancellationToken ct = default) => Task.FromResult(new FleetHostSnapshot
        {
            Time = DateTimeOffset.UnixEpoch,
            Fleets = _monitor.Evaluate(_tracker, DateTimeOffset.UnixEpoch),
            Voyages = [.. Voyages.Values],
            Alerts = Alerts,
        });

        public Task<FleetDefinition> SaveFleetAsync(FleetChange change, CancellationToken ct = default)
        {
            var fleet = new FleetDefinition
            {
                Id = change.Id ?? $"fleet-{Fleets.Count + 1}",
                Name = change.Name,
                ShortLabel = change.ShortLabel,
                Vessels = change.Vessels ?? Fleets.FirstOrDefault(f => f.Id == change.Id)?.Vessels ?? [],
            };
            _monitor.AddOrUpdateFleet(fleet);
            return Task.FromResult(fleet);
        }

        public Task<FleetDefinition> SaveVesselAsync(string fleetId, VesselProfile vessel, CancellationToken ct = default)
        {
            var fleet = Fleets.Single(f => f.Id == fleetId);
            return SaveFleetAsync(new FleetChange(fleet.Id, fleet.Name, fleet.ShortLabel, [.. fleet.Vessels.Where(v => v.Key != vessel.Key), vessel]), ct);
        }

        public Task<ToolResult<FleetVoyage?>> AssignVoyageAsync(VesselKey vessel, string? route, CancellationToken ct = default)
        {
            Voyages.Remove(vessel);
            if (route is not null)
                Voyages[vessel] = new FleetVoyage(vessel, route, null, Assessment: null);
            return Task.FromResult(ToolResult<FleetVoyage?>.Ok(Voyages.GetValueOrDefault(vessel)));
        }

        public Task<IReadOnlyList<FleetVesselRisk>> CheckRisksAsync(IReadOnlyList<VesselKey> vessels, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<FleetVesselRisk>>([.. vessels.Select(v => new FleetVesselRisk(v, FleetRiskState.NoVoyage))]);

        public Task<FleetAlertSnapshot> GetFleetAlertsAsync(CancellationToken ct = default) =>
            Task.FromResult(Alerts);

        public Task<ToolResult<FleetAlertAcknowledgeOutcome>> AcknowledgeFleetAlertAsync(string alertId, CancellationToken ct = default)
        {
            var existing = Alerts.Alerts.FirstOrDefault(a => a.AlertId == alertId);
            if (existing is null)
                return Task.FromResult(ToolResult<FleetAlertAcknowledgeOutcome>.Err(new FleetAlertNotFound(alertId)));

            var changed = existing.State != FleetAlertState.Acknowledged;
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
            Alerts = new FleetAlertSnapshot([.. Alerts.Alerts.Select(a => a.AlertId == alertId ? updated : a)], DateTimeOffset.UnixEpoch);
            return Task.FromResult(ToolResult<FleetAlertAcknowledgeOutcome>.Ok(new FleetAlertAcknowledgeOutcome(updated, changed)));
        }
    }
}
