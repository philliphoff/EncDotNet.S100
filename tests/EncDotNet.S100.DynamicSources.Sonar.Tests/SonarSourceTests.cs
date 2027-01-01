using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using EncDotNet.S100.Core;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.S102.Grids;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Quantities;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Sonar.Tests;

/// <summary>The sonar sources, and several of them feeding one swath (#2161).</summary>
public sealed class SonarSourceTests : IDisposable
{
    private static readonly CodedError Refused = new(ConnectionErrors.Unreachable, "keel:10110");

    private static readonly DateTimeOffset T0 = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoPosition Origin = new(47.62, -122.36);

    private readonly string _directory = Directory.CreateTempSubdirectory("sonar-source-").FullName;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    // ---- Several sonars, one swath -------------------------------------------

    [Fact]
    public void TwoSonars_ShareASwath_EachPlacedFromItsOwnTransducer()
    {
        using var swath = new ForwardSonarSource(new ForwardSonarSourceOptions
        {
            GridOptions = new LiveBathymetryGridOptions { CellSize = 1.0, TileSize = 64 },
        });
        var pose = new SonarVesselPose(Origin, Angle.FromDegrees(0), T0);
        swath.IngestPing(new SonarPing(
            "bow", pose, new SonarTransducerOffsets { ForwardMetres = 20, DepthBelowWaterlineMetres = 2 }, 100, 90, [new SonarBeamReturn(40, 0, 10f)]));
        swath.IngestPing(new SonarPing(
            "stern", pose, new SonarTransducerOffsets { ForwardMetres = -30, DepthBelowWaterlineMetres = 5 }, 1, 1, [new SonarBeamReturn(0, 0, 10f)]));

        Assert.Equal(12f, swath.Sample(GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0, 60))!.Value.Depth);
        Assert.Equal(15f, swath.Sample(GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 180, 30))!.Value.Depth);
        Assert.Equal(["sonar.fan.bow", "sonar.fan.stern"], swath.CurrentFeatures.Select(f => f.Id));

        // A sonar that goes quiet loses its fan; its soundings stay.
        var changes = new List<DynamicFeaturesChanged>();
        swath.FeaturesChanged += (_, e) => changes.Add(e);
        swath.ClearFeatures("bow");
        swath.ClearFeatures("bow");

        Assert.Equal("sonar.fan.stern", Assert.Single(swath.CurrentFeatures).Id);
        var change = Assert.Single(changes);
        Assert.Equal(DynamicSourceChangeKind.Removed, change.Kind);
        Assert.Equal(["sonar.fan.bow"], change.ChangedIds);
        Assert.Equal(12f, swath.Sample(GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0, 60))!.Value.Depth);
    }

    [Fact]
    public async Task Pipeline_MarksPingsWithTheirSonarAndTransducer()
    {
        var offsets = new SonarTransducerOffsets { ForwardMetres = 7 };
        var poses = new SonarPoseHistory();
        poses.AddPosition(T0, Origin);
        poses.AddHeading(T0, Angle.FromDegrees(0));
        var pings = new List<SonarPing>();
        var path = Capture("one.s1sc", (T0, Frame(T0)));
        var source = new PacketSonarSource(
            new SonarSourceMetadata { Id = "bow", DisplayName = "Bow", Kind = DynamicSourceKind.Replayed },
            new SonarCaptureTransport(path),
            () => new SonarPingFrame(),
            TimeProvider.System);

        await new SonarIngestPipeline(source, poses, offsets, pings.Add, TimeProvider.System).RunAsync(Cancel);

        var ping = Assert.Single(pings);
        Assert.Equal("bow", ping.SourceId);
        Assert.Same(offsets, ping.TransducerOffsets);
    }

    // ---- Ping frames ----------------------------------------------------------

    [Theory]
    [InlineData("udp:10120", true)]
    [InlineData(" UDP:10120 ", true)]
    [InlineData("udp://0.0.0.0:10120", true)]
    [InlineData("udp://[::1]:10120", true)]
    [InlineData("tcp://sonar.local:4000", true)]
    [InlineData("tcp://[::1]:4000", true)]
    [InlineData("udp:0", false)]
    [InlineData("udp:70000", false)]
    [InlineData("udp", false)]
    [InlineData("udp://sonar.local:10120", false)]
    [InlineData("tcp://sonar.local", false)]
    [InlineData("file:///tmp/a.s1sc", false)]
    [InlineData("nonsense", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ForPingFrames_UnderstandsAnAddressWithAPort(string? address, bool understood)
    {
        var source = PacketSonarSource.ForPingFrames("bow", "Bow", address, TimeProvider.System);

        Assert.Equal(understood, source is not null);
        Assert.Equal(understood ? DynamicSourceKind.Live : null, source?.Metadata.Kind);
    }

    [Theory]
    [InlineData(DynamicSourceKind.Live)]
    [InlineData(DynamicSourceKind.Simulated)]
    public void ARecordingCantPassForAnythingElse(DynamicSourceKind kind) =>
        Assert.Throws<ArgumentException>(() => new PacketSonarSource(
            new SonarSourceMetadata { Id = "a", DisplayName = "A", Kind = kind },
            new SonarCaptureTransport("a.s1sc"),
            () => new SonarPingFrame(),
            TimeProvider.System));

    // ---- NMEA depth -----------------------------------------------------------

    [Fact]
    public async Task NmeaDepth_SharesOneConnectionWithAnotherReader()
    {
        var opened = 0;
        var input = Channel.CreateUnbounded<string>();
        await using var hub = new NmeaLineHub();
        var lines = hub.GetOrCreate("test", () =>
        {
            opened++;
            return new ScriptedLines((_, token) => input.Reader.ReadAllAsync(token));
        }, isLive: true);
        var time = new FakeTimeProvider(T0);
        var subscription = new NmeaDepthSonarSource("keel", "Keel", lines, time).Subscribe();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        var other = FirstAsync(lines.ReadLinesAsync(stop.Token));
        var ping = FirstAsync(subscription.ReadPingsAsync(stop.Token));

        // The hub has no history, so send until both have subscribed and read.
        while (!other.IsCompleted || !ping.IsCompleted)
        {
            input.Writer.TryWrite("not NMEA");
            input.Writer.TryWrite(Sentence("SDDPT,10.5,0.0"));
            await Task.Delay(5, Cancel);
        }

        Assert.Equal(1, opened);
        Assert.Equal("not NMEA", await other);
        var depth = await ping;
        Assert.Equal(T0, depth.TimestampUtc);
        Assert.Equal(10.5f, Assert.Single(depth.Returns).DepthBelowTransducerMetres);
        Assert.True(subscription.Status.MessagesRejected >= 1);
    }

    [Fact]
    public async Task NmeaDepth_ShowsAConnectionThatDrops_AndOpensAFailedOneAgain()
    {
        var time = new FakeTimeProvider(T0);
        var lines = new ScriptedConnection(
            changed => throw new IOException("port in use"),
            changed =>
            {
                changed(new NmeaConnectionChange { IsOpen = true });
                changed(new NmeaConnectionChange { IsOpen = false, Error = Refused, RetryAfter = TimeSpan.FromSeconds(5) });
                changed(new NmeaConnectionChange { IsOpen = true });
                return [Sentence("SDDPT,4.0,0.0")];
            });
        var subscription = new NmeaDepthSonarSource("keel", "Keel", lines, time).Subscribe();
        var states = new List<(SonarConnectionState, CodedError?)>();
        subscription.StatusChanged += (_, _) => states.Add((subscription.Status.State, subscription.Status.Error));

        var ping = FirstAsync(subscription.ReadPingsAsync(Cancel));
        while (!ping.IsCompleted)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5, Cancel);
        }

        Assert.Equal(4f, (await ping).Returns[0].DepthBelowTransducerMetres);
        Assert.Equal(
            [
                (SonarConnectionState.Connecting, null),
                (SonarConnectionState.Waiting, new CodedError(ConnectionErrors.Failed).WithDetail("port in use")),
                (SonarConnectionState.Connecting, null),
                (SonarConnectionState.Connected, null),
                (SonarConnectionState.Waiting, Refused),
                (SonarConnectionState.Connected, null),
                (SonarConnectionState.Stopped, null),
            ],
            states);
    }

    // ---- Replay ---------------------------------------------------------------

    [Fact]
    public async Task Replay_RunsAtItsOwnPace_AsIfItWereNow()
    {
        var path = Capture("session.s1sc", (T0.AddSeconds(1), Frame(T0.AddSeconds(1))), (T0.AddSeconds(4), Frame(T0.AddSeconds(4))));
        var now = T0.AddDays(100);
        var time = new FakeTimeProvider(now);

        var replay = await SonarReplay.OpenAsync("file", "File", path, time, cancellationToken: Cancel);
        var pings = new List<SonarPing>();
        var arrivals = new List<DateTimeOffset>();
        var pipeline = new SonarIngestPipeline(
            replay.Source,
            replay.Poses,
            new SonarTransducerOffsets(),
            ping =>
            {
                pings.Add(ping);
                arrivals.Add(time.GetUtcNow());
            },
            time,
            new SonarIngestOptions { TimeOffset = replay.TimeOffset });
        var run = pipeline.RunAsync(Cancel);
        while (!run.IsCompleted)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(5, Cancel);
        }

        await run;
        Assert.Equal(DynamicSourceKind.Replayed, replay.Source.Metadata.Kind);
        Assert.Equal(T0.AddSeconds(1), replay.RecordedUtc);
        Assert.Equal([now, now.AddSeconds(3)], pings.Select(p => p.Pose.TimestampUtc));
        Assert.True(arrivals[1] >= now.AddSeconds(3));

        // Where the vessel was then, 10 m further on each second.
        Assert.Equal([10, 40], pings.Select(p => Math.Round(Wgs84Geodesy.GeodesicDistanceMetres(Origin, p.Pose.Position))));
    }

    [Fact]
    public async Task Replay_RecognizesNmea_AndRefusesWhatItCant()
    {
        var nmea = Capture("nmea.s1sc", (T0, Encoding.ASCII.GetBytes(Sentence("SDDPT,10.5,0.0") + "\r\n")));
        var replay = await SonarReplay.OpenAsync("file", "File", nmea, TimeProvider.System, cancellationToken: Cancel);
        Assert.Equal(10.5f, (await FirstAsync(replay.Source.Subscribe().ReadPingsAsync(Cancel))).Returns[0].DepthBelowTransducerMetres);

        var unknown = Capture("unknown.s1sc", (T0, "vendor"u8.ToArray()));
        await Assert.ThrowsAsync<InvalidDataException>(() => SonarReplay.OpenAsync("file", "File", unknown, TimeProvider.System, cancellationToken: Cancel));
        await Assert.ThrowsAsync<InvalidDataException>(() => SonarReplay.OpenAsync("file", "File", Capture("empty.s1sc"), TimeProvider.System, cancellationToken: Cancel));
    }

    // ---- Helpers --------------------------------------------------------------

    /// <summary>A capture of a vessel running north at 10 m/s from T0, with these messages.</summary>
    private string Capture(string name, params (DateTimeOffset Time, byte[] Payload)[] packets)
    {
        var path = Path.Combine(_directory, name);
        using var writer = new SonarCaptureWriter(File.Create(path));
        for (var i = 0; i <= 5; i++)
        {
            writer.WritePosition(T0.AddSeconds(i), GeodesicHelper.DirectProblem(Origin.Latitude, Origin.Longitude, 0, i * 10));
            writer.WriteHeading(T0.AddSeconds(i), Angle.FromDegrees(0));
        }

        foreach (var (time, payload) in packets)
        {
            writer.Write(new SonarPacket(payload, time));
        }

        return path;
    }

    private static byte[] Frame(DateTimeOffset time) =>
        SonarPingFrame.Encode(new DecodedSonarPing(time, 100, 90, [new SonarBeamReturn(10, 0, 5f)]));

    private static string Sentence(string body)
    {
        var sum = body.Aggregate(0, (c, ch) => c ^ ch);
        return $"${body}*{sum:X2}";
    }

    private static async Task<T> FirstAsync<T>(IAsyncEnumerable<T> items)
    {
        await foreach (var item in items)
        {
            return item;
        }

        throw new InvalidOperationException("Nothing arrived.");
    }

    private sealed class ScriptedLines(Func<int, CancellationToken, IAsyncEnumerable<string>> read) : INmeaLineSource
    {
        private int _attempt;

        public string Description => "script";

        public bool IsLive => true;

        public IAsyncEnumerable<string> ReadLinesAsync(CancellationToken cancellationToken = default) => read(_attempt++, cancellationToken);
    }

    /// <summary>Each opening runs the next step, which reports changes and gives the lines or throws.</summary>
    private sealed class ScriptedConnection(params Func<Action<NmeaConnectionChange>, string[]>[] steps) : INmeaConnectionSource
    {
        private int _attempt;

        public string Description => "script";

        public bool IsLive => true;

        public IAsyncEnumerable<string> ReadLinesAsync(CancellationToken cancellationToken = default) =>
            ReadLinesAsync(static _ => { }, cancellationToken);

        public async IAsyncEnumerable<string> ReadLinesAsync(Action<NmeaConnectionChange> connectionChanged, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var line in steps[_attempt++](connectionChanged))
            {
                yield return line;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }
}
