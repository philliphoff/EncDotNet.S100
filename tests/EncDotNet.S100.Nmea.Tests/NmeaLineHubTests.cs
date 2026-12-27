using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace EncDotNet.S100.Nmea.Tests;

public sealed class NmeaLineHubTests
{
    [Theory]
    [InlineData("udp:10110", true)]
    [InlineData("tcp://boat:10110", true)]
    [InlineData("file:///tmp/recorded.nmea", false)]
    [InlineData("recorded.nmea", false)]
    public void Only_a_file_isnt_live_through_the_hub_or_without_it(string spec, bool isLive)
    {
        using var hub = new NmeaLineHub();

        Assert.Equal(isLive, NmeaInput.Parse(spec)?.IsLive);
        Assert.Equal(isLive, hub.GetOrCreate(spec)?.IsLive);
    }

    [Theory]
    [InlineData("udp", "udp://0.0.0.0:10110")]
    [InlineData("udp:10110", "udp://0.0.0.0:10110")]
    [InlineData("udp://0.0.0.0:10110", "udp://0.0.0.0:10110")]
    [InlineData("tcp://BOAT.local", "tcp://boat.local:10110")]
    [InlineData("tcp://boat.local:10110", "tcp://boat.local:10110")]
    [InlineData("serial://COM3?baud=4800", "serial://com3/?baud=4800")]
    public void NormalizeSpec_CanonicalizesEquivalentSpecs(string input, string expected)
    {
        Assert.Equal(expected, NmeaLineHub.NormalizeSpec(input));
    }

    [Fact]
    public async Task SharedBus_OpensOnceForMultipleSubscribersAndClosesWhenLastLeaves()
    {
        var upstream = new ControlledLineSource("tcp://boat:10110");
        await using var hub = new NmeaLineHub();
        var handleA = hub.GetOrCreate("tcp://boat:10110", () => upstream, isLive: true);
        var handleB = hub.GetOrCreate("tcp://boat:10110", () => upstream, isLive: true);

        using var ctsA = new CancellationTokenSource();
        using var ctsB = new CancellationTokenSource();
        var receivedA = new List<string>();
        var receivedB = new List<string>();
        var openA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var openB = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var ct = TestContext.Current.CancellationToken;
        var taskA = Task.Run(async () =>
        {
            await foreach (var line in handleA.ReadLinesAsync(c => openA.TrySetResult(c.IsOpen), ctsA.Token))
            {
                receivedA.Add(line);
                if (receivedA.Count == 2)
                {
                    ctsA.Cancel();
                }
            }
        }, ct);

        await upstream.WaitForOpenCountAsync(1, ct);
        upstream.EmitConnection(new NmeaConnectionChange { IsOpen = true });
        Assert.True(await openA.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));

        // Late-joining second subscriber shares the single open connection and gets replayed status.
        var taskB = Task.Run(async () =>
        {
            await foreach (var line in handleB.ReadLinesAsync(c => openB.TrySetResult(c.IsOpen), ctsB.Token))
            {
                receivedB.Add(line);
                if (receivedB.Count == 2)
                {
                    ctsB.Cancel();
                }
            }
        }, ct);

        Assert.True(await openB.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));
        Assert.Equal(1, upstream.OpenCount);
        Assert.Equal(1, hub.ActiveBusCount);

        upstream.Push("$GPRMC,1");
        upstream.Push("$GPGGA,2");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => taskA.WaitAsync(TimeSpan.FromSeconds(5), ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => taskB.WaitAsync(TimeSpan.FromSeconds(5), ct));

        // After the last subscriber leaves, upstream closes and bus is removed.
        await upstream.WaitForCloseCountAsync(1, ct);
        Assert.Equal(0, hub.ActiveBusCount);
    }

    [Fact]
    public async Task CustomSourceFactory_SupportsCustomSchemeLikeSerial()
    {
        var ct = TestContext.Current.CancellationToken;
        var upstream = new ControlledLineSource("serial:///dev/ttyUSB0");
        await using var hub = new NmeaLineHub(customSourceFactory: (spec, _) =>
            spec.StartsWith("serial://", StringComparison.OrdinalIgnoreCase) ? upstream : null);

        var source = hub.GetOrCreate("serial:///dev/ttyUSB0?baud=4800");
        Assert.NotNull(source);
        Assert.Equal("serial:///dev/ttyUSB0", source.Description);

        using var cts = new CancellationTokenSource();
        var gotLine = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Run(async () =>
        {
            await foreach (var line in source.ReadLinesAsync(cts.Token))
            {
                gotLine.TrySetResult(line);
                cts.Cancel();
            }
        }, ct);

        await upstream.WaitForOpenCountAsync(1, ct);
        upstream.Push("$GPGGA,test");
        Assert.Equal("$GPGGA,test", await gotLine.Task.WaitAsync(TimeSpan.FromSeconds(5), ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.WaitAsync(TimeSpan.FromSeconds(5), ct));
    }

    private sealed class ControlledLineSource(string description) : INmeaConnectionSource
    {
        private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
        private Action<NmeaConnectionChange>? _onChange;
        private int _openCount;
        private int _closeCount;
        private readonly SemaphoreSlim _opened = new(0);
        private readonly SemaphoreSlim _closed = new(0);

        public string Description => description;

        public bool IsLive => true;
        public int OpenCount => Volatile.Read(ref _openCount);

        public void Push(string line) => _lines.Writer.TryWrite(line);

        public void EmitConnection(NmeaConnectionChange change) => _onChange?.Invoke(change);

        public async Task WaitForOpenCountAsync(int expected, CancellationToken ct)
        {
            while (Volatile.Read(ref _openCount) < expected)
            {
                await _opened.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
        }

        public async Task WaitForCloseCountAsync(int expected, CancellationToken ct)
        {
            while (Volatile.Read(ref _closeCount) < expected)
            {
                await _closed.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
        }

        public IAsyncEnumerable<string> ReadLinesAsync(CancellationToken cancellationToken = default) =>
            ReadCoreAsync(null, cancellationToken);

        public IAsyncEnumerable<string> ReadLinesAsync(Action<NmeaConnectionChange> connectionChanged, CancellationToken cancellationToken = default) =>
            ReadCoreAsync(connectionChanged, cancellationToken);

        private async IAsyncEnumerable<string> ReadCoreAsync(
            Action<NmeaConnectionChange>? connectionChanged,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            _onChange = connectionChanged;
            Interlocked.Increment(ref _openCount);
            _opened.Release();
            try
            {
                await foreach (var line in _lines.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                {
                    yield return line;
                }
            }
            finally
            {
                Interlocked.Increment(ref _closeCount);
                _closed.Release();
            }
        }
    }
}
