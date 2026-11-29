using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine.Prediction;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The Timeline's cursor per pane and Link times (split map step 3 §2.3 and
/// §2.6, D21, D23, Q3, #1800): dragging a pane's cursor moves it (linked,
/// every pane) and makes it active, an Alt-drag moves it alone, and the
/// link toggle and offset follow.
/// </summary>
public sealed class TimelineCursorsTests
{
    private static readonly DateTime Run = new(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc);
    private static readonly MapViewId Map1 = new("map-1");
    private static readonly MapViewId Map2 = new("map-2");

    /// <summary>The real split, pane source and <see cref="MapTimes"/> over fake maps, and a Timeline over 48 hourly samples.</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Views = new MapViews(
                new MapCapabilityAccessor<IMapViewportController>(),
                new MapCapabilityAccessor<IMapCoordinateConverter>(),
                new MapCapabilityAccessor<IImageRenderer>(),
                new DemandPlannerSet());
            Split = new MapSplitViewModel(Views, new FakePaneHost(Views), () => { });
            Split.Restore(saved: null, restoreViews: true);
            Datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
            Datasets.Entries.Add(new DatasetEntry("/tmp/currents.h5", "S-111"));
            Panes = new TimelinePanes(Split, Datasets);

            var clock = new FakeTimeProvider(new DateTimeOffset(Run.AddHours(5)));
            Range = new TimelineRange { Clock = clock };
            Times = new MapTimes(Views, Range, clock, action => action());
            View = new ActiveViewTime(Times, clock);
            Timeline = new TimelineViewModel(View, null, action => action(), refresher: null, progress: null, scope: null, library: null);
            var samples = Enumerable.Range(0, 49).Select(h => Run.AddHours(h)).ToArray();
            Range.ApplySnapshot(new MapsuiMapTimeSnapshot
            {
                Minimum = samples[0],
                Maximum = samples[^1],
                Current = samples[0],
                Samples = samples,
                CoverageSegments = [new MapsuiMapTimeSegment(samples[0], samples[^1])],
                Datasets = [new MapsuiMapTimedDataset("111US00_currents", samples[0], samples[^1])
                {
                    DatasetId = "currents.h5",
                    ProductSpec = "S-111",
                    Samples = samples,
                }],
            });
            Timeline.AttachPanes(Panes);
        }

        public MapViews Views { get; }

        public MapSplitViewModel Split { get; }

        public DatasetsViewModel Datasets { get; }

        public TimelinePanes Panes { get; }

        public TimelineRange Range { get; }

        public MapTimes Times { get; }

        public ActiveViewTime View { get; }

        public TimelineViewModel Timeline { get; }

        /// <summary>Opens Map 2 (it becomes active) and pins Map 2 at 12:00 and Map 1 at 08:00, still linked.</summary>
        public void SplitAtAnOffset()
        {
            Split.OpenSplit();
            Times.SetTime(Map2, Run.AddHours(12));
            Times.SetTimeAlone(Map1, Run.AddHours(8));
        }

        public void Dispose()
        {
            Panes.Dispose();
            View.Dispose();
            Times.Dispose();
        }
    }

    private sealed class FakePaneHost(MapViews views) : IMapPaneHost
    {
        public IMapViewCapabilities OpenPane(MapViewId id, MapPaneViewport? viewport)
        {
            var view = new MapViewsTests.FakeMapView(id.Value);
            views.Add(view);
            return view;
        }

        public void ClosePane(IMapViewCapabilities view) => views.Remove(view);

        public MapPaneViewport? GetViewport(IMapViewCapabilities view) => null;
    }

    private static ViewHost Show(Fixture f) =>
        ViewHost.Show(new TimelineView { DataContext = f.Timeline }, width: 900, height: 360);

    /// <summary>The cursor named "Map n time".</summary>
    private static TimelineCursor Cursor(ViewHost host, int number) =>
        host.FindAll<TimelineCursor>("Timeline.Cursor").Single(c => AutomationProperties.GetName(c) == $"Map {number} time");

    /// <summary>A point on <paramref name="cursor"/>'s flag row at <paramref name="position"/> along the axis, in the window.</summary>
    private static Point At(ViewHost host, TimelineCursor cursor, double position) =>
        cursor.TranslatePoint(new Point(position * cursor.Bounds.Width, TimelineCursor.FlagHeight / 2), host.Window)
            ?? throw new InvalidOperationException("The cursor isn't shown.");

    /// <summary>Drags <paramref name="cursor"/> by its flag to where <paramref name="target"/> is drawn.</summary>
    private static void Drag(ViewHost host, TimelineCursor cursor, TimelineCursor target, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var from = At(host, cursor, cursor.Position);
        var to = At(host, cursor, target.Position);
        host.Window.MouseMove(from, modifiers);
        host.Window.MouseDown(from, MouseButton.Left, modifiers);
        host.Window.MouseMove(new Point((from.X + to.X) / 2, from.Y), modifiers);
        host.Window.MouseMove(to, modifiers);
        host.Window.MouseUp(to, MouseButton.Left, modifiers);
        host.Settle();
    }

    private static void Near(DateTime expected, DateTime? actual)
    {
        Assert.NotNull(actual);
        Assert.InRange(actual.Value, expected.AddMinutes(-30), expected.AddMinutes(30));
    }

    [AvaloniaFact]
    public void Each_pane_has_a_cursor_the_active_one_solid_and_the_pane_named_in_the_readout()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = Show(f);

        var cursors = host.FindAll<TimelineCursor>("Timeline.Cursor");
        Assert.Equal(["Map 1 time", "Map 2 time"], cursors.Select(AutomationProperties.GetName));
        Assert.False(Cursor(host, 1).IsActiveCursor);
        Assert.True(Cursor(host, 2).IsActiveCursor);
        Assert.False(Cursor(host, 2).Focusable);
        Assert.StartsWith("1 ", Cursor(host, 1).Flag);
        Assert.StartsWith("2 ", Cursor(host, 2).Flag);
        Assert.True(Cursor(host, 1).Position < Cursor(host, 2).Position);

        // The mode pill names the active pane, and the readout reads it first.
        Assert.True(host.IsShown("Timeline.ActivePane"));
        Assert.Equal("Map 2", AutomationProperties.GetName(host.Find<Border>("Timeline.ActivePane")));
        Assert.StartsWith("Map 2, ", f.Timeline.TimeReading);

        // Linked at Map 2 − Map 1 = +4 h: on the toggle and the chip.
        Assert.Equal("+4 h", f.Timeline.LinkOffsetText);
        Assert.Equal("Link times · +4 h", f.Timeline.LinkTimesText);
        Assert.True(f.Timeline.HasLinkChip);
    }

    [AvaloniaFact]
    public void Dragging_a_non_active_cursor_while_linked_moves_every_pane_and_makes_it_active()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = Show(f);

        // Map 1 (08:00) onto where Map 2 (12:00) is: both move by +4 h.
        Drag(host, Cursor(host, 1), Cursor(host, 2));

        Near(Run.AddHours(12), f.Times.TimeOf(Map1));
        Assert.Equal(TimeSpan.FromHours(4), f.Times.TimeOf(Map2) - f.Times.TimeOf(Map1));
        Assert.Equal(Map1, f.Times.ActiveMap);
        Assert.Equal(Map1, f.Split.ActivePane?.Id);
        Assert.True(Cursor(host, 1).IsActiveCursor);
        Assert.False(Cursor(host, 2).IsActiveCursor);
        Assert.Equal("Map 1", AutomationProperties.GetName(host.Find<Border>("Timeline.ActivePane")));
        // The offset now reads from Map 1, the active pane.
        Assert.Equal("−4 h", f.Timeline.LinkOffsetText);
    }

    [AvaloniaFact]
    public void Dragging_a_non_active_cursor_while_unlinked_moves_only_that_pane()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        f.Times.SetLinked(false);
        using var host = Show(f);
        Assert.False(f.Timeline.HasLinkOffset);
        Assert.Equal("Link times", f.Timeline.LinkTimesText);

        Drag(host, Cursor(host, 1), Cursor(host, 2));

        Near(Run.AddHours(12), f.Times.TimeOf(Map1));
        Assert.Equal(Run.AddHours(12), f.Times.TimeOf(Map2));
        Assert.Equal(Map1, f.Times.ActiveMap);
        Assert.False(f.Times.IsLinked);
    }

    [AvaloniaFact]
    public void An_alt_drag_while_linked_moves_only_that_pane_and_recaptures_its_offset()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = Show(f);

        Drag(host, Cursor(host, 1), Cursor(host, 2), RawInputModifiers.Alt);

        Near(Run.AddHours(12), f.Times.TimeOf(Map1));
        Assert.Equal(Run.AddHours(12), f.Times.TimeOf(Map2));
        Assert.True(f.Times.IsLinked);
        Assert.Equal(Map1, f.Times.ActiveMap);

        // The new offset is kept: the slider (now Map 1's) moves Map 2 with it.
        var offset = f.Times.TimeOf(Map2) - f.Times.TimeOf(Map1);
        f.Times.Step(null, TimeSpan.FromHours(1));
        Assert.Equal(offset, f.Times.TimeOf(Map2) - f.Times.TimeOf(Map1));
    }

    [AvaloniaFact]
    public void The_link_toggle_unlinks_and_relinks_at_the_current_offset()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = Show(f);
        var toggle = host.Find<ToggleButton>("Timeline.LinkTimes");
        Assert.Equal("Link times", AutomationProperties.GetName(toggle));
        Assert.True(toggle.IsChecked);

        host.Click(toggle);
        Assert.False(f.Times.IsLinked);
        Assert.False(toggle.IsChecked);
        Assert.False(f.Timeline.HasLinkChip);

        // Unlinked, a move of Map 2 leaves Map 1; linking again keeps the new offset (D23).
        f.Times.SetTime(Map2, Run.AddHours(14));
        Assert.Equal(Run.AddHours(8), f.Times.TimeOf(Map1));
        host.Click(toggle);
        Assert.True(f.Times.IsLinked);
        Assert.Equal("+6 h", f.Timeline.LinkOffsetText);
        Assert.Equal("Link times · +6 h", f.Timeline.LinkTimesText);
        f.Times.Step(null, TimeSpan.FromHours(1));
        Assert.Equal(Run.AddHours(9), f.Times.TimeOf(Map1));
    }

    [AvaloniaFact]
    public void An_automation_client_setting_a_cursor_moves_its_pane_and_makes_it_active()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = Show(f);
        var target = Cursor(host, 2).Position;

        var peer = ControlAutomationPeer.CreatePeerForElement(Cursor(host, 1));
        var range = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetProvider<IRangeValueProvider>());
        Assert.Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
        range.SetValue(target);
        host.Settle();

        Near(Run.AddHours(12), f.Times.TimeOf(Map1));
        Assert.Equal(Map1, f.Times.ActiveMap);
    }

    [AvaloniaFact]
    public void The_keyboard_moves_a_focused_cursor_and_enter_makes_its_pane_active()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = Show(f);
        var cursor = Cursor(host, 1);
        var before = f.Times.TimeOf(Map1);

        cursor.Focus();
        host.Press(PhysicalKey.ArrowRight, RawInputModifiers.Alt);

        Assert.True(f.Times.TimeOf(Map1) > before);
        Assert.Equal(Run.AddHours(12), f.Times.TimeOf(Map2));
        Assert.Equal(Map2, f.Times.ActiveMap);
        host.Press(PhysicalKey.Enter);
        Assert.Equal(Map1, f.Times.ActiveMap);
    }

    [AvaloniaFact]
    public void One_pane_has_no_cursors_and_no_link_toggle()
    {
        using var f = new Fixture();
        using var host = Show(f);

        Assert.Empty(f.Timeline.Cursors);
        Assert.False(host.IsShown("Timeline.LinkTimes"));
        Assert.False(host.IsShown("Timeline.ActivePane"));
        Assert.DoesNotContain(host.FindAll<TimelineCursor>("Timeline.Cursor"), c => c.IsEffectivelyVisible);
        Assert.DoesNotContain("Map", f.Timeline.TimeReading, StringComparison.Ordinal);

        // Closing a split goes back to that.
        f.SplitAtAnOffset();
        Assert.Equal(2, f.Timeline.Cursors.Count);
        f.Split.CloseSplit();
        Assert.Empty(f.Timeline.Cursors);
        Assert.False(f.Timeline.HasLinkOffset);
    }

    [AvaloniaFact]
    public void The_time_hud_shows_the_active_panes_linked_offset()
    {
        using var f = new Fixture();
        f.SplitAtAnOffset();
        using var host = ViewHost.Show(new TimeHudView { DataContext = f.Timeline }, width: 700, height: 200);

        Assert.True(host.IsShown("TimeHud.LinkOffset"));
        Assert.Equal("+4 h", AutomationProperties.GetName(host.Find<StackPanel>("TimeHud.LinkOffset")));
        Assert.Equal("+4 h from Map 1, kept while times are linked", f.Timeline.LinkOffsetTooltip);
        var text = host.All<TextBlock>().Single(t => t.Classes.Contains("LinkOffsetText"));
        Assert.True(text.IsEffectivelyVisible);

        // A narrow pane's HUD keeps only the link glyph; the offset stays in its name and tooltip.
        var hud = (TimeHudView)host.Window.Content!;
        hud.MapWidth = TimeHudView.TinyWidth - 1;
        host.Settle();
        Assert.True(host.IsShown("TimeHud.LinkOffset"));
        Assert.False(text.IsEffectivelyVisible);

        f.Times.SetLinked(false);
        host.Settle();
        Assert.False(host.IsShown("TimeHud.LinkOffset"));
    }

    [Theory]
    [InlineData(0, 45, "+45 m")]
    [InlineData(6, 12, "+6 h 12 m")]
    [InlineData(-6, 0, "−6 h")]
    [InlineData(51, 0, "+2 d 3 h")]
    [InlineData(48, 0, "+2 d")]
    public void Offsets_read_as_signed_spans(int hours, int minutes, string expected) =>
        Assert.Equal(expected, TimelineViewModel.FormatLinkOffset(TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes)));
}
