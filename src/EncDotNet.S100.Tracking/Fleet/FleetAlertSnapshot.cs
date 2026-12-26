using System.Collections.ObjectModel;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Immutable point-in-time snapshot of all active <see cref="FleetAlert"/>
/// instances produced by <see cref="FleetAlertMonitor"/>, ordered by severity
/// descending (worst first) and then newest first.
/// </summary>
public sealed class FleetAlertSnapshot
{
    private readonly IReadOnlyList<FleetAlert> _alerts;

    /// <summary>Empty snapshot containing no active alerts.</summary>
    public static FleetAlertSnapshot Empty { get; } = new([], DateTimeOffset.MinValue);

    /// <summary>Creates an immutable alert snapshot.</summary>
    /// <param name="alerts">Active alerts to include; defensively copied and sorted worst-severity then newest first.</param>
    /// <param name="generatedAt">UTC timestamp at which this snapshot was produced.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="alerts"/> or any element in <paramref name="alerts"/> is <see langword="null"/>.
    /// </exception>
    public FleetAlertSnapshot(IReadOnlyList<FleetAlert> alerts, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(alerts);

        GeneratedAt = generatedAt;

        if (alerts.Count == 0)
        {
            _alerts = ReadOnlyCollection<FleetAlert>.Empty;
            UnacknowledgedCount = 0;
            WorstUnacknowledgedSeverity = null;
            return;
        }

        var copy = new FleetAlert[alerts.Count];
        var unacknowledged = 0;
        FleetAlertSeverity? worstUnacknowledged = null;

        for (var i = 0; i < alerts.Count; i++)
        {
            var alert = alerts[i];
            ArgumentNullException.ThrowIfNull(alert, nameof(alerts));
            copy[i] = alert;

            if (alert.State == FleetAlertState.New)
            {
                unacknowledged++;
                if (worstUnacknowledged is null || alert.Severity > worstUnacknowledged.Value)
                {
                    worstUnacknowledged = alert.Severity;
                }
            }
        }

        Array.Sort(copy, CompareAlerts);
        _alerts = Array.AsReadOnly(copy);
        UnacknowledgedCount = unacknowledged;
        WorstUnacknowledgedSeverity = worstUnacknowledged;
    }

    /// <summary>Active alerts ordered by worst <see cref="FleetAlert.Severity"/> first, then newest first.</summary>
    public IReadOnlyList<FleetAlert> Alerts => _alerts;

    /// <summary>Number of active alerts currently in <see cref="FleetAlertState.New"/>.</summary>
    public int UnacknowledgedCount { get; }

    /// <summary>
    /// Highest <see cref="FleetAlert.Severity"/> among active alerts in
    /// <see cref="FleetAlertState.New"/>, or <see langword="null"/> when
    /// <see cref="UnacknowledgedCount"/> is zero.
    /// </summary>
    public FleetAlertSeverity? WorstUnacknowledgedSeverity { get; }

    /// <summary>UTC timestamp at which this snapshot was generated.</summary>
    public DateTimeOffset GeneratedAt { get; }

    private static int CompareAlerts(FleetAlert a, FleetAlert b)
    {
        var severity = b.Severity.CompareTo(a.Severity);
        if (severity != 0)
        {
            return severity;
        }

        var updated = b.UpdatedAt.CompareTo(a.UpdatedAt);
        if (updated != 0)
        {
            return updated;
        }

        var raised = b.RaisedAt.CompareTo(a.RaisedAt);
        if (raised != 0)
        {
            return raised;
        }

        return StringComparer.Ordinal.Compare(a.AlertId, b.AlertId);
    }
}
