using EncDotNet.S100.Timing;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Core.Tests.Timing;

public sealed class AdjustableTimeProviderTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly FakeTimeProvider _real = new(Start);
    private readonly AdjustableTimeProvider _clock;

    public AdjustableTimeProviderTests() => _clock = new AdjustableTimeProvider(_real);

    [Fact]
    public void Tells_the_real_time_until_it_is_adjusted()
    {
        var start = _clock.GetTimestamp();
        _real.Advance(Minute);

        Assert.Equal(_real.GetUtcNow(), _clock.GetUtcNow());
        Assert.Equal(Minute, _clock.GetElapsedTime(start));
        Assert.True(_clock.IsRealTime);
        Assert.Equal(TimeSpan.Zero, _clock.Offset);
    }

    [Fact]
    public void Runs_at_its_rate_and_keeps_what_passed_when_the_rate_changes()
    {
        var start = _clock.GetTimestamp();

        _clock.SetRate(4);
        _real.Advance(Minute);
        Assert.Equal(Start.AddMinutes(4), _clock.GetUtcNow());

        _clock.SetRate(0.5);
        _real.Advance(Minute);
        Assert.Equal(Start.AddMinutes(4.5), _clock.GetUtcNow());

        _clock.SetRate(1);
        _real.Advance(Minute);
        Assert.Equal(Start.AddMinutes(5.5), _clock.GetUtcNow());
        Assert.Equal(TimeSpan.FromMinutes(5.5), _clock.GetElapsedTime(start));
        Assert.Equal(TimeSpan.FromMinutes(2.5), _clock.Offset);
        Assert.False(_clock.IsRealTime);
    }

    [Fact]
    public void The_real_time_is_found_behind_it()
    {
        Assert.Same(_real, _clock.GetRealTime());
        Assert.Same(_real, new AdjustableTimeProvider(_clock).GetRealTime());
        Assert.Same(TimeProvider.System, TimeProvider.System.GetRealTime());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Refuses_a_rate_that_is_not_a_positive_number(double rate) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => _clock.SetRate(rate));

    [Fact]
    public void Stands_still_while_paused_and_runs_on_from_there()
    {
        _clock.Pause();
        _real.Advance(TimeSpan.FromHours(1));
        Assert.Equal(Start, _clock.GetUtcNow());
        Assert.True(_clock.IsPaused);
        Assert.False(_clock.IsRealTime);

        _clock.Resume();
        _real.Advance(Minute);
        Assert.Equal(Start + Minute, _clock.GetUtcNow());
        Assert.Equal(TimeSpan.FromHours(-1), _clock.Offset);
    }

    [Fact]
    public void A_jump_moves_now_but_no_time_passes()
    {
        var start = _clock.GetTimestamp();

        _clock.SetNow(Start.AddYears(1));
        Assert.Equal(Start.AddYears(1), _clock.GetUtcNow());
        _clock.SetNow(Start.AddYears(-1));
        Assert.Equal(Start.AddYears(-1), _clock.GetUtcNow());
        Assert.Equal(TimeSpan.Zero, _clock.GetElapsedTime(start));

        _real.Advance(Minute);
        Assert.Equal(Start.AddYears(-1) + Minute, _clock.GetUtcNow());
        Assert.Equal(Minute, _clock.GetElapsedTime(start));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Advancing_lets_time_pass_paused_or_running(bool isPaused)
    {
        if (isPaused)
            _clock.Pause();
        var start = _clock.GetTimestamp();

        _clock.Advance(Minute);

        Assert.Equal(Start + Minute, _clock.GetUtcNow());
        Assert.Equal(Minute, _clock.GetElapsedTime(start));
        Assert.Equal(isPaused, _clock.IsPaused);
        Assert.Throws<ArgumentOutOfRangeException>(() => _clock.Advance(-Minute));
    }

    [Fact]
    public void Reset_returns_to_the_real_time()
    {
        _clock.SetNow(Start.AddDays(3));
        _clock.SetRate(8);
        _clock.Pause();
        _real.Advance(Minute);

        _clock.Reset();

        Assert.True(_clock.IsRealTime);
        Assert.Equal(_real.GetUtcNow(), _clock.GetUtcNow());
    }

    [Fact]
    public void Says_when_it_was_adjusted_but_not_when_time_passes()
    {
        var changes = 0;
        _clock.Changed += (_, _) => changes++;

        _real.Advance(Minute);
        Assert.Equal(0, changes);

        _clock.SetRate(2);
        _clock.Pause();
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Timers_keep_the_clocks_time()
    {
        var (ticks, once) = (0, 0);
        _clock.SetRate(4);
        using var periodic = _clock.CreateTimer(_ => ticks++, null, Minute, Minute);
        using var oneShot = _clock.CreateTimer(_ => once++, null, 2 * Minute, Timeout.InfiniteTimeSpan);

        _real.Advance(TimeSpan.FromSeconds(14));
        Assert.Equal((0, 0), (ticks, once));
        _real.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((1, 0), (ticks, once));
        for (var second = 0; second < 45; second++)
            _real.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((4, 1), (ticks, once));
    }

    // A timer set at one rate must not keep the wait it was given then.
    [Fact]
    public void Changing_the_rate_reschedules_timers()
    {
        var once = 0;
        using var timer = _clock.CreateTimer(_ => once++, null, Minute, Timeout.InfiniteTimeSpan);
        _real.Advance(TimeSpan.FromSeconds(30));

        _clock.SetRate(30);
        _real.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(1, once);
    }

    [Fact]
    public void While_paused_periodic_timers_keep_polling_and_one_shot_ones_wait()
    {
        var (ticks, once) = (0, 0);
        using var periodic = _clock.CreateTimer(_ => ticks++, null, Minute, Minute);
        using var oneShot = _clock.CreateTimer(_ => once++, null, Minute, Timeout.InfiniteTimeSpan);
        _clock.Pause();

        for (var minute = 0; minute < 3; minute++)
            _real.Advance(Minute);
        Assert.Equal((3, 0), (ticks, once));

        _clock.Resume();
        _real.Advance(Minute);
        Assert.Equal(1, once);
    }

    [Fact]
    public void Advancing_fires_only_the_timers_that_come_due_once_each()
    {
        var (seconds, hours, once) = (0, 0, 0);
        _clock.Pause();
        using var second = _clock.CreateTimer(_ => seconds++, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        using var hour = _clock.CreateTimer(_ => hours++, null, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        using var oneShot = _clock.CreateTimer(_ => once++, null, TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan);

        _clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal((1, 0, 1), (seconds, hours, once));
    }

    [Fact]
    public void A_jump_fires_periodic_timers_once_and_leaves_one_shot_ones()
    {
        var (ticks, once) = (0, 0);
        using var periodic = _clock.CreateTimer(_ => ticks++, null, Minute, Minute);
        using var oneShot = _clock.CreateTimer(_ => once++, null, Minute, Timeout.InfiniteTimeSpan);

        _clock.SetNow(Start.AddDays(-1));
        Assert.Equal((1, 0), (ticks, once));

        // A jump back doesn't put the timers off by a day.
        _real.Advance(Minute);
        Assert.Equal((2, 1), (ticks, once));
    }

    [Fact]
    public void A_very_fast_clock_does_not_flood_periodic_timers()
    {
        var ticks = 0;
        _clock.SetRate(1000);
        using var timer = _clock.CreateTimer(_ => ticks++, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        for (var millisecond = 0; millisecond < 1000; millisecond++)
            _real.Advance(TimeSpan.FromMilliseconds(1));

        Assert.InRange(ticks, 40, 51);
    }

    [Fact]
    public void A_timer_due_at_once_fires_at_once_even_while_paused()
    {
        var ticks = 0;
        _clock.Pause();
        using var timer = _clock.CreateTimer(_ => ticks++, null, TimeSpan.Zero, Minute);
        _real.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(1, ticks);
    }

    [Fact]
    public void A_disposed_timer_never_fires()
    {
        var ticks = 0;
        var timer = _clock.CreateTimer(_ => ticks++, null, Minute, Minute);
        timer.Dispose();

        _clock.Advance(TimeSpan.FromHours(1));
        _clock.Reset();
        _real.Advance(TimeSpan.FromHours(1));

        Assert.Equal(0, ticks);
        Assert.False(timer.Change(Minute, Minute));
    }

    [Fact]
    public async Task A_delay_ends_when_the_clock_reaches_it()
    {
        var delay = Task.Delay(TimeSpan.FromHours(1), _clock, TestContext.Current.CancellationToken);
        Assert.False(delay.IsCompleted);

        _clock.Advance(TimeSpan.FromHours(1));

        await delay.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    // The other tests fake the real clock; this one checks the wait against the system's timers.
    [Fact]
    public async Task Works_over_the_system_clock()
    {
        var clock = new AdjustableTimeProvider(TimeProvider.System);
        clock.SetRate(100);
        var start = clock.GetTimestamp();

        await Task.Delay(TimeSpan.FromSeconds(5), clock, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.True(clock.GetElapsedTime(start) >= TimeSpan.FromSeconds(5));
    }
}
