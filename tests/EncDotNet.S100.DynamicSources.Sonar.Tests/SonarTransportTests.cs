using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Quantities;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Sonar.Tests;

/// <summary>The sonar transports, decoders, pose matching and ingest pipeline, without hardware (#2138).</summary>
public sealed class SonarTransportTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Origin = new(47.62, -122.36);

    private readonly string _directory = Directory.CreateTempSubdirectory("sonar-transport-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // ---- Ping frame ---------------------------------------------------------

    [Fact]
    public void PingFrame_RoundTrips()
    {
        var ping = new DecodedSonarPing(T0.AddMicroseconds(1234567), 150, 90,
        [
            new SonarBeamReturn(40.5, -12.25, 8.5f, 0.25f, 0.75f, true),
            new SonarBeamReturn(60, 3, 12f),
        ]);

        var read = Assert.Single(Decode(SonarPingFrame.Encode(ping)));

        Assert.Equal(ping.TimestampUtc, read.TimestampUtc);
        Assert.Equal(150, read.MaxRangeMetres);
        Assert.Equal(90, read.HorizontalFieldOfViewDegrees);
        Assert.Equal(ping.Returns, read.Returns);
    }

    [Fact]
    public void PingFrame_MatchesTheDocumentedLayoutAndChecksum()
    {
        var frame = SonarPingFrame.Encode(new DecodedSonarPing(DateTimeOffset.UnixEpoch.AddMicroseconds(0x0102), 1, 2, []));

        // The header as laid out in docs/design/sonar-transports.md. The CRC is
        // computed here bit by bit, independently of the encoder.
        Assert.Equal("53314653" + "01" + "00" + "0000" + "0201000000000000" + "0000803F" + "00000040", Convert.ToHexString(frame.AsSpan(0, 24)));
        Assert.Equal(0xE3069283u, Crc32C("123456789"u8));
        Assert.Equal(Crc32C(frame.AsSpan(0, 24)), BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(24)));
        Assert.Equal(28, frame.Length);

        static uint Crc32C(ReadOnlySpan<byte> data)
        {
            var crc = uint.MaxValue;
            foreach (var b in data)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++)
                {
                    crc = (crc >> 1) ^ ((crc & 1) * 0x82F63B78);
                }
            }

            return ~crc;
        }
    }

    [Fact]
    public void PingFrame_RejectsDamage_AndSkipsReturnsThatArentNumbers()
    {
        var frame = Frame(0, 10);
        for (var i = 0; i < frame.Length; i++)
        {
            var damaged = (byte[])frame.Clone();
            damaged[i] ^= 0x10;
            Assert.Null(TryDecode(damaged));
        }

        Assert.Null(TryDecode(frame[..^1]));
        Assert.Null(TryDecode([]));
        var read = Assert.Single(Decode(SonarPingFrame.Encode(new DecodedSonarPing(T0, 50, 90,
            [new SonarBeamReturn(double.NaN, 0, 5f), new SonarBeamReturn(10, 0, 5f)]))));
        Assert.Equal(10, Assert.Single(read.Returns).ForwardMetres);
    }

    // ---- Streams ------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100_000)]
    public async Task StreamTransport_CutsFramesFromAnyChunks_AndResyncsAfterNoise(int chunk)
    {
        var damaged = Frame(1, 20);
        damaged[30] ^= 0xFF;
        byte[] bytes = [.. "noise S1F S1FS more"u8, .. Frame(0, 10), .. damaged, .. Frame(2, 30), .. Frame(3, 40)];
        var transport = new StreamSonarTransport(_ => ValueTask.FromResult<Stream>(new ChunkedStream(bytes, chunk)), new SonarPingFrame(), "test", TimeProvider.System);

        var pings = new List<DecodedSonarPing>();
        await foreach (var packet in transport.ReadPacketsAsync(cancellationToken: Cancel))
        {
            Assert.True(new SonarPingFrame().TryDecode(packet, pings));
        }

        Assert.Equal([10, 30, 40], pings.Select(p => p.Returns[0].ForwardMetres));
    }

    [Fact]
    public async Task StreamTransport_GrowsItsBufferForALargePing()
    {
        var ping = new DecodedSonarPing(T0, 100, 90, Enumerable.Range(0, 20_000).Select(i => new SonarBeamReturn(i, 0, 5f)).ToList());
        var bytes = SonarPingFrame.Encode(ping);
        var transport = new StreamSonarTransport(_ => ValueTask.FromResult<Stream>(new MemoryStream(bytes)), new SonarPingFrame(), "test", TimeProvider.System);

        var packets = new List<SonarPacket>();
        await foreach (var packet in transport.ReadPacketsAsync(cancellationToken: Cancel))
        {
            packets.Add(packet);
        }

        Assert.Equal(20_000, Assert.Single(Decode(Assert.Single(packets).Payload.ToArray())).Returns.Count);
    }

    [Fact]
    public async Task StreamTransport_GivesUpASilentConnection()
    {
        var time = new FakeTimeProvider(T0);
        var transport = new StreamSonarTransport(_ => ValueTask.FromResult<Stream>(new SilentStream()), new LineSonarFramer(), "test", time, TimeSpan.FromSeconds(5));

        var read = Task.Run(async () =>
        {
            await foreach (var _ in transport.ReadPacketsAsync(cancellationToken: Cancel))
            {
            }
        }, Cancel);
        await AdvanceUntil(time, TimeSpan.FromSeconds(1), () => read.IsCompleted);

        await Assert.ThrowsAsync<IOException>(() => read);
    }

    [Fact]
    public async Task TcpTransport_ReadsFramesFromAServer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = Assert.IsType<IPEndPoint>(listener.LocalEndpoint).Port;
        var serve = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(Cancel);
            await client.GetStream().WriteAsync(Frame(0, 10), Cancel);
        }, Cancel);

        var transport = StreamSonarTransport.ForTcp("127.0.0.1", port, new SonarPingFrame(), TimeProvider.System);
        var count = 0;
        await foreach (var packet in transport.ReadPacketsAsync(cancellationToken: Cancel))
        {
            Assert.NotNull(TryDecode(packet.Payload.ToArray()));
            count++;
        }

        await serve;
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task UdpTransport_ReadsDatagrams()
    {
        var transport = new UdpSonarTransport(0, TimeProvider.System, IPAddress.Loopback);
        using var sender = new UdpClient();
        await foreach (var packet in transport.ReadPacketsAsync(
            () => sender.Send(Frame(0, 10), new IPEndPoint(IPAddress.Loopback, transport.BoundPort ?? 0)),
            Cancel))
        {
            Assert.NotNull(TryDecode(packet.Payload.ToArray()));
            break;
        }

        Assert.Null(transport.BoundPort);
    }

    // ---- NMEA ---------------------------------------------------------------

    [Fact]
    public void NmeaDecoder_PrefersDpt_AndIgnoresLostBottomAndOtherSentences()
    {
        var decoder = new NmeaDepthDecoder();
        Assert.Equal(11.1f, Assert.Single(Nmea("SDDBT,36.4,f,11.1,M,6.0,F")).Returns[0].DepthBelowTransducerMetres);
        var dpt = Assert.Single(Nmea("SDDPT,10.5,1.5"));
        Assert.Equal(10.5f, dpt.Returns[0].DepthBelowTransducerMetres);
        Assert.Equal((0, 0), (dpt.Returns[0].ForwardMetres, dpt.Returns[0].StarboardMetres));
        Assert.Equal(T0, dpt.TimestampUtc);
        Assert.Empty(Nmea("SDDBT,34.4,f,10.5,M,5.7,F"));
        Assert.Empty(Nmea("SDDPT,0.0,1.5"));
        Assert.Empty(Nmea("SDDPT,,1.5"));
        Assert.Empty(Nmea("HEHDT,83.0,T"));
        Assert.False(decoder.TryDecode(new SonarPacket("$SDDPT,10.5,1.5*00"u8.ToArray(), T0), []));

        List<DecodedSonarPing> Nmea(string body)
        {
            var pings = new List<DecodedSonarPing>();
            Assert.True(decoder.TryDecode(new SonarPacket(Encoding.ASCII.GetBytes(NmeaSentence.Format(body)), T0), pings));
            return pings;
        }
    }

    // ---- Poses --------------------------------------------------------------

    [Fact]
    public void Poses_AreInterpolatedPerSensor_TheShortWayThroughNorth()
    {
        var poses = new SonarPoseHistory();
        var next = GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0, 10);
        poses.AddPosition(T0.AddSeconds(1), next, Speed.FromMetresPerSecond(10));
        poses.AddPosition(T0, Origin, Speed.FromMetresPerSecond(8)); // late
        poses.AddHeading(T0, Angle.FromDegrees(358));
        poses.AddHeading(T0.AddSeconds(1), Angle.FromDegrees(4));
        poses.AddAttitude(T0.AddSeconds(0.2), Angle.FromDegrees(2), Angle.FromDegrees(-4), 1);
        poses.AddAttitude(T0.AddSeconds(0.6), Angle.FromDegrees(0), Angle.FromDegrees(4), 0);

        Assert.True(poses.TryGetPose(T0.AddSeconds(0.5), out var pose));
        Assert.Equal(5, Wgs84Geodesy.GeodesicDistanceMetres(Origin, pose.Position), 3);
        Assert.Equal(1, pose.Heading.TotalDegrees, 9);
        Assert.Equal(0.5, pose.Pitch!.Value.TotalDegrees, 9);
        Assert.Equal(2, pose.Roll!.Value.TotalDegrees, 9);
        Assert.Equal(0.25, pose.HeaveMetres, 9);
        Assert.Equal(T0.AddSeconds(0.5), pose.TimestampUtc);

        // Between no attitude samples: not placed as if the vessel were level.
        Assert.False(poses.TryGetPose(T0.AddSeconds(0.9), out _));
    }

    [Fact]
    public void Poses_CarryOnBriefly_AndStopAtGapsAndEnds()
    {
        var poses = new SonarPoseHistory();
        var next = GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0, 10);
        foreach (var (second, position) in new[] { (0, Origin), (1, next), (10, next) })
        {
            poses.AddPosition(T0.AddSeconds(second), position);
            poses.AddHeading(T0.AddSeconds(second), Angle.FromDegrees(0));
            if (second == 1)
            {
                Assert.True(poses.TryGetPose(T0.AddSeconds(1.5), out var pose));
                Assert.Equal(15, Wgs84Geodesy.GeodesicDistanceMetres(Origin, pose.Position), 3);
                Assert.False(poses.TryGetPose(T0.AddSeconds(2.5), out _));
                Assert.False(poses.TryGetPose(T0.AddSeconds(-0.5), out _));
            }
        }

        Assert.False(poses.TryGetPose(T0.AddSeconds(5), out _));
    }

    // ---- Capture and replay -------------------------------------------------

    [Fact]
    public async Task Capture_ReplaysTheSameSwath()
    {
        var path = Path.Combine(_directory, "session.s1sc");
        var poses = new SonarPoseHistory();
        using var live = new ForwardSonarSource();
        await using (var file = File.Create(path))
        {
            using var writer = new SonarCaptureWriter(file, leaveOpen: true);
            for (var i = 0; i <= 5; i++)
            {
                var at = GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 45, i * 3);
                poses.AddPosition(T0.AddSeconds(i), at);
                writer.WritePosition(T0.AddSeconds(i), at);
                poses.AddHeading(T0.AddSeconds(i), Angle.FromDegrees(45 + i));
                writer.WriteHeading(T0.AddSeconds(i), Angle.FromDegrees(45 + i));
                poses.AddAttitude(T0.AddSeconds(i), Angle.FromDegrees(i), Angle.FromDegrees(-i), 0.1 * i);
                writer.WriteAttitude(T0.AddSeconds(i), Angle.FromDegrees(i), Angle.FromDegrees(-i), 0.1 * i);
            }

            for (var i = 0; i < 5; i++)
            {
                var packet = new SonarPacket(SonarPingFrame.Encode(Simulated(T0.AddSeconds(i))), T0.AddSeconds(i + 0.1));
                writer.Write(packet);
                var ping = Assert.Single(Decode(packet.Payload.ToArray()));
                Assert.True(poses.TryGetPose(ping.TimestampUtc, out var pose));
                live.IngestPing(new SonarPing("bow", pose, new SonarTransducerOffsets(), ping.MaxRangeMetres, ping.HorizontalFieldOfViewDegrees, ping.Returns));
            }
        }

        // A capture cut off mid-record still replays up to it.
        await using (var file = new FileStream(path, FileMode.Append))
        {
            file.Write([1, 0, 0, 0, 0, 0, 0, 0, 0, 50, 0, 0, 0, 1, 2]);
        }

        // Loose attitude limits, since the capture has one sample a second.
        var options = new SonarPoseHistoryOptions { MaximumAttitudeGap = TimeSpan.FromSeconds(2) };
        using var replayed = new ForwardSonarSource();
        var pipeline = new SonarIngestPipeline(
            FrameSource(new SonarCaptureTransport(path)),
            await SonarCapture.ReadPosesAsync(path, options, Cancel),
            new SonarTransducerOffsets(),
            p => replayed.IngestPing(p),
            TimeProvider.System,
            new SonarIngestOptions { QueueCapacity = 1 });
        await pipeline.RunAsync(Cancel);

        Assert.Equal((5, 0, 0, 0), (pipeline.Status.PingsDelivered, pipeline.Status.PingsDropped, pipeline.Status.Source.MessagesRejected, pipeline.Status.PingsWithoutPose));
        Assert.Equal(SonarConnectionState.Stopped, pipeline.Status.Source.State);
        Assert.NotEmpty(live.ActiveTileKeys);
        Assert.Equal(live.ActiveTileKeys.ToHashSet(), replayed.ActiveTileKeys.ToHashSet());
        foreach (var key in live.ActiveTileKeys)
        {
            Assert.Equal(live.GetTileSnapshot(key)!.Depth, replayed.GetTileSnapshot(key)!.Depth);
        }
    }

    [Fact]
    public async Task Capture_RefusesAnotherFile()
    {
        var path = Path.Combine(_directory, "other.bin");
        await File.WriteAllTextAsync(path, "not a capture", Cancel);
        var pipeline = new SonarIngestPipeline(FrameSource(new SonarCaptureTransport(path)), new SonarPoseHistory(), new SonarTransducerOffsets(), _ => { }, TimeProvider.System);

        await Assert.ThrowsAsync<InvalidDataException>(() => pipeline.RunAsync(Cancel));
    }

    [Fact]
    public async Task CapturingTransport_WritesWhatItPassesOn()
    {
        var path = Path.Combine(_directory, "tee.s1sc");
        using (var writer = new SonarCaptureWriter(File.Create(path)))
        {
            var inner = new ScriptedTransport(isLive: false, (_, _) => Packets(Frame(0, 10), Frame(1, 20)));
            await foreach (var _ in new CapturingSonarTransport(inner, writer).ReadPacketsAsync(cancellationToken: Cancel))
            {
            }
        }

        var forward = new List<double>();
        await foreach (var packet in new SonarCaptureTransport(path).ReadPacketsAsync(cancellationToken: Cancel))
        {
            forward.Add(Assert.Single(Decode(packet.Payload.ToArray())).Returns[0].ForwardMetres);
        }

        Assert.Equal([10, 20], forward);
    }

    // ---- Pipeline -----------------------------------------------------------

    [Fact]
    public async Task Pipeline_ReconnectsWithGrowingWaits_AndCountsWhatItCantUse()
    {
        var time = new FakeTimeProvider(T0);
        var opened = new List<DateTimeOffset>();
        var delivered = new List<SonarPing>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var transport = new ScriptedTransport(isLive: true, (attempt, _) =>
        {
            opened.Add(time.GetUtcNow());
            return attempt < 3
                ? throw new IOException("refused")
                : Packets("rubbish"u8.ToArray(), Frame(1, 10), Frame(500, 20));
        });
        var pipeline = new SonarIngestPipeline(FrameSource(transport, time), StillVessel(), new SonarTransducerOffsets(), delivered.Add, time, new SonarIngestOptions { MaximumPoseWait = TimeSpan.Zero });
        var states = new List<SonarConnectionState>();
        pipeline.StateChanged += (_, _) => states.Add(pipeline.Status.Source.State);

        var run = pipeline.RunAsync(stop.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.RunAsync(Cancel));
        await AdvanceUntil(time, TimeSpan.FromMilliseconds(100), () => pipeline.Status is { PingsWithoutPose: > 0, Source.State: SonarConnectionState.Waiting });
        stop.Cancel();
        await run;

        // Waits of 1, 2 and 4 s, give or take the fake clock's steps.
        Assert.InRange((opened[1] - opened[0]).TotalSeconds, 1, 1.9);
        Assert.InRange((opened[2] - opened[1]).TotalSeconds, 2, 2.9);
        Assert.InRange((opened[3] - opened[2]).TotalSeconds, 4, 4.9);
        Assert.Equal(10, delivered[0].Returns[0].ForwardMetres);
        Assert.Equal(T0.AddSeconds(1), delivered[0].Pose.TimestampUtc);
        Assert.True(pipeline.Status.Source.MessagesRejected >= 1);
        Assert.Contains(SonarConnectionState.Connected, states);
        Assert.Equal(SonarConnectionState.Stopped, pipeline.Status.Source.State);
    }

    [Fact]
    public async Task Pipeline_DropsTheOldestWhenTheConsumerFallsBehind()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        using var release = new ManualResetEventSlim();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new List<double>();
        var transport = new ScriptedTransport(isLive: true, (_, token) => Send(token));
        var pipeline = new SonarIngestPipeline(
            FrameSource(transport),
            StillVessel(),
            new SonarTransducerOffsets(),
            ping =>
            {
                first.TrySetResult();
                release.Wait(Cancel);
                delivered.Add(ping.Returns[0].ForwardMetres);
                if (delivered.Count == 4)
                {
                    stop.Cancel();
                }
            },
            TimeProvider.System,
            new SonarIngestOptions { QueueCapacity = 3, MaximumPoseWait = TimeSpan.Zero });

        var run = pipeline.RunAsync(stop.Token);
        await allSent.Task.WaitAsync(Cancel);
        Assert.Equal(7, pipeline.Status.PingsDropped);
        release.Set();
        await run;

        Assert.Equal([0, 8, 9, 10], delivered);

        async IAsyncEnumerable<SonarPacket> Send([EnumeratorCancellation] CancellationToken token)
        {
            yield return new SonarPacket(Frame(0, 0), T0);
            await first.Task.WaitAsync(token);
            for (var i = 1; i <= 10; i++)
            {
                yield return new SonarPacket(Frame(0, i), T0);
            }

            allSent.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
    }

    [Fact]
    public async Task Pipeline_HoldsALivePing_ForTheFixAfterIt()
    {
        var time = new FakeTimeProvider(T0);
        var poses = new SonarPoseHistory();
        poses.AddPosition(T0, Origin);
        poses.AddHeading(T0, Angle.FromDegrees(0));
        var delivered = new TaskCompletionSource<SonarPing>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var transport = new ScriptedTransport(isLive: true, (_, token) => Hold(token, new SonarPacket(Frame(0.5, 10), T0.AddSeconds(0.5))));
        var pipeline = new SonarIngestPipeline(FrameSource(transport, time), poses, new SonarTransducerOffsets(), ping => delivered.TrySetResult(ping), time);

        var run = pipeline.RunAsync(stop.Token);
        poses.AddHeading(T0.AddSeconds(1), Angle.FromDegrees(20));
        Assert.False(delivered.Task.IsCompleted);
        poses.AddPosition(T0.AddSeconds(1), Origin);

        Assert.Equal(10, (await delivered.Task.WaitAsync(Cancel)).Pose.Heading.TotalDegrees, 9);
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task Pipeline_AppliesTheClockOffset_AndStopsWhenDeliveryFails()
    {
        var times = new List<DateTimeOffset>();
        var pipeline = new SonarIngestPipeline(
            FrameSource(new ScriptedTransport(isLive: false, (_, _) => Packets(Frame(2, 10), Frame(3, 10)))),
            StillVessel(),
            new SonarTransducerOffsets(),
            ping =>
            {
                times.Add(ping.Pose.TimestampUtc);
                throw new InvalidOperationException("consumer");
            },
            TimeProvider.System,
            new SonarIngestOptions { TimeOffset = TimeSpan.FromSeconds(-0.5) });

        await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.RunAsync(Cancel));
        Assert.Equal([T0.AddSeconds(1.5)], times);
    }

    // ---- Helpers ------------------------------------------------------------

    private static PacketSonarSource FrameSource(ISonarPingTransport transport, TimeProvider? time = null) => new(
        new SonarSourceMetadata { Id = "bow", DisplayName = "Bow", Kind = transport.IsLive ? DynamicSourceKind.Live : DynamicSourceKind.Replayed },
        transport,
        () => new SonarPingFrame(),
        time ?? TimeProvider.System);

    private static byte[] Frame(double second, double forward) =>
        SonarPingFrame.Encode(new DecodedSonarPing(T0.AddSeconds(second), 100, 90, [new SonarBeamReturn(forward, 0, 5f)]));

    private static DecodedSonarPing Simulated(DateTimeOffset time)
    {
        var simulator = new ForwardSonarSimulator(options: new ForwardSonarSimulatorOptions { OmitUnchartedReturns = false, MaxRangeMetres = 60 });
        var ping = simulator.GeneratePing(new SonarVesselPose(Origin, Angle.FromDegrees(0), time));
        return new DecodedSonarPing(time, ping.MaxRangeMetres, ping.HorizontalFieldOfViewDegrees, ping.Returns);
    }

    private static List<DecodedSonarPing>? TryDecode(byte[] bytes)
    {
        var pings = new List<DecodedSonarPing>();
        return new SonarPingFrame().TryDecode(new SonarPacket(bytes, T0), pings) ? pings : null;
    }

    private static List<DecodedSonarPing> Decode(byte[] bytes)
    {
        var pings = TryDecode(bytes);
        Assert.NotNull(pings);
        return pings;
    }

    private static SonarPoseHistory StillVessel()
    {
        var poses = new SonarPoseHistory();
        for (var i = 0; i < 10; i++)
        {
            poses.AddPosition(T0.AddSeconds(i), Origin);
            poses.AddHeading(T0.AddSeconds(i), Angle.FromDegrees(0));
        }

        return poses;
    }

    private static async IAsyncEnumerable<SonarPacket> Packets(params byte[][] payloads)
    {
        foreach (var payload in payloads)
        {
            yield return new SonarPacket(payload, T0);
        }

        await Task.CompletedTask;
    }

    private static async IAsyncEnumerable<SonarPacket> Hold([EnumeratorCancellation] CancellationToken token, SonarPacket packet)
    {
        yield return packet;
        await Task.Delay(Timeout.Infinite, token);
    }

    private static async Task AdvanceUntil(FakeTimeProvider time, TimeSpan step, Func<bool> done)
    {
        while (!done())
        {
            time.Advance(step);

            // Lets the work the advance released run before the next step.
            await Task.Delay(5, Cancel);
        }
    }

    private sealed class ScriptedTransport(bool isLive, Func<int, CancellationToken, IAsyncEnumerable<SonarPacket>> script) : ISonarPingTransport
    {
        private int _attempt;

        public string Description => "script";

        public bool IsLive => isLive;

        public async IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var packets = script(_attempt++, cancellationToken);
            opened?.Invoke();
            await foreach (var packet in packets.WithCancellation(cancellationToken))
            {
                yield return packet;
            }
        }
    }

    private sealed class ChunkedStream(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], cancellationToken);
    }

    private sealed class SilentStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
