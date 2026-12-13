using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Air draft and required air gap (design note <c>catalogue-versions-ux.md</c>
/// D16–D18): Passage card check settings that reach the route check's plan,
/// and the findings list's prompt when a span is found without one.
/// </summary>
public sealed class RouteAirDraftTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public RouteAirDraftTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    // Finds one span over the track and records the plan it was given.
    private sealed class SpanCheck : IRouteCheck
    {
        public string Name => "chart";

        public PassagePlan? LastPlan { get; private set; }

        // How the water level at the ETA was applied to the span, if at all.
        public ClearanceAdjustmentStatus? Adjustment { get; init; }

        public RouteCheckOutcome Run(RouteCheckContext context, CancellationToken cancellationToken)
        {
            LastPlan = context.Plan;
            var finding = new RouteFinding("chart.span.1", RouteFindingCodes.OverheadOnRoute)
            {
                LegIndex = 0,
                Details = new HazardDetails
                {
                    FeatureType = "SpanFixed",
                    HazardClass = RouteHazardClass.Overhead,
                    Position = RouteFindingPosition.OnTrack,
                    VerticalClearance = Length.FromMetres(19.5),
                    ClearanceAdjustment = Adjustment,
                },
            };
            return RouteCheckOutcome.Ran([finding]);
        }
    }

    [AvaloniaFact]
    public void Air_draft_and_air_gap_are_check_settings_on_the_passage_card()
    {
        var service = new RoutesService(new ClockViewTime(TimeProvider.System));
        var panel = TestRoutesPanel.Create(service);
        var route = service.Routes.CreateRoute("Thames");
        route.AppendWaypoint(new GeoPosition(51.50, 0.00));
        route.AppendWaypoint(new GeoPosition(51.50, 0.10));
        using var host = ViewHost.Show(new RoutesView { DataContext = panel }, width: 420, height: 800);

        host.Click(host.Find<Button>("Routes.Passage.Toggle"));
        Assert.True(host.IsShown("Routes.Passage.AirDraft"));
        Assert.True(host.IsShown("Routes.Passage.RequiredAirGap"));

        host.Click(host.Find<TextBox>("Routes.Passage.AirDraft"));
        host.Type("18");
        host.Press(PhysicalKey.Enter);
        Assert.Equal(18, route.Passage.AirDraftMeters);

        // Invalid input reverts; a valid gap shows the static suffix.
        var gap = host.Find<TextBox>("Routes.Passage.RequiredAirGap");
        host.Click(gap);
        host.Type("high");
        host.Press(PhysicalKey.Enter);
        Assert.Null(route.Passage.RequiredAirGapMeters);
        host.Click(gap);
        gap.Text = string.Empty;
        host.Type("2");
        host.Press(PhysicalKey.Enter);
        Assert.Equal(2, route.Passage.RequiredAirGapMeters);
        Assert.True(panel.Passage.RequiredAirGap.IsSet);

        Assert.True(RoutePassageFields.IsCheckSetting(RoutePassageField.AirDraft));
        Assert.False(RoutePassageFields.IsLegOverridable(RoutePassageField.AirDraft));
        Assert.Contains("air draft 18.0 m", panel.Passage.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_check_takes_the_air_draft_and_prompts_for_one_when_a_span_is_found_without_it()
    {
        var routes = new RoutesService(new ClockViewTime(TimeProvider.System));
        var route = routes.Routes.CreateRoute("Thames");
        route.AppendWaypoint(new GeoPosition(51.50, 0.00));
        route.AppendWaypoint(new GeoPosition(51.50, 0.10));
        route.SetDeparture(new DateTimeOffset(2026, 3, 1, 6, 0, 0, TimeSpan.Zero));
        routes.Routes.SetActiveRoute(route);
        var span = new SpanCheck();
        var catalog = new PassageCheckFixture.FixedCatalog([]);
        using var check = new PassageCheckService(routes, catalog,
            checks: () => [span], debounce: TimeSpan.Zero, post: PassageCheckFixture.SerialPost, weather: new FixedWeatherLimits(),
            sources: PassageCheckFixture.NewSources(), warnings: null, mariner: null, options: null);
        using var findings = new RouteFindingsService(check, routes, catalog, timeFormat: new Utc(), viewport: null, mariner: null, warnings: null);
        var list = new RouteFindingsViewModel(findings, TestRoutesPanel.NoWarnings);
        routes.IsCheckModeActive = true;
        await findings.WhenIdle();
        list.Refresh();

        Assert.Null(span.LastPlan?.AirDraft);
        var found = Assert.Single(findings.Findings, f => f.Code == RouteFindingCodes.OverheadOnRoute);
        Assert.EndsWith("clearance 19.5 m", found.Meta, StringComparison.Ordinal);
        Assert.True(list.NeedsAirDraft);

        route.SetCheckSetting(RoutePassageField.AirDraft, 18);
        route.SetCheckSetting(RoutePassageField.RequiredAirGap, 2);
        await findings.WhenIdle();
        list.Refresh();

        Assert.Equal(18, span.LastPlan?.AirDraft?.TotalMetres);
        Assert.Equal(2, span.LastPlan?.RequiredAirGap?.TotalMetres);
        Assert.False(list.NeedsAirDraft);
    }

    [Fact]
    public async Task The_list_prompts_for_a_speed_when_a_span_has_a_water_level_but_no_eta()
    {
        // clearance-water-level-adjustment.md §2.6.
        var routes = new RoutesService(new ClockViewTime(TimeProvider.System));
        var route = routes.Routes.CreateRoute("Thames");
        route.AppendWaypoint(new GeoPosition(51.50, 0.00));
        route.AppendWaypoint(new GeoPosition(51.50, 0.10));
        route.SetDeparture(new DateTimeOffset(2026, 3, 1, 6, 0, 0, TimeSpan.Zero));
        route.SetCheckSetting(RoutePassageField.AirDraft, 18);
        routes.Routes.SetActiveRoute(route);
        var span = new SpanCheck { Adjustment = ClearanceAdjustmentStatus.NoEta };
        var catalog = new PassageCheckFixture.FixedCatalog([]);
        using var check = new PassageCheckService(routes, catalog,
            checks: () => [span], debounce: TimeSpan.Zero, post: PassageCheckFixture.SerialPost, weather: new FixedWeatherLimits(),
            sources: PassageCheckFixture.NewSources(), warnings: null, mariner: null, options: null);
        using var findings = new RouteFindingsService(check, routes, catalog, timeFormat: new Utc(), viewport: null, mariner: null, warnings: null);
        var list = new RouteFindingsViewModel(findings, TestRoutesPanel.NoWarnings);
        routes.IsCheckModeActive = true;
        await findings.WhenIdle();
        list.Refresh();

        var found = Assert.Single(findings.Findings, f => f.Code == RouteFindingCodes.OverheadOnRoute);
        Assert.EndsWith("water level not applied: the leg has no speed, so there is no ETA at the span", found.Meta, StringComparison.Ordinal);
        Assert.True(list.NeedsSpeedForSpans);
        Assert.False(list.NeedsAirDraft);
    }
}
