using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>One violation row in the Watch panel's Compliance tab (#2220).</summary>
internal sealed class WatchComplianceRow : ViewModelBase
{
    private ComplianceAlert _alert;
    private IReadOnlyList<VesselTagChip> _chips = [];
    private string _title = string.Empty;
    private string _ruleText = string.Empty;
    private string _severityText = string.Empty;
    private string _zoneText = string.Empty;
    private string _metricText = string.Empty;
    private string _detail = string.Empty;
    private string _time = string.Empty;
    private string _stateText = string.Empty;
    private string _helpText = string.Empty;

    /// <summary>Creates a row for <paramref name="alert"/>.</summary>
    /// <param name="alert">The compliance alert.</param>
    public WatchComplianceRow(ComplianceAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        Key = alert.Violation.ViolationKey;
        _alert = alert;
    }

    /// <summary>The deterministic violation key.</summary>
    public ComplianceViolationKey Key { get; }

    /// <summary>The underlying compliance alert.</summary>
    public ComplianceAlert Alert => _alert;

    /// <summary>The underlying compliance violation.</summary>
    public ComplianceViolation Violation => _alert.Violation;

    /// <summary>The vessel's name or MMSI.</summary>
    public string Title => _title;

    /// <summary>The localized rule name, e.g. "Speed limit" or "TSS wrong way".</summary>
    public string RuleText => _ruleText;

    /// <summary>The localized severity name: Critical, Warning, or Caution.</summary>
    public string SeverityText => _severityText;

    /// <summary>The zone's display name.</summary>
    public string ZoneText => _zoneText;

    /// <summary>Observed vs. limit detail, e.g. "14.2 kn / 10 kn" or "Wrong way 168°".</summary>
    public string MetricText => _metricText;

    /// <summary>Second line in the row: zone name and observed detail.</summary>
    public string Detail => _detail;

    /// <summary>Duration in violation, e.g. "2 min" or "under 1 min".</summary>
    public string Time => _time;

    /// <summary>Rule badge + state text shown on the right.</summary>
    public string StateText => _stateText;

    /// <summary>Screen-reader summary of the row.</summary>
    public string HelpText => _helpText;

    /// <summary>The vessel's tag chips.</summary>
    public IReadOnlyList<VesselTagChip> Chips => _chips;

    /// <summary>Whether this alert is new (unacknowledged, unmuted).</summary>
    public bool IsNew => _alert.Response == TrafficAlertResponse.New;

    /// <summary>Whether this alert has been acknowledged.</summary>
    public bool IsAcknowledged => _alert.Response == TrafficAlertResponse.Acknowledged;

    /// <summary>Whether this alert is muted.</summary>
    public bool IsMuted => _alert.Response == TrafficAlertResponse.Muted;

    /// <summary>Whether the vessel stopped reporting.</summary>
    public bool IsSignalLost => _alert.IsSignalLost;

    /// <summary>Whether the violation is Critical or Warning severity (red cue when not muted).</summary>
    public bool IsUrgent => !IsMuted && _alert.Violation.Severity is ComplianceSeverity.Critical or ComplianceSeverity.Warning;

    /// <summary>Whether the violation is Caution severity (amber cue when not muted).</summary>
    public bool IsCaution => !IsMuted && _alert.Violation.Severity == ComplianceSeverity.Caution;

    /// <summary>Updates the row from the latest alert snapshot.</summary>
    /// <param name="alert">The latest alert.</param>
    /// <param name="chips">The vessel's current tag chips.</param>
    /// <param name="now">The current time.</param>
    public void Update(ComplianceAlert alert, IReadOnlyList<VesselTagChip> chips, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var violation = alert.Violation;
        var title = alert.Name;
        var ruleText = WatchComplianceText.Rule(violation.Rule);
        var severityText = WatchComplianceText.Severity(violation.Severity);
        var zoneText = WatchComplianceText.Zone(violation);
        var metricText = WatchComplianceText.Metric(violation);
        var detail = VesselText.Join(zoneText, metricText);
        var time = alert.IsSignalLost
            ? Strings.Watch_Encounter_SignalLost
            : WatchAnchorText.Duration(now - violation.EnteredAt);
        var stateText = ruleText;
        var responseText = alert.Response switch
        {
            TrafficAlertResponse.New => Strings.Watch_Encounter_New,
            TrafficAlertResponse.Acknowledged => Strings.Watch_Encounter_Acknowledged,
            _ => Strings.Watch_Encounter_Muted,
        };
        var helpText = VesselText.Join(ruleText, severityText, zoneText, metricText, time, responseText);

        if (_alert == alert
            && _chips.SequenceEqual(chips)
            && _title == title
            && _ruleText == ruleText
            && _severityText == severityText
            && _zoneText == zoneText
            && _metricText == metricText
            && _detail == detail
            && _time == time
            && _stateText == stateText
            && _helpText == helpText)
        {
            return;
        }

        _alert = alert;
        _chips = chips;
        _title = title;
        _ruleText = ruleText;
        _severityText = severityText;
        _zoneText = zoneText;
        _metricText = metricText;
        _detail = detail;
        _time = time;
        _stateText = stateText;
        _helpText = helpText;
        OnPropertyChanged(string.Empty);
    }
}
