using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine.Prediction;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The view time as the viewer wires it, for tests: a <see cref="TimelineRange"/>,
/// <see cref="MapTimes"/> over an empty <see cref="MapViews"/> (one time
/// stands for "the map") and the <see cref="ActiveViewTime"/> and
/// <see cref="PickedViewTime"/> over it, all on one clock.
/// </summary>
/// <remarks>
/// <see cref="MapTimes"/> is built on first use, so a test can name the clock
/// (<see cref="WithClock"/>) after it has loaded a range.
/// </remarks>
internal sealed class TestTime
{
    private TimeProvider _clock;
    private MapTimes? _times;
    private ActiveViewTime? _view;
    private PickedViewTime? _picked;

    /// <summary>Creates the view time on <paramref name="clock"/> (the system clock when null).</summary>
    /// <param name="clock">What now is.</param>
    public TestTime(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        Range = new TimelineRange { Clock = _clock };
    }

    /// <summary>What now is.</summary>
    public TimeProvider Clock => _clock;

    /// <summary>The maps <see cref="Times"/> follows; empty unless a test adds some.</summary>
    public MapViews Views { get; } = new(new(), new(), new(), new DemandPlannerSet());

    /// <summary>The loaded range.</summary>
    public TimelineRange Range { get; }

    /// <summary>Each map's view time.</summary>
    public MapTimes Times => _times ??= new MapTimes(Views, Range, _clock, action => action());

    /// <summary>The active map's view time.</summary>
    public ActiveViewTime View => _view ??= new ActiveViewTime(Times, _clock);

    /// <summary>The picked map's view time.</summary>
    public PickedViewTime Picked => _picked ??= new PickedViewTime(Times, _clock);

    /// <summary>
    /// A view time pinned at <paramref name="time"/>: open-ended predictions
    /// start the view time, as they would in the viewer, and the map is
    /// pinned there.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <returns>The view time.</returns>
    public static TestTime PinnedAt(DateTimeOffset time)
    {
        var testTime = new TestTime();
        testTime.Range.SetOpenEndedTime(true);
        testTime.MoveTo(time);
        return testTime;
    }

    /// <summary>
    /// Splits the map into two panes, unlinked, Map 1 at <paramref name="one"/>
    /// and Map 2 at <paramref name="two"/>, with Map 1 active (split map step
    /// 3). Opens the view time with open-ended predictions while no range is
    /// loaded.
    /// </summary>
    /// <param name="one">Map 1's time.</param>
    /// <param name="two">Map 2's time.</param>
    /// <returns>The two panes.</returns>
    public (MapViewsTests.FakeMapView One, MapViewsTests.FakeMapView Two) Split(DateTimeOffset one, DateTimeOffset two)
    {
        if (!Range.HasViewTime)
            Range.SetOpenEndedTime(true);
        var first = new MapViewsTests.FakeMapView("map-1");
        var second = new MapViewsTests.FakeMapView("map-2");
        _ = Times;
        Views.Add(first);
        Views.Add(second);
        Views.Activate(first);
        Times.SetLinked(false);
        Times.SetTime(first.Id, one.UtcDateTime);
        Times.SetTime(second.Id, two.UtcDateTime);
        return (first, second);
    }

    /// <summary>Pins the active map (and, linked, the others) at <paramref name="time"/>.</summary>
    /// <param name="time">The time.</param>
    public void MoveTo(DateTimeOffset time) => Times.SetTime(null, time.UtcDateTime);

    /// <summary>Uses <paramref name="clock"/> for now; before <see cref="Times"/> is first used.</summary>
    /// <param name="clock">What now is.</param>
    /// <returns>The active map's view time on that clock.</returns>
    public ActiveViewTime WithClock(TimeProvider clock)
    {
        if (_times is not null && !ReferenceEquals(_clock, clock))
            throw new InvalidOperationException("The view time already runs on another clock.");
        _clock = clock;
        return View;
    }

    /// <summary>The active map's time, or null without a view time.</summary>
    public DateTime? CurrentTime => Times.TimeOf(null);

    /// <summary>The active map's mode.</summary>
    public TimeMode Mode => Times.ModeOf(null);

    /// <summary>Pins the active map (and, linked, the others).</summary>
    /// <param name="time">The time.</param>
    public void SetCurrentTime(DateTime time) => Times.SetTime(null, time);

    /// <summary>Makes the active map Live.</summary>
    public void GoLive() => Times.GoLive(null);

    /// <inheritdoc cref="TimelineRange.IsActive"/>
    public bool IsActive => Range.IsActive;

    /// <inheritdoc cref="TimelineRange.HasViewTime"/>
    public bool HasViewTime => Range.HasViewTime;

    /// <inheritdoc cref="TimelineRange.MinTime"/>
    public DateTime? MinTime => Range.MinTime;

    /// <inheritdoc cref="TimelineRange.MaxTime"/>
    public DateTime? MaxTime => Range.MaxTime;

    /// <inheritdoc cref="TimelineRange.AllSamples"/>
    public IReadOnlyList<DateTime> AllSamples => Range.AllSamples;

    /// <inheritdoc cref="TimelineRange.CoverageSegments"/>
    public IReadOnlyList<CoverageSegment> CoverageSegments => Range.CoverageSegments;

    /// <inheritdoc cref="TimelineRange.TimedDatasets"/>
    public IReadOnlyList<MapsuiMapTimedDataset> TimedDatasets => Range.TimedDatasets;

    /// <inheritdoc cref="TimelineRange.SetOpenEndedTime"/>
    public void SetOpenEndedTime(bool openEnded)
    {
        // The maps start Live when this starts the view time, as MapTimes sees it.
        _ = Times;
        Range.SetOpenEndedTime(openEnded);
    }

    /// <inheritdoc cref="TimelineRange.ApplySnapshot"/>
    public void ApplySnapshot(MapsuiMapTimeSnapshot snapshot) => Range.ApplySnapshot(snapshot);

    /// <summary>The range.</summary>
    /// <param name="time">The view time.</param>
    public static implicit operator TimelineRange(TestTime time) => time.Range;

    /// <summary>Each map's view time.</summary>
    /// <param name="time">The view time.</param>
    public static implicit operator MapTimes(TestTime time) => time.Times;

    /// <summary>The active map's view time.</summary>
    /// <param name="time">The view time.</param>
    public static implicit operator ActiveViewTime(TestTime time) => time.View;
}
