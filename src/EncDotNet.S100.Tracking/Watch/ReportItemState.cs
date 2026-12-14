namespace EncDotNet.S100.Tracking.Watch;

/// <summary>Where a <see cref="ReportItem"/> stands (design note <c>vts-watch-ux.md</c>, P4).</summary>
public enum ReportItemState
{
    /// <summary>The vessel crossed the line and the operator is waiting for its report.</summary>
    Due,

    /// <summary>Still waiting, past the line's <see cref="ReportingLine.OverdueAfter"/>.</summary>
    Overdue,

    /// <summary>The operator marked the report received.</summary>
    Reported,

    /// <summary>The operator marked the report not required.</summary>
    NotRequired,
}
