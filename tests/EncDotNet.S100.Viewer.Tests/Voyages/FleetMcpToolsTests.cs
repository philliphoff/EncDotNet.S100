using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Fleet;
using EncDotNet.S100.Viewer.McpTools.Groups;
using EncDotNet.S100.Viewer.Services.Voyages;
using static EncDotNet.S100.Viewer.Tests.Voyages.VoyageRiskRig;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>The fleet and voyage tools (#2153) over SoundCharts' fleets.</summary>
public sealed class FleetMcpToolsTests : IAsyncDisposable
{
    private readonly VoyageRiskRig _rig = new();
    private readonly ViewerFleetHost _host;

    public FleetMcpToolsTests() =>
        _host = new ViewerFleetHost(_rig.Voyage.Service, _rig.Risks, () => _rig.Voyage.Traffic.Layer, Run);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _rig.DisposeAsync();

    [Fact]
    public async Task Status_and_voyage_follow_the_vessel_on_the_map()
    {
        await _rig.ReportAsync(VoyageBindingService.Interval, OnFirstLeg(1), 0);

        var status = Value(await new GetFleetStatusTool(_host).InvokeAsync(null, Ct));
        var voyages = Value(await new GetVoyageStatusTool(_host).InvokeAsync(null, "MV AURORA", Ct));

        var vessel = Assert.Single(Assert.Single(status.Fleets).Vessels);
        Assert.Equal(("live", VoyageRig.AuroraMmsi, 12.0), (vessel.Presence, vessel.Mmsi, vessel.SpeedKnots));
        var voyage = Assert.Single(voyages.Voyages);
        Assert.Equal((_rig.Route.Id, "on_track", 0), (voyage.RouteId, voyage.Status, voyage.LegIndex));
        Assert.Equal(14, voyage.DistanceToGoNm!.Value, 0.2);
    }

    [Fact]
    public async Task Risks_are_the_last_check_with_what_changed_since_the_review()
    {
        _rig.AddWarning("1/26", OnSecondLeg(2));
        Assert.Equal("not_checked", (await Risk()).State);

        await _rig.ReportAsync(VoyageBindingService.Interval, OnFirstLeg(4.9), 0);
        await _rig.ReportAsync(VoyageRiskService.Cadence, OnSecondLeg(1), 90);
        _rig.AddWarning("2/26", OnSecondLeg(6));
        await _rig.ReportAsync(VoyageRiskService.MinimumGap, OnSecondLeg(1.1), 90);
        var evaluations = _rig.Risks.Evaluations;

        var risk = await Risk();

        Assert.Equal(("checked", "position", 1), (risk.State, risk.CheckedFrom, risk.FirstLegIndex));
        var warnings = risk.Findings!.Where(f => f.Category == "warning").ToList();
        Assert.Equal(2, warnings.Count);
        // The whole route's second leg, not the first of what's left.
        Assert.All(warnings, f => Assert.Equal(1, f.LegIndex));
        Assert.Equal([warnings.Single(f => f.Warning!.Number!.EndsWith("2/26", StringComparison.Ordinal)).Id], risk.Changes!.Added);
        Assert.Equal(evaluations, _rig.Risks.Evaluations);
    }

    [Fact]
    public async Task Assigning_answers_with_where_the_vessel_is_on_the_route()
    {
        // The UI thread runs what is posted to it before what is asked of it later.
        var posted = new Queue<Action>();
        _rig.Voyage.Post = posted.Enqueue;
        var host = new ViewerFleetHost(
            _rig.Voyage.Service,
            _rig.Risks,
            () => _rig.Voyage.Traffic.Layer,
            action =>
            {
                while (posted.TryDequeue(out var earlier))
                    PassageCheckFixture.Serially(earlier);
                return Run(action);
            });
        await _rig.ReportAsync(VoyageBindingService.Interval, OnFirstLeg(1), 0);
        _rig.Voyage.Service.Unassign(VoyageRig.Aurora);

        var assigned = Value(await new AssignVoyageTool(host).InvokeAsync("9074729", _rig.Route.Id, null, Ct));

        Assert.Equal(("on_track", 0), (assigned.Voyage!.Status, assigned.Voyage.LegIndex));
    }

    [Fact]
    public async Task Assigning_takes_an_open_route_and_clearing_it_ends_the_voyage()
    {
        var tool = new AssignVoyageTool(_host);

        var assigned = Value(await tool.InvokeAsync("9074729", _rig.Other.Id, null, Ct));
        Assert.Equal((_rig.Other.Id, "Another route"), (assigned.Voyage!.RouteId, assigned.Voyage.RouteName));

        var missing = await tool.InvokeAsync("9074729", "nope", null, Ct);
        Assert.True(missing.TryGetError(out var error));
        Assert.Equal("route_not_found", error!.Code);
        Assert.Same(_rig.Other, _rig.Voyage.Service.RouteOf(VoyageRig.Aurora));

        Assert.Null(Value(await tool.InvokeAsync("9074729", null, true, Ct)).Voyage);
        Assert.Empty(_rig.Voyage.Service.Bindings);
        Assert.Equal("no_voyage", (await Risk()).State);
    }

    [Fact]
    public async Task Fleets_are_saved_as_the_panel_saves_them()
    {
        var created = Value(await new UpsertFleetTool(_host).InvokeAsync(null, "Ferries", "FER", [new() { Mmsi = 7, Name = "WALLA" }], Ct));
        await new AddFleetVesselTool(_host).InvokeAsync(created.Fleet.Id, new() { Mmsi = 7, DraftMetres = 3 }, Ct);
        await new UpsertFleetTool(_host).InvokeAsync(created.Fleet.Id, "State ferries", null, null, Ct);

        var fleet = Assert.Single(_rig.Voyage.Fleets.Fleets, f => f.Id == created.Fleet.Id);
        Assert.Equal(("State ferries", "FER"), (fleet.Name, fleet.ShortLabel));
        var vessel = Assert.Single(fleet.Vessels);
        Assert.Equal(("WALLA", 3.0), (vessel.Name, vessel.Draft?.TotalMetres));

        await new UpsertFleetTool(_host).InvokeAsync(created.Fleet.Id, null, null, [], Ct);
        Assert.Empty(Assert.Single(_rig.Voyage.Fleets.Fleets, f => f.Id == created.Fleet.Id).Vessels);
        Assert.Equal(2, Value(await new ListFleetsTool(_host).InvokeAsync(Ct)).Fleets.Count);
    }

    private async Task<FleetVesselRiskDto> Risk() =>
        Assert.Single(Value(await new CheckFleetRisksTool(_host).InvokeAsync(null, "9074729", null, Ct)).Vessels);

    private static Task Run(Action action)
    {
        PassageCheckFixture.Serially(action);
        return Task.CompletedTask;
    }

    private static T Value<T>(ToolResult<T> result)
        where T : class
    {
        Assert.True(result.TryGetValue(out var value), result.TryGetError(out var error) ? error?.Message : null);
        return value!;
    }
}
