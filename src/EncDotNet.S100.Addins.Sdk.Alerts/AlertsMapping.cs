using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using ProtocolAlert = EncDotNet.S100.Addins.Protocol.Alerts.V1.Alert;
using ProtocolSeverity = EncDotNet.S100.Addins.Protocol.Alerts.V1.AlertSeverity;

namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>Turns the SDK's alerts into the protocol's.</summary>
internal static class AlertsMapping
{
    public static AlertsStreamStatus ToProto(AlertsProviderState state, string? message) => new()
    {
        State = state switch
        {
            AlertsProviderState.Starting => AlertsStreamState.Starting,
            AlertsProviderState.Watching => AlertsStreamState.Watching,
            _ => AlertsStreamState.Error,
        },
        Message = message ?? string.Empty,
    };

    public static ProtocolAlert ToProto(Alert alert)
    {
        var proto = new ProtocolAlert
        {
            Id = alert.Id,
            Severity = alert.Severity switch
            {
                AlertSeverity.Alarm => ProtocolSeverity.Alarm,
                AlertSeverity.Warning => ProtocolSeverity.Warning,
                _ => ProtocolSeverity.Caution,
            },
            Title = alert.Title,
            Text = alert.Text,
            TimeUnixMs = alert.Time?.ToUnixTimeMilliseconds() ?? 0,
        };
        if (alert is { Latitude: { } latitude, Longitude: { } longitude })
        {
            proto.Latitude = latitude;
            proto.Longitude = longitude;
        }

        return proto;
    }

    /// <summary>One event for a batch: the last change to each id wins, clears before raises as the host applies them.</summary>
    public static AlertsServerEvent? ToEvent(IReadOnlyList<AlertChange> changes, AlertsStreamStatus? status)
    {
        var last = new Dictionary<string, AlertChange>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var change in changes)
        {
            if (!last.ContainsKey(change.Id))
            {
                order.Add(change.Id);
            }

            last[change.Id] = change;
        }

        var evt = new AlertsServerEvent();
        if (status is not null)
        {
            evt.Status = status;
        }

        foreach (var id in order)
        {
            if (last[id].Raised is { } raised)
            {
                evt.Raised.Add(ToProto(raised));
            }
            else
            {
                evt.Cleared.Add(id);
            }
        }

        return evt.Raised.Count == 0 && evt.Cleared.Count == 0 && status is null ? null : evt;
    }
}
