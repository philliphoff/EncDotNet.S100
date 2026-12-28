using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Navigation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Check route's verdict card (#959, handoff A1–A5, B1–B6): one verdict,
/// worst group first, over every check; the no-draft state; the summary rows
/// that filter the findings list; and <c>get_check_state</c>. The S-124 cases
/// use the generated "Warnings on route" scenario without a draft.
/// </summary>
public sealed class RouteCheckVerdictTests(WarningsScenarioFixture fixture) : IClassFixture<WarningsScenarioFixture>, IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    private sealed class InlineInvoker : IRouteEditInvoker
    {
        public Task<T> InvokeAsync<T>(Func<T> action) => Task.FromResult(action());
    }

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    private WarningsRouteCheck Create(Action<Action>? post = null) => WarningsRouteCheck.Create(fixture, post);

    private static RouteFinding Finding(string id, RouteFindingCode code, RouteFindingGroup group, RouteFindingCategory category, string? title = null, string? meta = null) =>
        TestFinding.Make(id, code, group, category, title ?? id, meta ?? $"meta {id}", 0, 100, null);

    // The kind is the report's (RouteCheckVerdict.From); the card words it.
    private static RouteCheckCard Build(bool hasDraft, params RouteFinding[] findings) =>
        RouteCheckCard.Build(RouteCheckVerdict.From(findings, null).Kind, hasDraft, null, findings, warningsChecked: true, weather: null, ["S-101", "S-124"], DepthUnit.Metres, TimeFormat.Utc);

    [Fact]
    public void Must_review_titles_name_the_worst_kind_in_order()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        RouteFinding[] all =
        [
            Finding("w", RouteFindingCodes.WarningOnRoute, RouteFindingGroup.MustReview, RouteFindingCategory.Warning, "Inside navigational warning 001/26"),
            Finding("b", RouteFindingCodes.BelowSetting, RouteFindingGroup.MustReview, RouteFindingCategory.Clearance, "Below your UKC setting for 12 min"),
            Finding("x", RouteFindingCodes.DangerInCorridor, RouteFindingGroup.MustReview, RouteFindingCategory.Chart, "Wreck in the corridor"),
            Finding("a", RouteFindingCodes.EntersProhibitedArea, RouteFindingGroup.MustReview, RouteFindingCategory.Area, "Enters restricted area: entry prohibited"),
            Finding("d", RouteFindingCodes.CrossesDrying, RouteFindingGroup.MustReview, RouteFindingCategory.Chart, "Crosses drying ground", "Leg 6 → 7 · Calshot Spit"),
            Finding("l", RouteFindingCodes.CrossesLand, RouteFindingGroup.MustReview, RouteFindingCategory.Chart, "Crosses land", "Leg 2 → 3"),
        ];

        // Removing the worst each time names the next: land → drying → area → danger → below UKC → warning.
        var expected = new[] { "Crosses land", "Crosses drying ground", "Enters restricted area: entry prohibited", "Wreck in the corridor", "Below your UKC setting for 12 min", "Inside navigational warning 001/26" };
        var remaining = all.ToList();
        foreach (var title in expected)
        {
            var verdict = Build(true, [.. remaining]);
            Assert.Equal(RouteCheckVerdictKind.MustReview, verdict.Kind);
            Assert.Equal(CheckTone.Destructive, verdict.Tone);
            Assert.Equal(title, verdict.Title);
            remaining.RemoveAll(f => f.Title == title);
        }

        var drying = Build(true, all[4], all[1]);
        Assert.Equal("Leg 6 → 7 · Calshot Spit · and 1 more to review", drying.Subtitle);
    }

    [Fact]
    public void Must_review_wins_over_check_and_check_over_clear()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var check = Finding("c", RouteFindingCodes.LandInCorridor, RouteFindingGroup.Check, RouteFindingCategory.Chart, "Land inside the cross-track limits");
        var info = Finding("i", RouteFindingCodes.WarningCancelled, RouteFindingGroup.Info, RouteFindingCategory.Warning);
        var review = Finding("r", RouteFindingCodes.CrossesLand, RouteFindingGroup.MustReview, RouteFindingCategory.Chart, "Crosses land");

        var noDraftReview = Build(false, check, info, review);
        Assert.Equal((RouteCheckVerdictKind.MustReview, "1 to review"), (noDraftReview.Kind, noDraftReview.Title));
        Assert.Equal("Crosses land · 1 to check", noDraftReview.Subtitle);

        var noDraftCheck = Build(false, check, info);
        Assert.Equal((RouteCheckVerdictKind.Check, CheckTone.Warning, "1 to check"), (noDraftCheck.Kind, noDraftCheck.Tone, noDraftCheck.Title));
        Assert.Equal("Land inside the cross-track limits", noDraftCheck.Subtitle);

        var draftCheck = Build(true, check);
        Assert.Equal("Meets your settings · 1 to check", draftCheck.Title);

        // Info only: nothing to review or check; never "Safe".
        var clear = Build(false, info);
        Assert.Equal((RouteCheckVerdictKind.Clear, CheckTone.Success, "No findings for your settings"), (clear.Kind, clear.Tone, clear.Title));
        Assert.Equal("Land, drying, dangers, areas and warnings checked", clear.Subtitle);
        Assert.DoesNotContain("Safe", clear.Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Summary_rows_count_each_check_and_offer_a_draft()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var verdict = Build(
            false,
            Finding("w1", RouteFindingCodes.WarningOnRoute, RouteFindingGroup.MustReview, RouteFindingCategory.Warning),
            Finding("w2", RouteFindingCodes.WarningOnRoute, RouteFindingGroup.MustReview, RouteFindingCategory.Warning),
            Finding("w3", RouteFindingCodes.WarningNearRoute, RouteFindingGroup.Check, RouteFindingCategory.Warning),
            Finding("w4", RouteFindingCodes.WarningCancelled, RouteFindingGroup.Info, RouteFindingCategory.Warning),
            Finding("c", RouteFindingCodes.OutsideChartCoverage, RouteFindingGroup.Check, RouteFindingCategory.Data));

        Assert.Equal([FindingsFilter.Clearance, FindingsFilter.Route, FindingsFilter.Warnings], verdict.Rows.Select(r => r.Filter));
        Assert.Equal(("Not checked", null, true), (verdict.Rows[0].Text, verdict.Rows[0].Chip, verdict.Rows[0].AddDraft));
        Assert.Equal(("1 to check", "1", CheckTone.Warning), (verdict.Rows[1].Text, verdict.Rows[1].Chip, verdict.Rows[1].ChipTone));
        Assert.Equal(("2 in force on route · 1 near", "3", CheckTone.Destructive), (verdict.Rows[2].Text, verdict.Rows[2].Chip, verdict.Rows[2].ChipTone));
        Assert.Equal("Not for navigation · computed from S-101, S-124 for your settings", verdict.Footer);

        var nothing = RouteCheckCard.Build(RouteCheckVerdictKind.Clear, false, null, [], warningsChecked: false, weather: null, [], DepthUnit.Metres, TimeFormat.Utc);
        Assert.Equal(2, nothing.Rows.Count); // no Warnings row when no warnings were checked
        Assert.Equal(("Nothing found", "0", CheckTone.Success), (nothing.Rows[1].Text, nothing.Rows[1].Chip, nothing.Rows[1].ChipTone));
        Assert.Equal("Not for navigation · no data loaded for this route", nothing.Footer);
    }

    [Fact]
    public async Task Without_a_draft_the_scenario_has_one_warning_to_review_and_two_near()
    {
        using var s = Create();
        var panel = TestRoutesPanel.Create(s.Routes, check: s.Check, findings: s.Findings, timeFormat: new Utc());
        Assert.True(panel.CanCheckPassage);
        panel.IsCheckingPassage = true;
        await s.Findings.WhenIdle();

        var check = panel.Check!;
        Assert.True(check.NeedsDraft);
        Assert.Equal(RouteCheckVerdictKind.MustReview, check.Kind);
        Assert.Equal("1 to review", check.Title);
        Assert.Equal("Inside navigational warning 001/26 · 2 to check", check.Subtitle);
        Assert.Equal(["Clearance", "Route", "Warnings"], check.SummaryRows.Select(r => r.Label));
        Assert.Equal("1 in force on route · 2 near", check.SummaryRows[2].Text);
        Assert.Contains("S-124", check.FooterText, StringComparison.Ordinal);
        Assert.Equal("No draft · 8.0 kn · dep 06:00Z · arr 06:21Z", check.HeaderMeta);

        // A3: no draft, so the line keeps the accent rather than UKC colours.
        var overlay = RouteCheckOverlay.Build(true, s.Check.Current, s.Check.IsStale, null, MeasureOverlayAppearance.Default,
            DepthUnit.Metres, TimeFormat.Utc, null, s.Findings.Findings, hasDraft: false)!;
        Assert.True(overlay.NoDraft);
        Assert.False(overlay.IsStale);
        Assert.False(overlay.HasClearance);

        // B3: the Warnings row filters the list and shows it.
        check.SelectSummaryCommand.Execute(check.SummaryRows[2]);
        Assert.True(check.ShowFindings);
        Assert.Equal(FindingsFilter.Warnings, check.Findings!.Filter);
        Assert.All(check.Findings.Shown, f => Assert.Equal(RouteFindingCategory.Warning, f.Category));
        Assert.True(check.Findings.FilterChips.Single(c => c.Filter == FindingsFilter.Warnings).IsSelected);
    }

    [Fact]
    public async Task Get_check_state_returns_the_verdict_and_summary_rows()
    {
        using var s = Create();
        s.Routes.IsCheckModeActive = true;
        await s.Findings.WhenIdle();

        var result = await new GetCheckStateTool(s.Routes, new InlineInvoker(), s.Check, s.Findings)
            .InvokeAsync(wait: true, TestContext.Current.CancellationToken);
        Assert.True(result.TryGetValue(out var state), result.TryGetError(out var e) ? e.Message : "");

        Assert.False(state!.HasDraft);
        Assert.False(state.ClearanceChecked);
        Assert.Null(state.Verdict);
        Assert.Equal(("must_review", "destructive", "1 to review"), (state.VerdictKind, state.VerdictTone, state.VerdictTitle));
        Assert.Equal("Inside navigational warning 001/26 · 2 to check", state.VerdictSubtitle);
        Assert.Equal(["clearance", "route", "warnings"], state.Summary.Select(r => r.Key));
        Assert.Equal(("Not checked", "+ Add draft"), (state.Summary[0].Text, state.Summary[0].Link));
        Assert.Equal(("Nothing found", "0", "success"), (state.Summary[1].Text, state.Summary[1].Chip, state.Summary[1].ChipTone));
        Assert.Equal(("1 in force on route · 2 near", "3", "destructive"), (state.Summary[2].Text, state.Summary[2].Chip, state.Summary[2].ChipTone));
        Assert.StartsWith("Not for navigation · computed from ", state.Footer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("S-57", false)]
    [InlineData("S-401", false)]
    [InlineData("S-101", false)]
    [InlineData("S-57", true)]
    [InlineData("S-401", true)]
    [InlineData("S-101", true)]
    public async Task The_footer_names_the_only_chart_by_its_own_product(string spec, bool hasDraft)
    {
        // With a draft the cell also gives the clearance check its depths, as a fallback for S-102.
        var (card, report) = await CheckChartsAsync(hasDraft, Chart("cell", spec, 0.01, -0.01));

        Assert.Contains("cell", report.DatasetsUsed);
        if (hasDraft)
            Assert.Equal(["cell"], report.Clearance!.Sources.FallbackDatasets);
        Assert.Equal($"Not for navigation · computed from {spec} for your settings", card.Footer);
    }

    [Fact]
    public async Task The_footer_names_every_chart_product_over_the_route()
    {
        var (card, _) = await CheckChartsAsync(true, Chart("a", "S-401", 0.01, -0.01), Chart("b", "S-101", 0.01, -0.01), Chart("c", "S-57", 0.01, -0.01));

        Assert.Equal("Not for navigation · computed from S-57, S-101, S-401 for your settings", card.Footer);
    }

    [Fact]
    public async Task The_footer_names_a_cell_that_only_reaches_the_cross_track_limits()
    {
        // The route runs along the equator; the cell starts about 22 m north of it, inside the default 50 m limit.
        var (card, report) = await CheckChartsAsync(false, Chart("beside", "S-57", 0.01, 0.0002));

        Assert.Contains("beside", report.DatasetsUsed);
        Assert.Equal("Not for navigation · computed from S-57 for your settings", card.Footer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_footer_says_no_data_when_the_only_cell_is_away_from_the_route(bool hasDraft)
    {
        var (card, report) = await CheckChartsAsync(hasDraft, Chart("away", "S-57", 1.01, 1));

        Assert.Empty(report.DatasetsUsed);
        Assert.Equal("Not for navigation · no data loaded for this route", card.Footer);
    }

    // A cell as the catalog lists it: S-57 and S-401 cells carry the S-101 model under their own product.
    private static LoadedDataset Chart(string id, string spec, double north, double south)
    {
        var box = S101AreaSynth.Box(south, -0.01, north, 0.05);
        return new LoadedDataset(
            new DatasetId(id),
            new SpecRef(spec, default),
            new BoundingBox(south, -0.01, north, 0.05),
            null,
            new S101DatasetData(S101AreaSynth.Cell([S101AreaSynth.DataCoverage(22_000, box), S101AreaSynth.DepthArea(13, box)])));
    }

    // Every check, over a route along the equator, with only these charts loaded.
    private static async Task<(RouteCheckCard Card, RouteCheckReport Report)> CheckChartsAsync(bool hasDraft, params LoadedDataset[] charts)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var routes = new RoutesService(new ClockViewTime(TimeProvider.System));
        var route = routes.Routes.CreateRoute("Charts");
        route.AppendWaypoint(new GeoPosition(0, 0));
        route.AppendWaypoint(new GeoPosition(0, 0.04));
        route.SetPassageValue(RoutePassageField.Speed, 6);
        route.SetPassageValue(RoutePassageField.Draft, hasDraft ? 5 : null);
        route.SetDeparture(PassageCheckFixture.Departure);
        routes.Routes.SetActiveRoute(route);

        var catalog = new PassageCheckFixture.FixedCatalog(charts);
        using var check = new PassageCheckService(routes, catalog, warnings: null, checks: PassageCheckService.BuiltInChecks, options: null,
            debounce: TimeSpan.Zero, post: PassageCheckFixture.SerialPost, weather: new FixedWeatherLimits(), sources: PassageCheckFixture.NewSources(), mariner: null);
        using var findings = new RouteFindingsService(check, routes, catalog, null, mariner: null, timeFormat: new Utc(), warnings: null);
        PassageCheckFixture.Serially(() => routes.IsCheckModeActive = true);
        await check.WhenIdle();

        var card = RouteCheckCard.For(check, findings, DepthUnit.Metres, TimeFormat.Utc);
        Assert.NotNull(card);
        Assert.NotNull(check.Report);
        return (card, check.Report);
    }

    [AvaloniaFact]
    public void The_card_shows_the_no_draft_rows_and_add_draft_focuses_the_draft_field()
    {
        void Post(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action);
        using var s = Create(Post);
        var panel = TestRoutesPanel.Create(s.Routes, check: s.Check, findings: s.Findings, timeFormat: new Utc());
        using var host = ViewHost.Show(new RoutesView { DataContext = panel }, width: 420, height: 900);

        // A1: the toggle is "Check route", enabled with two waypoints.
        var toggle = host.Find<ToggleButton>("Routes.CheckRouteToggle");
        Assert.True(toggle.IsEnabled);
        Assert.Equal("Check route", Avalonia.Automation.AutomationProperties.GetName(toggle));
        host.Click(toggle);

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (s.Findings.Findings.Count == 0 && DateTime.UtcNow < deadline)
        {
            host.Settle();
            Thread.Sleep(10);
        }
        host.Settle();

        Assert.Equal("1 to review", host.Find<TextBlock>("Routes.Check.VerdictTitle").Text);
        Assert.True(host.IsShown("Routes.Check.Summary.Clearance"));
        Assert.True(host.IsShown("Routes.Check.Summary.Route"));
        Assert.True(host.IsShown("Routes.Check.Summary.Warnings"));
        Assert.Equal(
            ["Not checked", "Nothing found", "1 in force on route · 2 near"],
            host.FindAll<TextBlock>("Routes.Check.Summary.Text").Select(t => t.Text));
        Assert.False(host.IsShown("Routes.Check.WindowNote"));

        // "Not for navigation" appears once, on the verdict; never "Safe".
        var texts = host.All<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is not null).Select(t => t.Text!).ToList();
        Assert.Single(texts, t => t.Contains("Not for navigation", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.Contains("Safe", StringComparison.Ordinal));

        // B3: clicking the Warnings row shows the Findings tab, filtered.
        var warningsRow = host.Find<Button>("Routes.Check.Summary.Warnings");
        warningsRow.BringIntoView();
        host.Settle();
        host.Click(warningsRow);
        Assert.True(panel.Check!.ShowFindings);
        Assert.True(host.IsShown("Routes.Check.Filter.Warnings"));
        Assert.Contains("selected", host.Find<Button>("Routes.Check.Filter.Warnings").Classes);
        Assert.All(host.FindAll<Border>("Routes.Check.Finding.Tag"), t => Assert.Equal("S-124", Avalonia.Automation.AutomationProperties.GetName(t)));

        // A5: + Add draft expands the Passage card and focuses Draft.
        var addDraft = host.Find<Button>("Routes.Check.Summary.AddDraft");
        addDraft.BringIntoView();
        host.Settle();
        host.Click(addDraft);
        host.Settle();
        Assert.True(panel.Passage.IsExpanded);
        var draft = host.Find<TextBox>("Routes.Passage.Draft");
        Assert.True(draft.IsFocused);
    }
}

/// <summary>
/// The generated "Warnings on route" scenario's S-421 route without a draft,
/// at 06:00 and 8 kn, with its S-124 warnings listed and checked (#957).
/// </summary>
internal sealed record WarningsRouteCheck(RoutesService Routes, Route Route, PassageCheckService Check, RouteFindingsService Findings) : IDisposable
{
    /// <summary>The listed warnings the producer checks.</summary>
    public NavigationalWarningsService Warnings { get; init; } = null!;

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    private sealed class WarningProcessor(IReadOnlyList<RouteWarning> parts) : IDatasetProcessor
    {
        public string ProductSpec => "S-124";
        public SpecRef Spec { get; } = new("S-124", default);
        public FeatureInfo? GetFeatureInfo(string featureRef) => null;
        public IEnumerable<FeatureSummary> EnumerateFeatures() => [];

        public IReadOnlyList<NavigationalWarningFeature> GetNavigationalWarnings() =>
            parts.Select((p, i) => new NavigationalWarningFeature(p.Feature!.FeatureId, i, p.Info)).ToList();

        public S100FeatureGeometry? GetFeatureGeometryAt(int ordinal) =>
            parts[ordinal].Shapes.FirstOrDefault() ?? new S100FeatureGeometry { Primitive = S100GeometryType.None };
    }

    // The scenario's S-421 route without a draft, its S-124 warnings listed, at 06:00 and 8 kn.
    public static WarningsRouteCheck Create(WarningsScenarioFixture fixture, Action<Action>? post = null, RouteWarningOptions? options = null)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        var routes = new RoutesService(new EncDotNet.S100.Viewer.Services.ClockViewTime(TimeProvider.System));
        var route = RouteS421Mapping.FromS421(fixture.S421Route());
        route.SetPassageValue(RoutePassageField.Draft, null);
        route.SetDeparture(new DateTimeOffset(2026, 3, 1, 6, 0, 0, TimeSpan.Zero));
        routes.Routes.Add(route);
        routes.Routes.SetActiveRoute(route);

        var loader = new FakeDatasetLoaderService
        {
            Processors = RouteWarningSources.FromDatasets(fixture.Datasets)
                .GroupBy(w => w.Feature!.DatasetId)
                .ToDictionary(
                    g => new DatasetEntry($"/tmp/{g.Key}.gml", "S-124"),
                    g => (IDatasetProcessor)new WarningProcessor(g.ToList())),
        };
        var warnings = new NavigationalWarningsService(loader, datasets: null, sources: null, seen: new EncDotNet.S100.Viewer.Services.NavigationalWarningSeenStore(null), clock: TimeProvider.System, ownShip: null, activeRoute: null, classifications: new EncDotNet.S100.Viewer.Services.NavigationalWarningClassificationStore(null));
        var catalog = new PassageCheckFixture.FixedCatalog(fixture.Datasets);
        var check = new PassageCheckService(routes, catalog, warnings: new PanelRouteWarningSource(warnings),
            checks: () => [new WarningCheck(), new ClearanceCheck()],
            options: options is null ? null : new RouteCheckOptions { Warnings = options }, debounce: TimeSpan.Zero, post: post ?? PassageCheckFixture.SerialPost, weather: new FixedWeatherLimits(), sources: PassageCheckFixture.NewSources(),
            mariner: null);
        var findings = new RouteFindingsService(check, routes, catalog, null, timeFormat: new Utc(), warnings: warnings, mariner: null);
        return new WarningsRouteCheck(routes, route, check, findings) { Warnings = warnings };
    }

    public void Dispose()
    {
        Findings.Dispose();
        Check.Dispose();
    }
}
