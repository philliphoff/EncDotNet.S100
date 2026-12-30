using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Mcp.Tools.Tests.Fakes;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.McpTools;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tools;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Activities;
using EncDotNet.S100.Viewer.Views;
using Mapsui;
using Mapsui.Layers;
using Mapsui.UI.Avalonia;
using Phase = EncDotNet.S100.Viewer.Tools.CrossSectionState.CrossSectionPhase;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The cross section (#2126): its line, map tool, background section, tab and
/// MCP tools, over <see cref="PassageCheckFixture"/>'s synthetic S-102 and
/// S-104 (15 m deep, a 9 m shoal at 0.105–0.115° E, 0.5 m of tide 06:00–12:00).
/// </summary>
public sealed class CrossSectionTests : IDisposable
{
    /// <summary>West to east over the shoal, clear of the route along the equator.</summary>
    private static readonly GeoPosition OverShoalA = new(0.005, 0.095);
    private static readonly GeoPosition OverShoalB = new(0.005, 0.130);

    /// <summary>Across the route's leg 3 → 4, in 15 m.</summary>
    private static readonly GeoPosition AcrossA = new(-0.005, 0.05);
    private static readonly GeoPosition AcrossB = new(0.005, 0.05);

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public CrossSectionTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    // ── The line (D1–D3) ────────────────────────────────────────────

    [Fact]
    public void Two_clicks_place_the_line_and_B_follows_the_pointer_between_them()
    {
        var state = new CrossSectionState();
        var placed = 0;
        state.Placed += (_, _) => placed++;

        state.Click(AcrossA);
        Assert.False(state.HasSection);
        state.Hover(new GeoPosition(0, 0.05));
        Assert.Equal(new GeoPosition(0, 0.05), state.B);
        Assert.Equal(Phase.PlacingB, state.Phase);
        Assert.Equal(0, placed);

        state.Click(AcrossB);
        Assert.Equal((AcrossA, AcrossB), state.Line);
        Assert.Equal(1, placed);
        Assert.False(state.Hover(AcrossA)); // placed: B stays
    }

    [Fact]
    public void Backspace_takes_back_B_then_the_line()
    {
        var state = new CrossSectionState();
        state.SetLine(AcrossA, AcrossB);

        Assert.True(state.Backstep());
        Assert.Equal(Phase.PlacingB, state.Phase);
        Assert.True(state.HasSection); // the tab stays while B moves
        Assert.True(state.Backstep());
        Assert.False(state.HasSection);
        Assert.False(state.Backstep());
    }

    [Fact]
    public void Leaving_the_tool_keeps_the_section_and_puts_back_one_being_redrawn()
    {
        var state = new CrossSectionState { IsToolActive = true };
        state.SetLine(AcrossA, AcrossB);
        state.Click(OverShoalA); // a new line starts
        Assert.True(state.HasSection);

        state.IsToolActive = false;

        Assert.Equal((AcrossA, AcrossB), state.Line);
        Assert.Equal(Phase.Placed, state.Phase);
    }

    [Fact]
    public void Swap_mirrors_the_line_and_keeps_the_marked_point_in_place()
    {
        var state = new CrossSectionState();
        state.SetLine(AcrossA, AcrossB);
        state.SetCursor(200);

        state.Swap(lengthMetres: 1000);

        Assert.Equal((AcrossB, AcrossA), state.Line);
        Assert.Equal(800, state.Cursor);
    }

    [Fact]
    public void An_end_cannot_be_put_on_the_other()
    {
        var state = new CrossSectionState();
        state.SetLine(AcrossA, AcrossB);
        Assert.False(state.SetEnd(first: true, AcrossB));
        Assert.Throws<ArgumentException>(() => state.SetLine(AcrossA, AcrossA));
        Assert.Equal((AcrossA, AcrossB), state.Line);
    }

    [AvaloniaFact]
    public void The_tool_draws_drags_and_moves_the_line_with_the_pointer()
    {
        var control = new MapControl { Width = 300, Height = 300 };
        using var host = ViewHost.Show(control, width: 300, height: 300);
        string? summary = null;
        var context = new MapToolContext(
            control,
            s => summary = s,
            p => new GeoPosition(48 - (p.Y / 100), -123 + (p.X / 100)),
            g => new Point((g.Longitude + 123) * 100, (48 - g.Latitude) * 100));
        var state = new CrossSectionState();
        var tools = new MapToolController();
        tools.Register(new CrossSectionTool(state));
        tools.Initialize(context);
        tools.Activate(CrossSectionTool.ToolId);
        control.AddHandler(InputElement.PointerPressedEvent, (_, e) => tools.OnPointerPressed(context, e), RoutingStrategies.Tunnel);
        control.AddHandler(InputElement.PointerMovedEvent, (_, e) => tools.OnPointerMoved(context, e), RoutingStrategies.Tunnel);
        control.AddHandler(InputElement.PointerReleasedEvent, (_, e) => tools.OnPointerReleased(context, e), RoutingStrategies.Tunnel);
        Assert.False(string.IsNullOrEmpty(summary));

        Drag(new Point(50, 50), new Point(50, 50));
        host.Window.MouseMove(new Point(100, 50));
        AssertNear(47.5, -122.0, state.B);
        Drag(new Point(150, 50), new Point(150, 50));
        Assert.Equal(Phase.Placed, state.Phase);
        AssertNear(47.5, -121.5, state.B);

        // An end, then the middle.
        Drag(new Point(150, 50), new Point(150, 150));
        AssertNear(47.5, -122.5, state.A);
        AssertNear(46.5, -121.5, state.B);
        Drag(new Point(100, 100), new Point(120, 100));
        AssertNear(47.5, -122.3, state.A);
        AssertNear(46.5, -121.3, state.B);

        // A click on the line holds it; one elsewhere starts a new line.
        Drag(new Point(120, 100), new Point(120, 100));
        Assert.Equal(Phase.Placed, state.Phase);
        Drag(new Point(250, 250), new Point(250, 250));
        Assert.Equal(Phase.PlacingB, state.Phase);
        AssertNear(45.5, -120.5, state.A);

        void Drag(Point from, Point to)
        {
            host.Window.MouseMove(from);
            host.Window.MouseDown(from, MouseButton.Left);
            host.Window.MouseMove(to);
            host.Window.MouseUp(to, MouseButton.Left);
            host.Settle();
        }

        static void AssertNear(double latitude, double longitude, GeoPosition? actual)
        {
            var p = Assert.NotNull(actual);
            Assert.Equal(latitude, p.Latitude, 6);
            Assert.Equal(longitude, p.Longitude, 6);
        }
    }

    // ── The needed depth (D8) ───────────────────────────────────────

    [Fact]
    public void The_need_comes_from_the_crossed_leg_then_the_deepest_then_the_safety_depth()
    {
        var route = new PassageCheckFixture().Route;
        var safety = Depth.FromMetres(20);

        var crossed = CrossSectionNeed.Resolve(AcrossA, AcrossB, route, safety, CrossSectionEdits.None);
        Assert.Equal(CrossSectionNeedSource.CrossedLeg, crossed.Source);
        Assert.Equal(12, crossed.Needed.TotalMetres, 6); // 11 m draft + 1 m UKC
        Assert.False(crossed.IsEdited);

        var away = CrossSectionNeed.Resolve(OverShoalA, OverShoalB, route, safety, CrossSectionEdits.None);
        Assert.Equal(CrossSectionNeedSource.DeepestLeg, away.Source);

        var none = CrossSectionNeed.Resolve(AcrossA, AcrossB, null, safety, CrossSectionEdits.None);
        Assert.Equal(CrossSectionNeedSource.SafetyDepth, none.Source);
        Assert.Equal(20, none.Needed.TotalMetres, 6);
    }

    [Fact]
    public void Typed_values_replace_the_routes_for_this_section()
    {
        var route = new PassageCheckFixture().Route;
        var edits = new CrossSectionEdits { Draft = Depth.FromMetres(8), Needed = Depth.FromMetres(3) };

        var need = CrossSectionNeed.Resolve(AcrossA, AcrossB, route, Depth.FromMetres(20), edits);

        Assert.Equal(9, need.Needed.TotalMetres, 6); // Needed is for a section without a draft
        Assert.True(need.IsEdited);
        Assert.Equal(3, CrossSectionNeed.Resolve(AcrossA, AcrossB, null, Depth.FromMetres(20), edits).Needed.TotalMetres, 6);
    }

    // ── The section (§4) ────────────────────────────────────────────

    [AvaloniaFact]
    public void The_shoal_splits_the_line_into_two_stretches_never_added_together()
    {
        using var fixture = new Fixture();
        fixture.Place(OverShoalA, OverShoalB);

        var evaluation = fixture.Current.Active;
        Assert.Equal(2, evaluation.Stretches.Count);
        Assert.Equal(evaluation.Stretches.Max(s => s.Width.TotalMetres), evaluation.NavigableWidth!.Value.TotalMetres);
        Assert.Equal(15.5, evaluation.DeepestDepth!.Value.TotalMetres, 3);
    }

    [AvaloniaFact]
    public void A_result_for_an_older_line_is_dropped()
    {
        using var fixture = new Fixture();
        var held = new TaskCompletionSource();
        var holds = 0;
        // Ignores the cancellation, as a slow read would.
        fixture.Service.HoldHook = _ => Interlocked.Increment(ref holds) == 1 ? held.Task : Task.CompletedTask;
        var seen = new List<GeoPosition>();
        fixture.Service.Changed += (_, _) =>
        {
            if (fixture.Service.Current is { } c && !fixture.Service.IsStale)
                seen.Add(c.Section.A);
        };

        fixture.State.SetLine(AcrossA, AcrossB);
        Wait(() => Volatile.Read(ref holds) == 1);
        fixture.State.SetLine(OverShoalA, OverShoalB);
        held.SetResult();
        fixture.Settle();

        Assert.Equal(OverShoalA, fixture.Current.Section.A);
        Assert.DoesNotContain(AcrossA, seen);
    }

    [AvaloniaFact]
    public void The_section_follows_the_view_time_without_reading_the_depths_again()
    {
        using var fixture = new Fixture(tide: PassageCheckFixture.HighWaterUntil0750);
        fixture.Place(OverShoalA, OverShoalB);
        var section = fixture.Current.Section;
        Assert.Single(fixture.Current.Active.Stretches); // 9 + 4 m clears 12 m

        fixture.Time.MoveTo(new DateTimeOffset(PassageCheckFixture.WaterStart.AddHours(3)));
        fixture.Settle();

        Assert.Same(section, fixture.Current.Section);
        Assert.Equal(2, fixture.Current.Active.Stretches.Count);
    }

    [AvaloniaFact]
    public void Each_map_gets_the_section_at_its_own_time()
    {
        using var fixture = new Fixture(tide: PassageCheckFixture.HighWaterUntil0750);
        var (one, two) = fixture.Time.Split(PassageCheckFixture.Departure, new DateTimeOffset(PassageCheckFixture.WaterStart.AddHours(3)));
        fixture.Place(OverShoalA, OverShoalB);

        Assert.Single(fixture.Current.For(one.Id).Stretches);
        Assert.Equal(2, fixture.Current.For(two.Id).Stretches.Count);
    }

    [AvaloniaFact]
    public void High_and_low_water_need_the_whole_day()
    {
        using var fixture = new Fixture(tide: PassageCheckFixture.HighWaterUntil0750);
        fixture.Place(OverShoalA, OverShoalB);
        Assert.Null(fixture.Current.HighWater); // the data is 06:00–12:00
        Assert.Null(fixture.Current.LowWater);

        var start = PassageCheckFixture.WaterStart;
        var (high, low) = CrossSectionService.Tides(fixture.Current.Section, (start, start.AddHours(6)));
        Assert.Equal(4, high!.Height.TotalMetres, 3);
        Assert.Equal(0.5, low!.Height.TotalMetres, 3);
    }

    // ── The map (D3, D4) ────────────────────────────────────────────

    [AvaloniaFact]
    public void The_line_is_drawn_on_the_map_until_the_section_is_closed()
    {
        using var fixture = new Fixture();
        var layers = new FakeLayers();
        using var overlay = new CrossSectionOverlayController(
            layers, fixture.Service, new MapViewId("map-1"), new StubMeasureOverlayAppearanceProvider(), a => a(), () => { });
        var layer = Assert.IsType<MemoryLayer>(Assert.Single(layers.Tools));
        Assert.Empty(layer.Features);

        fixture.Place(OverShoalA, OverShoalB);
        var withoutCursor = layer.Features.Count();
        Assert.True(withoutCursor >= 5); // the line, two stretches, A and B
        fixture.State.SetCursor(100);
        Assert.True(layer.Features.Count() > withoutCursor);

        fixture.State.Close();
        Assert.Empty(layer.Features);
    }

    [Fact]
    public void The_map_moves_only_as_far_as_the_line_needs()
    {
        var shown = new MRect(0, 0, 1000, 1000);
        Assert.Equal(default, CrossSectionPresenter.Reframe(shown, new MPoint(200, 200), new MPoint(800, 800)));

        var (centre, extent) = CrossSectionPresenter.Reframe(shown, new MPoint(200, -100), new MPoint(800, 300));
        Assert.Null(extent);
        Assert.Equal(500, centre!.X, 6);
        Assert.Equal(500 - 250, centre.Y, 6); // its low end goes to the 150 m margin

        (centre, extent) = CrossSectionPresenter.Reframe(shown, new MPoint(-2000, 0), new MPoint(2000, 0));
        Assert.Null(centre);
        Assert.True(extent!.MinX < -2000 && extent.MaxX > 2000);
    }

    [AvaloniaFact]
    public void Placing_B_opens_the_tab_and_closing_the_section_goes_back()
    {
        using var fixture = new Fixture();
        using var visibility = new CrossSectionVisibilitySource(fixture.State);
        var timeline = new Tab(ShellLayoutViewModel.TimelineTabId) { IsVisible = true };
        var section = new Tab(ShellLayoutViewModel.CrossSectionTabId);
        visibility.VisibilityChanged += visible => section.IsVisible = visible;
        var path = Path.Combine(Path.GetTempPath(), $"viewer-tests-{Guid.NewGuid():N}.json");
        try
        {
            var timelineVm = new TimelineViewModel(fixture.Time.View, null, dispatch: a => a(), refresher: null, progress: null, scope: null, library: null);
            var layout = new ShellLayoutViewModel(new ViewerSettings { SettingsFilePath = path }, [timeline, section], timelineVm, a => a());
            fixture.State.Placed += (_, _) => layout.ShowCrossSection();
            layout.SelectedBottomTab = timeline;
            layout.IsBottomDockOpen = false;

            fixture.Place(AcrossA, AcrossB);
            Assert.True(layout.IsCrossSectionTabSelected);
            Assert.True(layout.IsBottomDockOpen);

            // Placing again doesn't forget what was there first.
            fixture.Place(OverShoalA, OverShoalB);
            fixture.State.Close();
            Assert.Same(timeline, layout.SelectedBottomTab);
            Assert.False(layout.IsBottomDockOpen);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── The tab (D4–D10, D16–D20) ───────────────────────────────────

    [AvaloniaFact]
    public void The_tab_states_the_width_the_need_and_the_other_stretch()
    {
        using var fixture = new Fixture();
        fixture.Place(OverShoalA, OverShoalB);
        using var host = fixture.ShowTab();

        var widest = CrossSectionText.Widest(fixture.Current.Active)!;
        var width = host.Find<TextBlock>("CrossSection.Width");
        Assert.Contains(CrossSectionText.Metres(widest.Width.TotalMetres), width.Text);
        Assert.Contains("12", host.Find<TextBlock>("CrossSection.Need").Text);
        Assert.Single(fixture.Tab.Others);
        Assert.True(host.IsShown("CrossSection.Plot"));
        Assert.True(host.IsShown("CrossSection.Draft"));
        Assert.False(host.IsShown("CrossSection.NeededDepth"));
        Assert.Contains("102FIXTURE", host.Find<TextBlock>("CrossSection.Sources").Text);
        Assert.Contains("104FIXTURE", host.Find<TextBlock>("CrossSection.Sources").Text);
        Assert.True(host.Find<CrossSectionPlotControl>("CrossSection.Plot").VerticalStretch > 1);
        Assert.NotEmpty(host.CaptureFrame()); // it draws
    }

    [AvaloniaFact]
    public void The_plot_makes_room_for_long_level_labels()
    {
        double? Room(string label)
        {
            var plot = new CrossSectionPlotControl { Plot = new() { Length = 100, Points = [], SurfaceLabel = label } };
            using var host = ViewHost.Show(plot, width: 600, height: 300);
            return plot.LabelRoom;
        }

        Assert.Equal(104, Room("Level +0.5 m"));
        Assert.True(Room("Vannstand i sentrum +0.5 m") > 104);
        Assert.Equal(240, Room(new string('W', 200)));
    }

    [AvaloniaFact]
    public void A_typed_draft_is_marked_and_reset_goes_back_to_the_routes()
    {
        using var fixture = new Fixture();
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();
        Assert.False(host.IsShown("CrossSection.Reset"));

        Type(host, "CrossSection.Draft", "15");
        fixture.Settle();
        host.Settle();
        Assert.Equal(16, fixture.Current.Need.Needed.TotalMetres, 6);
        Assert.Empty(fixture.Current.Active.Stretches); // 15.5 m of water
        Assert.Contains("0.5", host.Find<TextBlock>("CrossSection.Need").Text);
        Assert.True(host.IsShown("CrossSection.Changed"));
        Assert.Equal(11, Assert.Single(Routing.RouteEtas.ToPassageLegs(fixture.Route).Select(l => l.Draft!.Value.TotalMetres).Distinct()), 6);

        host.Click(host.Find<Button>("CrossSection.Reset"));
        fixture.Settle();
        host.Settle();
        Assert.Equal(12, fixture.Current.Need.Needed.TotalMetres, 6);
        Assert.False(host.IsShown("CrossSection.Changed"));
    }

    [AvaloniaFact]
    public void Without_a_route_the_safety_depth_is_the_need_and_can_be_changed()
    {
        using var fixture = new Fixture(withRoute: false);
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();

        Assert.True(host.IsShown("CrossSection.NeededDepth"));
        Assert.False(host.IsShown("CrossSection.Draft"));
        Type(host, "CrossSection.NeededDepth", "5");
        fixture.Settle();
        Assert.Equal(5, fixture.Current.Need.Needed.TotalMetres, 6);

        // Typed values go with the section.
        fixture.State.Close();
        fixture.Place(AcrossA, AcrossB);
        Assert.False(fixture.Current.Need.IsEdited);
    }

    [AvaloniaFact]
    public void A_typed_position_moves_an_end_and_one_that_cant_be_read_says_why()
    {
        using var fixture = new Fixture();
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();

        Type(host, "CrossSection.EndB", "0.004, 0.06");
        Assert.Equal(0.004, fixture.State.B!.Value.Latitude, 6);
        Assert.Equal(0.06, fixture.State.B!.Value.Longitude, 6);

        Type(host, "CrossSection.EndB", "nowhere");
        Assert.NotNull(fixture.Tab.BError);
        Assert.Equal(0.06, fixture.State.B!.Value.Longitude, 6);
        host.Press(PhysicalKey.Escape);
        Assert.Null(fixture.Tab.BError);
        Assert.NotEqual("nowhere", fixture.Tab.BText);
    }

    [AvaloniaFact]
    public void Typing_again_after_Enter_survives_the_section_finishing()
    {
        using var fixture = new Fixture();
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();
        var release = new TaskCompletionSource();
        fixture.Service.HoldHook = token => release.Task.WaitAsync(token);
        Type(host, "CrossSection.EndB", "0.004, 0.06");

        // Enter kept the focus; the new section lands between two keys.
        host.Find<TextBox>("CrossSection.EndB").SelectAll();
        host.Type("0.004, 0.0");
        release.SetResult();
        fixture.Settle();
        host.Type("7");
        host.Press(PhysicalKey.Enter);

        Assert.Equal(0.07, fixture.State.B!.Value.Longitude, 6);
    }

    [AvaloniaFact]
    public void Editing_keys_in_a_field_do_not_reach_the_map_tool()
    {
        using var fixture = new Fixture();
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();
        // What the main window does with them while a tool is on, as it is once B is placed.
        MapToolKeys.Attach(
            host.Window,
            commit: new CommunityToolkit.Mvvm.Input.RelayCommand(() => Assert.Fail("Enter reached the tool.")),
            backstep: new CommunityToolkit.Mvvm.Input.RelayCommand(() => fixture.State.Backstep()));

        foreach (var id in new[] { "CrossSection.Draft", "CrossSection.EndA" })
        {
            var box = host.Find<TextBox>(id);
            box.Focus();
            box.SelectAll();
            host.Type("12");
            host.Press(PhysicalKey.Backspace);
            Assert.Equal("1", box.Text);
            Assert.Equal(Phase.Placed, fixture.State.Phase);
            host.Press(PhysicalKey.Enter);
        }

        // With the plot focused, Backspace is the tool's.
        host.Find<CrossSectionPlotControl>("CrossSection.Plot").Focus();
        host.Press(PhysicalKey.Backspace);
        Assert.Equal(Phase.PlacingB, fixture.State.Phase);
    }

    [AvaloniaFact]
    public void The_keyboard_marks_a_point_and_the_readout_adds_up()
    {
        using var fixture = new Fixture();
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();
        var readout = host.Find<TextBlock>("CrossSection.Readout");
        Assert.Contains("15.5", readout.Text); // the deepest point until one is marked

        host.Find<CrossSectionPlotControl>("CrossSection.Plot").Focus();
        host.Press(PhysicalKey.Home);
        Assert.Equal(0, fixture.State.Cursor);
        host.Press(PhysicalKey.ArrowRight);
        Assert.Equal(fixture.Current.Section.Length.TotalMetres / 100, fixture.State.Cursor!.Value, 3);
        Assert.Contains("15", readout.Text);
        Assert.Contains("0.5", readout.Text);
        Assert.Contains("15.5", readout.Text);
    }

    [Theory]
    [InlineData(9.64, 4.94)]
    [InlineData(9.66, -0.46)]
    [InlineData(1.25, 2.25)]
    public void The_printed_sum_is_of_the_printed_parts(double charted, double level)
    {
        var depth = new ChartedDepth(charted, ChartedDepthKind.Bathymetry, null, null, "102", null, null);
        var text = CrossSectionViewModel.DepthAt(depth, isLand: false, Length.FromMetres(level), DepthUnit.Metres);
        var c = Math.Round(charted, 1, MidpointRounding.AwayFromZero);
        var l = Math.Round(level, 1, MidpointRounding.AwayFromZero);
        Assert.Contains((c + l).ToString("0.0", CultureInfo.InvariantCulture), text);
        Assert.Contains(Math.Abs(l).ToString("0.0", CultureInfo.InvariantCulture), text);
    }

    [AvaloniaFact]
    public void Outside_the_water_level_data_there_is_no_width_and_a_way_back()
    {
        using var fixture = new Fixture();
        fixture.Time.MoveTo(new DateTimeOffset(PassageCheckFixture.WaterStart.AddDays(2)));
        fixture.Place(AcrossA, AcrossB);
        using var host = fixture.ShowTab();

        Assert.Null(fixture.Current.Active.NavigableWidth);
        Assert.False(fixture.Tab.IsNavigable);
        Assert.False(fixture.Tab.IsTooShallow);
        Assert.Null(fixture.Tab.Plot!.Needed);
        Assert.NotEmpty(fixture.Tab.Notes);

        host.Click(host.Find<Button>("CrossSection.GoToData"));
        fixture.Settle();
        host.Settle();
        Assert.Equal(PassageCheckFixture.WaterStart.AddHours(6), fixture.Time.CurrentTime);
        Assert.NotNull(fixture.Current.Active.NavigableWidth);
        Assert.False(host.IsShown("CrossSection.GoToData"));
    }

    [AvaloniaFact]
    public void A_datum_mismatch_is_said_in_words_and_the_level_left_out()
    {
        using var fixture = new Fixture(depthDatum: 12);
        fixture.Place(AcrossA, AcrossB);

        Assert.False(fixture.Current.Active.HasSurface);
        Assert.Contains(Viewer.Resources.Strings.CrossSection_NoteLevelDatum, fixture.Tab.Notes);
        Assert.Null(fixture.Tab.Plot!.SurfaceLabel);
    }

    [AvaloniaFact]
    public void Where_there_is_no_depth_the_plot_has_a_gap_and_the_notes_say_so()
    {
        using var fixture = new Fixture();
        fixture.Place(new GeoPosition(0.005, 0.18), new GeoPosition(0.005, 0.2)); // the grid ends at 0.19° E

        var gap = Assert.Single(fixture.Tab.Plot!.Gaps);
        Assert.Equal(Viewer.Resources.Strings.CrossSection_PlotNoDepth, gap.Label);
        Assert.Contains(Viewer.Resources.Strings.CrossSection_NoteNoDepth, fixture.Tab.Notes);
        Assert.True(CrossSectionText.Widest(fixture.Current.Active)!.IsAtLeast);
    }

    [AvaloniaFact]
    public async Task The_plot_draws_when_another_thread_used_its_type_first()
    {
        // A static pen, brush or dash style that's an AvaloniaObject belongs to
        // the thread that first touches the type, and can't be drawn from others.
        var type = typeof(CrossSectionPlotControl);
        await Task.Run(() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(type.TypeHandle), Token);

        using var fixture = new Fixture();
        fixture.Place(OverShoalA, OverShoalB);
        using var host = fixture.ShowTab();
        Assert.NotEmpty(host.CaptureFrame());

        // Another test may have touched the type first, so look at the fields too.
        Assert.DoesNotContain(
            type.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic),
            f => f.GetValue(null) is AvaloniaObject);
    }

    [Theory]
    [InlineData(10, 5, 2)]
    [InlineData(1, 5, 0.2)]
    [InlineData(7300, 10, 1000)]
    [InlineData(0, 5, 1)]
    public void Axis_steps_are_round_numbers(double span, int count, double expected) =>
        Assert.Equal(expected, CrossSectionPlotControl.NiceStep(span, count), 9);

    // ── MCP ─────────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task An_agent_sets_reads_and_clears_the_shown_section()
    {
        using var fixture = new Fixture();
        var set = new SetCrossSectionTool(fixture.Service, new DispatcherRouteEditInvoker());
        var get = new GetCrossSectionTool(fixture.Service, new DispatcherRouteEditInvoker());
        var clear = new ClearCrossSectionTool(fixture.Service, new DispatcherRouteEditInvoker());

        Assert.False(Value(await get.InvokeAsync(Token)).Shown);
        var shown = Value(await set.InvokeAsync(Json("[0.005, 0.095]"), Json("\"0.005, 0.130\""), null, null, null, null, null, Token));
        Assert.True(shown.Shown);
        Assert.Equal(2, shown.Stretches.Count);
        Assert.Equal(shown.Stretches.Max(s => s.WidthMetres), shown.NavigableWidthMetres);
        Assert.Equal(12, shown.Need!.NeededDepthMetres, 6);
        Assert.Equal("deepest_leg", shown.Need.Source);
        Assert.Equal(0.5, shown.WaterLevel!.HighestMetres!.Value, 3);
        Assert.Equal("102FIXTURE", Assert.Single(shown.DepthDatasets));

        // Only what's given changes.
        shown = Value(await set.InvokeAsync(null, null, 7, null, null, null, null, Token));
        Assert.Equal(8, shown.Need!.NeededDepthMetres, 6);
        Assert.True(shown.Need.Edited);
        Assert.Single(shown.Stretches);
        shown = Value(await set.InvokeAsync(null, null, null, null, null, null, true, Token));
        Assert.False(shown.Need!.Edited);

        Assert.False(Value(await clear.InvokeAsync(Token)).Shown);
        Assert.False(fixture.State.HasSection);
    }

    [AvaloniaFact]
    public async Task Refused_arguments_change_nothing()
    {
        using var fixture = new Fixture();
        var set = new SetCrossSectionTool(fixture.Service, new DispatcherRouteEditInvoker());
        var a = Json("[0.005, 0.095]");
        var b = Json("[0.005, 0.130]");

        Assert.True((await set.InvokeAsync(a, null, null, null, null, null, null, Token)).TryGetError(out _));
        Assert.True((await set.InvokeAsync(a, a, null, null, null, null, null, Token)).TryGetError(out _));
        Assert.True((await set.InvokeAsync(a, Json("\"nowhere\""), null, null, null, null, null, Token)).TryGetError(out _));
        Assert.True((await set.InvokeAsync(a, b, 0, null, null, null, null, Token)).TryGetError(out _));
        Assert.True((await set.InvokeAsync(a, b, null, null, null, 5, null, Token)).TryGetError(out _)); // the route has a draft
        Assert.False(fixture.State.HasSection);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static void Type(ViewHost host, string id, string text)
    {
        var box = host.Find<TextBox>(id);
        box.Focus();
        box.SelectAll();
        host.Type(text);
        host.Press(PhysicalKey.Enter);
    }

    private static ShownCrossSectionDto Value(ToolResult<ShownCrossSectionDto> result) =>
        result.TryGetValue(out var value) ? value : throw new Xunit.Sdk.XunitException(result.TryGetError(out var e) ? e.Message : "error");

    [AvaloniaFact]
    public void The_section_is_the_same_whether_or_not_a_map_has_shown_its_charts()
    {
        using var loaded = new Fixture();
        loaded.Place(OverShoalA, OverShoalB);
        using var unshown = new Fixture(host: datasets => new LazyDatasetCatalog(datasets));
        unshown.Place(OverShoalA, OverShoalB);

        Assert.Empty(unshown.Current.Unread);
        Assert.Equal(
            loaded.Current.Section.Samples.Select(s => s.Depth?.DepthMeters),
            unshown.Current.Section.Samples.Select(s => s.Depth?.DepthMeters));
        Assert.Equal(loaded.Current.Active.NavigableWidth, unshown.Current.Active.NavigableWidth);
        Assert.Equal(loaded.Current.HighWater, unshown.Current.HighWater);
        Assert.Equal(loaded.Tab.Notes, unshown.Tab.Notes);
    }

    [AvaloniaFact]
    public void Charts_on_the_line_that_could_not_be_read_are_noted()
    {
        using var fixture = new Fixture(host: datasets => new LazyDatasetCatalog(datasets, unreadable: ["102FIXTURE"]));

        fixture.Place(OverShoalA, OverShoalB);

        Assert.Equal(["102FIXTURE"], fixture.Current.Unread);
        Assert.Contains("1 dataset on the line wasn't read, so the section doesn't show it.", fixture.Tab.Notes);

        // Another time keeps the section, and with it what it lacks.
        fixture.Time.Times.SetTime(null, PassageCheckFixture.WaterStart.AddHours(2));
        fixture.Settle();
        Assert.Equal(["102FIXTURE"], fixture.Current.Unread);
    }

    private static void Wait(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(done(), "Timed out waiting for the section.");
    }

    private sealed class Utc : ITimeFormatProvider
    {
        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    private sealed class FakeLayers : IMapLayerCollection
    {
        public List<ILayer> Tools { get; } = [];

        public void SetBasemapLayer(ILayer? layer) { }

        public void AddOverlayLayer(ILayer layer) { }

        public void RemoveOverlayLayer(ILayer layer) { }

        public void AddRouteLayer(ILayer layer) { }

        public void RemoveRouteLayer(ILayer layer) { }

        public void AddToolLayer(ILayer layer) => Tools.Add(layer);

        public void RemoveToolLayer(ILayer layer) => Tools.Remove(layer);
    }

    private sealed class Tab(string id) : IActivityTab
    {
        private bool _isVisible;

        public string Id => id;

        public int Order => 1;

        public string Title => id;

        public string Tooltip => id;

        public object ViewModel { get; } = new();

        public bool PersistAsLastSelected => false;

        public TabDock Dock => TabDock.Bottom;

        public bool AutoOpenOnContentSignal => false;

        public bool IsVisible
        {
            get => _isVisible;
            set
            {
                _isVisible = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsVisible)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public Control CreateView() => new ContentControl();

        public Control CreateIcon() => new ContentControl();
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture(Func<DateTime, float>? tide = null, int? depthDatum = PassageCheckFixture.Lat, bool withRoute = true, Func<IReadOnlyList<LoadedDataset>, IDatasetCatalog>? host = null)
        {
            var data = new PassageCheckFixture(tide: tide, depthDatum: depthDatum);
            Route = data.Route;
            Time = TestTime.PinnedAt(PassageCheckFixture.Departure);
            Service = new CrossSectionService(
                State,
                host?.Invoke(data.Catalog.Datasets) ?? data.Catalog,
                PassageCheckFixture.NewSources(),
                Time.Times,
                withRoute ? data.Routes : new RoutesService(new ClockViewTime(TimeProvider.System)),
                mariner: null,
                new Utc(),
                action => Dispatcher.UIThread.Post(action));
            Tab = new CrossSectionViewModel(Service, CrossSectionChartTests.Unadjusted(Service), mariner: null, new Utc());
        }

        public CrossSectionState State { get; } = new();

        public CrossSectionService Service { get; }

        public CrossSectionViewModel Tab { get; }

        public TestTime Time { get; }

        public Routing.Route Route { get; }

        public CrossSectionSnapshot Current => Assert.IsType<CrossSectionSnapshot>(Service.Current);

        public void Place(GeoPosition a, GeoPosition b)
        {
            State.SetLine(a, b);
            Settle();
        }

        public void Settle()
        {
            Dispatcher.UIThread.RunJobs();
            Wait(() => !Service.IsBuilding);
            Assert.Null(Service.Error);
        }

        public ViewHost ShowTab()
        {
            var host = ViewHost.Show(new CrossSectionView { DataContext = Tab }, width: 1000, height: 420);
            host.Settle();
            return host;
        }

        public void Dispose() => Service.Dispose();
    }
}
