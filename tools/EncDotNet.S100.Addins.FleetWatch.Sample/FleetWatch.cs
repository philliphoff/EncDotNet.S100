using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using EncDotNet.S100.Addins.Sdk;
using EncDotNet.S100.Addins.Sdk.Alerts;
using Grpc.Core;

/// <summary>
/// Watches live managed fleets and voyages via <c>host.fleet.v1</c>, raises
/// <c>alerts.provider.v1</c> alarms/warnings for diverted, off-track and risky
/// voyages, and optionally posts JSON webhook notifications when
/// <see cref="FleetWatchOptions.WebhookUrl"/> is configured.
/// </summary>
/// <param name="host">The host's services.</param>
/// <param name="httpClient">HTTP client used for optional webhook delivery.</param>
internal sealed class FleetWatch(IHostContext host, HttpClient httpClient) : AlertProvider<FleetWatchOptions>
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task RunAsync(IAlertSession<FleetWatchOptions> session, CancellationToken cancellationToken)
    {
        var active = new Dictionary<string, ActiveAlert>(StringComparer.Ordinal);
        while (true)
        {
            if (await WhyNotAsync(cancellationToken) is { } problem)
            {
                active.Clear();
                session.ClearAll();
                session.SetStatus(AlertsProviderState.Error, problem);
                await Task.Delay(RetryDelay, cancellationToken);
                continue;
            }

            session.SetStatus(AlertsProviderState.Starting, "Waiting for fleet state from host.");
            try
            {
                var interval = TimeSpan.FromMilliseconds(session.Options.MinIntervalMs);
                await foreach (var state in host.Fleet.WatchAsync(interval, cancellationToken))
                {
                    await EvaluateAsync(session, state, active, cancellationToken);
                }
            }
            catch (RpcException ex) when (ex.StatusCode is StatusCode.Unavailable or StatusCode.Internal)
            {
                session.SetStatus(AlertsProviderState.Error, "Lost the host's services; trying again.");
            }

            await Task.Delay(RetryDelay, cancellationToken);
        }
    }

    private async Task<string?> WhyNotAsync(CancellationToken cancellationToken)
    {
        var reason = await host.Fleet.GetStatusAsync(cancellationToken) switch
        {
            HostServiceAvailability.Available => null,
            HostServiceAvailability.NotGranted => "isn't granted",
            HostServiceAvailability.NoHost => "needs a host",
            _ => "isn't in this host",
        };
        return reason is null ? null : $"{host.Fleet.ServiceId} {reason}.";
    }

    private async Task EvaluateAsync(
        IAlertSession<FleetWatchOptions> session,
        HostFleetState state,
        Dictionary<string, ActiveAlert> active,
        CancellationToken cancellationToken)
    {
        session.SetStatus(AlertsProviderState.Watching);
        var options = session.Options;
        var membersByKey = state.Members.ToDictionary(m => m.VesselKey, StringComparer.Ordinal);
        var desired = new Dictionary<string, ActiveAlert>(StringComparer.Ordinal);

        foreach (var voyage in state.Voyages)
        {
            membersByKey.TryGetValue(voyage.VesselKey, out var member);
            var vesselName = string.IsNullOrWhiteSpace(member?.Name) ? voyage.VesselKey : member.Name.Trim();
            var routeLabel = string.IsNullOrWhiteSpace(voyage.RouteName) ? voyage.RouteId : voyage.RouteName.Trim();

            if (voyage.Status == HostFleetVoyageStatus.Diverted)
            {
                var id = $"fleet.diverted.{voyage.VesselKey}";
                var xtd = voyage.CrossTrackMetres is { } metres
                    ? $" ({Math.Abs(metres):0} m off route)"
                    : string.Empty;
                var alert = new Alert(id, AlertSeverity.Alarm, Truncate($"Voyage diverted: {vesselName}", Alert.MaxTitleLength))
                {
                    Text = Truncate($"{vesselName} diverted from {routeLabel}{xtd}.", Alert.MaxTextLength),
                    Latitude = member?.Latitude,
                    Longitude = member?.Longitude,
                };
                desired[id] = new ActiveAlert(alert, voyage.VesselKey, vesselName);
            }
            else if (options.AlertOnOffTrack && voyage.Status == HostFleetVoyageStatus.OffTrack)
            {
                var id = $"fleet.offtrack.{voyage.VesselKey}";
                var xtd = voyage.CrossTrackMetres is { } metres
                    ? $" ({Math.Abs(metres):0} m cross-track)"
                    : string.Empty;
                var alert = new Alert(id, AlertSeverity.Warning, Truncate($"Off track: {vesselName}", Alert.MaxTitleLength))
                {
                    Text = Truncate($"{vesselName} is off track on {routeLabel}{xtd}.", Alert.MaxTextLength),
                    Latitude = member?.Latitude,
                    Longitude = member?.Longitude,
                };
                desired[id] = new ActiveAlert(alert, voyage.VesselKey, vesselName);
            }

            if (options.AlertOnRisk && (voyage.RiskVerdict == HostFleetRiskVerdict.MustReview || voyage.NewRiskCount > 0))
            {
                var id = $"fleet.risk.{voyage.VesselKey}";
                var severity = voyage.RiskVerdict == HostFleetRiskVerdict.MustReview
                    ? AlertSeverity.Alarm
                    : AlertSeverity.Warning;
                var details = !string.IsNullOrWhiteSpace(voyage.RiskSummary)
                    ? voyage.RiskSummary
                    : string.Create(CultureInfo.InvariantCulture, $"{voyage.NewRiskCount} new risk finding(s) ahead on {routeLabel}.");
                var alert = new Alert(id, severity, Truncate($"Voyage risk: {vesselName}", Alert.MaxTitleLength))
                {
                    Text = Truncate(details, Alert.MaxTextLength),
                    Latitude = member?.Latitude,
                    Longitude = member?.Longitude,
                };
                desired[id] = new ActiveAlert(alert, voyage.VesselKey, vesselName);
            }
        }

        // Raise new or changed alerts.
        foreach (var (id, next) in desired)
        {
            var isChanged = !active.TryGetValue(id, out var existing) || !SameAlert(existing.Alert, next.Alert);
            session.Raise(next.Alert);
            active[id] = next;
            if (isChanged && options.WebhookUrl is { } webhookUrl)
            {
                await PostWebhookAsync(webhookUrl, "raised", next, state.UpdatedAt, cancellationToken);
            }
        }

        // Clear alerts whose conditions have resolved.
        foreach (var id in active.Keys.Where(id => !desired.ContainsKey(id)).ToArray())
        {
            var previous = active[id];
            active.Remove(id);
            session.Clear(id);
            if (options.WebhookUrl is { } webhookUrl)
            {
                await PostWebhookAsync(webhookUrl, "cleared", previous, state.UpdatedAt, cancellationToken);
            }
        }
    }

    private async Task PostWebhookAsync(
        Uri webhookUrl,
        string eventType,
        ActiveAlert entry,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken)
    {
        var payload = new WebhookPayload(
            eventType,
            entry.Alert.Id,
            entry.Alert.Severity.ToString().ToLowerInvariant(),
            entry.VesselKey,
            entry.VesselName,
            entry.Alert.Title,
            entry.Alert.Text,
            entry.Alert.Latitude,
            entry.Alert.Longitude,
            timestamp == default ? DateTimeOffset.UtcNow : timestamp);
        try
        {
            using var response = await httpClient.PostAsJsonAsync(webhookUrl, payload, JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            await Console.Error.WriteLineAsync($"FleetWatch webhook POST to {webhookUrl} failed: {ex.Message}");
        }
    }

    private static bool SameAlert(Alert a, Alert b) =>
        a.Severity == b.Severity
        && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
        && string.Equals(a.Text, b.Text, StringComparison.Ordinal);

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private sealed record ActiveAlert(Alert Alert, string VesselKey, string VesselName);

    private sealed record WebhookPayload(
        string Event,
        string AlertId,
        string Severity,
        string VesselKey,
        string VesselName,
        string Title,
        string? Text,
        double? Latitude,
        double? Longitude,
        DateTimeOffset Timestamp);
}
