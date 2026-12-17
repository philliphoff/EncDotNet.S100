using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>A report in the Watch panel's Reports tab. The row stays while the report does.</summary>
internal sealed class WatchReportRow : ViewModelBase
{
    private IReadOnlyList<VesselTagChip> _chips = [];

    /// <summary>Creates the row.</summary>
    /// <param name="report">The report.</param>
    public WatchReportRow(WatchReport report) => Report = report;

    /// <summary>The report now.</summary>
    public WatchReport Report { get; private set; }

    /// <summary>The item's id.</summary>
    public string Id => Report.Item.Id;

    /// <summary>The vessel.</summary>
    public string Title => VesselText.Name(Report.VesselName, WatchVessels.MmsiOf(Report.Item.Vessel.Id));

    /// <summary>"RP 3 Inner Basin · outbound · 14:29".</summary>
    public string Detail { get; private set; } = string.Empty;

    /// <summary>"VHF 12 · KESTREL VTS", where the report is expected, or <see langword="null"/>.</summary>
    public string? Expect => Report.Item.IsOpen ? WatchReportText.Expect(Report.Item.Line) : null;

    /// <summary>Whether <see cref="Expect"/> shows.</summary>
    public bool HasExpect => Expect is not null;

    /// <summary>"Overdue" or "Due"; once answered, the answer.</summary>
    public string StateText => WatchReportText.State(Report.Item.State);

    /// <summary>How long it has waited, or when it was answered.</summary>
    public string Time { get; private set; } = string.Empty;

    /// <summary>The vessel's tags.</summary>
    public IReadOnlyList<VesselTagChip> Chips => _chips;

    /// <summary>Whether it's overdue in the operator's sectors: in amber.</summary>
    public bool IsOverdue => Report.Counts;

    /// <summary>Whether it can be answered here: open, in the operator's sectors.</summary>
    public bool CanAnswer => Report is { IsMine: true, Item.IsOpen: true };

    /// <summary>Whether it was answered, so the answer can be corrected.</summary>
    public bool IsAnswered => !Report.Item.IsOpen;

    /// <summary>The answer a correction gives.</summary>
    public ReportAnswer OtherAnswer =>
        Report.Item.State == ReportItemState.Reported ? ReportAnswer.NotRequired : ReportAnswer.Reported;

    /// <summary>The Reported button's accessible name: "KITTIWAKE reported".</summary>
    public string ReportedName => VesselText.Format(Strings.Label_Watch_ReportedFormat, Title);

    /// <summary>The Not required button's accessible name.</summary>
    public string NotRequiredName => VesselText.Format(Strings.Label_Watch_NotRequiredFormat, Title);

    /// <summary>The Show on chart button's accessible name.</summary>
    public string ShowName => VesselText.Format(Strings.Watch_ShowAreaNameFormat, Title);

    /// <summary>The correction's accessible name.</summary>
    public string ChangeName => VesselText.Format(
        OtherAnswer == ReportAnswer.Reported ? Strings.Label_Watch_ReportedFormat : Strings.Label_Watch_NotRequiredFormat, Title);

    /// <summary>What the row says besides the name, for a screen reader.</summary>
    public string HelpText => VesselText.Join(
        StateText,
        Time,
        Detail,
        Expect,
        Report.IsMine ? null : Strings.Watch_Encounter_NotCounted,
        Chips.Count == 0 ? null : string.Join(", ", Chips.Select(c => c.Name)));

    /// <summary>Shows the latest values.</summary>
    /// <param name="report">The report.</param>
    /// <param name="chips">The vessel's tags.</param>
    /// <param name="clock">Writes a time of day.</param>
    /// <param name="now">The time now.</param>
    public void Update(WatchReport report, IReadOnlyList<VesselTagChip> chips, Func<DateTimeOffset, string> clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var item = report.Item;
        var time = item.AnsweredAt is { } answered ? clock(answered) : WatchReportText.Waiting(item, now);
        var detail = VesselText.Join(
            item.Line.Name,
            WatchReportText.Direction(item.Line, item.Course),
            report.IsMine ? null : report.Place,
            clock(item.CrossedAt));
        // A new list would draw the chips again.
        var hasNewChips = !chips.SequenceEqual(_chips);
        if (report == Report && time == Time && detail == Detail && !hasNewChips)
            return;
        (Report, Time, Detail) = (report, time, detail);
        if (hasNewChips)
            _chips = chips;
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>A traffic log entry in the Reports tab.</summary>
/// <param name="Time">The time of day.</param>
/// <param name="Text">What happened.</param>
internal sealed record WatchLogRow(string Time, string Text);
