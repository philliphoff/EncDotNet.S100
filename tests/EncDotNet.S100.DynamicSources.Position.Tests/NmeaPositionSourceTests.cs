using System.Runtime.CompilerServices;
using EncDotNet.S100.Nmea;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Position.Tests;

public sealed class NmeaPositionSourceTests
{
    [Theory]
    [InlineData("udp:10110", DynamicSourceKind.Live)]
    [InlineData("tcp://localhost:10110", DynamicSourceKind.Live)]
    [InlineData("file:///tmp/recorded.nmea", DynamicSourceKind.Replayed)]
    public void A_recording_is_replayed_and_a_receiver_live(string input, DynamicSourceKind expected)
    {
        var lines = NmeaInput.Parse(input);

        Assert.NotNull(lines);
        Assert.Equal(expected, new NmeaPositionSource(lines).Metadata.Kind);
    }

    [Fact]
    public async Task CoalescesEpochMetadataOntoRmcFixAndEmitsHeading()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        string[] lines =
        [
            NmeaSentence.Format("GPGGA,123519.00,5048.000,N,00118.000,W,2,11,0.8,12.5,M,45.0,M,,"),
            NmeaSentence.Format("GNGST,123519.00,1.0,2.5,1.5,30.0,1.5,2.0,3.2"),
            NmeaSentence.Format("HEHDT,088.5,T"),
            NmeaSentence.Format("TIROT,6.5,A"),
            NmeaSentence.Format("GPRMC,123519.00,A,5048.000,N,00118.000,W,10.5,090.0,151226,1.2,W,D"),
        ];

        var gated = new GatedLineSource(lines);
        var source = new NmeaPositionSource(gated, timeProvider: clock);
        var fixes = new List<PositionFix>();
        var headings = new List<HeadingReading>();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);
        sub.FixReceived += (_, fix) => fixes.Add(fix);
        sub.HeadingReceived += (_, h) => headings.Add(h);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.Stopped)
            {
                stopped.TrySetResult();
            }
        };
        sub.Start();

        gated.Release();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Equal(2, fixes.Count); // GGA fix + enriched RMC fix
        var rmcFix = fixes[^1];
        Assert.Equal(50.8, rmcFix.Latitude, 5);
        Assert.Equal(-1.3, rmcFix.Longitude, 5);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 12, 35, 19, TimeSpan.Zero), rmcFix.Timestamp);
        Assert.Equal(clock.GetUtcNow(), rmcFix.ReceivedAt);
        Assert.Equal(90.0, rmcFix.CourseOverGround!.Value.TotalDegrees, 4);
        Assert.Equal(10.5, rmcFix.SpeedOverGround!.Value.TotalKnots, 4);
        Assert.Equal(88.5, rmcFix.Heading!.Value.TotalDegrees, 4);
        Assert.Equal(6.5, rmcFix.RateOfTurnDegPerMin!.Value, 4);
        Assert.Equal(-1.2, rmcFix.MagneticVariation!.Value.TotalDegrees, 4);
        Assert.Equal(PositionFixQuality.Differential, rmcFix.Quality);
        Assert.Equal(11, rmcFix.SatellitesInUse);
        Assert.Equal(0.8, rmcFix.Hdop!.Value, 4);
        Assert.Equal(12.5, rmcFix.Altitude!.Value.TotalMetres, 4);
        Assert.Equal(2.5, rmcFix.HorizontalAccuracy!.Value.TotalMetres, 4);
        Assert.Equal(3.2, rmcFix.VerticalAccuracy!.Value.TotalMetres, 4);

        Assert.True(headings.Count >= 2);
        Assert.Equal(88.5, headings[^1].Heading!.Value.TotalDegrees, 4);
        Assert.Equal(6.5, headings[^1].RateOfTurnDegPerMin!.Value, 4);
    }

    [Fact]
    public async Task InvalidRmcReportsNoFixWithoutEmittingPosition()
    {
        var ct = TestContext.Current.CancellationToken;
        var gated = new GatedLineSource([NmeaSentence.Format("GPRMC,123519.00,V,,,,,,,151226,,,N")]);
        var source = new NmeaPositionSource(gated);
        var sawNoFix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixes = new List<PositionFix>();

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);
        sub.FixReceived += (_, f) => fixes.Add(f);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.NoFix)
            {
                sawNoFix.TrySetResult();
            }
        };
        sub.Start();

        gated.Release();
        await sawNoFix.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Empty(fixes);
    }

    [Fact]
    public async Task GetCurrentPositionAsync_ReturnsFirstValidFix()
    {
        var nmeaText = string.Join(
            '\n',
            NmeaSentence.Format("GPRMC,120000.00,V,,,,,,,151226,,,N"),
            NmeaSentence.Format("GNGLL,5048.000,N,00118.000,W,120001.00,A,A"));
        var source = new NmeaPositionSource(NmeaStreamLineSource.FromText(nmeaText));

        var fix = await ((IPositionSource)source).GetCurrentPositionAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(fix);
        Assert.Equal(50.8, fix.Latitude, 5);
        Assert.Equal(-1.3, fix.Longitude, 5);
    }

    [Fact]
    public async Task DeliversEveryFixFromASynchronousLineSource()
    {
        // A line source that never yields drains on the pump's first run. Before
        // Subscribe returned the subscription idle, it could drain before the
        // handlers below were attached and every fix was lost.
        var ct = TestContext.Current.CancellationToken;
        const int count = 200;
        var lines = new SynchronousLineSource(
            Enumerable.Repeat(NmeaSentence.Format("GNGLL,5048.000,N,00118.000,W,120001.00,A,A"), count).ToList());
        var source = new NmeaPositionSource(lines);
        var received = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);

        // Give a pump started by Subscribe every chance to run first.
        await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
        Assert.Equal(0, lines.Opened);

        sub.FixReceived += (_, _) => Interlocked.Increment(ref received);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.Stopped)
            {
                stopped.TrySetResult();
            }
        };
        sub.Start();

        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.Equal(count, Volatile.Read(ref received));
        Assert.Equal(1, lines.Opened);
    }

    [Fact]
    public async Task StartIsIdempotentAndRefusedAfterDispose()
    {
        var ct = TestContext.Current.CancellationToken;
        var lines = new SynchronousLineSource([NmeaSentence.Format("GNGLL,5048.000,N,00118.000,W,120001.00,A,A")]);
        var sub = new NmeaPositionSource(lines).Subscribe(PositionSubscriptionRequest.Default);
        var received = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.FixReceived += (_, _) => Interlocked.Increment(ref received);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.Stopped)
            {
                stopped.TrySetResult();
            }
        };

        sub.Start();
        sub.Start();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await sub.DisposeAsync();
        await sub.DisposeAsync();

        Assert.Equal(1, lines.Opened);
        Assert.Equal(1, Volatile.Read(ref received));
        Assert.Throws<ObjectDisposedException>(sub.Start);
    }

    [Fact]
    public async Task DisposedWithoutStartNeverOpensTheLineSource()
    {
        var lines = new SynchronousLineSource([NmeaSentence.Format("GNGLL,5048.000,N,00118.000,W,120001.00,A,A")]);
        var sub = new NmeaPositionSource(lines).Subscribe(PositionSubscriptionRequest.Default);

        await sub.DisposeAsync();

        Assert.Equal(0, lines.Opened);
        Assert.Equal(PositionConnectionState.Connecting, sub.ConnectionStatus.State);
    }

    /// <summary>Yields every line without ever suspending, like a fast local input.</summary>
    private sealed class SynchronousLineSource(IReadOnlyList<string> lines) : INmeaLineSource
    {
        private int _opened;

        public string Description => "synchronous";

        public bool IsLive => true;

        public int Opened => Volatile.Read(ref _opened);

        public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _opened);
            foreach (var line in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return line;
            }

            await Task.CompletedTask;
        }
    }

    private sealed class GatedLineSource(IReadOnlyList<string> lines) : INmeaLineSource
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Description => "gated-test";

        public bool IsLive => true;

        public void Release() => _gate.TrySetResult();

        public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            foreach (var line in lines)
            {
                yield return line;
            }
        }
    }
}
