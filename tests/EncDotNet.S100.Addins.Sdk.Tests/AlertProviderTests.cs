using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Sdk.Alerts;
using EncDotNet.S100.Addins.Sdk.Streaming;
using EncDotNet.S100.Addins.Sdk.Testing;
using Alert = EncDotNet.S100.Addins.Sdk.Alerts.Alert;
using AlertSeverity = EncDotNet.S100.Addins.Sdk.Alerts.AlertSeverity;
using ProtocolSeverity = EncDotNet.S100.Addins.Protocol.Alerts.V1.AlertSeverity;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AlertProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_provider_conforms()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAlertProvider<ScriptedAlertProvider>(), cancellationToken: Ct);

        var report = await AlertsProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct);

        report.ThrowIfFailed();
        Assert.Equal(5, report.Checks.Count);
    }

    [Fact]
    public async Task Registering_a_provider_registers_its_capability()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAlertProvider<ScriptedAlertProvider>(), cancellationToken: Ct);

        Assert.Contains(AddinCapabilities.AlertsProviderV1, host.Application?.Manifest.Capabilities ?? []);
    }

    [Fact]
    public async Task The_host_hears_watching_then_raises_clears_and_acknowledgements()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAlertProvider<ScriptedAlertProvider>(), cancellationToken: Ct);
        var client = host.CreateAlertsClient();
        await using var stream = await client.SubscribeAsync(cancellationToken: Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Raised.Count > 0));
        Assert.Equal(AlertsStreamState.Watching, events[0].Status?.State);
        var raised = events.SelectMany(e => e.Raised).ToList();
        var shoal = Assert.Single(raised, a => a.Id == "shoal");
        Assert.Equal(ProtocolSeverity.Warning, shoal.Severity);
        Assert.Equal(50.5, shoal.Latitude);

        await AlertsTestClient.AcknowledgeAsync(stream, "shoal", Ct);
        var after = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Cleared.Contains("shoal")));

        // The provider clears an alert when it's acknowledged; the duplicate raise sent nothing.
        Assert.DoesNotContain(after.SelectMany(e => e.Raised), a => a.Id == "shoal");
    }

    [Fact]
    public async Task A_provider_that_fails_sends_an_error_status()
    {
        await using var host = await AddinTestHost.StartAsync(builder => builder.AddAlertProvider<FailingAlertProvider>(), cancellationToken: Ct);
        await using var stream = await host.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);

        var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == AlertsStreamState.Error));

        Assert.Equal("No chart.", events.Last().Status?.Message);
    }

    [Fact]
    public void The_session_keeps_one_alert_per_id_and_resets_acknowledgement_when_it_escalates()
    {
        var session = new AlertSession<AddinNoOptions>(AddinNoOptions.Instance, new AlertsSubscribeCommand(), new AddinStreamOptions());
        var acknowledged = new List<string>();
        session.OnAcknowledged(acknowledged.Add);
        var caution = new Alert("a", AlertSeverity.Caution, "Shallow") { Time = DateTimeOffset.UnixEpoch };

        session.Raise(caution);
        session.Raise(caution with { Time = DateTimeOffset.UnixEpoch.AddSeconds(5) });
        session.Apply(new AlertsClientCommand { Acknowledged = new AlertAcknowledgedCommand { AlertId = "a" } });
        session.Apply(new AlertsClientCommand { Acknowledged = new AlertAcknowledgedCommand { AlertId = "a" } });
        session.Apply(new AlertsClientCommand { Acknowledged = new AlertAcknowledgedCommand { AlertId = "unknown" } });
        Assert.True(session.IsAcknowledged("a"));
        session.Raise(caution with { Text = "Less shallow." });
        Assert.True(session.IsAcknowledged("a"));
        session.Raise(caution with { Severity = AlertSeverity.Alarm });
        Assert.False(session.IsAcknowledged("a"));
        session.Clear("a");
        session.Clear("a");

        Assert.Equal(["a"], acknowledged);
        Assert.Empty(session.Raised);
    }

    [Fact]
    public void A_batch_sends_the_last_change_to_each_id()
    {
        var a = new Alert("a", AlertSeverity.Warning, "A");
        var evt = AlertsMapping.ToEvent(
            [new AlertChange("a", a), new AlertChange("b", new Alert("b", AlertSeverity.Caution, "B")), new AlertChange("b", null), new AlertChange("a", a with { Title = "A2" })],
            status: null);

        Assert.Equal("A2", Assert.Single(evt?.Raised ?? []).Title);
        Assert.Equal(["b"], evt?.Cleared);
        Assert.Null(AlertsMapping.ToEvent([], status: null));
    }

    [Theory]
    [InlineData("", "Title")]
    [InlineData("id", "")]
    public void An_alert_without_an_id_or_title_is_refused(string id, string title)
    {
        var session = new AlertSession<AddinNoOptions>(AddinNoOptions.Instance, new AlertsSubscribeCommand(), new AddinStreamOptions());

        Assert.Throws<ArgumentException>(() => session.Raise(new Alert(id, AlertSeverity.Caution, title)));
        Assert.Throws<ArgumentException>(() => session.Raise(new Alert("id", AlertSeverity.Caution, "T") { Latitude = 50 }));
        Assert.Throws<ArgumentException>(() => session.Raise(new Alert("id", AlertSeverity.Caution, "T") { Text = new string('x', 1001) }));
    }
}

/// <summary>Raises a warning twice, and clears it when it's acknowledged.</summary>
internal sealed class ScriptedAlertProvider : AlertProvider<AddinNoOptions>
{
    protected override async Task RunAsync(IAlertSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        var shoal = new Alert("shoal", AlertSeverity.Warning, "Shoal ahead") { Text = "4.2 m at 0.5 NM.", Latitude = 50.5, Longitude = -1 };
        session.Raise(shoal);
        session.Raise(shoal);
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    protected override void OnAcknowledged(IAlertSession<AddinNoOptions> session, string alertId) => session.Clear(alertId);
}

internal sealed class FailingAlertProvider : AlertProvider<AddinNoOptions>
{
    protected override Task RunAsync(IAlertSession<AddinNoOptions> session, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No chart.");
}
