using EncDotNet.S100.Navigation;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.PassageCheck;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The route check and Follow passage with two panes at two times (split map
/// step 3 §2.9, Q1, #1803): a route with no departure is checked at the
/// active pane's time and re-checked on an active-pane change only when the
/// new active pane's time differs; Follow passage drives the pane active when
/// it was turned on.
/// </summary>
public sealed class SplitMapRouteTimeTests
{
    private static readonly DateTimeOffset Now = new(2024, 6, 2, 0, 0, 0, TimeSpan.Zero);

    private static DateTime At(int hour, int minute) => new(2024, 6, 1, hour, minute, 0, DateTimeKind.Utc);

    private sealed class Setup
    {
        public Setup(bool routeDeparture)
        {
            Time = new TestTime(new FakeTimeProvider(Now));
            F = new PassageCheckFixture(tide: PassageCheckFixture.HighWaterUntil0750, viewTime: Time.View);
            if (!routeDeparture)
                F.Route.SetDeparture(null);
            Follow = new FollowPassageService(F.Check, Time);
            Time.Views.Add(One);
            Time.Views.Add(Two);
            Time.Views.Activate(One);
            var samples = Enumerable.Range(0, 37).Select(i => At(6, 0).AddMinutes(10 * i)).ToArray();
            Time.ApplySnapshot(new MapsuiMapTimeSnapshot
            {
                Minimum = samples[0],
                Maximum = samples[^1],
                Current = samples[0],
                Samples = samples,
                CoverageSegments = [new MapsuiMapTimeSegment(samples[0], samples[^1])],
                Datasets =
                [
                    new MapsuiMapTimedDataset("104FIXTURE", samples[0], samples[^1]) { ProductSpec = "S-104", DatasetId = "104FIXTURE", Samples = samples },
                ],
            });
            Time.Times.SetTime(One.Id, At(7, 0));
        }

        public TestTime Time { get; }

        public PassageCheckFixture F { get; }

        public FollowPassageService Follow { get; }

        public MapViewsTests.FakeMapView One { get; } = new("map-1");

        public MapViewsTests.FakeMapView Two { get; } = new("map-2");

        public MapTimes Times => Time.Times;
    }

    [Fact]
    public async Task A_route_without_a_departure_is_checked_at_the_active_panes_time()
    {
        var s = new Setup(routeDeparture: false);
        s.Times.SetLinked(false);
        s.Times.SetTime(s.Two.Id, At(8, 0));
        var first = await s.F.CheckAsync();
        Assert.Equal(new DateTimeOffset(At(7, 0)), s.F.Check.Departure);

        // The other pane at the same time: activating it doesn't check again.
        s.Times.SetTime(s.Two.Id, At(7, 0));
        await s.F.Check.WhenIdle();
        Assert.Same(first, s.F.Check.Current);
        s.Time.Views.Activate(s.Two);
        await s.F.Check.WhenIdle();
        Assert.Same(first, s.F.Check.Current);

        // At another time: activating it checks again at its time, and back.
        s.Times.SetTime(s.One.Id, At(6, 30));
        await s.F.Check.WhenIdle();
        Assert.Same(first, s.F.Check.Current); // Map 1 isn't active
        s.Time.Views.Activate(s.One);
        await s.F.Check.WhenIdle();
        var second = Assert.IsType<PassageCheckSnapshot>(s.F.Check.Current);
        Assert.NotSame(first, second);
        Assert.Equal(new DateTimeOffset(At(6, 30)), s.F.Check.Departure);

        s.Time.Views.Activate(s.Two);
        await s.F.Check.WhenIdle();
        Assert.NotSame(second, s.F.Check.Current);
        Assert.Equal(new DateTimeOffset(At(7, 0)), s.F.Check.Departure);
    }

    [Fact]
    public async Task A_route_with_a_departure_isnt_checked_again_on_an_active_pane_change()
    {
        var s = new Setup(routeDeparture: true);
        s.Times.SetLinked(false);
        s.Times.SetTime(s.Two.Id, At(9, 0));
        var first = await s.F.CheckAsync();

        s.Time.Views.Activate(s.Two);
        await s.F.Check.WhenIdle();

        Assert.Same(first, s.F.Check.Current);
        Assert.Equal(PassageCheckFixture.Departure, s.F.Check.Departure);
    }

    [Fact]
    public async Task Linked_at_an_offset_the_check_follows_the_active_pane()
    {
        var s = new Setup(routeDeparture: false);
        s.Times.SetTimeAlone(s.Two.Id, At(8, 0)); // linked, an hour ahead
        await s.F.CheckAsync();
        Assert.Equal(new DateTimeOffset(At(7, 0)), s.F.Check.Departure);

        s.Time.Views.Activate(s.Two);
        await s.F.Check.WhenIdle();
        Assert.Equal(new DateTimeOffset(At(8, 0)), s.F.Check.Departure);

        // A linked step moves both; the active pane's time is checked.
        s.Times.Step(null, TimeSpan.FromMinutes(20));
        await s.F.Check.WhenIdle();
        Assert.Equal(new DateTimeOffset(At(8, 20)), s.F.Check.Departure);
    }

    [Fact]
    public async Task Follow_passage_drives_the_pane_active_when_it_was_turned_on()
    {
        var s = new Setup(routeDeparture: true);
        s.Times.SetTimeAlone(s.Two.Id, At(8, 0)); // linked, an hour ahead
        await s.F.CheckAsync();

        Assert.True(s.Follow.SetOn(true));
        Assert.Equal(s.One.Id, s.Follow.FollowedMap);
        var min = s.F.Check.Current!.Result.Minimum!.Time.UtcDateTime;
        Assert.Equal(min, s.Times.TimeOf(s.One.Id));
        Assert.Equal(min.AddHours(1), s.Times.TimeOf(s.Two.Id)); // the link moved Map 2

        // Making Map 2 active doesn't move what's followed: the cursor still drives Map 1.
        s.Time.Views.Activate(s.Two);
        s.F.Check.SetCursor(3 * PassageGeodesy.MetersPerNauticalMile);
        var eta = s.F.Check.Cursor!.Value.Eta!.Value.UtcDateTime;
        Assert.True(s.Follow.IsOn);
        Assert.Equal(eta, s.Times.TimeOf(s.One.Id));
        Assert.Equal(eta.AddHours(1), s.Times.TimeOf(s.Two.Id));
    }

    [Fact]
    public async Task Follow_passage_turns_off_when_its_panes_time_is_set_by_anything_else()
    {
        var s = new Setup(routeDeparture: true);
        await s.F.CheckAsync();

        // Unlinked, setting the other pane leaves it on.
        s.Times.SetLinked(false);
        Assert.True(s.Follow.SetOn(true));
        s.Times.SetTime(s.Two.Id, At(11, 0));
        Assert.True(s.Follow.IsOn);

        // Setting its own pane turns it off.
        s.Times.SetTime(s.One.Id, At(10, 0));
        Assert.False(s.Follow.IsOn);

        // Linked, moving the other pane moves it too, which turns it off.
        s.Times.SetLinked(true);
        Assert.True(s.Follow.SetOn(true));
        s.Times.SetTime(s.Two.Id, At(11, 30));
        Assert.False(s.Follow.IsOn);
    }

    [Fact]
    public async Task Follow_passage_turns_off_when_its_pane_closes()
    {
        var s = new Setup(routeDeparture: true);
        await s.F.CheckAsync();
        Assert.True(s.Follow.SetOn(true));

        // Closing the other pane leaves it on.
        var three = new MapViewsTests.FakeMapView("map-3");
        s.Time.Views.Add(three);
        s.Time.Views.Remove(three);
        Assert.True(s.Follow.IsOn);

        s.Time.Views.Remove(s.One);
        Assert.False(s.Follow.IsOn);
        Assert.Null(s.Follow.FollowedMap);
    }
}
