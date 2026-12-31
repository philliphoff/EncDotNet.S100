using EncDotNet.S100.Viewer.Services;
using Mapsui;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// <see cref="MapAnimationWatchdog"/>: an animated move ends even when no
/// frame is drawn to advance it, as when the window is covered. Nothing draws
/// the maps here, so every step comes from the watchdog.
/// </summary>
public sealed class MapAnimationWatchdogTests
{
    private readonly FakeTimeProvider _time = new();

    private static Navigator CreateNavigator()
    {
        var navigator = new Map { CRS = "EPSG:3857" }.Navigator;
        navigator.SetSize(800, 600);
        navigator.CenterOnAndZoomTo(new MPoint(0, 0), 1000);
        return navigator;
    }

    private MapAnimationWatchdog Watch(Navigator navigator) => new(navigator, _time, action => action());

    // Mapsui times animations by the system clock.
    private static Task PastEndAsync() => Task.Delay(30, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Stalled_move_reaches_its_target()
    {
        var navigator = CreateNavigator();
        using var watchdog = Watch(navigator);

        navigator.CenterOnAndZoomTo(new MPoint(5000, 6000), 500, duration: 1);
        await PastEndAsync();
        Assert.Equal(1000, navigator.Viewport.Resolution);
        Assert.True(watchdog.IsMoving);

        _time.Advance(MapAnimationWatchdog.StallDelay);

        Assert.Equal(500, navigator.Viewport.Resolution, 6);
        Assert.Equal(5000, navigator.Viewport.CenterX, 6);
        Assert.Equal(6000, navigator.Viewport.CenterY, 6);
        Assert.False(watchdog.IsMoving);
    }

    [Fact]
    public void Long_stalled_move_keeps_moving_until_it_ends()
    {
        var navigator = CreateNavigator();
        using var watchdog = Watch(navigator);

        navigator.ZoomTo(500, duration: 600_000);
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(MapAnimationWatchdog.StallDelay);
            Assert.True(watchdog.IsMoving);
        }

        Assert.InRange(navigator.Viewport.Resolution, 501, 1000);
    }

    [Fact]
    public void Move_that_frames_advance_is_left_alone()
    {
        var steps = 0;
        var navigator = CreateNavigator();
        using var watchdog = new MapAnimationWatchdog(navigator, _time, _ => steps++);

        navigator.ZoomTo(500, duration: 600_000);
        for (var i = 1; i <= 10; i++)
        {
            _time.Advance(MapAnimationWatchdog.StallDelay / 2);
            // A frame moves the view on.
            navigator.SetViewportAnimations([]);
        }

        Assert.Equal(0, steps);
    }

    [Fact]
    public void Instant_move_is_not_moving()
    {
        var navigator = CreateNavigator();
        using var watchdog = Watch(navigator);

        navigator.CenterOnAndZoomTo(new MPoint(5000, 6000), 500);

        Assert.False(watchdog.IsMoving);
        _time.Advance(MapAnimationWatchdog.StallDelay);
        Assert.Equal(500, navigator.Viewport.Resolution);
    }

    [Fact]
    public async Task Disposed_watchdog_stops_following()
    {
        var navigator = CreateNavigator();
        var watchdog = Watch(navigator);
        navigator.ZoomTo(500, duration: 1);
        await PastEndAsync();

        watchdog.Dispose();
        _time.Advance(MapAnimationWatchdog.StallDelay);

        Assert.False(watchdog.IsMoving);
        Assert.Equal(1000, navigator.Viewport.Resolution);
    }
}
