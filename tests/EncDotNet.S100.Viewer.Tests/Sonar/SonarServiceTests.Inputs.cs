using EncDotNet.S100.Addins.Sonar;
using EncDotNet.S100.Core;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.DynamicSources.Sonar.Transport;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Services.Sonar;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>The list of sonars (#2161): what's saved, what can be on together, and several sonars in one swath.</summary>
public sealed partial class SonarServiceTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Network", 4000, "udp:4000")]
    [InlineData("Network", 70000, "udp:10120")]
    [InlineData("Simulator", 4000, null)]
    [InlineData(null, null, null)]
    public void Settings_from_before_the_list_become_inputs(string? input, int? port, string? address)
    {
        var read = SonarConfiguration.From(new SonarSettings { IsOn = true, Input = input, UdpPort = port, TransducerAftOfBowMetres = 7, TransducerDepthMetres = 3 });

        var used = Assert.Single(read.InputsOn);
        Assert.True(read.IsOn);
        Assert.Equal(address ?? string.Empty, used.Address);
        Assert.Equal(address is null ? SonarInputKind.Simulator : SonarInputKind.PingFrames, used.Kind);
        Assert.Equal(address is null ? 1 : 2, read.Inputs.Count);
        Assert.All(read.Inputs, i => Assert.Equal((7, 0, 3), (i.TransducerAftOfBow, i.TransducerStarboard, i.TransducerDepth)));

        // Once only: the next save has the list.
        Assert.Null(read.ToSaved().Input);
        Assert.Equal(read.Inputs, SonarConfiguration.From(read.ToSaved()).Inputs);
    }

    [Fact]
    public void The_simulator_and_recordings_are_never_on_with_anything_else()
    {
        var recording = new SonarInput { Id = "file", Kind = SonarInputKind.Recording, Address = "/a.s1sc" };
        var all = SonarConfiguration.Default
            .WithInput(SonarRig.Sonar("1"))
            .WithInput(SonarRig.Sonar("2"))
            .WithInput(recording);
        Assert.Equal(["1", "2"], On(all));
        Assert.Equal(["file"], On(all.WithInputOn("file", true)));
        Assert.Equal(["simulator"], On(all.WithInputOn("file", true).WithInputOn("simulator", true)));
        Assert.Equal(["2"], On(all.WithInputOn("simulator", true).WithInputOn("2", true)));

        // Edited by hand, or saved by another version.
        var mixed = all.ToSaved();
        mixed.Inputs?.ForEach(static i => i.IsOn = true);
        Assert.Equal(["file"], On(SonarConfiguration.From(mixed)));

        Assert.Equal(4, all.WithoutInput("simulator").Inputs.Count);
        Assert.Equal(["2"], On(all.WithoutInput("1")));

        static IEnumerable<string> On(SonarConfiguration c) => c.InputsOn.Select(i => i.Id);
    }

    [Fact]
    public void An_input_for_one_run_is_not_saved_and_neither_are_the_switches()
    {
        using var rig = new SonarRig(c => c.WithInput(SonarRig.Sonar("1")));
        using (var restarted = new SonarRig())
            Assert.Equal(SonarInputState.Ready, Assert.Single(restarted.Service.Current.Inputs).State);

        rig.State.UseForThisRun(Assert.IsType<SonarInput>(SonarInput.FromStartupValue("nmea:udp:10110", out _)));
        rig.State.Update(c => c.WithInputOn("1", false) with { Draught = 6 });

        Assert.Equal((true, SonarInput.StartupId), (rig.State.Current.IsOn, Assert.Single(rig.State.Current.InputsOn).Id));
        var saved = SonarConfiguration.From(rig.Settings.Sonar);
        Assert.Equal((false, 6, 2, "1"), (saved.IsOn, saved.Draught, saved.Inputs.Count, Assert.Single(saved.InputsOn).Id));
    }

    [Fact]
    public async Task Several_sonars_share_a_swath_and_one_can_fail_or_be_switched_off()
    {
        using var rig = new SonarRig();
        var (bow, keel) = (new Script(), new Script());
        var opened = new List<string>();
        rig.OpenSource = input =>
        {
            opened.Add(input.Id);
            return input.Id switch { "1" => Source(input, bow), "2" => Source(input, keel), _ => null };
        };
        rig.ReportPosition();
        rig.State.Update(c => c.WithInput(SonarRig.Sonar("1")).WithInput(SonarRig.Sonar("2")).WithInput(SonarRig.Sonar("bad") with { Address = "?" }) with { IsOn = true });
        rig.Run(1);
        Assert.Equal(SonarStatus.WaitingForPings, rig.Service.Current.Status);

        rig.ReportPosition();
        bow.Send(Ping(rig.Time.GetUtcNow(), -30));
        keel.Send(Ping(rig.Time.GetUtcNow(), 30));
        await rig.LookUntil(() => rig.Service.Current.Features.Count == 2, Cancel);
        Assert.Equal(SonarStatus.Running, rig.Service.Current.Status);
        Assert.Equal(["sonar.fan.1", "sonar.fan.2"], rig.Service.Current.Features.Select(f => f.Id).Order());
        Assert.Equal(
            [SonarInputState.Off, SonarInputState.Receiving, SonarInputState.Receiving, SonarInputState.Failed],
            rig.Service.Current.Inputs.Select(i => i.State));
        Assert.NotNull(rig.Service.Current.Inputs[3].Error);
        var (port, starboard) = (At(-30), At(30));
        Assert.NotNull(rig.Service.ReadAt(port));
        Assert.NotNull(rig.Service.ReadAt(starboard));

        // A new name changes nothing that was seen.
        rig.State.Update(c => c.WithInput(c.Inputs[1] with { Name = "Bow" }));
        rig.Run(1);
        Assert.NotNull(rig.Service.ReadAt(port));
        Assert.Equal("Bow", rig.Service.Current.Inputs[1].Input.DisplayName);

        // One sonar's soundings can't be taken out, so the swath starts again; the other stays connected.
        rig.State.Update(c => c.WithInputOn("2", false));
        rig.Run(1);
        Assert.Null(rig.Service.ReadAt(port));
        Assert.Equal(["1", "2", "bad"], opened);
        rig.ReportPosition();
        bow.Send(Ping(rig.Time.GetUtcNow(), -30));
        keel.Send(Ping(rig.Time.GetUtcNow(), 30));
        await rig.LookUntil(() => rig.Service.ReadAt(port) is not null, Cancel);
        Assert.Null(rig.Service.ReadAt(starboard));

        // Quiet for too long: its sector goes and what it saw stays.
        rig.Run(12);
        Assert.Empty(rig.Service.Current.Features);
        Assert.NotNull(rig.Service.ReadAt(port));

        // The bow is 20 m ahead of own ship's position, and the transducer 2 m behind it.
        static DataModel.GeoPosition At(double starboard) =>
            Wgs84Geodesy.GeodesicDestination(Ahead(18 + 60), 90, starboard);
    }

    [Fact]
    public async Task Pings_at_a_time_own_ship_has_no_position_for_are_told_from_silence()
    {
        using var rig = new SonarRig();
        var transport = new Script();
        rig.OpenSource = input => Source(input, transport);
        rig.ReportPosition();
        rig.State.Update(c => c.WithInput(SonarRig.Sonar("1")) with { IsOn = true });

        // An hour fast.
        transport.Send(Ping(rig.Time.GetUtcNow().AddHours(1)));
        await rig.LookUntil(() => rig.Service.Current.Status == SonarStatus.NotPlaced, Cancel);

        rig.State.Update(c => c.WithInput(c.Inputs[1] with { ClockCorrection = -3600 }));
        rig.Run(1);
        rig.ReportPosition();
        transport.Send(Ping(rig.Time.GetUtcNow().AddHours(1)));
        await rig.LookUntil(() => rig.Service.Current.Status == SonarStatus.Running, Cancel);
    }

    [Fact]
    public async Task A_recording_plays_where_and_with_the_water_level_it_was_recorded()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".s1sc");
        try
        {
            // A week ago, a mile north, when the water was 5 m above datum rather than 2 m.
            var then = SonarRig.T0.AddDays(-7);
            var there = Ahead(1852);
            using (var writer = new SonarCaptureWriter(File.Create(path)))
            {
                for (var i = 0; i < 5; i++)
                {
                    writer.WritePosition(then.AddSeconds(i), there);
                    writer.WriteHeading(then.AddSeconds(i), Angle.Zero);
                    writer.Write(Ping(then.AddSeconds(i)));
                }
            }

            using var rig = new SonarRig { IsOwnShipOn = false };
            var recording = new SonarInput { Id = "file", Kind = SonarInputKind.Recording, Address = path, IsOn = true, TransducerAftOfBow = 20 };
            rig.State.Update(c => c.WithInput(recording) with { IsOn = true });
            var seen = Wgs84Geodesy.GeodesicDestination(there, 0, 60);
            await rig.LookUntil(() => rig.Service.ReadAt(seen)?.TrustedDepth is not null, Cancel);

            var reading = rig.Service.ReadAt(seen);
            Assert.Equal((DynamicSourceKind.Replayed, SonarStatus.Running), (rig.Service.SourceKind, rig.Service.Current.Status));
            Assert.Equal(25, reading?.AdjustedChartedDepth?.TotalMetres ?? 0, 3);
            Assert.InRange(reading?.Age.TotalSeconds ?? -1, 0, 10);
            Assert.Null(rig.Service.Current.Report);

            await rig.LookUntil(() => rig.Service.Current.Status == SonarStatus.Finished, Cancel);
            Assert.NotNull(rig.Service.ReadAt(seen));
            Assert.Empty(rig.Service.Current.Features);

            // Live soundings never join recorded ones.
            rig.State.Update(c => c.WithInput(SonarRig.Sonar("1")));
            rig.Run(1);
            Assert.Null(rig.Service.ReadAt(seen));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_recording_that_is_gone_has_failed()
    {
        using var rig = new SonarRig(c => c.WithInput(new SonarInput { Id = "file", Kind = SonarInputKind.Recording, Address = "/not/there.s1sc", IsOn = true }) with { IsOn = true });

        await rig.LookUntil(() => rig.Service.Current.Status == SonarStatus.InputFailed, Cancel);

        Assert.Contains("there.s1sc", SonarText.Status(rig.Service.Current), StringComparison.Ordinal);
    }

    [Fact]
    public void Addresses_open_the_sources_they_name()
    {
        using var rig = new SonarRig();
        using var folder = new SonarAddinFolder(rig);
        var addins = folder.Open(new InMemorySecretStore());
        using var hub = new NmeaLineHub();
        ISonarSource? Open(SonarInputKind kind, string address) => SonarServiceCollectionExtensions.Open(
            new SonarInput { Id = "x", Kind = kind, Address = address }, addins, hub, TimeProvider.System, NullLoggerFactory.Instance);

        Assert.IsType<PacketSonarSource>(Open(SonarInputKind.PingFrames, "udp:10120"));
        Assert.IsType<NmeaDepthSonarSource>(Open(SonarInputKind.Nmea, "tcp://boat:10110"));
        Assert.IsType<GrpcSonarSource>(Open(SonarInputKind.Remote, "https://boat:7443"));
        Assert.Null(Open(SonarInputKind.PingFrames, "10120"));
        Assert.Equal("SND3104", Assert.Throws<CodedException>(() => Open(SonarInputKind.Addin, "not.there")).Error.Code.Id);

        // Its depths would be placed where own ship is now.
        Assert.Null(Open(SonarInputKind.Nmea, "/logs/depth.nmea"));
        Assert.Null(Open(SonarInputKind.Nmea, "file:///logs/depth.nmea"));
    }
}
