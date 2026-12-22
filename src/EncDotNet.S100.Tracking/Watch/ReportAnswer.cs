namespace EncDotNet.S100.Tracking.Watch;

/// <summary>The operator's answer to a <see cref="ReportItem"/>, given to <see cref="ReportingMonitor.Answer"/>.</summary>
public enum ReportAnswer
{
    /// <summary>The vessel reported.</summary>
    Reported,

    /// <summary>The vessel didn't need to report.</summary>
    NotRequired,
}
