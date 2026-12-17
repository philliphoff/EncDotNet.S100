using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>The reports waiting at a reporting line in the operator's sectors, as the map shows them.</summary>
/// <param name="Open">How many wait, overdue or not.</param>
/// <param name="OverdueText">"Overdue 8 min" for the longest waiting, or <see langword="null"/> when none is overdue.</param>
internal sealed record WatchLineStatus(int Open, string? OverdueText)
{
    /// <summary>The status of each line with reports waiting, by area and line id.</summary>
    /// <param name="reports">The reports.</param>
    /// <param name="now">The time now.</param>
    public static Dictionary<(string AreaId, string LineId), WatchLineStatus> Of(WatchReports reports, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(reports);
        return reports.Reports
            .Where(r => r.IsMine && r.Item.IsOpen)
            .GroupBy(r => (r.Item.Area.Id, r.Item.Line.Id))
            .ToDictionary(
                g => g.Key,
                g => new WatchLineStatus(
                    g.Count(),
                    g.Where(r => r.IsOverdue).MinBy(r => r.Item.CrossedAt) is { } longest
                        ? VesselText.Format(Resources.Strings.Watch_Map_OverdueFormat, WatchReportText.Waiting(longest.Item, now))
                        : null));
    }
}
