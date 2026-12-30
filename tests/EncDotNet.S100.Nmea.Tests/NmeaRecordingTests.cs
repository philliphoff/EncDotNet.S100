using System.Globalization;
using EncDotNet.S100.Timing;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Nmea.Tests;

public sealed class NmeaRecordingTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly string _path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".nmea");

    public void Dispose() => File.Delete(_path);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(double seconds) => Start.AddSeconds(seconds);

    private static string Depth(int metres) => NmeaSentence.Format(string.Create(CultureInfo.InvariantCulture, $"SDDBT,,f,{metres}.0,M,,F"));

    private static string Tagged(DateTimeOffset time, string sentence, bool milliseconds = false)
    {
        var block = $"s:r1,c:{(milliseconds ? time.ToUnixTimeMilliseconds() : time.ToUnixTimeSeconds())}";
        return $"\\{block}*{NmeaSentence.ComputeChecksum(block):X2}\\{sentence}";
    }

    private static string Rmc(DateTimeOffset time, char status = 'A') =>
        NmeaSentence.Format(string.Create(CultureInfo.InvariantCulture, $"GPRMC,{time:HHmmss},{status},4221.0,N,07039.0,W,6.5,95.0,{time:ddMMyy},,"));

    private static string Zda(DateTimeOffset time) =>
        NmeaSentence.Format(string.Create(CultureInfo.InvariantCulture, $"GPZDA,{time:HHmmss},{time:dd},{time:MM},{time:yyyy},00,00"));

    private static string BaseStation(uint mmsi, DateTimeOffset time)
    {
        var bits = string.Concat(
            Bits(4, 6), Bits(0, 2), Bits(mmsi, 30), Bits((uint)time.Year, 14), Bits((uint)time.Month, 4), Bits((uint)time.Day, 5),
            Bits((uint)time.Hour, 5), Bits((uint)time.Minute, 6), Bits((uint)time.Second, 6), new string('0', 90));
        var payload = string.Concat(bits.Chunk(6).Select(six =>
        {
            int value = Convert.ToInt32(new string(six), 2);
            return (char)(value + (value < 40 ? 48 : 56));
        }));
        return NmeaSentence.Format($"AIVDM,1,1,,A,{payload},0", '!');
    }

    private static string Bits(uint value, int length) => Convert.ToString(value, 2).PadLeft(length, '0');

    private async Task<(NmeaRecording Recording, List<NmeaRecordedLine> Lines)> ReadAsync(params string[] lines)
    {
        await File.WriteAllLinesAsync(_path, lines, Ct);
        var recording = await NmeaRecording.OpenAsync(_path, Ct);
        var read = new List<NmeaRecordedLine>();
        await foreach (var line in recording.ReadLinesAsync(Ct))
            read.Add(line);
        return (recording, read);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tag_blocks_say_when_each_line_was_received(bool milliseconds)
    {
        var (recording, lines) = await ReadAsync(
            "# a comment", Tagged(At(0), Depth(1), milliseconds), Tagged(At(2), Depth(2), milliseconds), Tagged(At(7), Depth(3), milliseconds));

        Assert.Equal((NmeaRecordingClock.TagBlock, 3, At(0), At(7)), (recording.Clock, recording.LineCount, recording.Start, recording.End));
        Assert.Equal([At(0), At(2), At(7)], lines.Select(l => l.Time));
    }

    [Fact]
    public async Task Tag_blocks_win_over_the_times_in_sentences_and_a_bad_one_is_not_read()
    {
        var (recording, lines) = await ReadAsync(
            Tagged(At(0), Rmc(At(100))),
            Tagged(At(500), Depth(1)).Replace("*", "*0", StringComparison.Ordinal),
            Tagged(At(2), Rmc(At(102))));

        Assert.Equal(NmeaRecordingClock.TagBlock, recording.Clock);
        Assert.Equal([At(0), At(1), At(2)], lines.Select(l => l.Time));
    }

    [Fact]
    public async Task Lines_between_two_sentence_times_are_spread_evenly_and_the_ends_take_the_nearest()
    {
        var (recording, lines) = await ReadAsync(
            Depth(1), Rmc(At(0)), Depth(2), Depth(3), Depth(4), Zda(At(4)), Rmc(At(90), status: 'V'), Depth(5));

        Assert.Equal((NmeaRecordingClock.Sentence, At(0), At(4)), (recording.Clock, recording.Start, recording.End));
        Assert.Equal([At(0), At(0), At(1), At(2), At(3), At(4), At(4), At(4)], lines.Select(l => l.Time));
    }

    [Fact]
    public async Task Lines_before_a_break_in_the_recording_stay_before_it()
    {
        var (_, lines) = await ReadAsync(Rmc(At(0)), Depth(1), Rmc(At(3600)));

        Assert.Equal([At(0), At(0), At(3600)], lines.Select(l => l.Time));
    }

    [Fact]
    public async Task Times_never_go_back()
    {
        var (recording, lines) = await ReadAsync(Rmc(At(0)), Rmc(At(10)), Rmc(At(4)), Rmc(At(12)));

        Assert.Equal(At(12), recording.End);
        Assert.Equal([At(0), At(10), At(11), At(12)], lines.Select(l => l.Time));
    }

    [Fact]
    public async Task Without_other_times_the_base_station_heard_most_often_gives_them()
    {
        var (recording, lines) = await ReadAsync(
            BaseStation(3660001, At(0)), BaseStation(3660002, At(500)), BaseStation(3660001, At(10)));

        Assert.Equal((NmeaRecordingClock.AisBaseStation, At(0), At(10)), (recording.Clock, recording.Start, recording.End));
        Assert.Equal([At(0), At(5), At(10)], lines.Select(l => l.Time));
    }

    [Fact]
    public async Task A_recording_without_times_says_so()
    {
        var (recording, lines) = await ReadAsync(Depth(1), Depth(2));

        Assert.Equal((NmeaRecordingClock.None, null, null), (recording.Clock, recording.Start, recording.End));
        Assert.Equal([null, null], lines.Select(l => l.Time));
    }

    private async Task<List<(string Line, double Second)>> ReplayAsync(
        double rate, int count, Func<AdjustableTimeProvider, NmeaReplayOptions> options)
    {
        var clock = new AdjustableTimeProvider(new InstantClock(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero)));
        clock.SetNow(Start);
        clock.SetRate(rate);
        var sent = new List<(string, double)>();
        await foreach (var line in new NmeaReplayFile(_path, options(clock) with { TimeProvider = clock }).ReadLinesAsync(Ct))
        {
            // A timer waits whole milliseconds, so a fast clock can overshoot a little.
            sent.Add((line, Math.Round((clock.GetUtcNow() - Start).TotalSeconds, 1)));
            if (sent.Count == count)
                break;
        }

        return sent;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(0.5)]
    public async Task A_recording_replays_at_its_own_times_on_the_clock_at_any_speed(double rate)
    {
        await File.WriteAllLinesAsync(_path, [Tagged(At(0), Depth(1)), Tagged(At(3), Depth(2)), Tagged(At(63), Depth(3))], Ct);

        var sent = await ReplayAsync(rate, int.MaxValue, _ => new NmeaReplayOptions { UseRecordedTimes = true });

        Assert.Equal([0, 3, 63], sent.Select(s => s.Second));
    }

    [Fact]
    public async Task An_input_opened_later_joins_where_the_recording_is()
    {
        await File.WriteAllLinesAsync(_path, [Tagged(At(0), Depth(1)), Tagged(At(10), Depth(2)), Tagged(At(30), Depth(3))], Ct);

        var sent = await ReplayAsync(1, int.MaxValue, clock => new NmeaReplayOptions { UseRecordedTimes = true, Start = clock.GetUtcNow().AddSeconds(-5) });

        Assert.Equal([5, 25], sent.Select(s => s.Second));
    }

    [Fact]
    public async Task A_recording_of_one_line_pauses_before_it_starts_again()
    {
        await File.WriteAllLinesAsync(_path, [Depth(1)], Ct);
        var untimed = await ReplayAsync(1, 3, _ => new NmeaReplayOptions { Loop = true, LineInterval = TimeSpan.FromSeconds(2) });
        Assert.Equal([0, 2, 4], untimed.Select(s => s.Second));

        await File.WriteAllLinesAsync(_path, [Tagged(At(0), Depth(1))], Ct);
        var timed = await ReplayAsync(1, 3, _ => new NmeaReplayOptions { Loop = true, UseRecordedTimes = true });
        Assert.Equal([0, 1, 2], timed.Select(s => s.Second));
    }

    [Fact]
    public async Task A_paused_clock_holds_the_recording()
    {
        await File.WriteAllLinesAsync(_path, [Tagged(At(0), Depth(1)), Tagged(At(1), Depth(2))], Ct);
        var real = new FakeTimeProvider(Start);
        var clock = new AdjustableTimeProvider(real);
        clock.Pause();
        var replay = new NmeaReplayFile(_path, new NmeaReplayOptions { UseRecordedTimes = true, TimeProvider = clock });
        await using var lines = replay.ReadLinesAsync(Ct).GetAsyncEnumerator(Ct);
        Assert.True(await lines.MoveNextAsync());

        var next = lines.MoveNextAsync().AsTask();
        real.Advance(TimeSpan.FromHours(1));
        await Task.Delay(50, Ct);
        Assert.False(next.IsCompleted);

        clock.Resume();
        while (!next.IsCompleted)
        {
            real.Advance(TimeSpan.FromSeconds(1));
            await Task.WhenAny(next, Task.Delay(5, Ct));
        }

        Assert.True(await next);
        Assert.Equal(Tagged(At(1), Depth(2)), lines.Current);
    }

    [Fact]
    public async Task A_file_input_uses_the_recorded_times()
    {
        await File.WriteAllLinesAsync(_path, [Tagged(At(0), Depth(1)), Tagged(At(20), Depth(2))], Ct);
        var clock = new InstantClock(Start);

        var times = new List<DateTimeOffset>();
        await foreach (var _ in NmeaInput.Parse(_path, clock)!.ReadLinesAsync(Ct))
        {
            times.Add(clock.GetUtcNow());
            if (times.Count == 2)
                break;
        }

        Assert.Equal([At(0), At(20)], times);
    }

    /// <summary>A clock on which every wait is over at once, having taken as long as it should.</summary>
    private sealed class InstantClock(DateTimeOffset start) : TimeProvider
    {
        private long _elapsed;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _elapsed);

        public override DateTimeOffset GetUtcNow() => start.AddTicks(GetTimestamp());

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new InstantTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        private sealed class InstantTimer(InstantClock clock, TimerCallback callback, object? state) : ITimer
        {
            private volatile bool _isDisposed;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (dueTime >= TimeSpan.Zero && !_isDisposed)
                {
                    _ = Task.Run(() =>
                    {
                        if (_isDisposed)
                            return;
                        Interlocked.Add(ref clock._elapsed, dueTime.Ticks);
                        callback(state);
                    });
                }

                return true;
            }

            public void Dispose() => _isDisposed = true;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
