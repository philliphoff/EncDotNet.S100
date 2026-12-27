using System.ComponentModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// What needs the user: own ship's new close approaches and unread fleet alerts
/// on the Vessels tab; on the Watch tab, the new encounters, overdue reports
/// and new anchor alerts in the operator's sectors.
/// </summary>
internal sealed class TrafficAlertBadge : IActivityTabBadge
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(BadgeCount));

    private readonly ITrafficAlertService _alerts;
    private readonly IWatchReports? _reports;
    private readonly IFleetAlertService? _fleetAlerts;
    private int _new;
    private int _overdue;
    private string? _anchors;
    private int _newAnchors;
    private int _newCompliance;
    private int _newFleet;

    private TrafficAlertBadge(ITrafficAlertService alerts, IWatchReports? reports, IFleetAlertService? fleetAlerts)
    {
        _alerts = alerts;
        _reports = reports;
        _fleetAlerts = fleetAlerts;
        (_new, _overdue, _newAnchors, _anchors, _newCompliance, _newFleet) = Count();
        alerts.Changed += (_, _) => Update();
        if (reports is not null)
            reports.Changed += (_, _) => Update();
        if (fleetAlerts is not null)
            fleetAlerts.Changed += (_, _) => Update();
    }

    /// <summary>The Vessels tab's badge (own-ship close approaches + unread fleet alerts).</summary>
    /// <param name="alerts">The traffic alerts.</param>
    /// <param name="fleetAlerts">Optional proactive fleet alerts.</param>
    public static TrafficAlertBadge ForOwnShip(ITrafficAlertService alerts, IFleetAlertService? fleetAlerts = null)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        return new TrafficAlertBadge(alerts, reports: null, fleetAlerts: fleetAlerts);
    }

    /// <summary>The Watch tab's badge.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="reports">The watch areas' reports.</param>
    public static TrafficAlertBadge ForWatch(ITrafficAlertService alerts, IWatchReports reports)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(reports);
        return new TrafficAlertBadge(alerts, reports, fleetAlerts: null);
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int BadgeCount => _new + _overdue + _newAnchors + _newCompliance + _newFleet;

    /// <inheritdoc />
    public string BadgeName => _reports is null
        ? OwnShipBadgeName()
        : string.Join(", ", new[]
        {
            _new == 0 && _overdue + _newAnchors + _newCompliance > 0 ? null
                : _new == 1 ? Strings.Watch_BadgeOne
                : TrafficAlertText.Format(Strings.Watch_BadgeFormat, _new),
            _anchors,
            _newCompliance == 0 ? null : WatchComplianceText.Badge(_newCompliance),
            _overdue == 0 ? null : WatchReportText.Overdue(_overdue),
        }.OfType<string>());

    /// <inheritdoc />
    public bool IsBadgeUrgent => true;

    private string OwnShipBadgeName()
    {
        if (_newFleet == 0)
            return _new == 1 ? Strings.Traffic_BadgeOne : TrafficAlertText.Format(Strings.Traffic_BadgeFormat, _new);

        var fleet = _newFleet == 1
            ? Strings.FleetAlert_BadgeOne
            : TrafficAlertText.Format(Strings.FleetAlert_BadgeFormat, _newFleet);
        if (_new == 0)
            return fleet;

        var traffic = _new == 1 ? Strings.Traffic_BadgeOne : TrafficAlertText.Format(Strings.Traffic_BadgeFormat, _new);
        return string.Join(", ", traffic, fleet);
    }

    private void Update()
    {
        var counts = Count();
        if (counts == (_new, _overdue, _newAnchors, _anchors, _newCompliance, _newFleet))
            return;
        (_new, _overdue, _newAnchors, _anchors, _newCompliance, _newFleet) = counts;
        PropertyChanged?.Invoke(this, CountChanged);
    }

    private (int New, int Overdue, int NewAnchors, string? Anchors, int NewCompliance, int NewFleet) Count()
    {
        AnchorAlert[] anchors = _reports is null ? [] : [.. _alerts.AnchorAlerts.Where(a => a.Response == TrafficAlertResponse.New)];
        var newCompliance = _reports is null ? 0 : _alerts.ComplianceAlerts.Count(a => a.Response == TrafficAlertResponse.New);
        return (
            _alerts.Alerts.Count(a => a.Response == TrafficAlertResponse.New && a.Watch is not null == _reports is not null),
            _reports?.Current.OverdueCount ?? 0,
            anchors.Length,
            WatchAnchorText.Counts(anchors),
            newCompliance,
            _reports is null ? _fleetAlerts?.Current.UnacknowledgedCount ?? 0 : 0);
    }
}
