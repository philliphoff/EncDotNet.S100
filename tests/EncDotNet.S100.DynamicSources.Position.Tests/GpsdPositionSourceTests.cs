using System.Text;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.DynamicSources.Position.Tests;

public sealed class GpsdPositionSourceTests
{
    [Fact]
    public void GpsdJsonParser_ParsesTpvSkyAndAtt()
    {
        var tpvLine = """{"class":"TPV","mode":3,"status":2,"time":"2026-12-15T12:00:01.000Z","lat":50.8,"lon":-1.3,"altMSL":14.2,"track":125.5,"speed":6.0,"epx":1.5,"epy":2.0,"epv":3.5,"magvar":-1.1}""";
        Assert.True(GpsdJsonParser.TryParseLine(tpvLine, out var tpv, out var sky, out var att));
        Assert.NotNull(tpv);
        Assert.Null(sky);
        Assert.Null(att);
        Assert.True(tpv.HasFix);
        Assert.Equal(50.8, tpv.Latitude!.Value, 6);
        Assert.Equal(-1.3, tpv.Longitude!.Value, 6);
        Assert.Equal(PositionFixQuality.Differential, tpv.Quality);
        Assert.Equal(125.5, tpv.CourseOverGround!.Value.TotalDegrees, 4);
        Assert.Equal(6.0, tpv.SpeedOverGround!.Value.TotalMetresPerSecond, 4);
        Assert.Equal(14.2, tpv.Altitude!.Value.TotalMetres, 4);
        Assert.Equal(2.5, tpv.HorizontalAccuracy!.Value.TotalMetres, 4);
        Assert.Equal(3.5, tpv.VerticalAccuracy!.Value.TotalMetres, 4);
        Assert.Equal(-1.1, tpv.MagneticVariation!.Value.TotalDegrees, 4);

        var skyLine = """{"class":"SKY","hdop":0.95,"satellites":[{"PRN":1,"used":true},{"PRN":2,"used":false},{"PRN":3,"used":true}]}""";
        Assert.True(GpsdJsonParser.TryParseLine(skyLine, out tpv, out sky, out att));
        Assert.NotNull(sky);
        Assert.Equal(0.95, sky.Hdop!.Value, 6);
        Assert.Equal(2, sky.SatellitesInUse);

        var attLine = """{"class":"ATT","time":"2026-12-15T12:00:01.000Z","heading":122.0}""";
        Assert.True(GpsdJsonParser.TryParseLine(attLine, out tpv, out sky, out att));
        Assert.NotNull(att);
        Assert.Equal(122.0, att.Heading!.Value.TotalDegrees, 4);
    }

    [Fact]
    public async Task GpsdPositionSource_SendsWatchCommandMergesSkyAndAttAndHandlesNoFix()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var payload = string.Join(
            '\n',
            """{"class":"VERSION","release":"3.25"}""",
            """{"class":"TPV","mode":1}""",
            """{"class":"SKY","hdop":1.1,"uSat":8}""",
            """{"class":"ATT","heading":241.5}""",
            """{"class":"TPV","mode":3,"status":3,"time":"2026-12-15T12:00:02.000Z","lat":50.81,"lon":-1.29,"track":240.0,"speed":5.0,"eph":0.05}""") + "\n";

        var sentBuffer = new MemoryStream();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new DuplexMemoryStream(Encoding.UTF8.GetBytes(payload), sentBuffer);
        var openCount = 0;

        var source = new GpsdPositionSource(
            async openCt =>
            {
                await gate.Task.WaitAsync(openCt).ConfigureAwait(false);
                if (Interlocked.Increment(ref openCount) == 1)
                {
                    return stream;
                }

                await Task.Delay(Timeout.InfiniteTimeSpan, openCt).ConfigureAwait(false);
                throw new OperationCanceledException();
            },
            "gpsd test",
            timeProvider: clock);

        var sawNoFix = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotFix = new TaskCompletionSource<PositionFix>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sub = source.Subscribe(PositionSubscriptionRequest.Default);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == PositionConnectionState.NoFix)
            {
                sawNoFix.TrySetResult();
            }
        };
        sub.FixReceived += (_, f) => gotFix.TrySetResult(f);
        sub.Start();

        gate.TrySetResult();
        await sawNoFix.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        var fix = await gotFix.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.Contains("?WATCH={\"enable\":true,\"json\":true}", Encoding.ASCII.GetString(sentBuffer.ToArray()));
        Assert.Equal(50.81, fix.Latitude, 5);
        Assert.Equal(-1.29, fix.Longitude, 5);
        Assert.Equal(PositionFixQuality.RtkFixed, fix.Quality);
        Assert.Equal(0.05, fix.HorizontalAccuracy!.Value.TotalMetres, 4);
        Assert.Equal(1.1, fix.Hdop!.Value, 4);
        Assert.Equal(8, fix.SatellitesInUse);
        Assert.Equal(241.5, fix.Heading!.Value.TotalDegrees, 4);
    }

    private sealed class DuplexMemoryStream(byte[] readBytes, MemoryStream writeTarget) : Stream
    {
        private readonly MemoryStream _read = new(readBytes, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => writeTarget.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _read.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _read.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => writeTarget.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            writeTarget.Write(buffer.Span);
            return ValueTask.CompletedTask;
        }
    }
}
