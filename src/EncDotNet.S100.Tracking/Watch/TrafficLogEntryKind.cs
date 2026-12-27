namespace EncDotNet.S100.Tracking.Watch;

/// <summary>What a <see cref="TrafficLogEntry"/> records.</summary>
public enum TrafficLogEntryKind
{
    /// <summary>A vessel crossed a reporting line.</summary>
    LineCrossed,

    /// <summary>A vessel entered a watch area.</summary>
    AreaEntered,

    /// <summary>A vessel left a watch area.</summary>
    AreaExited,

    /// <summary>The operator answered a report item.</summary>
    ReportAnswered,

    /// <summary>A vessel triggered a compliance violation in a compliance zone.</summary>
    ComplianceEntered,

    /// <summary>An active compliance violation cleared.</summary>
    ComplianceCleared,

    /// <summary>The operator acknowledged a compliance violation.</summary>
    ComplianceAcknowledged,
}
