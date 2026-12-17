using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>What the Encounters tab uses besides the alerts.</summary>
internal sealed class WatchEncountersServices
{
    /// <summary>The loaded AIS layer, for the vessels' values.</summary>
    public required AisLayerSession Session { get; init; }

    /// <summary>The tags on vessels.</summary>
    public required VesselTagState Tags { get; init; }

    /// <summary>The user's Local/UTC setting.</summary>
    public required ITimeFormatProvider TimeFormat { get; init; }

    /// <summary>The clock.</summary>
    public required TimeProvider Time { get; init; }

    /// <summary>Runs an action on the UI thread later.</summary>
    public required Action<Action> Post { get; init; }

    /// <summary>Centres the map on a position.</summary>
    public required Action<GeoPosition> CenterOn { get; init; }
}

/// <summary>
/// The Watch panel's Encounters tab (shore watch design note P3): the close
/// approaches between vessels in the operator's sectors, then those in other
/// sectors, the selected one's detail, and the pairs kept quiet. It shows
/// <see cref="ITrafficAlertService"/>'s alerts and sends the responses to it.
/// </summary>
internal sealed class WatchEncountersViewModel : ViewModelBase
{
    private readonly ITrafficAlertService _alerts;
    private readonly WatchEncounterService _watch;
    private readonly SelectedEncounter _selection;
    private readonly WatchEncountersServices _services;
    private readonly Dictionary<TargetPair, WatchEncounterRow> _rows = [];
    private WatchEncounterRow? _selected;
    private bool _isUpdating;
    private bool _showsQuiet;
    private int _refreshPending;

    /// <summary>Creates the tab. Call it on the UI thread.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="watch">The encounters, for the quiet pairs and ignoring.</param>
    /// <param name="selection">The selected pair, shared with the map.</param>
    /// <param name="services">What else it uses.</param>
    public WatchEncountersViewModel(
        ITrafficAlertService alerts, WatchEncounterService watch, SelectedEncounter selection, WatchEncountersServices services)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(services);
        _alerts = alerts;
        _watch = watch;
        _selection = selection;
        _services = services;
        AcknowledgeCommand = new RelayCommand(() => WithSelected(r => _alerts.Acknowledge(r.Pair)));
        MuteCommand = new RelayCommand<int>(minutes => WithSelected(r => _alerts.Mute(r.Pair, TimeSpan.FromMinutes(minutes))));
        UnmuteCommand = new RelayCommand(() => WithSelected(r => _alerts.Unmute(r.Pair)));
        IgnoreCommand = new RelayCommand<int>(minutes =>
            WithSelected(r => _watch.Ignore(r.Pair, minutes > 0 ? TimeSpan.FromMinutes(minutes) : null)));
        UnignoreCommand = new RelayCommand<WatchQuietPair>(quiet =>
        {
            if (quiet is not null)
                _watch.Unignore(quiet.Pair);
        });
        ShowOnChartCommand = new RelayCommand(() => WithSelected(r => _services.CenterOn(r.Watch.Encounter.ClosestApproachPosition)));
        ToggleQuietCommand = new RelayCommand(() =>
        {
            _showsQuiet = !_showsQuiet;
            OnPropertyChanged(nameof(ShowsQuiet));
            OnPropertyChanged(nameof(ToggleQuietText));
        });
        _alerts.Changed += (_, _) => Refresh();
        _watch.Changed += (_, _) => ScheduleRefresh();
        _services.Tags.Changed += (_, _) => ScheduleRefresh();
        _services.TimeFormat.TimeFormatChanged += _ => ScheduleRefresh();
        _selection.Changed += (_, _) => ShowSelection();
        Refresh();
    }

    /// <summary>The close approaches in the operator's sectors, soonest first.</summary>
    public ObservableCollection<WatchEncounterRow> Mine { get; } = [];

    /// <summary>Those in other operators' sectors: grey and not counted.</summary>
    public ObservableCollection<WatchEncounterRow> Others { get; } = [];

    /// <summary>The pairs that don't alert.</summary>
    public ObservableCollection<WatchQuietPair> Quiet { get; } = [];

    /// <summary>Whether the operator's sectors have any.</summary>
    public bool HasMine => Mine.Count > 0;

    /// <summary>Whether other sectors have any.</summary>
    public bool HasOthers => Others.Count > 0;

    /// <summary>"2" beside "MY SECTORS".</summary>
    public string MineCountText => Mine.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>"1 · not counted" beside "OTHER SECTORS".</summary>
    public string OthersCountText => TrafficAlertText.Format(Strings.Watch_Encounters_OthersCountFormat, Others.Count);

    /// <summary>"No close approaches in your sectors", or that nothing is being watched.</summary>
    public string ClearTitle => _alerts.AreaWatch == AreaWatchState.Watching
        ? Strings.Watch_Encounters_ClearTitle
        : Strings.Watch_Encounters_NotWatchingTitle;

    /// <summary>"Checking 64 moving vessels in Inner harbour against Harbour · 0.20 NM, 6 min."</summary>
    public string ClearBody
    {
        get
        {
            if (_alerts.AreaWatch != AreaWatchState.Watching)
                return Strings.Tooltip_Traffic_NoInput;
            var traffic = _watch.Current;
            var vessels = traffic.MovingInMySectors == 1
                ? Strings.Watch_Encounters_MovingOne
                : TrafficAlertText.Format(Strings.Watch_Encounters_MovingFormat, traffic.MovingInMySectors);
            return traffic.Areas.Areas is [var only]
                ? TrafficAlertText.Format(
                    Strings.Watch_Encounters_CheckingFormat, vessels, only.Name, WatchLimitsChoice.Describe(only.Limits))
                : TrafficAlertText.Format(Strings.Watch_Encounters_CheckingSeveralFormat, vessels);
        }
    }

    /// <summary>The selected row of <see cref="Mine"/>.</summary>
    public WatchEncounterRow? SelectedMine
    {
        get => _selected is { } row && Mine.Contains(row) ? row : null;
        set => SelectFrom(Mine, value);
    }

    /// <summary>The selected row of <see cref="Others"/>.</summary>
    public WatchEncounterRow? SelectedOther
    {
        get => _selected is { } row && Others.Contains(row) ? row : null;
        set => SelectFrom(Others, value);
    }

    /// <summary>The selected row, or <see langword="null"/> when there's no detail to show.</summary>
    public WatchEncounterRow? Selected => _selected;

    /// <summary>Whether a row is selected.</summary>
    public bool HasSelected => _selected is not null;

    /// <summary>"Predicted 0.12 NM".</summary>
    public string? ClosestText => _selected is { } row
        ? TrafficAlertText.Format(Strings.Vessels_PredictedFormat, row.Distance)
        : null;

    /// <summary>"in 7 min (14:37)".</summary>
    public string? TimeText => _selected is { Alert.Assessment: var assessment } row
        ? TrafficAlertText.Format(Strings.Vessels_InAtFormat, row.Time, Clock(assessment.EvaluatedAt + assessment.Tcpa))
        : null;

    /// <summary>"Crossing".</summary>
    public string? GeometryText => _selected is { } row ? WatchEncounterRow.Geometry(row.Alert.Assessment.ColregsKind) : null;

    /// <summary>"Sector 2 · Inner harbour".</summary>
    public string? WhereText => _selected?.Watch.Encounter is { } encounter
        ? VesselText.Join(encounter.Sector?.Name, encounter.Area.Name)
        : null;

    /// <summary>"Harbour · 0.20 NM, 6 min".</summary>
    public string? LimitsText => _selected?.Watch.Encounter is { } encounter ? WatchLimitsChoice.Describe(encounter.Limits) : null;

    /// <summary>What was done about it and what follows, or <see langword="null"/>.</summary>
    public string? ResponseText => _selected switch
    {
        { IsMuted: true, Alert.MutedUntil: { } until } => TrafficAlertText.Format(Strings.Vessels_MutedUntilFormat, Clock(until)),
        { IsAcknowledged: true } => Strings.Vessels_AcknowledgedNote,
        { IsNew: true, Alert.IsCloserThanAcknowledged: true } => Strings.Vessels_CloserThanAcknowledged,
        _ => null,
    };

    /// <summary>The vessel named first.</summary>
    public WatchEncounterVessel First { get; } = new();

    /// <summary>The other vessel.</summary>
    public WatchEncounterVessel Second { get; } = new();

    /// <summary>Whether it can be acknowledged.</summary>
    public bool CanAcknowledge => _selected is { IsNew: true };

    /// <summary>Whether it can be muted. Those in other sectors make no messages to stop.</summary>
    public bool CanMute => _selected is { IsMine: true, IsMuted: false };

    /// <summary>Whether its mute can be ended.</summary>
    public bool CanUnmute => _selected is { IsMuted: true };

    /// <summary>Whether it can be ignored: not once a vessel is lost, when nothing is tracked to ignore.</summary>
    public bool CanIgnore => _selected is { Alert.IsSignalLost: false };

    /// <summary>Whether any pair is quiet.</summary>
    public bool HasQuiet => Quiet.Count > 0;

    /// <summary>"2 quiet pairs".</summary>
    public string QuietText => Quiet.Count == 1
        ? Strings.Watch_QuietPairOne
        : TrafficAlertText.Format(Strings.Watch_QuietPairsFormat, Quiet.Count);

    /// <summary>Whether the quiet pairs are listed.</summary>
    public bool ShowsQuiet => _showsQuiet;

    /// <summary>"Show" or "Hide".</summary>
    public string ToggleQuietText => _showsQuiet ? Strings.Watch_QuietPairs_Hide : Strings.Watch_QuietPairs_Show;

    /// <summary>Acknowledges the selected encounter.</summary>
    public IRelayCommand AcknowledgeCommand { get; }

    /// <summary>Mutes the selected encounter for a number of minutes.</summary>
    public IRelayCommand<int> MuteCommand { get; }

    /// <summary>Ends the selected encounter's mute.</summary>
    public IRelayCommand UnmuteCommand { get; }

    /// <summary>Ignores the selected pair for a number of minutes, or with 0 until a vessel leaves the area.</summary>
    public IRelayCommand<int> IgnoreCommand { get; }

    /// <summary>Stops ignoring a quiet pair.</summary>
    public IRelayCommand<WatchQuietPair> UnignoreCommand { get; }

    /// <summary>Centres the map on the selected encounter's closest approach.</summary>
    public IRelayCommand ShowOnChartCommand { get; }

    /// <summary>Lists the quiet pairs or hides them.</summary>
    public IRelayCommand ToggleQuietCommand { get; }

    private string Clock(DateTimeOffset time) => TimeFormatting.FormatClock(time.UtcDateTime, _services.TimeFormat.Current);

    private void WithSelected(Action<WatchEncounterRow> act)
    {
        if (_selected is { } row)
            act(row);
    }

    private void SelectFrom(ObservableCollection<WatchEncounterRow> list, WatchEncounterRow? row)
    {
        // A list clears its selection while its rows move, and when a row of the other list is selected.
        if (_isUpdating || (row is null && (_selected is not { } current || !list.Contains(current))))
            return;
        _selection.Select(row?.Pair);
    }

    private void ShowSelection()
    {
        var row = _selection.Pair is { } pair ? _rows.GetValueOrDefault(pair) : null;
        if (ReferenceEquals(row, _selected))
            return;
        _selected = row;
        UpdateVessels(FeaturesOf(row is null ? [] : [row.Pair]));
        OnPropertyChanged(string.Empty);
    }

    private void ScheduleRefresh()
    {
        if (Interlocked.Exchange(ref _refreshPending, 1) != 0)
            return;
        _services.Post(() =>
        {
            Volatile.Write(ref _refreshPending, 0);
            Refresh();
        });
    }

    private void Refresh()
    {
        var now = _services.Time.GetUtcNow();
        var traffic = _watch.Current;
        TrafficAlert[] alerts = [.. _alerts.Alerts.Concat(_alerts.OtherSectorAlerts).Where(a => a.Watch is not null)];
        var features = FeaturesOf(
        [
            .. alerts.Select(a => a.Subject.Pair).OfType<TargetPair>(),
            .. traffic.Quiet.Select(q => q.Pair),
            .. traffic.Ignored.Select(i => i.Pair),
        ]);

        var mine = new List<WatchEncounterRow>();
        var others = new List<WatchEncounterRow>();
        foreach (var alert in alerts)
        {
            if (alert is not { Subject.Pair: { } pair, Watch: { } watch })
                continue;
            if (!_rows.TryGetValue(pair, out var row))
                _rows[pair] = row = new WatchEncounterRow(pair, alert, watch);
            row.Update(
                alert, watch, [.. ChipsOf(watch.First.Id, features).Concat(ChipsOf(watch.Second.Id, features)).Distinct()], now);
            (watch.IsMine ? mine : others).Add(row);
        }

        foreach (var gone in _rows.Keys.Except(mine.Concat(others).Select(r => r.Pair)).ToArray())
            _rows.Remove(gone);

        _isUpdating = true;
        try
        {
            Arrange(Mine, mine);
            Arrange(Others, others);
            Arrange(Quiet, QuietPairs(traffic, features));
        }
        finally
        {
            _isUpdating = false;
        }

        _selected = _selection.Pair is { } selected ? _rows.GetValueOrDefault(selected) : null;
        UpdateVessels(features);
        OnPropertyChanged(string.Empty);
        if (_selected is null)
            _selection.Select(null);
    }

    private void UpdateVessels(Dictionary<TargetId, DynamicFeature> features)
    {
        if (_selected is not { Watch: var watch })
            return;
        Show(First, watch.First);
        Show(Second, watch.Second);

        void Show(WatchEncounterVessel shown, WatchAlertVessel vessel) => shown.Update(
            vessel.Name,
            features.GetValueOrDefault(vessel.Id) is { } feature ? VesselSnapshot.From(feature, own: null) : null,
            ChipsOf(vessel.Id, features));
    }

    private List<WatchQuietPair> QuietPairs(WatchTraffic traffic, Dictionary<TargetId, DynamicFeature> features)
    {
        var pairs = new List<WatchQuietPair>();
        foreach (var ignored in traffic.Ignored)
        {
            pairs.Add(ToQuiet(ignored.Pair, isIgnored: true, ignored.Until is { } until
                ? TrafficAlertText.Format(Strings.Watch_Quiet_IgnoredUntilFormat, Clock(until))
                : Strings.Watch_Quiet_IgnoredInArea));
        }

        foreach (var service in traffic.Quiet.Where(q => q.Quiet == AreaEncounterQuiet.ServiceCraft))
            pairs.Add(ToQuiet(service.Pair, isIgnored: false, Strings.Watch_Quiet_ServiceCraft));
        return [.. pairs.OrderBy(p => p.Title, StringComparer.CurrentCulture)];

        WatchQuietPair ToQuiet(TargetPair pair, bool isIgnored, string reason)
        {
            string[] names = [.. new[] { NameOf(pair.First, features), NameOf(pair.Second, features) }
                .Order(StringComparer.CurrentCulture)];
            return new WatchQuietPair(
                pair,
                TrafficAlertText.Format(Strings.Watch_PairFormat, names[0], names[1]),
                reason,
                isIgnored,
                TrafficAlertText.Format(
                    Strings.Label_Watch_StopIgnoringFormat,
                    TrafficAlertText.Format(Strings.Watch_PairSpokenFormat, names[0], names[1])));
        }
    }

    private Dictionary<TargetId, DynamicFeature> FeaturesOf(IReadOnlyList<TargetPair> pairs)
    {
        var found = new Dictionary<TargetId, DynamicFeature>();
        if (pairs.Count == 0 || _services.Session.Current is not { } source)
            return found;
        var wanted = pairs.SelectMany(p => new[] { p.First, p.Second }).ToHashSet();
        foreach (var feature in source.CurrentFeatures)
        {
            var id = new TargetId(feature.Id);
            if (wanted.Contains(id))
                found[id] = feature;
        }

        return found;
    }

    private IReadOnlyList<VesselTagChip> ChipsOf(TargetId id, Dictionary<TargetId, DynamicFeature> features) =>
        features.GetValueOrDefault(id) is { } feature && VesselSnapshot.From(feature, own: null) is { } vessel
            ? VesselTagChip.From(_services.Tags.TagsOf(vessel.Mmsi, vessel.TagFacts))
            : [];

    private static string NameOf(TargetId id, Dictionary<TargetId, DynamicFeature> features) =>
        features.GetValueOrDefault(id) is { } feature && VesselSnapshot.From(feature, own: null) is { } vessel
            ? VesselText.Name(vessel.Name, vessel.Mmsi)
            : id.Value;

    // Moves what's there rather than refilling the list, so the rows keep the focus.
    private static void Arrange<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(list[i]))
                list.RemoveAt(i);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var at = list.IndexOf(wanted[i]);
            if (at < 0)
                list.Insert(i, wanted[i]);
            else if (at != i)
                list.Move(at, i);
        }
    }
}
