using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine.Prediction;
using EncDotNet.S100.Tides;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Services.Tides;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The pane header's time chip and the per-pane stamp (split map step 3
/// §2.3, §2.6; D22, D24, D25; #1801), driven through the chip's automation ids.
/// </summary>
public sealed class MapTimeChipTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime First = Now.AddHours(-3);

    // Lows at 00:00 and 12:00, highs at 06:00 and 18:00 (UTC).
    private static readonly DateTime NextLow = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NextHigh = new(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>A tide that's high every 12 hours from 06:00 UTC, 2 m ± 1.5 m.</summary>
    private sealed class SineTide : ITidePredictor
    {
        private static readonly DateTime Epoch = new(2026, 11, 28, 6, 0, 0, DateTimeKind.Utc);
        private static readonly TimeSpan HalfPeriod = TimeSpan.FromHours(6);

        public string DatumName => "MLLW";

        public double HeightAt(DateTime utc) => 2 + (1.5 * Math.Cos(Math.PI * ((utc - Epoch) / HalfPeriod)));

        public double RateAt(DateTime utc) => -1.5 * Math.PI / HalfPeriod.TotalHours * Math.Sin(Math.PI * ((utc - Epoch) / HalfPeriod));

        public void Predict(DateTime startUtc, TimeSpan step, Span<double> heights)
        {
            for (var i = 0; i < heights.Length; i++)
                heights[i] = HeightAt(startUtc + (step * i));
        }

        public IReadOnlyList<TideExtreme> FindExtremes(DateTime startUtc, DateTime endUtc)
        {
            var result = new List<TideExtreme>();
            var k = (long)Math.Floor((startUtc - Epoch) / HalfPeriod);
            for (var t = Epoch + (HalfPeriod * k); t < endUtc; t += HalfPeriod, k++)
            {
                if (t > startUtc)
                {
                    var high = k % 2 == 0;
                    result.Add(new TideExtreme(t, high ? 3.5 : 0.5, high ? TideExtremeKind.High : TideExtremeKind.Low));
                }
            }

            return result;
        }
    }

    private sealed class Utc : ITimeFormatProvider
    {
        public static Utc Instance { get; } = new();

        public TimeFormat Current => TimeFormat.Utc;

        public event Action<TimeFormat>? TimeFormatChanged { add { } remove { } }
    }

    private sealed class Host(MapViews views) : IMapPaneHost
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

    private sealed class Fixture : IDisposable
    {
        public Fixture(ViewTideStation? station)
        {
            Range = new TimelineRange { Clock = Clock };
            Times = new MapTimes(Views, Range, Clock, action => action());
            Split = new MapSplitViewModel(Views, new Host(Views), () => { });
            Split.Restore(saved: null, restoreViews: true);
            Split.OpenSplit();
            // A loaded range with samples every hour from 09:00: both maps start pinned there, linked.
            Range.ApplySnapshot(new MapsuiMapTimeSnapshot
            {
                Minimum = First,
                Maximum = First.AddHours(6),
                Current = First,
                Samples = [First, First.AddHours(1), First.AddHours(6)],
                CoverageSegments = [new MapsuiMapTimeSegment(First, First.AddHours(6))],
                Datasets = [new MapsuiMapTimedDataset("water level", First, First.AddHours(6))],
            });
            var tides = new FixedTidePredictions(TidePredictionsInView.None, station);
            Left = new MapTimeViewModel(Split.Panes[0], Split, Times, tides, Utc.Instance, () => PickTimeCalls++, action => action());
            Right = new MapTimeViewModel(Split.Panes[1], Split, Times, tides, Utc.Instance, () => PickTimeCalls++, action => action());
        }

        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(Now));

        public MapViews Views { get; } = new(new(), new(), new(), new DemandPlannerSet());

        public TimelineRange Range { get; }

        public MapTimes Times { get; }

        public MapSplitViewModel Split { get; }

        public MapTimeViewModel Left { get; }

        public MapTimeViewModel Right { get; }

        public int PickTimeCalls { get; private set; }

        public MapViewId One => Split.Panes[0].Id;

        public MapViewId Two => Split.Panes[1].Id;

        public (ViewHost Host, MapPane Left, MapPane Right) Show()
        {
            var left = new MapPane();
            var right = new MapPane();
            left.Bind(Split.Panes[0], MapPaneTests.NoDatasets(Split.Panes[0]), Left);
            right.Bind(Split.Panes[1], MapPaneTests.NoDatasets(Split.Panes[1]), Right);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return (ViewHost.Show(grid, width: 1000, height: 500), left, right);
        }

        public void Dispose()
        {
            Left.Dispose();
            Right.Dispose();
            Times.Dispose();
        }
    }

    private static ViewTideStation Seattle() => new("Seattle", "9447130", new SineTide());

    /// <summary>
    /// A pane's time for a view where it doesn't matter: no view time, so the
    /// chip and the stamp stay hidden.
    /// </summary>
    /// <param name="split">The split.</param>
    /// <param name="pane">The pane.</param>
    /// <returns>The pane's time.</returns>
    internal static MapTimeViewModel NoTime(MapSplitViewModel split, MapPaneViewModel pane)
    {
        var views = new MapViews(new(), new(), new(), new DemandPlannerSet());
        var times = new MapTimes(views, new TimelineRange(), TimeProvider.System, action => action());
        return new MapTimeViewModel(pane, split, times, FixedTidePredictions.None, Utc.Instance, () => { }, action => action());
    }

    // Opens the chip's menu and returns its items.
    private static IReadOnlyList<MenuItem> OpenMenu(ViewHost host, string map)
    {
        var chip = host.Find<Button>($"MapPane.{map}.Header.TimeChip");
        Assert.True(chip.IsEffectivelyVisible);
        host.Click(chip);
        host.Settle();
        var menu = Assert.IsType<MenuFlyout>(chip.Flyout);
        Assert.True(menu.IsOpen);
        return [.. menu.Items.OfType<MenuItem>()];
    }

    private static MenuItem Item(IReadOnlyList<MenuItem> items, string map, string suffix) =>
        items.Single(i => AutomationProperties.GetAutomationId(i) == $"MapPane.{map}.Header.TimeChip.{suffix}");

    private static void Choose(ViewHost host, string map, string suffix)
    {
        var item = Item(OpenMenu(host, map), map, suffix);
        Assert.True(item.IsEnabled);
        host.Click(item);
        host.Settle();
    }

    [AvaloniaFact]
    public void Jumping_one_pane_to_low_water_and_the_other_to_high_water_recaptures_the_linked_offset()
    {
        using var f = new Fixture(Seattle());
        var (host, left, right) = f.Show();
        using var _ = host;
        Assert.True(f.Times.IsLinked);
        Assert.Equal("09:00 UTC", f.Left.ChipText);

        // Map 1 to the next low water: only Map 1 moves, and it becomes active.
        Choose(host, "map-1", "NextLowWater");
        Assert.Equal(NextLow, f.Times.TimeOf(f.One));
        Assert.Equal(First, f.Times.TimeOf(f.Two));
        Assert.True(f.Split.Panes[0].IsActive);

        // Map 2 to the next high water after its own time.
        Choose(host, "map-2", "NextHighWater");
        Assert.Equal(NextLow, f.Times.TimeOf(f.One));
        Assert.Equal(NextHigh, f.Times.TimeOf(f.Two));
        Assert.True(f.Split.Panes[1].IsActive);

        // Still linked, at the re-captured offset (Q3): a step moves both (O4).
        Assert.True(f.Times.IsLinked);
        Assert.Equal(TimeSpan.FromHours(-6), f.Times.OffsetOf(f.One));
        Assert.Equal("LW", left.FindControl<TextBlock>("TimeChipTag")?.Text);
        Assert.Equal("HW", right.FindControl<TextBlock>("TimeChipTag")?.Text);
        Assert.Equal("12:00 UTC", left.FindControl<TextBlock>("TimeChipText")?.Text);

        f.Times.Step(null, TimeSpan.FromHours(1));
        Assert.Equal(NextLow.AddHours(1), f.Times.TimeOf(f.One));
        Assert.Equal(NextHigh.AddHours(1), f.Times.TimeOf(f.Two));
        // An hour after high water the tag is gone; the offset stays.
        Assert.Null(f.Right.TideTag);
        Assert.False(right.FindControl<TextBlock>("TimeChipTag")?.IsEffectivelyVisible);
        Assert.Equal(TimeSpan.FromHours(-6), f.Times.OffsetOf(f.One));
    }

    [AvaloniaFact]
    public void The_tide_items_show_the_station_time_and_height()
    {
        using var f = new Fixture(Seattle());
        var (host, _, _) = f.Show();
        using var _h = host;

        var items = OpenMenu(host, "map-1");

        Assert.Equal(
            ["GoLive", "SameTime.map-2", "NextLowWater", "NextHighWater", "PickTime"],
            items.Select(i => AutomationProperties.GetAutomationId(i)!["MapPane.map-1.Header.TimeChip.".Length..]));
        Assert.All(items, i => Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(i))));
        var low = Item(items, "map-1", "NextLowWater");
        Assert.Equal("Next low water · Seattle 9447130", AutomationProperties.GetName(low));
        Assert.Equal($"12:00 UTC · {0.5.ToString("0.0", CultureInfo.CurrentCulture)} m", AutomationProperties.GetHelpText(low));
        Assert.Equal($"18:00 UTC · {3.5.ToString("0.0", CultureInfo.CurrentCulture)} m", AutomationProperties.GetHelpText(Item(items, "map-1", "NextHighWater")));
        Assert.Equal("Same time as Map 2", AutomationProperties.GetName(Item(items, "map-1", "SameTime.map-2")));

        host.Click(Item(items, "map-1", "PickTime"));
        Assert.Equal(1, f.PickTimeCalls);
        Assert.True(f.Split.Panes[0].IsActive);
    }

    [AvaloniaFact]
    public void Same_time_as_another_pane_moves_only_this_pane()
    {
        using var f = new Fixture(Seattle());
        var (host, _, _) = f.Show();
        using var _h = host;
        f.Times.SetTimeAlone(f.Two, NextHigh);

        Choose(host, "map-1", "SameTime.map-2");

        Assert.Equal(NextHigh, f.Times.TimeOf(f.One));
        Assert.Equal(NextHigh, f.Times.TimeOf(f.Two));
        Assert.Equal(TimeSpan.Zero, f.Times.OffsetOf(f.Two));
        Assert.True(f.Split.Panes[0].IsActive);
    }

    [AvaloniaFact]
    public void A_pane_live_at_an_offset_shows_the_stamp_and_a_live_pane_does_not()
    {
        using var f = new Fixture(Seattle());
        var (host, left, right) = f.Show();
        using var _h = host;
        f.Left.HasDateDependentData = true;
        f.Right.HasDateDependentData = true;
        // Map 2 six hours after Map 1, then linked.
        f.Times.SetLinked(false);
        f.Times.SetTime(f.Two, First.AddHours(6));
        f.Times.SetLinked(true);

        // Go live from Map 1's chip: Map 1 is Live, Map 2 Live +6 h (D24).
        Choose(host, "map-1", "GoLive");

        Assert.True(f.Split.Panes[0].IsActive);
        Assert.Equal("Live", left.FindControl<TextBlock>("TimeChipText")?.Text);
        Assert.Equal("Live +6 h", right.FindControl<TextBlock>("TimeChipText")?.Text);
        Assert.True(f.Left.IsRealTime);
        Assert.False(f.Right.IsRealTime);

        // Map 1 holds the HUD and is in real time: no stamp. Map 2 isn't: its stamp says so.
        var leftStamp = left.FindControl<Panel>("Stamp");
        var rightStamp = right.FindControl<Panel>("Stamp");
        Assert.False(leftStamp?.IsEffectivelyVisible);
        Assert.True(rightStamp?.IsEffectivelyVisible);
        // Compact: the header chip has the time.
        Assert.Equal(Strings.TimelinePanel_DisplayNotRealTime, right.FindControl<TextBlock>("StampText")?.Text);
        // Below the scale bar while split.
        Assert.Equal(48, rightStamp?.Margin.Top);

        // With the Timeline tab shown every pane has its stamp; only Map 2 is "not real time".
        f.Left.IsMapStampMode = true;
        f.Right.IsMapStampMode = true;
        host.Window.UpdateLayout();
        Assert.True(leftStamp?.IsEffectivelyVisible);
        Assert.DoesNotContain(Strings.TimelinePanel_DisplayNotRealTime, left.FindControl<TextBlock>("StampText")?.Text);
        Assert.StartsWith($"{Strings.TimelinePanel_DisplayNotRealTime} · ", right.FindControl<TextBlock>("StampText")?.Text);
    }

    [AvaloniaFact]
    public void With_no_station_in_view_the_tide_items_are_disabled_and_say_why()
    {
        using var f = new Fixture(station: null);
        var (host, _, _) = f.Show();
        using var _h = host;

        var items = OpenMenu(host, "map-2");

        foreach (var suffix in new[] { "NextLowWater", "NextHighWater" })
        {
            var item = Item(items, "map-2", suffix);
            Assert.False(item.IsEnabled);
            Assert.Equal(Strings.SplitMap_TimeMenuNoStation, ToolTip.GetTip(item));
            Assert.Equal(Strings.SplitMap_TimeMenuNoStation, AutomationProperties.GetHelpText(item));
        }

        Assert.True(Item(items, "map-2", "GoLive").IsEnabled);
        Assert.True(Item(items, "map-2", "SameTime.map-1").IsEnabled);
        Assert.Null(f.Right.TideTag);
    }

    [AvaloniaFact]
    public void The_chip_is_named_after_its_pane_and_hidden_without_a_view_time()
    {
        using var f = new Fixture(Seattle());
        var (host, _, _) = f.Show();
        using var _h = host;

        var chip = host.Find<Button>("MapPane.map-2.Header.TimeChip");
        Assert.Equal("Map 2 time", AutomationProperties.GetName(chip));
        Assert.Contains("28", ToolTip.GetTip(chip) as string);

        f.Range.ApplySnapshot(new MapsuiMapTimeSnapshot());
        host.Window.UpdateLayout();
        Assert.False(chip.IsEffectivelyVisible);
    }

    [Theory]
    [InlineData(6 * 60, "+6 h")]
    [InlineData((6 * 60) + 12, "+6 h 12 m")]
    [InlineData(-45, "−45 min")]
    [InlineData(51 * 60, "+2 d 3 h")]
    public void Offsets_read_in_hours_and_minutes(int minutes, string expected) =>
        Assert.Equal(expected, MapTimeViewModel.FormatOffset(TimeSpan.FromMinutes(minutes)));
}
