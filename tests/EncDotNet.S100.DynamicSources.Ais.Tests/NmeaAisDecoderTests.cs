using System.Runtime.CompilerServices;
using EncDotNet.S100.Nmea;

namespace EncDotNet.S100.DynamicSources.Ais.Tests;

public sealed class NmeaAisDecoderTests
{
    private static readonly DateTimeOffset T0 = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("udp:10110", DynamicSourceKind.Live)]
    [InlineData("tcp://localhost:10110", DynamicSourceKind.Live)]
    [InlineData("file:///tmp/recorded.nmea", DynamicSourceKind.Replayed)]
    public void A_recording_is_replayed_and_a_receiver_live(string input, DynamicSourceKind expected)
    {
        var lines = NmeaInput.Parse(input);

        Assert.NotNull(lines);
        Assert.Equal(expected, new NmeaAisMessageSource(lines).Metadata.Kind);
    }

    [Fact]
    public void Decodes_class_a_position_report_type_1()
    {
        // Standard ITU-R M.1371-5 / gpsd sample Type 1 sentence:
        // MMSI 366053209, NavStatus RestrictedManoeuvrability (3), lon -122.345833, lat 37.802128.
        const string line = "!AIVDM,1,1,,B,15M67FC000G?ufbE`FepT@3n00Sa,0*5C";
        var decoder = new NmeaAisDecoder();

        Assert.True(decoder.TryFeedLine(line, T0, out var msg));
        var report = Assert.IsType<AisPositionReport>(msg);
        Assert.Equal(366053209u, report.Mmsi);
        Assert.Equal(AisNavigationStatus.RestrictedManoeuvrability, report.NavigationStatus);
        Assert.InRange(report.Latitude, 37.7, 37.9);
        Assert.InRange(report.Longitude, -122.5, -122.2);
    }

    [Fact]
    public void Reassembles_multi_fragment_class_a_static_voyage_type_5()
    {
        var (frag1, frag2) = EncodeType5TwoFragments(
            mmsi: 351759000,
            imo: 9168831,
            callSign: "3FOF8",
            name: "EVER DIADEM",
            shipType: AisShipType.Cargo,
            toBow: 225,
            toStern: 69,
            toPort: 16,
            toStarboard: 16,
            draughtTenths: 122,
            destination: "SEATTLE");
        var decoder = new NmeaAisDecoder();

        Assert.False(decoder.TryFeedLine(frag1, T0, out _));
        Assert.True(decoder.TryFeedLine(frag2, T0, out var msg));

        var staticData = Assert.IsType<AisStaticVoyageData>(msg);
        Assert.Equal(351759000u, staticData.Mmsi);
        Assert.Equal(9168831u, staticData.ImoNumber);
        Assert.Equal("3FOF8", staticData.CallSign);
        Assert.Equal("EVER DIADEM", staticData.VesselName);
        Assert.Equal(AisShipType.Cargo, staticData.ShipType);
        Assert.Equal(AisShipTypeClass.Cargo, staticData.ShipTypeClass);
        Assert.NotNull(staticData.Dimensions);
        Assert.Equal(294, staticData.Dimensions!.LengthMetres);
        Assert.Equal(32, staticData.Dimensions.BeamMetres);
        Assert.Equal(12.2, staticData.DraughtMetres);
        Assert.Equal("SEATTLE", staticData.Destination);
    }

    [Fact]
    public void Decodes_class_b_position_report_type_18()
    {
        const string line = "!AIVDM,1,1,,B,B69>7mh0?J<:>05B0`0e;wq2QP06,0*53";
        var decoder = new NmeaAisDecoder();

        Assert.True(decoder.TryFeedLine(line, T0, out var msg));
        var report = Assert.IsType<AisPositionReport>(msg);
        Assert.Equal(412321751u, report.Mmsi);
        Assert.Null(report.NavigationStatus);
    }

    [Fact]
    public async Task NmeaAisMessageSource_streams_decoded_reports_from_line_source()
    {
        var lines = new InMemoryLineSource(
        [
            "!AIVDM,1,1,,B,15M67FC000G?ufbE`FepT@3n00Sa,0*5C",
        ]);
        var source = new NmeaAisMessageSource(lines);
        var received = new TaskCompletionSource<AisPositionReport>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sub = source.Subscribe(new AisSubscriptionRequest());
        sub.PositionReportReceived += (_, report) => received.TrySetResult(report);
        sub.Start();

        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(366053209u, result.Mmsi);
    }

    [Fact]
    public async Task NmeaAisMessageSource_delivers_every_report_from_a_synchronous_line_source()
    {
        // A line source that never yields drains on the pump's first run. Before
        // Subscribe returned the subscription idle, it could drain before the
        // handler below was attached and every report was lost.
        const int count = 200;
        var lines = new SynchronousLineSource(Enumerable.Repeat("!AIVDM,1,1,,B,15M67FC000G?ufbE`FepT@3n00Sa,0*5C", count).ToList());
        var source = new NmeaAisMessageSource(lines);
        var received = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var sub = source.Subscribe(new AisSubscriptionRequest());

        // Give a pump started by Subscribe every chance to run first.
        await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        Assert.Equal(0, lines.Opened);

        sub.PositionReportReceived += (_, _) => Interlocked.Increment(ref received);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == AisConnectionState.Stopped)
            {
                stopped.TrySetResult();
            }
        };
        sub.Start();

        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(count, Volatile.Read(ref received));
        Assert.Equal(1, lines.Opened);
    }

    [Fact]
    public async Task NmeaAisSubscription_start_is_idempotent_and_refused_after_dispose()
    {
        var lines = new SynchronousLineSource(["!AIVDM,1,1,,B,15M67FC000G?ufbE`FepT@3n00Sa,0*5C"]);
        var sub = new NmeaAisMessageSource(lines).Subscribe(new AisSubscriptionRequest());
        var received = 0;
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sub.PositionReportReceived += (_, _) => Interlocked.Increment(ref received);
        sub.ConnectionStatusChanged += (_, _) =>
        {
            if (sub.ConnectionStatus.State == AisConnectionState.Stopped)
            {
                stopped.TrySetResult();
            }
        };

        sub.Start();
        sub.Start();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await sub.DisposeAsync();

        Assert.Equal(1, lines.Opened);
        Assert.Equal(1, Volatile.Read(ref received));
        Assert.Throws<ObjectDisposedException>(sub.Start);
    }

    [Fact]
    public async Task NmeaAisSubscription_disposed_without_start_never_opens_the_line_source()
    {
        var lines = new SynchronousLineSource(["!AIVDM,1,1,,B,15M67FC000G?ufbE`FepT@3n00Sa,0*5C"]);
        var sub = new NmeaAisMessageSource(lines).Subscribe(new AisSubscriptionRequest());

        await sub.DisposeAsync();

        Assert.Equal(0, lines.Opened);
        Assert.Equal(AisConnectionState.Connecting, sub.ConnectionStatus.State);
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

    private sealed class InMemoryLineSource(IReadOnlyList<string> lines) : INmeaLineSource
    {
        public string Description => "in-memory";

        public bool IsLive => true;

        public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var line in lines)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return line;
                await Task.Yield();
            }
        }
    }

    private static (string Frag1, string Frag2) EncodeType5TwoFragments(
        uint mmsi,
        uint imo,
        string callSign,
        string name,
        AisShipType shipType,
        int toBow,
        int toStern,
        int toPort,
        int toStarboard,
        int draughtTenths,
        string destination)
    {
        var bits = new bool[426]; // 424 bits + 2 fill bits = 71 six-bit chars
        WriteUInt(bits, 0, 6, 5);
        WriteUInt(bits, 8, 30, mmsi);
        WriteUInt(bits, 40, 30, imo);
        WriteSixBitString(bits, 70, 42, callSign);
        WriteSixBitString(bits, 112, 120, name);
        WriteUInt(bits, 232, 8, (uint)shipType);
        WriteUInt(bits, 240, 9, (uint)toBow);
        WriteUInt(bits, 249, 9, (uint)toStern);
        WriteUInt(bits, 258, 6, (uint)toPort);
        WriteUInt(bits, 264, 6, (uint)toStarboard);
        WriteUInt(bits, 294, 8, (uint)draughtTenths);
        WriteSixBitString(bits, 302, 120, destination);

        var chars = new char[71];
        for (var i = 0; i < 71; i++)
        {
            var v = 0;
            for (var b = 0; b < 6; b++)
            {
                v = (v << 1) | (bits[i * 6 + b] ? 1 : 0);
            }

            chars[i] = (char)(v < 40 ? v + 48 : v + 56);
        }

        var full = new string(chars);
        var p1 = full[..60];
        var p2 = full[60..];
        return (WrapNmea($"AIVDM,2,1,3,B,{p1},0"), WrapNmea($"AIVDM,2,2,3,B,{p2},2"));
    }

    private static void WriteUInt(bool[] bits, int start, int length, uint value)
    {
        for (var i = 0; i < length; i++)
        {
            bits[start + length - 1 - i] = ((value >> i) & 1) != 0;
        }
    }

    private static void WriteSixBitString(bool[] bits, int start, int bitLength, string text)
    {
        var count = bitLength / 6;
        for (var i = 0; i < count; i++)
        {
            var ch = i < text.Length ? text[i] : '@';
            var code = ch >= 64 ? ch - 64 : ch;
            WriteUInt(bits, start + i * 6, 6, (uint)(code & 0x3F));
        }
    }

    private static string WrapNmea(string body)
    {
        var cs = 0;
        foreach (var ch in body)
        {
            cs ^= ch;
        }

        return $"!{body}*{cs:X2}";
    }
}
