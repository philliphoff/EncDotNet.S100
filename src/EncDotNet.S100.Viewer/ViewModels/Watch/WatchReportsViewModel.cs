using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>What the Reports tab uses besides the reports.</summary>
internal sealed class WatchReportsServices
{
    /// <summary>The watch areas, for the empty state.</summary>
    public required WatchAreaState Areas { get; init; }

    /// <summary>Whether the areas are being watched.</summary>
    public required ITrafficAlertService Alerts { get; init; }

    /// <summary>The vessels' tags.</summary>
    public required WatchVessels Vessels { get; init; }

    /// <summary>The selected vessel, shared with the map and the Vessels panel.</summary>
    public required SelectedVessel Selection { get; init; }

    /// <summary>The user's Local/UTC setting.</summary>
    public required ITimeFormatProvider TimeFormat { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Centres the map on a position.</summary>
    public required Action<GeoPosition> CenterOn { get; init; }

    /// <summary>Asks where to save the log, suggesting a file name; <see langword="null"/> when cancelled.</summary>
    public required Func<string, Task<string?>> PickExportFile { get; init; }

    /// <summary>Where an export is reported.</summary>
    public INotificationService? Notifications { get; init; }

    /// <summary>Runs an action on the UI thread; inline when omitted (tests).</summary>
    public Action<Action>? Post { get; init; }
}

/// <summary>
/// The Watch panel's Reports tab (shore watch design note P4, mocks B2 and
/// B7): the reports waiting in the operator's sectors, overdue first, those
/// in other sectors, the ones answered, and the traffic log.
/// </summary>
internal sealed class WatchReportsViewModel : ViewModelBase
{
    /// <summary>How many answered reports are listed; the log has them all.</summary>
    internal const int AnsweredShown = 10;

    /// <summary>How many log entries are listed; the export has them all.</summary>
    internal const int LogShown = 50;

    private readonly WatchReportingService _reports;
    private readonly WatchReportsServices _services;
    private readonly Dictionary<string, WatchReportRow> _rows = [];
    private WatchReportRow? _selected;
    private bool _isUpdating;
    private int _loggedCount = -1;
    private int _answered;

    /// <summary>Creates the tab. Call it on the UI thread.</summary>
    /// <param name="reports">The reports and the traffic log.</param>
    /// <param name="services">What else it uses.</param>
    public WatchReportsViewModel(WatchReportingService reports, WatchReportsServices services)
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(services);
        _reports = reports;
        _services = services;
        ReportedCommand = new RelayCommand<WatchReportRow>(row => Answer(row, ReportAnswer.Reported));
        NotRequiredCommand = new RelayCommand<WatchReportRow>(row => Answer(row, ReportAnswer.NotRequired));
        ChangeAnswerCommand = new RelayCommand<WatchReportRow>(row => Answer(row, row?.OtherAnswer ?? ReportAnswer.Reported));
        ShowOnChartCommand = new RelayCommand<WatchReportRow>(Show);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => _loggedCount > 0);
        _reports.Changed += (_, _) => Refresh();
        _reports.Log.EntryAdded += (_, _) => (_services.Post ?? (static a => a()))(Refresh);
        _services.Areas.Changed += (_, _) => Refresh();
        _services.Vessels.TagsChanged += (_, _) => Refresh();
        _services.Alerts.Changed += (_, _) => RaiseEmpty();
        _services.TimeFormat.TimeFormatChanged += _ =>
        {
            _loggedCount = -1;
            Refresh();
        };
        Refresh();
    }

    /// <summary>The reports waiting in the operator's sectors: overdue first, then the longest waiting.</summary>
    public ObservableCollection<WatchReportRow> Due { get; } = [];

    /// <summary>Those waiting in other operators' sectors: grey and not counted.</summary>
    public ObservableCollection<WatchReportRow> Others { get; } = [];

    /// <summary>The last reports answered, latest first.</summary>
    public ObservableCollection<WatchReportRow> Answered { get; } = [];

    /// <summary>The last log entries, latest first.</summary>
    public ObservableCollection<WatchLogRow> Log { get; } = [];

    /// <summary>Whether any report waits in the operator's sectors.</summary>
    public bool HasDue => Due.Count > 0;

    /// <summary>Whether any waits in other sectors.</summary>
    public bool HasOthers => Others.Count > 0;

    /// <summary>Whether any was answered.</summary>
    public bool HasAnswered => Answered.Count > 0;

    /// <summary>Whether the log has entries.</summary>
    public bool HasLog => Log.Count > 0;

    /// <summary>"3" beside "DUE".</summary>
    public string DueCountText => Due.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>"1 · not counted" beside "OTHER SECTORS".</summary>
    public string OthersCountText => VesselText.Format(Strings.Watch_Encounters_OthersCountFormat, Others.Count);

    /// <summary>"4" beside "ANSWERED".</summary>
    public string AnsweredCountText => _answered.ToString(CultureInfo.CurrentCulture);

    /// <summary>How many are overdue in the operator's sectors.</summary>
    public int OverdueCount => _reports.Current.OverdueCount;

    /// <summary>"Nothing due", "No watch areas", or that nothing is being watched.</summary>
    public string EmptyTitle => _services.Areas.Current.IsEmpty
        ? Strings.Watch_NoAreas_Title
        : IsWatched ? Strings.Watch_Reports_EmptyTitle : Strings.Watch_Encounters_NotWatchingTitle;

    /// <summary>"3 reporting lines in Kestrel Sound VTS. A vessel that crosses one appears here until you answer."</summary>
    public string EmptyBody
    {
        get
        {
            if (_services.Areas.Current.IsEmpty)
                return Strings.Watch_NoAreas_ReportsBody;
            if (!IsWatched)
                return Strings.Tooltip_Traffic_NoInput;
            var areas = _services.Areas.Current.Areas.Areas;
            var lines = areas.Sum(a => a.ReportingLines.Count);
            if (lines == 0)
                return Strings.Watch_Reports_NoLines;
            var text = lines == 1 ? Strings.Watch_LineOne : VesselText.Format(Strings.Watch_LinesFormat, lines);
            return areas is [var only]
                ? VesselText.Format(Strings.Watch_Reports_EmptyBodyFormat, text, only.Name)
                : VesselText.Format(Strings.Watch_Reports_EmptyBodySeveralFormat, text);
        }
    }

    /// <summary>"14 entries. Kept until SoundCharts closes."</summary>
    public string LogNote => VesselText.Format(
        _loggedCount == 1 ? Strings.Watch_Log_NoteOne : Strings.Watch_Log_NoteFormat, Math.Max(0, _loggedCount));

    /// <summary>The selected row of <see cref="Due"/>.</summary>
    public WatchReportRow? SelectedDue
    {
        get => SelectedIn(Due);
        set => SelectFrom(Due, value);
    }

    /// <summary>The selected row of <see cref="Others"/>.</summary>
    public WatchReportRow? SelectedOther
    {
        get => SelectedIn(Others);
        set => SelectFrom(Others, value);
    }

    /// <summary>Marks a report received.</summary>
    public IRelayCommand<WatchReportRow> ReportedCommand { get; }

    /// <summary>Marks a report not required.</summary>
    public IRelayCommand<WatchReportRow> NotRequiredCommand { get; }

    /// <summary>Gives an answered report the other answer.</summary>
    public IRelayCommand<WatchReportRow> ChangeAnswerCommand { get; }

    /// <summary>Centres the map on a report's vessel or, once AIS lost it, on where it crossed.</summary>
    public IRelayCommand<WatchReportRow> ShowOnChartCommand { get; }

    /// <summary>Saves the traffic log as CSV.</summary>
    public IAsyncRelayCommand ExportCommand { get; }

    private bool IsWatched => _services.Alerts.AreaWatch == AreaWatchState.Watching;

    /// <summary>Centres the map on the selected report, for a double click.</summary>
    public void ShowSelected() => Show(_selected);

    private string Clock(DateTimeOffset time) => TimeFormatting.FormatClock(time.UtcDateTime, _services.TimeFormat.Current);

    private void Answer(WatchReportRow? row, ReportAnswer answer)
    {
        if (row is not null)
            _reports.Answer(row.Id, answer);
    }

    private void Show(WatchReportRow? row)
    {
        if (row is null)
            return;
        var id = row.Report.Item.Vessel.Id;
        _services.Selection.Select(WatchVessels.MmsiOf(id));
        var position = _services.Vessels.Find([id]).GetValueOrDefault(id) is { } feature ? VesselSnapshot.PositionOf(feature) : null;
        _services.CenterOn(position ?? row.Report.Item.Position);
    }

    private WatchReportRow? SelectedIn(ObservableCollection<WatchReportRow> list) =>
        _selected is { } row && list.Contains(row) ? row : null;

    private void SelectFrom(ObservableCollection<WatchReportRow> list, WatchReportRow? row)
    {
        // A list clears its selection while its rows move, and when a row of the other list is selected.
        if (_isUpdating || (row is null && SelectedIn(list) is null))
            return;
        _selected = row;
        OnPropertyChanged(nameof(SelectedDue));
        OnPropertyChanged(nameof(SelectedOther));
        if (row is not null)
            _services.Selection.Select(WatchVessels.MmsiOf(row.Report.Item.Vessel.Id));
    }

    private void Refresh()
    {
        var now = _services.Time.GetUtcNow();
        var reports = _reports.Current.Reports;
        var answered = reports.Where(r => !r.Item.IsOpen).OrderByDescending(r => r.Item.AnsweredAt).ToList();
        _answered = answered.Count;
        WatchReport[] shown = [.. reports.Where(r => r.Item.IsOpen), .. answered.Take(AnsweredShown)];
        var features = _services.Vessels.Find(shown.Select(r => r.Item.Vessel.Id));
        foreach (var report in shown)
        {
            if (!_rows.TryGetValue(report.Item.Id, out var row))
                _rows[report.Item.Id] = row = new WatchReportRow(report);
            row.Update(report, _services.Vessels.ChipsOf(report.Item.Vessel.Id, features), Clock, now);
        }

        foreach (var gone in _rows.Keys.Except(shown.Select(r => r.Item.Id)).ToArray())
            _rows.Remove(gone);
        if (_selected is { } selected && (!_rows.ContainsValue(selected) || selected.IsAnswered))
            _selected = null;

        _isUpdating = true;
        try
        {
            WatchVessels.Arrange(Due, Rows(Open(shown, mine: true)));
            WatchVessels.Arrange(Others, Rows(Open(shown, mine: false)));
            WatchVessels.Arrange(Answered, Rows(answered.Take(AnsweredShown)));
            RefreshLog(reports);
        }
        finally
        {
            _isUpdating = false;
        }

        OnPropertyChanged(string.Empty);
    }

    private static IEnumerable<WatchReport> Open(IEnumerable<WatchReport> reports, bool mine) => reports
        .Where(r => r.Item.IsOpen && r.IsMine == mine)
        .OrderByDescending(r => r.IsOverdue)
        .ThenBy(r => r.Item.CrossedAt);

    private List<WatchReportRow> Rows(IEnumerable<WatchReport> reports) => [.. reports.Select(r => _rows[r.Item.Id])];

    private void RefreshLog(IReadOnlyList<WatchReport> reports)
    {
        if (_reports.Log.Count == _loggedCount)
            return;
        var entries = _reports.Log.Entries;
        _loggedCount = entries.Count;
        var lines = new Dictionary<string, ReportingLine>(StringComparer.Ordinal);
        foreach (var report in reports)
            lines[report.Item.Id] = report.Item.Line;
        Log.Clear();
        foreach (var entry in entries.Reverse().Take(LogShown))
        {
            Log.Add(new WatchLogRow(
                Clock(entry.Time),
                WatchReportText.Entry(entry, entry.ReportItemId is { } id ? lines.GetValueOrDefault(id) : null)));
        }

        ExportCommand.NotifyCanExecuteChanged();
    }

    private void RaiseEmpty()
    {
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyBody));
    }

    private async Task ExportAsync()
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"traffic-log-{_services.Time.GetUtcNow():yyyyMMdd-HHmm}Z.csv");
        if (await _services.PickExportFile(name) is not { Length: > 0 } path)
            return;
        try
        {
            // The byte order mark makes spreadsheets read the names as UTF-8.
            await File.WriteAllTextAsync(path, _reports.Log.ToCsv(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Notify(Strings.Watch_Log_ExportedTitle, path, NotificationSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify(Strings.Watch_Log_ExportFailedTitle, ex.Message, NotificationSeverity.Error);
        }
    }

    private void Notify(string title, string content, NotificationSeverity severity) => _services.Notifications?
        .Create(title)
        .WithContent(content)
        .WithSeverity(severity)
        .AutoDismiss(TimeSpan.FromSeconds(6))
        .Show();
}
