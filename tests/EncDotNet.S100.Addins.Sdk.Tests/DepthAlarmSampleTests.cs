using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Sdk.Testing;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>
/// Runs the depth alarm sample as the host does, against fake host services, as
/// an add-in author would test their own.
/// </summary>
public sealed class DepthAlarmSampleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<AddinTestHost> StartAsync(FakeHostServices services) =>
        AddinTestHost.StartProcessAsync(
            "dotnet",
            [ConformanceTests.FindSample("EncDotNet.S100.Addins.DepthAlarm.Sample")],
            hostServices: services,
            cancellationToken: Ct);

    [Fact]
    public async Task The_sample_conforms_and_raises_an_alarm_in_shallow_water()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.OwnShip.SetVessel(draughtMetres: 3);
        services.Environment.SetChartedDepth(4);
        services.OwnShip.SetFix(50.8, -1.1);
        await using var host = await StartAsync(services);

        (await AlertsProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct)).ThrowIfFailed();
        await using var stream = await host.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);
        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Raised.Count > 0));

        var alarm = Assert.Single(events.SelectMany(e => e.Raised));
        Assert.Equal("depth.here", alarm.Id);
        Assert.Equal(AlertSeverity.Alarm, alarm.Severity);
        Assert.Contains("4.0 m", alarm.Text, StringComparison.Ordinal);
        Assert.Contains("5.0 m", alarm.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sample_warns_of_a_shoal_ahead_and_clears_it_when_it_has_gone()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.OwnShip.SetVessel(draughtMetres: 3);
        // A shoal north of 50.81°.
        services.Environment.SetDepths((point, _) => FakeHostEnvironment.ChartedDepth(point, point.Latitude > 50.81 ? 3.5 : 20));
        services.OwnShip.SetFix(50.8, -1.1, courseDegrees: 0, speedKnots: 10);
        await using var host = await StartAsync(services);
        await using var stream = await host.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);

        var raised = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Raised.Count > 0));
        var warning = Assert.Single(raised.SelectMany(e => e.Raised));
        Assert.Equal("depth.ahead", warning.Id);
        Assert.Equal(AlertSeverity.Warning, warning.Severity);
        Assert.True(warning.Latitude > 50.81);

        services.OwnShip.SetFix(50.8, -1.1, courseDegrees: 180, speedKnots: 10);
        var cleared = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Cleared.Count > 0));
        Assert.Equal(["depth.ahead"], cleared.SelectMany(e => e.Cleared));
    }

    [Fact]
    public async Task The_sample_reports_an_error_when_the_depths_aren_t_granted()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.SetStatus(AddinHostServices.EnvironmentV1, HostServiceStatus.NotGranted);
        await using var host = await StartAsync(services);
        await using var stream = await host.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == AlertsStreamState.Error));

        Assert.Equal("host.environment.v1 isn't granted.", events.Last().Status?.Message);
        Assert.Equal(0, services.Environment.Calls);
    }

    [Fact]
    public async Task Without_a_host_the_sample_says_so()
    {
        await using var host = await AddinTestHost.StartProcessAsync(
            "dotnet",
            [ConformanceTests.FindSample("EncDotNet.S100.Addins.DepthAlarm.Sample")],
            cancellationToken: Ct);
        await using var stream = await host.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == AlertsStreamState.Error));

        Assert.Equal("host.ownship.v1 needs a host.", events.Last().Status?.Message);
    }
}
