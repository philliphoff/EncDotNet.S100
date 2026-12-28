using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;
using EncDotNet.S100.Viewer.Services.Voyages;
using static EncDotNet.S100.Viewer.Tests.Voyages.VoyageRiskRig;

namespace EncDotNet.S100.Viewer.Tests.Voyages;

/// <summary>
/// <see cref="VoyageRiskService"/> (#2152): when a fleet vessel's remaining
/// passage is checked again, what counts as new, and handing the findings to
/// Check route.
/// </summary>
public sealed class VoyageRiskServiceTests
{
    private static readonly TimeSpan Tick = VoyageBindingService.Interval;

    [Fact]
    public async Task A_voyage_is_checked_from_the_vessel_and_names_the_routes_own_legs()
    {
        await using var rig = new VoyageRiskRig();
        rig.AddWarning("1/26", OnFirstLeg(1));
        rig.AddWarning("2/26", OnSecondLeg(6));

        // Past the first warning, on the second leg.
        await rig.ReportAsync(Tick, OnFirstLeg(4.9), 0);
        await rig.ReportAsync(TimeSpan.FromMinutes(10), OnSecondLeg(2), 90);

        var report = rig.Delta.CurrentReport;
        Assert.Equal(1, report.Plan.FirstLegIndex);
        var finding = Assert.Single(report.Findings, f => f.Category == RouteFindingCategory.Warning);
        Assert.Equal("2/26", Assert.IsType<WarningDetails>(finding.Details).Info.Number);
        Assert.EndsWith(" on leg 2", rig.Summary, StringComparison.Ordinal);
        // 4 NM ahead at 12 kn.
        Assert.Equal(20, (Assert.IsType<WarningDetails>(finding.Details).From - rig.Voyage.Traffic.Clock.GetUtcNow()).TotalMinutes, 2.0);
    }

    [Fact]
    public async Task A_voyage_is_checked_against_charts_no_map_has_shown()
    {
        Assert.Equal(await CheckedAsync(shown: true), await CheckedAsync(shown: false));

        static async Task<IReadOnlyList<string>> CheckedAsync(bool shown)
        {
            var charts = AreaOnSecondLeg();
            var catalog = new LazyDatasetCatalog([charts]);
            if (shown)
                catalog.Show(charts.Id.Value);
            await using var rig = new VoyageRiskRig(catalog: catalog);
            await rig.ReportAsync(Tick, OnFirstLeg(1), 0);
            Assert.Equal([charts], catalog.Datasets);
            var ids = rig.Delta.CurrentReport.Findings.Select(f => f.Id).ToList();
            Assert.Contains(ids, id => id.Contains("enters_prohibited_area", StringComparison.Ordinal));
            return ids;
        }
    }

    [Fact]
    public async Task A_chart_ahead_that_could_not_be_read_is_a_finding()
    {
        var charts = AreaOnSecondLeg();
        await using var rig = new VoyageRiskRig(catalog: new LazyDatasetCatalog([charts], unreadable: [charts.Id.Value]));

        await rig.ReportAsync(Tick, OnFirstLeg(1), 0);

        var finding = Assert.Single(rig.Delta.CurrentReport.Findings, f => f.Code == RouteFindingCodes.DatasetsNotRead);
        Assert.Equal([charts.Id.Value], Assert.IsType<UnreadDatasetsDetails>(finding.Details).Datasets);
    }

    // A harbour cell over the second leg, with a restricted area across it.
    private static LoadedDataset AreaOnSecondLeg()
    {
        var (south, west) = (OnSecondLeg(4).Latitude - 0.05, OnSecondLeg(4).Longitude);
        var east = OnSecondLeg(6).Longitude;
        var box = S101AreaSynth.Box(south, west, south + 0.1, east);
        return new LoadedDataset(
            new DatasetId("US5AHEAD"),
            new SpecRef("S-101", new SpecVersion(2, 0, 0)),
            new EncDotNet.S100.Pipelines.BoundingBox(south, west, south + 0.1, east),
            null,
            new S101DatasetData(S101AreaSynth.Cell(
                [S101AreaSynth.DataCoverage(box), S101AreaSynth.DepthArea(20, box), new S101AreaSynth.AreaFeature("RestrictedArea", box, new Dictionary<string, string> { ["restriction"] = "7" })])));
    }

    [Fact]
    public async Task Checks_follow_the_cadence_and_no_faster()
    {
        await using var rig = new VoyageRiskRig();
        await rig.ReportAsync(Tick, OnFirstLeg(1), 0);
        Assert.Equal(1, rig.Risks.Evaluations);

        for (var i = 0; i < 6; i++)
            await rig.ReportAsync(Tick, OnFirstLeg(1.02 + (i * 0.0167)), 0);
        Assert.Equal(1, rig.Risks.Evaluations);

        await rig.ReportAsync(VoyageRiskService.Cadence, OnFirstLeg(3.1), 0);
        Assert.Equal(2, rig.Risks.Evaluations);
    }

    [Fact]
    public async Task New_data_brings_the_next_check_forward_once_and_counts_as_new()
    {
        await using var rig = new VoyageRiskRig();
        await rig.ReportAsync(Tick, OnFirstLeg(1), 0);
        await rig.ReportAsync(VoyageRiskService.Cadence, OnFirstLeg(3), 0);
        Assert.Equal(2, rig.Risks.Evaluations);
        Assert.False(rig.Risks.SummaryOf(VoyageRig.Aurora)!.HasRisks);

        // Two warnings within the shortest gap are one check, after it.
        rig.AddWarning("1/26", OnSecondLeg(2));
        rig.AddWarning("2/26", OnSecondLeg(4));
        await rig.ReportAsync(Tick, OnFirstLeg(3.02), 0);
        Assert.Equal(2, rig.Risks.Evaluations);

        await rig.ReportAsync(VoyageRiskService.MinimumGap, OnFirstLeg(3.12), 0);
        Assert.Equal(3, rig.Risks.Evaluations);
        Assert.Equal(2, rig.Delta.Added.Count);
        Assert.StartsWith("2 new S-124 warnings", rig.Summary, StringComparison.Ordinal);

        // Still new at the next check: nobody has looked at them.
        await rig.ReportAsync(VoyageRiskService.Cadence, OnFirstLeg(4.9), 0);
        Assert.Equal(4, rig.Risks.Evaluations);
        Assert.StartsWith("2 new S-124 warnings", rig.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Warnings_there_when_the_voyage_starts_being_followed_arent_new()
    {
        await using var rig = new VoyageRiskRig();
        await rig.ReportAsync(Tick, OnFirstLeg(1), 0);

        // The data open at launch loads a little after the routes.
        rig.AddWarning("1/26", OnSecondLeg(2));
        await rig.ReportAsync(TimeSpan.FromSeconds(40), OnFirstLeg(1.1), 0);

        Assert.Equal(2, rig.Risks.Evaluations);
        Assert.Empty(rig.Delta.Added);
        Assert.True(rig.Risks.SummaryOf(VoyageRig.Aurora)!.HasRisks);
        Assert.DoesNotContain("new", rig.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_warning_after_a_review_is_new_even_soon_after_the_start()
    {
        await using var rig = new VoyageRiskRig();
        rig.AddWarning("1/26", OnSecondLeg(2));
        await rig.ReportAsync(Tick, OnFirstLeg(1), 0);
        PassageCheckFixture.Serially(() => Assert.True(rig.Risks.Review(VoyageRig.Aurora)));
        await rig.Check.WhenIdle();

        rig.AddWarning("2/26", OnSecondLeg(4));
        await rig.ReportAsync(TimeSpan.FromSeconds(40), OnFirstLeg(1.1), 0);

        Assert.Equal(2, rig.Risks.Evaluations);
        Assert.Single(rig.Delta.Added);
        Assert.StartsWith("1 new S-124 warning", rig.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_schedule_slip_a_profile_edit_and_the_weather_limits_each_check_again()
    {
        await using var rig = new VoyageRiskRig();
        await rig.ReportAsync(Tick, OnFirstLeg(1), 0);

        // 13 NM left: 12 kn to 6 kn on the 4 NM left of this leg is 20 minutes later.
        await rig.ReportAsync(TimeSpan.FromSeconds(40), OnFirstLeg(1.05), 0, knots: 6);
        Assert.Equal(2, rig.Risks.Evaluations);
        await rig.ReportAsync(TimeSpan.FromSeconds(40), OnFirstLeg(1.1), 0, knots: 6);
        Assert.Equal(2, rig.Risks.Evaluations);

        var profile = rig.Voyage.Fleets.FindProfile(VoyageRig.Aurora)!;
        rig.Voyage.Fleets.AddOrUpdateVessel(rig.Voyage.Fleet.Id, new VesselProfile
        {
            Key = profile.Key,
            Imo = profile.Imo,
            BoundMmsi = profile.BoundMmsi,
            Name = profile.Name,
            Draft = Depth.FromMetres(9),
        });
        await rig.ReportAsync(TimeSpan.FromSeconds(40), OnFirstLeg(1.15), 0, knots: 6);
        Assert.Equal(3, rig.Risks.Evaluations);
        Assert.All(rig.Delta.CurrentReport.Plan.Legs, l => Assert.Equal(Depth.FromMetres(9), l.Draft));

        rig.Weather.Limits = new WeatherLimits { MaxWind = Speed.FromKnots(30) };
        await rig.ReportAsync(TimeSpan.FromSeconds(40), OnFirstLeg(1.2), 0, knots: 6);
        Assert.Equal(4, rig.Risks.Evaluations);
    }

    [Fact]
    public async Task The_checks_run_off_the_calling_thread_and_updates_go_on_meanwhile()
    {
        await using var rig = new VoyageRiskRig();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Risks.HoldHook = _ => release.Task;

        // Each of these would hang here if the check ran on this thread.
        for (var i = 0; i < 3; i++)
        {
            rig.Voyage.Traffic.Clock.Advance(VoyageRiskService.Cadence);
            PassageCheckFixture.Serially(() => rig.Voyage.Report(OnFirstLeg(1 + i), 0));
        }

        Assert.False(rig.Risks.WhenIdle().IsCompleted);
        Assert.Null(rig.Risks.RiskOf(VoyageRig.Aurora));
        Assert.NotNull(rig.Voyage.Service.AssessmentOf(VoyageRig.Aurora));

        release.SetResult();
        await rig.Risks.WhenIdle();
        Assert.Equal(1, rig.Risks.Evaluations);
        Assert.NotNull(rig.Risks.RiskOf(VoyageRig.Aurora));
    }

    [Fact]
    public async Task Taking_the_route_away_while_it_is_checked_drops_the_result()
    {
        await using var rig = new VoyageRiskRig();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Risks.HoldHook = _ => release.Task;
        rig.Voyage.Traffic.Clock.Advance(Tick);
        PassageCheckFixture.Serially(() => rig.Voyage.Report(OnFirstLeg(1), 0));

        PassageCheckFixture.Serially(() => rig.Voyage.Service.Unassign(VoyageRig.Aurora));
        release.SetResult();
        await rig.Risks.WhenIdle();

        Assert.Null(rig.Risks.RiskOf(VoyageRig.Aurora));
        Assert.Null(rig.Risks.SummaryOf(VoyageRig.Aurora));
        Assert.False(rig.Risks.Review(VoyageRig.Aurora));
    }

    [Fact]
    public async Task Review_opens_the_findings_of_the_remaining_passage_and_they_stop_being_new()
    {
        await using var rig = new VoyageRiskRig();
        rig.AddWarning("1/26", OnFirstLeg(1));
        await rig.ReportAsync(Tick, OnFirstLeg(2), 0);
        await rig.ReportAsync(VoyageRiskService.Cadence, OnFirstLeg(4), 0);
        rig.AddWarning("2/26", OnSecondLeg(6));
        await rig.ReportAsync(VoyageRiskService.Cadence, OnSecondLeg(1), 90);
        Assert.StartsWith("1 new S-124 warning", rig.Summary, StringComparison.Ordinal);
        var opened = 0;
        rig.Findings.OpenRequested += (_, _) => opened++;

        PassageCheckFixture.Serially(() => Assert.True(rig.Risks.Review(VoyageRig.Aurora)));
        await rig.Check.WhenIdle();

        Assert.Equal(1, opened);
        Assert.Same(rig.Route, rig.Routes.Routes.ActiveRoute);
        Assert.True(rig.Check.IsActive);
        Assert.Equal((1, "MV AURORA"), (rig.Check.Remaining!.LegIndex, rig.Check.Remaining.VesselName));
        // Only what's ahead, on the full route's leg 2 → 3.
        var warning = Assert.Single(rig.Findings.Findings, f => f.Category == RouteFindingCategory.Warning);
        Assert.Equal("2/26", Assert.IsType<WarningDetails>(warning.Details).Info.Number);
        Assert.Equal(1, warning.LegIndex);
        Assert.DoesNotContain("new", rig.Summary, StringComparison.OrdinalIgnoreCase);

        // The whole route again, with the warning behind the vessel.
        PassageCheckFixture.Serially(rig.Check.CheckWholeRoute);
        await rig.Check.WhenIdle();
        Assert.Null(rig.Check.Remaining);
        Assert.Equal(2, rig.Findings.Findings.Count(f => f.Category == RouteFindingCategory.Warning));
    }

    [Fact]
    public async Task The_remaining_passage_ends_with_check_route_another_route_or_a_changed_one()
    {
        await using var rig = new VoyageRiskRig();
        await rig.ReportAsync(Tick, OnFirstLeg(2), 0);

        await ReviewAsync();
        Assert.False(rig.Check.SetDeparture(rig.Voyage.Traffic.Clock.GetUtcNow()));
        PassageCheckFixture.Serially(() => rig.Routes.IsCheckModeActive = false);
        Assert.Null(rig.Check.Remaining);

        await ReviewAsync();
        PassageCheckFixture.Serially(() => rig.Routes.Routes.SetActiveRoute(rig.Other));
        Assert.Null(rig.Check.Remaining);

        await ReviewAsync();
        PassageCheckFixture.Serially(() => rig.Route.AppendWaypoint(OnSecondLeg(12)));
        Assert.Null(rig.Check.Remaining);
        await rig.Check.WhenIdle();

        async Task ReviewAsync()
        {
            PassageCheckFixture.Serially(() => Assert.True(rig.Risks.Review(VoyageRig.Aurora)));
            await rig.Check.WhenIdle();
            Assert.NotNull(rig.Check.Remaining);
        }
    }

    [Fact]
    public async Task An_arrived_vessel_has_nothing_ahead()
    {
        await using var rig = new VoyageRiskRig();
        rig.AddWarning("1/26", OnSecondLeg(9.9));
        await rig.ReportAsync(Tick, OnSecondLeg(9), 90);
        Assert.NotNull(rig.Risks.RiskOf(VoyageRig.Aurora));

        for (var i = 0; i < 4; i++)
            await rig.ReportAsync(TimeSpan.FromMinutes(5), OnSecondLeg(10), 90, knots: 0);

        Assert.Equal(VoyageStatus.Arrived, rig.Voyage.Service.AssessmentOf(VoyageRig.Aurora)!.Status);
        Assert.Null(rig.Risks.RiskOf(VoyageRig.Aurora));
    }
}
