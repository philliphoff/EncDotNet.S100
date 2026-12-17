using System.ComponentModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// What needs the user: own ship's new close approaches on the Vessels tab; on
/// the Watch tab, the new encounters, overdue reports and new anchor alerts in the operator's sectors.
/// </summary>
internal sealed class TrafficAlertBadge : IActivityTabBadge
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(BadgeCount));

    private readonly ITrafficAlertService _alerts;
    private readonly IWatchReports? _reports;
    private int _new;
    private int _overdue;
    private string? _anchors;
    private int _newAnchors;

    private TrafficAlertBadge(ITrafficAlertService alerts, IWatchReports? reports)
    {
        _alerts = alerts;
        _reports = reports;
        (_new, _overdue, _newAnchors, _anchors) = Count();
        alerts.Changed += (_, _) => Update();
        if (reports is not null)
            reports.Changed += (_, _) => Update();
    }

    /// <summary>The Vessels tab's badge.</summary>
    /// <param name="alerts">The alerts.</param>
    public static TrafficAlertBadge ForOwnShip(ITrafficAlertService alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        return new TrafficAlertBadge(alerts, reports: null);
    }

    /// <summary>The Watch tab's badge.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="reports">The watch areas' reports.</param>
    public static TrafficAlertBadge ForWatch(ITrafficAlertService alerts, IWatchReports reports)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(reports);
        return new TrafficAlertBadge(alerts, reports);
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int BadgeCount => _new + _overdue + _newAnchors;

    /// <inheritdoc />
    public string BadgeName => _reports is null
        ? _new == 1 ? Strings.Traffic_BadgeOne : TrafficAlertText.Format(Strings.Traffic_BadgeFormat, _new)
        : string.Join(", ", new[]
        {
            _new == 0 && _overdue + _newAnchors > 0 ? null
                : _new == 1 ? Strings.Watch_BadgeOne
                : TrafficAlertText.Format(Strings.Watch_BadgeFormat, _new),
            _anchors,
            _overdue == 0 ? null : WatchReportText.Overdue(_overdue),
        }.OfType<string>());

    /// <inheritdoc />
    public bool IsBadgeUrgent => true;

    private void Update()
    {
        var counts = Count();
        if (counts == (_new, _overdue, _newAnchors, _anchors))
            return;
        (_new, _overdue, _newAnchors, _anchors) = counts;
        PropertyChanged?.Invoke(this, CountChanged);
    }

    private (int New, int Overdue, int NewAnchors, string? Anchors) Count()
    {
        AnchorAlert[] anchors = _reports is null ? [] : [.. _alerts.AnchorAlerts.Where(a => a.Response == TrafficAlertResponse.New)];
        return (
            _alerts.Alerts.Count(a => a.Response == TrafficAlertResponse.New && a.Watch is not null == _reports is not null),
            _reports?.Current.OverdueCount ?? 0,
            anchors.Length,
            WatchAnchorText.Counts(anchors));
    }
}
