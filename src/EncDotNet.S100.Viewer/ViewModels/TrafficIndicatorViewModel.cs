using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The status bar's TRAFFIC cell: how many close approaches there are or, with
/// none, whether anything is being watched. With watch areas it also counts
/// the encounters in the operator's sectors. Filled while an alert is new,
/// outlined once all are acknowledged or muted, amber while not watching, and
/// gone while AIS targets aren't added. It opens Vessels or Watch or, when a
/// switch is off and nothing else is watched, offers to turn it on.
/// </summary>
internal sealed class TrafficIndicatorViewModel : ViewModelBase
{
    private readonly ITrafficAlertService _alerts;
    private readonly Action _openVessels;
    private readonly Action _openWatch;
    private readonly Action _turnOnOwnShip;
    private readonly Action _turnOnAlerts;
    private Counts _ownShip;
    private Counts _watched;
    private TrafficWatchState _watch;
    private AreaWatchState _areaWatch;
    private string _tooltip = string.Empty;
    private bool _showsLabel = true;

    /// <summary>Creates the cell.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="openVessels">Opens the Vessels panel.</param>
    /// <param name="openWatch">Opens the Watch panel's Encounters tab.</param>
    /// <param name="turnOnOwnShip">Turns own ship on.</param>
    /// <param name="turnOnAlerts">Turns close approach alerts on.</param>
    public TrafficIndicatorViewModel(
        ITrafficAlertService alerts, Action openVessels, Action openWatch, Action turnOnOwnShip, Action turnOnAlerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(openVessels);
        ArgumentNullException.ThrowIfNull(openWatch);
        ArgumentNullException.ThrowIfNull(turnOnOwnShip);
        ArgumentNullException.ThrowIfNull(turnOnAlerts);
        _alerts = alerts;
        _openVessels = openVessels;
        _openWatch = openWatch;
        _turnOnOwnShip = turnOnOwnShip;
        _turnOnAlerts = turnOnAlerts;
        OpenVesselsCommand = new RelayCommand(openVessels);
        OpenCommand = new RelayCommand(Open);
        FixCommand = new RelayCommand(Fix);
        _alerts.Changed += (_, _) => Update();
        Update();
    }

    /// <summary>Whether AIS targets are added.</summary>
    public bool IsVisible => _watch != TrafficWatchState.NotAvailable || HasAreas;

    /// <summary>Whether an alert is new.</summary>
    public bool HasNew => _ownShip.New + _watched.New > 0;

    /// <summary>Whether there are alerts and all are acknowledged or muted.</summary>
    public bool IsQuiet => Total > 0 && !HasNew;

    /// <summary>Whether there are no alerts because something that should be watched isn't.</summary>
    public bool IsNotWatching => Total == 0
        && (HasAreas ? !IsAreaWatched || IsOwnShipMissed : _watch != TrafficWatchState.Watching);

    /// <summary>Whether the "TRAFFIC" label shows; false when the status bar is short of room.</summary>
    public bool ShowsLabel
    {
        get => _showsLabel;
        set => SetProperty(ref _showsLabel, value);
    }

    /// <summary>
    /// "3 close approaches · 1 new", "None within limits" or "Not watching:
    /// own ship off"; with watch areas "1 new · 2 encounters", "Watch clear"
    /// or "Own ship 1 · Watch 3, 1 new".
    /// </summary>
    public string Text => !HasAreas ? OwnShipText : IsWatchOnly ? WatchText : BothText;

    /// <summary>"Traffic: 3 close approaches · 1 new".</summary>
    public string AccessibleName => TrafficAlertText.Format(Strings.Traffic_AccessibleNameFormat, Text);

    /// <summary>Why nothing is watched, the alerts by sector, and what a click does.</summary>
    public string Tooltip => _tooltip;

    /// <summary>Whether the reason is a switch the cell can turn on. Not with watch areas: own ship is off on purpose ashore.</summary>
    public bool HasFix => !HasAreas && _watch is (TrafficWatchState.AlertsOff or TrafficWatchState.OwnShipOff);

    /// <summary>"Turn on own ship".</summary>
    public string FixText => _watch == TrafficWatchState.AlertsOff ? Strings.Traffic_TurnOnAlerts : Strings.Traffic_TurnOnOwnShip;

    /// <summary>Opens the Vessels panel.</summary>
    public ICommand OpenVesselsCommand { get; }

    /// <summary>Opens the panel that has what the cell shows: Watch, unless it's own ship's.</summary>
    public ICommand OpenCommand { get; }

    /// <summary>Turns on what's off.</summary>
    public ICommand FixCommand { get; }

    private int Total => _ownShip.Total + _watched.Total;

    private bool HasAreas => _areaWatch != AreaWatchState.None;

    private bool IsAreaWatched => _areaWatch == AreaWatchState.Watching;

    // Own ship is on with its alerts, but nothing covers the water around it.
    private bool IsOwnShipMissed => _watch == TrafficWatchState.OwnShipOutsideArea;

    private bool IsWatchOnly => _ownShip.Total == 0
        && _watch is (TrafficWatchState.NotAvailable or TrafficWatchState.AlertsOff or TrafficWatchState.OwnShipOff);

    private bool OpensVessels => !HasAreas || _ownShip.New > 0 || (_ownShip.Total > 0 && _watched.Total == 0);

    private string OwnShipText
    {
        get
        {
            if (_ownShip.Total == 0)
            {
                return _watch == TrafficWatchState.Watching
                    ? Strings.Traffic_NoneWithinLimits
                    : TrafficAlertText.Format(Strings.Traffic_NotWatchingFormat, Reason);
            }

            var text = _ownShip.Total == 1
                ? Strings.Traffic_CloseApproachOne
                : TrafficAlertText.Format(Strings.Traffic_CloseApproachesFormat, _ownShip.Total);
            if (_ownShip.New > 0)
                text = TrafficAlertText.Format(Strings.Traffic_WithNewFormat, text, _ownShip.New);
            return _watch == TrafficWatchState.Watching
                ? text
                : TrafficAlertText.Format(Strings.Traffic_WithNotWatchingFormat, text);
        }
    }

    private string WatchText
    {
        get
        {
            if (_watched.Total == 0)
            {
                return IsAreaWatched
                    ? Strings.Traffic_WatchClear
                    : TrafficAlertText.Format(Strings.Traffic_NotWatchingFormat, Strings.Traffic_Reason_NoInput);
            }

            var text = Encounters(_watched.Total);
            if (_watched.New > 0)
                text = TrafficAlertText.Format(Strings.Traffic_NewFirstFormat, _watched.New, text);
            return IsAreaWatched ? text : TrafficAlertText.Format(Strings.Traffic_WithNotWatchingFormat, text);
        }
    }

    private string BothText
    {
        get
        {
            if (Total == 0 && !IsAreaWatched)
                return TrafficAlertText.Format(Strings.Traffic_NotWatchingFormat, Strings.Traffic_Reason_NoInput);
            if (Total == 0 && !IsOwnShipMissed)
                return Strings.Traffic_NoneWithinLimits;
            var text = Total == 0 ? Strings.Traffic_WatchClear : VesselText.Join(
                IsOwnShipMissed && _ownShip.Total == 0 ? null : Part(Strings.Traffic_OwnShipCountFormat, _ownShip),
                Part(Strings.Traffic_WatchCountFormat, _watched));
            return !IsAreaWatched ? TrafficAlertText.Format(Strings.Traffic_WithNotWatchingFormat, text)
                : IsOwnShipMissed ? TrafficAlertText.Format(Strings.Traffic_WithOwnShipNotWatchedFormat, text)
                : text;
        }
    }

    private string Reason => _watch switch
    {
        TrafficWatchState.AlertsOff => Strings.Traffic_Reason_AlertsOff,
        TrafficWatchState.OwnShipOff => Strings.Traffic_Reason_OwnShipOff,
        TrafficWatchState.NoInputReceiving => Strings.Traffic_Reason_NoInput,
        _ => Strings.Traffic_Reason_OutsideArea,
    };

    private static string Part(string format, Counts counts)
    {
        var text = TrafficAlertText.Format(format, counts.Total);
        return counts.New > 0 ? TrafficAlertText.Format(Strings.Traffic_CountWithNewFormat, text, counts.New) : text;
    }

    private static string Encounters(int count) => count == 1
        ? Strings.Traffic_EncounterOne
        : TrafficAlertText.Format(Strings.Traffic_EncountersFormat, count);

    private void Open()
    {
        if (OpensVessels)
            _openVessels();
        else
            _openWatch();
    }

    private void Fix()
    {
        if (_watch == TrafficWatchState.AlertsOff)
            _turnOnAlerts();
        else if (_watch == TrafficWatchState.OwnShipOff)
            _turnOnOwnShip();
    }

    private string ToTooltip()
    {
        var reason = _watch switch
        {
            TrafficWatchState.AlertsOff => Strings.Tooltip_Traffic_AlertsOff,
            TrafficWatchState.OwnShipOff => Strings.Tooltip_Traffic_OwnShipOff,
            TrafficWatchState.NoInputReceiving => Strings.Tooltip_Traffic_NoInput,
            TrafficWatchState.OwnShipOutsideArea => Strings.Tooltip_Traffic_OutsideArea,
            _ => null,
        };
        if (!HasAreas)
            return reason ?? Strings.Tooltip_Traffic;

        var lines = new List<string>();
        if (!IsAreaWatched)
            lines.Add(Strings.Tooltip_Traffic_NoInput);
        else if (IsOwnShipMissed)
            lines.Add(Strings.Tooltip_Traffic_OutsideArea);
        if (_ownShip.Total > 0)
            lines.Add(Part(Strings.Traffic_OwnShipCountFormat, _ownShip));
        foreach (var (place, counts) in ByPlace(_alerts.Alerts))
        {
            var text = Encounters(counts.Total);
            if (counts.New > 0)
                text = TrafficAlertText.Format(Strings.Traffic_CountWithNewFormat, text, counts.New);
            lines.Add(TrafficAlertText.Format(Strings.Tooltip_Traffic_MySectorFormat, place, text));
        }

        if (_watched.Total == 0 && IsAreaWatched)
            lines.Add(Strings.Watch_Encounters_ClearTitle);
        foreach (var (place, counts) in ByPlace(_alerts.OtherSectorAlerts))
            lines.Add(TrafficAlertText.Format(Strings.Tooltip_Traffic_OtherSectorFormat, place, Encounters(counts.Total)));
        lines.Add(OpensVessels ? Strings.Tooltip_Traffic_ClickVessels : Strings.Tooltip_Traffic_ClickWatch);
        return string.Join(Environment.NewLine, lines);
    }

    private static IEnumerable<(string Place, Counts Counts)> ByPlace(IReadOnlyList<TrafficAlert> alerts) =>
        alerts
            .Where(a => a.Watch is not null)
            .GroupBy(a => a.Watch is { } watch ? TrafficAlertText.Place(watch) : string.Empty)
            .OrderBy(g => g.Key, StringComparer.CurrentCulture)
            .Select(g => (g.Key, Counts.Of(g)));

    private void Update()
    {
        var before = (_ownShip, _watched, _watch, _areaWatch, _tooltip);
        _ownShip = Counts.Of(_alerts.Alerts.Where(a => a.Watch is null));
        _watched = Counts.Of(_alerts.Alerts.Where(a => a.Watch is not null));
        _watch = _alerts.WatchState;
        _areaWatch = _alerts.AreaWatch;
        _tooltip = ToTooltip();
        if (before != (_ownShip, _watched, _watch, _areaWatch, _tooltip))
            OnPropertyChanged(string.Empty);
    }

    /// <summary>How many alerts, and how many of them are new.</summary>
    private readonly record struct Counts(int Total, int New)
    {
        public static Counts Of(IEnumerable<TrafficAlert> alerts)
        {
            var list = alerts.ToList();
            return new Counts(list.Count, list.Count(a => a.Response == TrafficAlertResponse.New));
        }
    }
}
