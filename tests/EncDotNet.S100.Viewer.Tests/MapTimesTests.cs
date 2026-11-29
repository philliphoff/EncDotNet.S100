using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine.Prediction;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="MapTimes"/> (split map step 3 §2.1, §2.3, #1797): a time per map
/// that follows the maps in the window, the time link, the Live tick, and the
/// view time kinds over it.
/// </summary>
public sealed class MapTimesTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime First = Now.AddHours(-3);

    private sealed class Fixture : IDisposable
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(Now));

        public MapViews Views { get; } = new(new(), new(), new(), new DemandPlannerSet());

        public TimelineRange Range { get; }

        public MapTimes Times { get; }

        public MapViewsTests.FakeMapView One { get; } = new("map-1");

        public MapViewsTests.FakeMapView Two { get; } = new("map-2");

        public List<string> Events { get; } = [];

        public Fixture(bool split = true)
        {
            Range = new TimelineRange { Clock = Clock };
            Times = new MapTimes(Views, Range, Clock, action => action());
            Views.Add(One);
            if (split)
                Views.Add(Two);
            // A loaded range with samples every hour from three hours ago.
            Range.ApplySnapshot(Snapshot(First, First.AddHours(1), First.AddHours(2), First.AddHours(3), First.AddHours(6)));
            Times.TimeChanged += (_, map) => Events.Add($"time {map?.Value}");
            Times.ModeChanged += (_, map) => Events.Add($"mode {map?.Value}");
            Times.LinkChanged += (_, _) => Events.Add("link");
        }

        public DateTime? TimeOf(MapViewsTests.FakeMapView view) => Times.TimeOf(view.Id);

        public TimeMode ModeOf(MapViewsTests.FakeMapView view) => Times.ModeOf(view.Id);

        public void Dispose() => Times.Dispose();
    }

    private static PickHit Light() => new()
    {
        FeatureType = "LIGHTS",
        FeatureTypeName = "Light",
        FeatureRef = "LIGHTS-1",
        ProductSpec = "S-57",
    };

    private static MapsuiMapTimeSnapshot Snapshot(params DateTime[] samples) => new()
    {
        Minimum = samples[0],
        Maximum = samples[^1],
        Current = samples[0],
        Samples = samples,
        CoverageSegments = [new MapsuiMapTimeSegment(samples[0], samples[^1])],
        Datasets =
        [
            new MapsuiMapTimedDataset("water level", samples[0], samples[^1]) { Samples = samples },
        ],
    };

    [Fact]
    public void The_view_time_starts_pinned_at_the_first_sample_in_every_map()
    {
        using var f = new Fixture();

        Assert.Equal(First, f.TimeOf(f.One));
        Assert.Equal(First, f.TimeOf(f.Two));
        Assert.Equal(TimeMode.Pinned, f.ModeOf(f.Two));
        Assert.True(f.Times.IsLinked);
    }

    [Fact]
    public void There_is_no_view_time_without_a_timed_dataset_or_open_ended_predictions()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(Now));
        var range = new TimelineRange { Clock = clock };
        using var times = new MapTimes(new MapViews(new(), new(), new(), new DemandPlannerSet()), range, clock, action => action());

        Assert.Null(times.TimeOf(null));

        // Open-ended predictions (D14) start the view time Live at now.
        range.SetOpenEndedTime(true);

        Assert.Equal(Now, times.TimeOf(null));
        Assert.Equal(TimeMode.Live, times.ModeOf(null));
    }

    [Fact]
    public void A_new_map_copies_the_active_maps_time_mode_and_offset_before_ViewAdded()
    {
        using var f = new Fixture();
        // Map 2 at +2 h, then everything Live: Map 2 reads "Live +2 h".
        f.Times.SetTimeAlone(f.Two.Id, f.TimeOf(f.One)!.Value.AddHours(2));
        f.Times.GoLive(f.One.Id);
        f.Views.Activate(f.Two);
        var three = new MapViewsTests.FakeMapView("map-3");
        DateTime? seenAtViewAdded = null;
        f.Views.ViewAdded += (_, view) => seenAtViewAdded = f.Times.TimeOf(view.Id);

        f.Views.Add(three);

        Assert.Equal(Now.AddHours(2), seenAtViewAdded);
        Assert.Equal(TimeMode.Live, f.Times.ModeOf(three.Id));
        Assert.Equal(TimeSpan.FromHours(2), f.Times.LiveOffsetOf(three.Id));
        // It joins the link at a zero offset from the map it copied.
        Assert.Equal(TimeSpan.Zero, f.Times.OffsetOf(three.Id));
    }

    [Fact]
    public void A_closed_map_is_dropped_and_the_survivor_keeps_its_own_time()
    {
        using var f = new Fixture();
        f.Times.SetLinked(false);
        f.Times.SetTime(f.Two.Id, First.AddHours(5));
        f.Views.Activate(f.Two);

        // Unsplit from Map 2: Map 1 closes, Map 2 keeps its time and mode.
        f.Views.Remove(f.One);

        Assert.Equal(First.AddHours(5), f.TimeOf(f.Two));
        Assert.Equal(First.AddHours(5), f.Times.TimeOf(null));
        // A read of the closed map falls back to the active map; a write throws.
        Assert.Equal(First.AddHours(5), f.TimeOf(f.One));
        Assert.Throws<ArgumentException>(() => f.Times.SetTime(f.One.Id, Now));

        // Reopening a pane copies the survivor's time, not the closed map's.
        var reopened = new MapViewsTests.FakeMapView("map-1");
        f.Views.Add(reopened);
        Assert.Equal(First.AddHours(5), f.TimeOf(reopened));
    }

    [Fact]
    public void A_linked_move_moves_every_map_by_the_same_amount_before_any_event()
    {
        using var f = new Fixture();
        f.Times.SetTimeAlone(f.Two.Id, First.AddMinutes(30));
        f.Events.Clear();
        var seen = new List<(DateTime?, DateTime?)>();
        f.Times.TimeChanged += (_, _) => seen.Add((f.TimeOf(f.One), f.TimeOf(f.Two)));

        f.Times.SetTime(f.Two.Id, First.AddHours(2).AddMinutes(30));

        Assert.Equal(First.AddHours(2), f.TimeOf(f.One));
        Assert.Equal(First.AddHours(2).AddMinutes(30), f.TimeOf(f.Two));
        Assert.Equal(["time map-1", "time map-2"], f.Events);
        // Both handlers saw the whole move.
        Assert.All(seen, pair => Assert.Equal((First.AddHours(2), First.AddHours(2).AddMinutes(30)), pair));
    }

    [Fact]
    public void An_unlinked_move_moves_only_its_map()
    {
        using var f = new Fixture();
        f.Times.SetLinked(false);
        f.Events.Clear();

        f.Times.SetTime(f.Two.Id, First.AddHours(4));
        f.Times.GoLive(f.One.Id);

        Assert.Equal(Now, f.TimeOf(f.One));
        Assert.Equal(TimeMode.Live, f.ModeOf(f.One));
        Assert.Equal(First.AddHours(4), f.TimeOf(f.Two));
        Assert.Equal(TimeMode.Pinned, f.ModeOf(f.Two));
        Assert.Equal(["time map-2", "mode map-1", "time map-1"], f.Events);
    }

    [Fact]
    public void Go_live_while_linked_puts_every_map_live_at_its_offset_and_the_tick_moves_them()
    {
        using var f = new Fixture();
        f.Times.SetTimeAlone(f.Two.Id, First.AddHours(6));

        f.Times.GoLive(null);

        Assert.Equal(Now, f.TimeOf(f.One));
        Assert.Equal(Now.AddHours(6), f.TimeOf(f.Two));
        Assert.Equal(TimeSpan.FromHours(6), f.Times.LiveOffsetOf(f.Two.Id));
        Assert.All([f.One, f.Two], view => Assert.Equal(TimeMode.Live, f.ModeOf(view)));

        // The one-minute tick moves every Live map on, offsets intact.
        f.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(Now.AddMinutes(1), f.TimeOf(f.One));
        Assert.Equal(Now.AddHours(6).AddMinutes(1), f.TimeOf(f.Two));

        // Pinning one pins them all, where they are.
        f.Times.SetTime(f.One.Id, Now);
        Assert.All([f.One, f.Two], view => Assert.Equal(TimeMode.Pinned, f.ModeOf(view)));
        Assert.Equal(Now.AddHours(6), f.TimeOf(f.Two));
    }

    [Fact]
    public void Unlinking_keeps_a_map_live_at_its_offset()
    {
        using var f = new Fixture();
        f.Times.SetTimeAlone(f.Two.Id, First.AddHours(6));
        f.Times.GoLive(null);
        f.Events.Clear();

        f.Times.SetLinked(false);
        f.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(["link", "time map-1", "time map-2"], f.Events);
        Assert.Equal(Now.AddHours(6).AddMinutes(1), f.TimeOf(f.Two));
        Assert.Equal(TimeMode.Live, f.ModeOf(f.Two));
    }

    [Fact]
    public void Linking_captures_the_offsets_and_takes_the_active_maps_mode()
    {
        using var f = new Fixture();
        f.Times.SetLinked(false);
        f.Times.GoLive(f.One.Id);
        f.Times.SetTime(f.Two.Id, Now.AddHours(-2));

        f.Times.SetLinked(true);

        // Map 1 is Live and active, so Map 2 goes Live at its own offset.
        Assert.Equal(TimeMode.Live, f.ModeOf(f.Two));
        Assert.Equal(Now.AddHours(-2), f.TimeOf(f.Two));
        Assert.Equal(TimeSpan.FromHours(-2), f.Times.OffsetOf(f.Two.Id));
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(Now.AddHours(-2).AddMinutes(1), f.TimeOf(f.Two));
    }

    [Fact]
    public void A_sample_step_while_linked_snaps_the_stepped_map_and_moves_the_others_by_the_same_delta()
    {
        // Q2: the active map snaps to its next sample; Map 2, 30 minutes on,
        // moves by the same delta and doesn't snap.
        using var f = new Fixture();
        f.Times.SetTimeAlone(f.Two.Id, First.AddMinutes(30));
        using var view = new ActiveViewTime(f.Times, f.Clock);
        var timeline = new TimelineViewModel(view, null, action => action(), refresher: null, progress: null, scope: null, library: null);
        timeline.SetStepCommand.Execute(nameof(TimelineStepKind.Sample));

        timeline.NextStepCommand.Execute(null);

        Assert.Equal(First.AddHours(1), f.TimeOf(f.One));
        Assert.Equal(First.AddHours(1).AddMinutes(30), f.TimeOf(f.Two));

        // From the last close sample the next is three hours on.
        timeline.NextStepCommand.Execute(null);
        timeline.NextStepCommand.Execute(null);
        timeline.NextStepCommand.Execute(null);

        Assert.Equal(First.AddHours(6), f.TimeOf(f.One));
        Assert.Equal(First.AddHours(6).AddMinutes(30), f.TimeOf(f.Two));
    }

    [Fact]
    public void A_one_pane_alone_jump_moves_only_that_map_and_recaptures_its_offset()
    {
        // Q3: the time chip's jumps and an Alt-drag move one map alone.
        using var f = new Fixture();
        f.Times.GoLive(null);

        f.Times.SetTimeAlone(f.Two.Id, Now.AddHours(4));

        Assert.Equal(Now, f.TimeOf(f.One));
        Assert.Equal(Now.AddHours(4), f.TimeOf(f.Two));
        // The link shares one mode, so the others are pinned where they are.
        Assert.All([f.One, f.Two], view => Assert.Equal(TimeMode.Pinned, f.ModeOf(view)));
        Assert.Equal(TimeSpan.FromHours(4), f.Times.OffsetOf(f.Two.Id));

        // The next linked move keeps the new offset.
        f.Times.Step(f.One.Id, TimeSpan.FromHours(1));

        Assert.Equal(Now.AddHours(1), f.TimeOf(f.One));
        Assert.Equal(Now.AddHours(5), f.TimeOf(f.Two));
    }

    [Fact]
    public void A_writer_that_reacts_to_TimeChanged_does_not_reenter_a_move()
    {
        // As Follow passage does: on any other time, put map 1 back.
        using var f = new Fixture();
        var target = First.AddHours(2);
        var depth = 0;
        var maxDepth = 0;
        var calls = 0;
        f.Times.TimeChanged += (_, map) =>
        {
            depth++;
            maxDepth = Math.Max(maxDepth, depth);
            if (f.Times.IsSameMap(map, f.One.Id) && f.TimeOf(f.One) != target && calls++ < 5)
                f.Times.SetTime(f.One.Id, target);
            depth--;
        };
        f.Events.Clear();

        f.Times.SetTime(f.One.Id, First.AddHours(5));

        Assert.Equal(1, maxDepth);
        Assert.Equal(1, calls);
        Assert.Equal(target, f.TimeOf(f.One));
        Assert.Equal(target, f.TimeOf(f.Two));
        // The writer's move is raised after the first move's events, in order.
        Assert.Equal(["time map-1", "time map-2", "time map-1", "time map-2"], f.Events);
    }

    [Fact]
    public void The_active_view_time_follows_the_active_map_and_reports_a_switch_only_when_the_time_differs()
    {
        using var f = new Fixture();
        using var active = new ActiveViewTime(f.Times, f.Clock);
        using var two = new MapViewTime(f.Times, f.Clock, f.Two.Id);
        var activeChanges = 0;
        var twoChanges = 0;
        active.Changed += (_, _) => activeChanges++;
        two.Changed += (_, _) => twoChanges++;

        // Linked at a zero offset: switching panes reads the same time.
        f.Views.Activate(f.Two);
        Assert.Equal(0, activeChanges);

        f.Times.SetLinked(false);
        f.Times.SetTime(f.One.Id, First.AddHours(1));
        Assert.Equal(0, activeChanges);
        Assert.Equal(0, twoChanges);
        Assert.Equal(First, active.Time);

        f.Views.Activate(f.One);
        Assert.Equal(1, activeChanges);
        Assert.Equal(First.AddHours(1), active.Time);
        Assert.Equal(new DateTimeOffset(First.AddHours(1)), active.Current);
        Assert.Equal(First, two.Time);
    }

    [Fact]
    public void The_picked_view_time_follows_the_picked_map_and_the_active_map_without_one()
    {
        using var f = new Fixture();
        f.Times.SetLinked(false);
        f.Times.SetTime(f.Two.Id, First.AddHours(2));
        using var picked = new PickedViewTime(f.Times, f.Clock);
        var report = TestPickReport.Create();
        picked.Follow(report);
        var changes = 0;
        picked.Changed += (_, _) => changes++;

        Assert.Equal(First, picked.Time);

        report.SetPicks(new PickResult([Light()], new PickLocation(47.68, -122.41), Map: f.Two.Id));
        Assert.Equal(First.AddHours(2), picked.Time);
        Assert.Equal(1, changes);

        // Map 1's time no longer concerns it; Map 2's does.
        f.Times.SetTime(f.One.Id, First.AddHours(1));
        Assert.Equal(1, changes);
        f.Times.SetTime(f.Two.Id, First.AddHours(3));
        Assert.Equal(2, changes);

        // A pick that names no map reads the active map.
        report.SetPicks(new PickResult([Light()], new PickLocation(47.68, -122.41)));
        Assert.Equal(First.AddHours(1), picked.Time);
        Assert.Equal(3, changes);
    }
}
