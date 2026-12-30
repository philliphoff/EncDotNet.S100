using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>What the Watch panel's buttons do outside it.</summary>
internal sealed class WatchPanelActions
{
    /// <summary>The drawing New area, Edit and Draw a sector start.</summary>
    public required WatchAreaEditor Editor { get; init; }

    /// <summary>Turns Pick on, so a charted area can be picked and watched from Object information.</summary>
    public Action PickOnChart { get; init; } = static () => { };

    /// <summary>Shows a whole area on the map.</summary>
    public Action<WatchArea> ShowArea { get; init; } = static _ => { };

    /// <summary>Adds the reporting lines of the loaded charts' calling-in points in an area.</summary>
    public Func<WatchArea, WatchArea> AddChartLines { get; init; } = static area => area;

    /// <summary>The navigational warnings in force in each area (#2050); <see langword="null"/> where the host has none.</summary>
    public IWatchAreaWarnings? Warnings { get; init; }
}

/// <summary>
/// A tab header of the Watch panel: its label, and a count of new items
/// shown only above zero (shore watch design note P2): new encounters, overdue
/// reports, new anchor alerts.
/// </summary>
internal sealed class WatchTabHeader : ViewModelBase
{
    private int _count;

    /// <summary>Creates the header.</summary>
    /// <param name="label">The tab's label.</param>
    public WatchTabHeader(string label) => Label = label;

    /// <summary>The tab's label.</summary>
    public string Label { get; }

    /// <summary>The new items in the tab.</summary>
    public int Count
    {
        get => _count;
        set
        {
            var count = Math.Max(0, value);
            if (SetProperty(ref _count, count))
            {
                OnPropertyChanged(nameof(HasCount));
                OnPropertyChanged(nameof(CountText));
                OnPropertyChanged(nameof(Name));
            }
        }
    }

    /// <summary>Whether the count shows: only above zero.</summary>
    public bool HasCount => _count > 0;

    /// <summary>The count as shown.</summary>
    public string CountText => _count.ToString(CultureInfo.CurrentCulture);

    /// <summary>The tab's accessible name: "Encounters" or "Encounters, 2 new".</summary>
    public string Name => HasCount
        ? string.Format(CultureInfo.CurrentCulture, Strings.Watch_TabCountNameFormat, Label, _count)
        : Label;
}

/// <summary>
/// The Watch activity panel (shore watch design note P2, mocks N4, B4, B5):
/// in the activity bar whenever AIS is on, with Encounters, Reports,
/// Anchored and Areas tabs. With nothing watched it says so and offers both
/// ways in: New area, and picking a charted area to watch from Object
/// information.
/// </summary>
internal sealed class WatchPanelViewModel : ViewModelBase
{
    /// <summary>The Encounters tab's index.</summary>
    public const int EncountersTab = 0;

    /// <summary>The Reports tab's index.</summary>
    public const int ReportsTab = 1;

    /// <summary>The Anchored tab's index.</summary>
    public const int AnchoredTab = 2;

    /// <summary>The Compliance tab's index.</summary>
    public const int ComplianceTab = 3;

    /// <summary>The Areas tab's index.</summary>
    public const int AreasTab = 4;

    private readonly WatchAreaState _state;
    private readonly WatchPanelActions _actions;
    private readonly Action<Action> _post;
    private int _selectedTab;
    private bool _wasEmpty;

    /// <summary>Creates the panel.</summary>
    /// <param name="state">The watch areas.</param>
    /// <param name="encounters">What the Encounters tab shows.</param>
    /// <param name="reports">What the Reports tab shows.</param>
    /// <param name="anchored">What the Anchored tab shows.</param>
    /// <param name="actions">What its buttons do outside it.</param>
    /// <param name="post">Runs an action on the UI thread; inline when omitted (tests).</param>
    /// <param name="compliance">Optional: what the Compliance tab shows.</param>
    public WatchPanelViewModel(
        WatchAreaState state, WatchEncountersViewModel encounters, WatchReportsViewModel reports, WatchAnchoredViewModel anchored,
        WatchPanelActions actions, Action<Action>? post = null, WatchComplianceViewModel? compliance = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(encounters);
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(anchored);
        ArgumentNullException.ThrowIfNull(actions);
        EncounterList = encounters;
        ReportList = reports;
        AnchoredList = anchored;
        ComplianceList = compliance;
        _state = state;
        _actions = actions;
        _post = post ?? (a => a());
        NewAreaCommand = new RelayCommand(() => _actions.Editor.BeginNewArea());
        PickOnChartCommand = new RelayCommand(() => _actions.PickOnChart());
        _wasEmpty = state.Current.IsEmpty;
        _selectedTab = _wasEmpty ? AreasTab : EncountersTab;
        _state.Changed += (_, _) => _post(Refresh);
        if (actions.Warnings is { } warnings)
            warnings.InForceChanged += (_, _) => _post(RefreshWarnings);
        EncounterList.PropertyChanged += (_, _) => CountEncounters();
        CountEncounters();
        ReportList.PropertyChanged += (_, _) => Reports.Count = ReportList.OverdueCount;
        Reports.Count = ReportList.OverdueCount;
        AnchoredList.PropertyChanged += (_, _) => Anchored.Count = AnchoredList.NewCount;
        Anchored.Count = AnchoredList.NewCount;
        if (ComplianceList is not null)
        {
            ComplianceList.PropertyChanged += (_, _) => OnComplianceChanged();
            Compliance.Count = ComplianceList.NewCount;
        }

        Refresh();
    }

    /// <summary>What the Encounters tab shows.</summary>
    public WatchEncountersViewModel EncounterList { get; }

    /// <summary>What the Reports tab shows.</summary>
    public WatchReportsViewModel ReportList { get; }

    /// <summary>What the Anchored tab shows.</summary>
    public WatchAnchoredViewModel AnchoredList { get; }

    /// <summary>What the Compliance tab shows, when configured.</summary>
    public WatchComplianceViewModel? ComplianceList { get; }

    /// <summary>The Encounters tab's header.</summary>
    public WatchTabHeader Encounters { get; } = new(Strings.Watch_Tab_Encounters);

    /// <summary>The Reports tab's header; it counts the overdue reports in the operator's sectors.</summary>
    public WatchTabHeader Reports { get; } = new(Strings.Watch_Tab_Reports);

    /// <summary>The Anchored tab's header; it counts the new anchor alerts in the operator's sectors.</summary>
    public WatchTabHeader Anchored { get; } = new(Strings.Watch_Tab_Anchored);

    /// <summary>The Compliance tab's header; it counts new chart-driven compliance violations.</summary>
    public WatchTabHeader Compliance { get; } = new(Strings.Watch_Tab_Compliance);

    /// <summary>The Areas tab's header; it never counts.</summary>
    public WatchTabHeader AreasHeader { get; } = new(Strings.Watch_Tab_Areas);

    /// <summary>The selected tab.</summary>
    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!SetProperty(ref _selectedTab, Math.Clamp(value, EncountersTab, AreasTab)))
                return;
            RaiseShows();
        }
    }

    /// <summary>Whether the segmented tabs are enabled: when watch areas exist, or chart compliance is unlocked (zero-drawing).</summary>
    public bool IsTabsEnabled => HasAreas || (ComplianceList is { } c && (c.IsEnabled || c.HasZones));

    /// <summary>Whether the "Nothing watched" prompt shows (no areas drawn, and either tabs are locked or the Areas tab is selected).</summary>
    public bool ShowsEmptyAreas => IsEmpty && (!IsTabsEnabled || _selectedTab == AreasTab);

    /// <summary>Whether the Encounters tab's content shows.</summary>
    public bool ShowsEncounters => IsTabsEnabled && _selectedTab == EncountersTab;

    /// <summary>Whether the Reports tab's content shows.</summary>
    public bool ShowsReports => IsTabsEnabled && _selectedTab == ReportsTab;

    /// <summary>Whether the Anchored tab's content shows.</summary>
    public bool ShowsAnchored => IsTabsEnabled && _selectedTab == AnchoredTab;

    /// <summary>Whether the Compliance tab's content shows.</summary>
    public bool ShowsCompliance => IsTabsEnabled && ComplianceList is not null && _selectedTab == ComplianceTab;

    /// <summary>Whether the Areas tab's content shows.</summary>
    public bool ShowsAreas => !IsEmpty && _selectedTab == AreasTab;

    /// <summary>Whether nothing is watched: the panel shows "Nothing watched" and the tabs are off.</summary>
    public bool IsEmpty => _state.Current.IsEmpty;

    /// <summary>Whether an area is watched.</summary>
    public bool HasAreas => !IsEmpty;

    /// <summary>The watch areas.</summary>
    public ObservableCollection<WatchAreaRowViewModel> Areas { get; } = [];

    /// <summary>"2 areas watched" under the Areas tab's buttons.</summary>
    public string AreasSummary => string.Format(CultureInfo.CurrentCulture, Strings.Watch_AreasSummaryFormat, Areas.Count);

    /// <summary>Whether tugs, pilots and tows are quiet near other vessels, in every area.</summary>
    public bool QuietServicePairs
    {
        get => _state.Current.QuietServicePairs;
        set => _state.SetQuietServicePairs(value);
    }

    /// <summary>Starts drawing a new area on the map.</summary>
    public IRelayCommand NewAreaCommand { get; }

    /// <summary>Turns Pick on to choose a charted area.</summary>
    public IRelayCommand PickOnChartCommand { get; }

    /// <summary>Shows an area's row in the Areas tab, such as one just watched.</summary>
    /// <param name="areaId">The area's id.</param>
    public void ShowArea(string areaId)
    {
        Refresh();
        if (Areas.Any(a => a.Id == areaId))
            SelectedTab = AreasTab;
    }

    private void RefreshWarnings()
    {
        foreach (var row in Areas)
            row.RefreshWarnings();
    }

    private void Refresh()
    {
        var snapshot = _state.Current;
        var rows = Areas.ToDictionary(a => a.Id);
        var next = snapshot.Entries
            .Select(e =>
            {
                if (rows.TryGetValue(e.Area.Id, out var row))
                {
                    row.Update(e, snapshot.MySectors);
                    return row;
                }

                return new WatchAreaRowViewModel(e, snapshot.MySectors, _state, _actions);
            })
            .ToList();
        if (!next.SequenceEqual(Areas))
        {
            Areas.Clear();
            foreach (var row in next)
                Areas.Add(row);
        }

        // The first area opens the Areas tab; the last one gone leaves "Nothing watched".
        if (_wasEmpty && !snapshot.IsEmpty)
            SelectedTab = AreasTab;
        _wasEmpty = snapshot.IsEmpty;
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsTabsEnabled));
        RaiseShows();
        OnPropertyChanged(nameof(HasAreas));
        OnPropertyChanged(nameof(AreasSummary));
        OnPropertyChanged(nameof(QuietServicePairs));
    }

    private void CountEncounters() => Encounters.Count = EncounterList.Mine.Count(r => r.IsNew);

    private void OnComplianceChanged()
    {
        if (ComplianceList is not null)
            Compliance.Count = ComplianceList.NewCount;
        OnPropertyChanged(nameof(IsTabsEnabled));
        RaiseShows();
    }

    private void RaiseShows()
    {
        OnPropertyChanged(nameof(ShowsEmptyAreas));
        OnPropertyChanged(nameof(ShowsEncounters));
        OnPropertyChanged(nameof(ShowsReports));
        OnPropertyChanged(nameof(ShowsAnchored));
        OnPropertyChanged(nameof(ShowsCompliance));
        OnPropertyChanged(nameof(ShowsAreas));
    }
}
