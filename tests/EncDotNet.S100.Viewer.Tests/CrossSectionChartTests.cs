using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Mapsui.Layers;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// How the Cross section tab says the chart differs from the section, and the
/// section in a split map (#2128): the real adjustment service, with the test
/// saying when a map has drawn what it was asked to. The section is
/// <see cref="PassageCheckFixture"/>'s shoal, with 4 m of water above chart
/// datum until 07:50 and 0.5 m after.
/// </summary>
public sealed class CrossSectionChartTests : IDisposable
{
    private static readonly GeoPosition A = new(0.005, 0.095);
    private static readonly GeoPosition B = new(0.005, 0.125);

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public CrossSectionChartTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    /// <summary>For the other cross section tests: water level adjustment is off and the map isn't split.</summary>
    internal static CrossSectionChartViewModel Unadjusted(CrossSectionService service) =>
        new(service, NoWaterLevelAdjustment.Instance, () => { }, new Utc());

    // ── The lag notice (D14) ────────────────────────────────────────

    [AvaloniaFact]
    public void The_tab_says_which_time_the_chart_still_shows_until_it_catches_up()
    {
        using var fixture = new Fixture(adjusted: true);
        using var host = fixture.Show();
        fixture.Draw();
        host.Settle();
        Assert.False(host.IsShown("CrossSection.ChartNote"));
        var plot = host.Find<CrossSectionPlotControl>("CrossSection.Plot").Bounds;

        fixture.MoveTo(8, 30);
        host.Settle();
        var note = host.Find<TextBlock>("CrossSection.ChartNote");
        Assert.Equal("Chart still shows 07:10", note.Text);
        Assert.True(fixture.Chart.IsCatchingUp);
        Assert.False(host.IsShown("CrossSection.ShowOnChart"));

        // The section didn't wait, and the plot doesn't jump.
        Assert.Contains("08:30", fixture.Tab.TimeText, StringComparison.Ordinal);
        Assert.Equal(plot, host.Find<CrossSectionPlotControl>("CrossSection.Plot").Bounds);

        fixture.Draw();
        host.Settle();
        Assert.False(host.IsShown("CrossSection.ChartNote"));
        Assert.Null(fixture.Chart.Note);
    }

    [AvaloniaFact]
    public void While_dragging_the_notice_follows_what_the_chart_has_drawn()
    {
        using var fixture = new Fixture(adjusted: true);
        fixture.Draw();
        fixture.MoveTo(8, 30);
        var first = fixture.Adjustment.Requested(null);
        fixture.MoveTo(10, 0);
        Assert.Equal("Chart still shows 07:10", fixture.Chart.Note);

        fixture.Adjustment.MarkApplied(null, first);
        Assert.Equal("Chart still shows 08:30", fixture.Chart.Note);

        // Back where the chart already is: there's nothing to say.
        fixture.MoveTo(8, 30);
        Assert.Null(fixture.Chart.Note);
    }

    [AvaloniaFact]
    public void Another_days_time_comes_with_its_date()
    {
        using var fixture = new Fixture(adjusted: true);
        fixture.Draw();
        fixture.MoveTo(24 + 7, 10);

        Assert.NotEqual("Chart still shows 07:10", fixture.Chart.Note);
        Assert.Contains("07:10", fixture.Chart.Note, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_live_tick_inside_the_minute_isnt_a_lag()
    {
        using var fixture = new Fixture(adjusted: true);
        fixture.Draw();
        fixture.Time.MoveTo(PassageCheckFixture.Departure.AddSeconds(20));
        fixture.Settle();

        Assert.True(fixture.Adjustment.IsUpdatingIn(null));
        Assert.Null(fixture.Chart.Note);
    }

    // ── Show on chart (D15) ─────────────────────────────────────────

    [AvaloniaFact]
    public void With_adjustment_off_the_tab_offers_to_show_the_water_level_on_the_chart()
    {
        using var fixture = new Fixture();
        using var host = fixture.Show();
        Assert.Equal(Strings.CrossSection_ChartNotAdjusted, host.Find<TextBlock>("CrossSection.ChartNote").Text);

        // Moving the time never changes the setting; only the button does.
        fixture.MoveTo(8, 30);
        Assert.Equal(WaterLevelAdjustmentMode.Off, fixture.Settings.WaterLevelAdjustment);

        host.Click(host.Find<Button>("CrossSection.ShowOnChart"));
        host.Settle();
        Assert.Equal(WaterLevelAdjustmentMode.AtViewTime, fixture.Settings.WaterLevelAdjustment);
        Assert.False(host.IsShown("CrossSection.ShowOnChart"));
        Assert.Equal(Strings.CrossSection_ChartStillCharted, fixture.Chart.Note);

        fixture.Draw();
        Assert.Null(fixture.Chart.Note);
    }

    [AvaloniaFact]
    public void Without_a_water_level_on_the_line_there_is_nothing_to_say()
    {
        using var fixture = new Fixture(depthDatum: 12); // another datum: the level isn't applied
        Assert.Null(fixture.Chart.Note);
        Assert.False(fixture.Chart.CanShowOnChart);
    }

    [AvaloniaFact]
    public void Depths_the_chart_leaves_out_for_their_datum_are_named()
    {
        using var fixture = new Fixture(adjusted: true, depthDatum: null);
        fixture.Draw();
        Assert.Equal(Strings.CrossSection_ChartUndeclaredDatum, fixture.Chart.Note);
        Assert.False(fixture.Chart.CanShowOnChart);

        // "Apply anyway when datum is not declared".
        fixture.Settings.SetUndeclared(true);
        fixture.Draw();
        Assert.Null(fixture.Chart.Note);
    }

    [AvaloniaFact]
    public void A_product_the_chart_never_adjusts_is_named_and_Show_on_chart_isnt_offered()
    {
        using var fixture = new Fixture(isS57: true);
        Assert.Equal(["S-57"], fixture.Service.Current!.DepthSpecs);
        Assert.Equal(Strings.CrossSection_ChartNotAdjusted, fixture.Chart.Note);
        Assert.False(fixture.Chart.CanShowOnChart);

        fixture.Settings.Set(WaterLevelAdjustmentMode.AtViewTime);
        Assert.Equal("The chart doesn't add the water level to S-57 depths", fixture.Chart.Note);
        Assert.False(fixture.Chart.IsCatchingUp);
    }

    // ── Split map (D3) ──────────────────────────────────────────────

    [AvaloniaFact]
    public void Each_map_of_a_split_draws_the_width_at_its_own_time_and_the_tab_names_the_active_one()
    {
        using var fixture = new Fixture(adjusted: true);
        using var host = fixture.Show();
        Assert.False(host.IsShown("CrossSection.Map"));

        var (one, two) = fixture.Time.Split(PassageCheckFixture.Departure, At(9, 0));
        fixture.Panes.Set(new TimelinePane(one.Id, 1, "Map 1"), new TimelinePane(two.Id, 2, "Low water"));
        var (first, second) = (new Layers(), new Layers());
        using var left = Overlay(fixture, first, one.Id);
        using var right = Overlay(fixture, second, two.Id);
        fixture.Settle();
        host.Settle();

        // High water in map 1 covers the shoal; in map 2 it splits the line.
        Assert.Equal("Map 1", host.Find<TextBlock>("CrossSection.Map").Text);
        Assert.Contains("07:10", fixture.Tab.TimeText, StringComparison.Ordinal);
        Assert.Equal(fixture.Tab.WidthText, first.WidthLabel());
        Assert.NotEqual(first.WidthLabel(), second.WidthLabel());
        var highWater = fixture.Tab.WidthText;

        fixture.Time.Views.Activate(two);
        fixture.Settle();
        host.Settle();
        Assert.Equal("Low water", host.Find<TextBlock>("CrossSection.Map").Text);
        Assert.Contains("09:00", fixture.Tab.TimeText, StringComparison.Ordinal);
        Assert.Equal(second.WidthLabel(), fixture.Tab.WidthText);
        Assert.Equal(highWater, first.WidthLabel());

        fixture.Panes.Set(new TimelinePane(two.Id, 1, "Low water"));
        Assert.Null(fixture.Chart.MapName);
    }

    [AvaloniaFact]
    public void The_notice_is_about_the_active_maps_own_chart()
    {
        using var fixture = new Fixture(adjusted: true);
        var (one, two) = fixture.Time.Split(PassageCheckFixture.Departure, At(9, 0));
        fixture.Settle();
        fixture.Adjustment.MarkApplied(one.Id, fixture.Adjustment.Requested(one.Id));
        fixture.Adjustment.MarkApplied(two.Id, fixture.Adjustment.Requested(two.Id));
        Assert.Null(fixture.Chart.Note);

        // Map 2 falls behind: map 1's section has nothing to say about it.
        fixture.Time.Times.SetTime(two.Id, At(10, 0).UtcDateTime);
        fixture.Settle();
        Assert.Null(fixture.Chart.Note);

        fixture.Time.Views.Activate(two);
        fixture.Settle();
        Assert.Equal("Chart still shows 09:00", fixture.Chart.Note);
    }

    private static DateTimeOffset At(int hour, int minute) =>
        new(PassageCheckFixture.WaterStart.Date.AddHours(hour).AddMinutes(minute));

    private static CrossSectionOverlayController Overlay(Fixture fixture, Layers layers, MapViewId map) =>
        new(layers, fixture.Service, map, new StubMeasureOverlayAppearanceProvider(), a => a(), () => { });

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    private sealed class Panes : ITimelinePanes
    {
        IReadOnlyList<TimelinePane> ITimelinePanes.Panes => _panes;

        private IReadOnlyList<TimelinePane> _panes = [];

        public MapViewId? Active => null;

        public event Action? Changed;

        public void Set(params TimelinePane[] panes)
        {
            _panes = panes;
            Changed?.Invoke();
        }

        public bool Draws(string datasetId, MapViewId map) => true;

        public void Activate(MapViewId map)
        {
        }
    }

    /// <summary>A map's layers, for the width drawn on it.</summary>
    private sealed class Layers : IMapLayerCollection
    {
        private ILayer? _tool;

        public string? WidthLabel() => Assert.IsType<MemoryLayer>(_tool).Features
            .SelectMany(f => f.Styles.OfType<Mapsui.Styles.LabelStyle>().Select(s => s.GetLabelText(f)))
            .SingleOrDefault(t => t is not ("A" or "B"));

        public void AddToolLayer(ILayer layer) => _tool = layer;

        public void RemoveToolLayer(ILayer layer) => _tool = null;

        public void SetBasemapLayer(ILayer? layer)
        {
        }

        public void AddOverlayLayer(ILayer layer)
        {
        }

        public void RemoveOverlayLayer(ILayer layer)
        {
        }

        public void AddRouteLayer(ILayer layer)
        {
        }

        public void RemoveRouteLayer(ILayer layer)
        {
        }
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(bool adjusted = false, int? depthDatum = PassageCheckFixture.Lat, bool isS57 = false)
        {
            var data = new PassageCheckFixture(
                tide: PassageCheckFixture.HighWaterUntil0750,
                depthDatum: depthDatum,
                s101FallbackUntilLon: isS57 ? 1 : null);
            var catalog = isS57
                ? new PassageCheckFixture.FixedCatalog([.. data.Catalog.Datasets.Select(d => d.Spec.Name == "S-101" ? d with { Spec = new SpecRef("S-57", d.Spec.Edition) } : d)])
                : data.Catalog;
            Time = TestTime.PinnedAt(PassageCheckFixture.Departure);
            Service = new CrossSectionService(
                State,
                catalog,
                PassageCheckFixture.NewSources(),
                Time.Times,
                new RoutesService(new ClockViewTime(TimeProvider.System)),
                mariner: null,
                new Utc(),
                action => Dispatcher.UIThread.Post(action));
            Adjustment = new ChartWaterLevelAdjustmentService(Settings, Time.Times, new ChartWaterLevelAdjustmentServiceTests.Catalog());
            if (adjusted)
                Settings.Set(WaterLevelAdjustmentMode.AtViewTime);
            Chart = new CrossSectionChartViewModel(
                Service, Adjustment, () => Settings.Set(WaterLevelAdjustmentMode.AtViewTime), new Utc());
            Chart.AttachPanes(Panes);
            Tab = new CrossSectionViewModel(Service, Chart, mariner: null, new Utc());
            State.SetLine(A, B);
            Service.SetEdits(new CrossSectionEdits { Needed = Depth.FromMetres(isS57 ? 1 : 12) });
            Settle();
        }

        public CrossSectionState State { get; } = new();

        public CrossSectionService Service { get; }

        public ChartWaterLevelAdjustmentServiceTests.Settings Settings { get; } = new();

        public ChartWaterLevelAdjustmentService Adjustment { get; }

        public Panes Panes { get; } = new();

        public CrossSectionChartViewModel Chart { get; }

        public CrossSectionViewModel Tab { get; }

        public TestTime Time { get; }

        /// <summary>The chart draws what it was last asked to.</summary>
        public void Draw() => Adjustment.MarkApplied(null, Adjustment.Requested(null));

        public void MoveTo(int hour, int minute)
        {
            Time.MoveTo(At(hour, minute));
            Settle();
        }

        public void Settle()
        {
            Dispatcher.UIThread.RunJobs();
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while ((Service.IsBuilding || Service.OverDay.IsBuilding) && DateTime.UtcNow < deadline)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(5);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.False(Service.IsBuilding || Service.OverDay.IsBuilding, "Timed out waiting for the section.");
            Assert.Null(Service.Error);
        }

        public ViewHost Show()
        {
            var host = ViewHost.Show(new CrossSectionView { DataContext = Tab }, width: 1000, height: 420);
            host.Settle();
            return host;
        }

        public void Dispose()
        {
            Adjustment.Dispose();
            Service.Dispose();
        }
    }
}
