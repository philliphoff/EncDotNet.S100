using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Sdk.Streaming;

namespace EncDotNet.S100.Addins.Sdk.Alerts;

/// <summary>A raise or clear waiting to be sent.</summary>
internal readonly record struct AlertChange(string Id, Alert? Raised);

/// <summary>The <see cref="IAlertSession{TOptions}"/> of one call.</summary>
internal sealed class AlertSession<TOptions>(TOptions options, AlertsSubscribeCommand raw, AddinStreamOptions streamOptions) : IAlertSession<TOptions>
    where TOptions : class
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (Alert Alert, bool Acknowledged)> _raised = new(StringComparer.Ordinal);
    private Action<string>? _onAcknowledged;

    public TOptions Options => options;

    public AlertsSubscribeCommand Raw => raw;

    public AddinEventQueue<AlertChange, AlertsStreamStatus> Queue { get; } = new(streamOptions);

    public IReadOnlyCollection<string> Raised
    {
        get
        {
            lock (_gate)
            {
                return [.. _raised.Keys];
            }
        }
    }

    public void Raise(Alert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        alert.Validate();
        lock (_gate)
        {
            var acknowledged = false;
            if (_raised.TryGetValue(alert.Id, out var existing))
            {
                if (existing.Alert with { Time = null } == alert with { Time = null })
                {
                    return;
                }

                // Alarm is the lowest value: a lower value is more urgent.
                acknowledged = existing.Acknowledged && alert.Severity >= existing.Alert.Severity;
            }

            _raised[alert.Id] = (alert, acknowledged);
            Queue.Report(new AlertChange(alert.Id, alert));
        }
    }

    public void Clear(string alertId)
    {
        ArgumentNullException.ThrowIfNull(alertId);
        lock (_gate)
        {
            if (_raised.Remove(alertId))
            {
                Queue.Report(new AlertChange(alertId, null));
            }
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            foreach (var id in _raised.Keys)
            {
                Queue.Report(new AlertChange(id, null));
            }

            _raised.Clear();
        }
    }

    public bool IsAcknowledged(string alertId)
    {
        ArgumentNullException.ThrowIfNull(alertId);
        lock (_gate)
        {
            return _raised.TryGetValue(alertId, out var entry) && entry.Acknowledged;
        }
    }

    public void SetStatus(AlertsProviderState state, string? message = null)
    {
        Queue.SetStatus(AlertsMapping.ToProto(state, message));
    }

    /// <summary>Sets what runs when the host acknowledges an alert.</summary>
    public void OnAcknowledged(Action<string> handler) => _onAcknowledged = handler;

    /// <summary>Applies one of the host's later commands.</summary>
    public void Apply(AlertsClientCommand command)
    {
        if (command.CommandCase != AlertsClientCommand.CommandOneofCase.Acknowledged)
        {
            return;
        }

        var id = command.Acknowledged.AlertId;
        lock (_gate)
        {
            if (!_raised.TryGetValue(id, out var entry) || entry.Acknowledged)
            {
                return;
            }

            _raised[id] = entry with { Acknowledged = true };
        }

        _onAcknowledged?.Invoke(id);
    }
}
