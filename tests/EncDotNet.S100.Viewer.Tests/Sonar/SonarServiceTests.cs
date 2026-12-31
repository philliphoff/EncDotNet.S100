using System.Runtime.CompilerServices;
using System.Text.Json;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tests.Notifications;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>The forward-looking sonar in SoundCharts (#2139): its settings, looks, readings and alerts.</summary>
public sealed partial class SonarServiceTests
{
    private static GeoPosition Ahead(double metres) => Wgs84Geodesy.GeodesicDestination(SonarRig.Start, 0, metres);

    [Fact]
    public void Settings_survive_a_restart()
    {
        var settings = new ViewerSettings { IsReadOnly = true };
        new SonarState(settings).Update(c => c with
        {
            IsOn = true,
            Inputs =
            [
                SonarInput.Simulator with { IsOn = false, TransducerDepth = 1 },
                SonarRig.Sonar("4000") with { Name = "Bow", TransducerAftOfBow = 7, TransducerStarboard = -1.5, TransducerDepth = 3, ClockCorrection = -0.5 },
                new SonarInput { Id = "keel", Kind = SonarInputKind.Nmea, Address = "tcp://boat:10110" },
            ],
            Swath = SonarSwathMode.Difference,
            Opacity = 0.5,
            FadeMinutes = 0,
            Vertical = SonarVerticalReductionMode.ReduceToChartDatum,
            Draught = 8.5,
            RequiredUkc = 0,
        });
        var expected = new SonarState(settings).Current;

        var saved = JsonSerializer.Deserialize<ViewerSettings>(JsonSerializer.Serialize(settings));

        Assert.NotNull(saved?.Sonar);
        var read = SonarConfiguration.From(saved.Sonar);
        Assert.Equal(expected.Inputs, read.Inputs);
        Assert.Equal(expected, read with { Inputs = expected.Inputs });
        Assert.Equal((3, "Bow"), (read.Inputs.Count, Assert.Single(read.InputsOn).DisplayName));
        Assert.Equal(SonarSwathMode.Difference, expected.Swath);
    }

    [Fact]
    public void Saved_values_out_of_range_become_the_defaults()
    {
        var read = SonarConfiguration.From(new SonarSettings
        {
            Inputs =
            [
                new SonarInputSettings { Id = "simulator", Kind = "Simulator", IsOn = true, TransducerAftOfBowMetres = 900, TransducerStarboardMetres = -51, TransducerDepthMetres = -1 },
                new SonarInputSettings { Id = "other", Kind = "7" },
                new SonarInputSettings { Kind = "Nmea", Address = "udp:1" },
                new SonarInputSettings { Id = "second", Kind = "Simulator" },
            ],
            Swath = "Contours",
            Opacity = 0,
            FadeMinutes = -1,
            DraughtMetres = double.NaN,
            RequiredUkcMetres = 400,
        });

        Assert.Equal(SonarConfiguration.Default.Inputs, read.Inputs);
        Assert.Equal(SonarConfiguration.Default, read with { Inputs = SonarConfiguration.Default.Inputs });
    }

    [Fact]
    public void A_simulated_swath_starts_again_when_the_charts_change()
    {
        using var rig = SonarRig.Running();
        var seenBefore = Ahead(100);
        Assert.NotNull(rig.Service.ReadAt(seenBefore));

        // Far enough away that new pings don't cover the old place.
        rig.ReportPosition(Ahead(5000));
        rig.Run(1);
        Assert.NotNull(rig.Service.ReadAt(seenBefore));

        rig.Charts = new RouteCheckSources { Depth = rig.Charts.Depth, WaterLevel = rig.Charts.WaterLevel };
        rig.Run(1);

        Assert.Null(rig.Service.ReadAt(seenBefore));
        Assert.NotNull(rig.Service.ReadAt(Ahead(5100)));
    }

    [Fact]
    public void Off_until_switched_on_and_forgets_the_swath_when_switched_off()
    {
        using var rig = new SonarRig();
        rig.ReportPosition();
        rig.Run(5);
        Assert.Equal(SonarStatus.Off, rig.Service.Current.Status);
        Assert.Empty(rig.Service.Coverage.ActiveTileKeys);

        rig.State.Update(c => c with { IsOn = true });
        rig.Run(5);
        Assert.Equal(SonarStatus.Running, rig.Service.Current.Status);
        Assert.NotEmpty(rig.Service.Coverage.ActiveTileKeys);

        rig.State.Update(c => c with { IsOn = false });
        rig.Run(1);
        Assert.False(rig.Service.Current.IsOn);
        Assert.Null(rig.Service.Current.Report);
        Assert.Empty(rig.Service.Coverage.ActiveTileKeys);
        Assert.Null(rig.Service.ReadAt(Ahead(80)));
    }

    [Fact]
    public void Says_why_it_is_waiting()
    {
        using var rig = new SonarRig(c => c with { IsOn = true });
        rig.Run(1);
        Assert.Equal(SonarStatus.NoPosition, rig.Service.Current.Status);

        rig.ReportPosition();
        rig.IsOwnShipOn = false;
        rig.Run(1);
        Assert.Equal(SonarStatus.OwnShipOff, rig.Service.Current.Status);

        rig.IsOwnShipOn = true;
        rig.ReportPosition(isStale: true);
        rig.Run(1);
        Assert.Equal(SonarStatus.NoPosition, rig.Service.Current.Status);
        Assert.Null(rig.Service.Current.Report);

        rig.ReportPosition();
        rig.Charted = null;
        rig.Run(1);
        Assert.Equal(SonarStatus.NoCharts, rig.Service.Current.Status);

        rig.Charted = new ChartedDepth(20, ChartedDepthKind.Bathymetry, VerticalDatum: SonarRig.Mllw);
        rig.Run(1);
        Assert.Equal(SonarStatus.Running, rig.Service.Current.Status);
    }

    [Fact]
    public void Reading_has_the_water_level_and_agrees_with_the_chart()
    {
        using var rig = SonarRig.Running();

        var reading = rig.Service.ReadAt(Ahead(80));

        Assert.NotNull(reading);
        Assert.Equal(DynamicCoverageVerticalReferenceKind.InstantaneousWaterline, reading.Sample.VerticalReference);
        Assert.InRange(reading.TrustedDepth?.TotalMetres ?? 0, 21, 23);
        Assert.Equal(20, reading.Charted?.DepthMeters);
        Assert.Equal(22, reading.AdjustedChartedDepth?.TotalMetres ?? 0, 3);
        Assert.InRange(reading.Difference?.TotalMetres ?? 99, -0.9, 0.9);
        Assert.Empty(rig.Service.Current.Report?.Findings ?? []);
    }

    [Fact]
    public void Reduced_to_the_chart_datum_reads_on_that_datum()
    {
        using var rig = SonarRig.Running(c => c with { Vertical = SonarVerticalReductionMode.ReduceToChartDatum });

        Assert.Equal(DynamicCoverageVerticalReferenceKind.VerticalDatum, rig.Service.Current.VerticalReference);
        Assert.Equal(SonarRig.Mllw, rig.Service.Current.VerticalDatum);
        Assert.InRange(rig.Service.ReadAt(Ahead(80))?.TrustedDepth?.TotalMetres ?? 0, 19, 21);
    }

    [Fact]
    public void Simulated_shoal_is_found_where_the_reading_says_it_is()
    {
        using var rig = SonarRig.Running();

        Assert.True(rig.Service.AddSimulatedShoal());
        rig.Run(5);

        var findings = rig.Service.Current.Report?.Findings ?? [];
        Assert.Contains(findings, f => f.Kind == LookAheadFindingKind.ChartDiscrepancy);
        var breach = Assert.Single(findings, f => f.Kind == LookAheadFindingKind.UkcBreach);
        var reading = rig.Service.ReadAt(breach.Position);
        Assert.Equal(breach.ObservedDepth, reading?.TrustedDepth);
        Assert.Equal(breach.Difference, reading?.Difference);
        Assert.Equal(1, rig.Service.Current.SimulatedShoals);

        rig.Service.ClearSimulatedShoals();
        rig.Run(5);
        Assert.Equal(0, rig.Service.Current.SimulatedShoals);
        Assert.Empty(rig.Service.Current.Report?.Findings ?? []);
    }

    [Fact]
    public void Moving_the_transducer_starts_a_new_swath_and_changing_colours_does_not()
    {
        using var rig = SonarRig.Running();
        var resets = 0;
        rig.Service.Coverage.Changed += (_, e) => resets += e.Kind == DynamicSourceChangeKind.Reset ? 1 : 0;
        Assert.NotNull(rig.Service.ReadAt(Ahead(80))?.TrustedDepth);

        rig.State.Update(c => c with { Opacity = 0.4, Draught = 5 });
        rig.Run(1);
        Assert.Equal(0, resets);
        Assert.NotNull(rig.Service.ReadAt(Ahead(80))?.TrustedDepth);

        rig.State.Update(c => c.WithInput(c.Inputs[0] with { TransducerDepth = 4 }));
        rig.Time.Advance(TimeSpan.Zero);
        Assert.NotEqual(0, resets);
        Assert.Null(rig.Service.ReadAt(Ahead(80))?.TrustedDepth);
    }

    [Fact]
    public void Difference_map_reads_the_chart_on_the_sonars_reference()
    {
        using var rig = SonarRig.Running();
        Assert.Null(rig.Service.Coverage.ReferenceAt(Ahead(80)));

        rig.State.Update(c => c with { Swath = SonarSwathMode.Difference });
        rig.Run(1);

        Assert.Equal(22f, rig.Service.Coverage.ReferenceAt(Ahead(80)) ?? 0, 3);
        var tile = rig.Service.Coverage.GetTileSnapshot(rig.Service.Coverage.ActiveTileKeys[0]);
        Assert.NotNull(tile);
    }

    [Fact]
    public async Task Network_sonar_waits_then_runs_on_its_pings()
    {
        using var rig = new SonarRig();
        var transport = new Script();
        rig.OpenSource = input => Source(input, transport);
        rig.ReportPosition();
        rig.State.Update(c => c.WithInput(SonarRig.Sonar("1")) with { IsOn = true });
        rig.Run(1);
        Assert.Equal(SonarStatus.WaitingForPings, rig.Service.Current.Status);
        Assert.Equal(DynamicSourceKind.Live, rig.Service.SourceKind);

        rig.ReportPosition();
        transport.Send(Ping(rig.Time.GetUtcNow()));

        // The ping is placed on another thread, which draws it in the swath and
        // then records it as the last ping; wait for a look that sees both, not
        // only the swath.
        await rig.LookUntil(
            () => rig.Service.Current.Status == SonarStatus.Running && rig.Service.Coverage.ActiveTileKeys.Count > 0,
            TestContext.Current.CancellationToken);

        rig.Time.Advance(SonarService.PingTimeout + TimeSpan.FromSeconds(1));
        rig.Run(1);
        Assert.Equal(SonarStatus.WaitingForPings, rig.Service.Current.Status);
    }

    [Fact]
    public void Alerts_once_for_a_place_follows_it_and_goes_when_it_has_gone()
    {
        using var rig = SonarRig.Running();
        var notifications = new NotificationService(new ImmediateUiDispatcher(), rig.Time, new RecordingUrls());
        var announced = new List<string>();
        notifications.Announced += (_, text) => announced.Add(text);
        GeoPosition? centred = null;
        using var alerts = new SonarAlertService(rig.Service, notifications, rig.MarinerSettings, p => centred = p, static a => a(), rig.Time);

        rig.Service.AddSimulatedShoal();
        rig.Run(5);

        Assert.Equal(2, notifications.Active.Count);
        Assert.Equal(2, announced.Count);
        var breach = Assert.Single(notifications.Active, n => n.Title == "Sonar: too little water ahead");
        Assert.StartsWith("Simulated. Bearing ", breach.Message, StringComparison.Ordinal);
        Assert.Contains("Under-keel clearance", breach.Message, StringComparison.Ordinal);
        Assert.Contains("Charted 20.0 m on Mean Lower Low Water", breach.Message, StringComparison.Ordinal);

        Assert.Single(breach.Actions).Command.Execute(null);
        Assert.NotNull(centred);
        Assert.InRange(Wgs84Geodesy.GeodesicDistanceMetres(Ahead(20 + SonarService.SimulatedShoalDistance), centred.Value), 0, 40);

        rig.Run(20);
        Assert.Equal(2, announced.Count);

        rig.Service.ClearSimulatedShoals();
        rig.Run(3);
        Assert.Equal(2, notifications.Active.Count);
        rig.Run(12);
        Assert.Empty(notifications.Active);
    }

    [Fact]
    public void Dismissed_alert_stays_away_for_the_same_place()
    {
        using var rig = SonarRig.Running();
        var notifications = new NotificationService(new ImmediateUiDispatcher(), rig.Time, new RecordingUrls());
        using var alerts = new SonarAlertService(rig.Service, notifications, rig.MarinerSettings, static _ => { }, static a => a(), rig.Time);
        rig.Service.AddSimulatedShoal();
        rig.Run(5);

        notifications.DismissAll();
        rig.Run(20);
        Assert.Empty(notifications.Active);

        // Another shoal, farther on.
        rig.ReportPosition(Ahead(400));
        rig.Run(15);
        rig.Service.AddSimulatedShoal();
        rig.Run(5);
        Assert.NotEmpty(notifications.Active);
    }

    [Fact]
    public void Alerts_close_when_the_sonar_is_switched_off()
    {
        using var rig = SonarRig.Running();
        var notifications = new NotificationService(new ImmediateUiDispatcher(), rig.Time, new RecordingUrls());
        using var alerts = new SonarAlertService(rig.Service, notifications, rig.MarinerSettings, static _ => { }, static a => a(), rig.Time);
        rig.Service.AddSimulatedShoal();
        rig.Run(5);
        Assert.NotEmpty(notifications.Active);

        rig.State.Update(c => c with { IsOn = false });
        rig.Run(1);

        Assert.Empty(notifications.Active);
    }

    private static PacketSonarSource Source(SonarInput input, ISonarPingTransport transport) => new(
        new SonarSourceMetadata { Id = input.Id, DisplayName = input.DisplayName, Kind = DynamicSourceKind.Live },
        transport,
        static () => new SonarPingFrame(),
        TimeProvider.System);

    private static SonarPacket Ping(DateTimeOffset at, double starboard = 0) =>
        new(SonarPingFrame.Encode(new DecodedSonarPing(at, 150, 90, [new(60, starboard, 9), new(60, starboard + 4, 9)])), at);

    private sealed class Script : ISonarPingTransport
    {
        private readonly System.Threading.Channels.Channel<SonarPacket> _packets = System.Threading.Channels.Channel.CreateUnbounded<SonarPacket>();

        public string Description => "script";

        public bool IsLive => true;

        public void Send(SonarPacket packet) => _packets.Writer.TryWrite(packet);

        public async IAsyncEnumerable<SonarPacket> ReadPacketsAsync(Action? opened = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            opened?.Invoke();
            await foreach (var packet in _packets.Reader.ReadAllAsync(cancellationToken))
                yield return packet;
        }
    }
}
