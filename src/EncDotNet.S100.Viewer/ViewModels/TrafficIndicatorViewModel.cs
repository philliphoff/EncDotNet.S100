using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The status bar's TRAFFIC cell: how many close approaches there are or, with
/// none, whether anything is being watched. Filled while an alert is new,
/// outlined once all are acknowledged or muted, amber while not watching, and
/// gone while AIS targets aren't added. It opens Vessels or, when a switch is
/// off, offers to turn it on.
/// </summary>
internal sealed class TrafficIndicatorViewModel : ViewModelBase
{
    private readonly ITrafficAlertService _alerts;
    private readonly Action _turnOnOwnShip;
    private readonly Action _turnOnAlerts;
    private int _total;
    private int _new;
    private TrafficWatchState _watch;
    private bool _showsLabel = true;

    /// <summary>Creates the cell.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="openVessels">Opens the Vessels panel.</param>
    /// <param name="turnOnOwnShip">Turns own ship on.</param>
    /// <param name="turnOnAlerts">Turns close approach alerts on.</param>
    public TrafficIndicatorViewModel(ITrafficAlertService alerts, Action openVessels, Action turnOnOwnShip, Action turnOnAlerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(openVessels);
        ArgumentNullException.ThrowIfNull(turnOnOwnShip);
        ArgumentNullException.ThrowIfNull(turnOnAlerts);
        _alerts = alerts;
        _turnOnOwnShip = turnOnOwnShip;
        _turnOnAlerts = turnOnAlerts;
        OpenVesselsCommand = new RelayCommand(openVessels);
        FixCommand = new RelayCommand(Fix);
        _alerts.Changed += (_, _) => Update();
        Update();
    }

    /// <summary>Whether AIS targets are added.</summary>
    public bool IsVisible => _watch != TrafficWatchState.NotAvailable;

    /// <summary>Whether an alert is new.</summary>
    public bool HasNew => _new > 0;

    /// <summary>Whether there are alerts and all are acknowledged or muted.</summary>
    public bool IsQuiet => _total > 0 && _new == 0;

    /// <summary>Whether there are no alerts because nothing is watched.</summary>
    public bool IsNotWatching => _total == 0 && _watch != TrafficWatchState.Watching;

    /// <summary>Whether the "TRAFFIC" label shows; false when the status bar is short of room.</summary>
    public bool ShowsLabel
    {
        get => _showsLabel;
        set => SetProperty(ref _showsLabel, value);
    }

    /// <summary>"3 close approaches · 1 new", "None within limits" or "Not watching: own ship off".</summary>
    public string Text
    {
        get
        {
            if (_total == 0)
            {
                return _watch == TrafficWatchState.Watching
                    ? Strings.Traffic_NoneWithinLimits
                    : TrafficAlertText.Format(Strings.Traffic_NotWatchingFormat, Reason);
            }

            var text = _total == 1
                ? Strings.Traffic_CloseApproachOne
                : TrafficAlertText.Format(Strings.Traffic_CloseApproachesFormat, _total);
            if (_new > 0)
                text = TrafficAlertText.Format(Strings.Traffic_WithNewFormat, text, _new);
            return _watch == TrafficWatchState.Watching
                ? text
                : TrafficAlertText.Format(Strings.Traffic_WithNotWatchingFormat, text);
        }
    }

    /// <summary>"Traffic: 3 close approaches · 1 new".</summary>
    public string AccessibleName => TrafficAlertText.Format(Strings.Traffic_AccessibleNameFormat, Text);

    /// <summary>Why nothing is watched, or what a click does.</summary>
    public string Tooltip => _watch switch
    {
        TrafficWatchState.AlertsOff => Strings.Tooltip_Traffic_AlertsOff,
        TrafficWatchState.OwnShipOff => Strings.Tooltip_Traffic_OwnShipOff,
        TrafficWatchState.NoInputReceiving => Strings.Tooltip_Traffic_NoInput,
        TrafficWatchState.OwnShipOutsideArea => Strings.Tooltip_Traffic_OutsideArea,
        _ => Strings.Tooltip_Traffic,
    };

    /// <summary>Whether the reason is a switch the cell can turn on.</summary>
    public bool HasFix => _watch is TrafficWatchState.AlertsOff or TrafficWatchState.OwnShipOff;

    /// <summary>"Turn on own ship".</summary>
    public string FixText => _watch == TrafficWatchState.AlertsOff ? Strings.Traffic_TurnOnAlerts : Strings.Traffic_TurnOnOwnShip;

    /// <summary>Opens the Vessels panel.</summary>
    public ICommand OpenVesselsCommand { get; }

    /// <summary>Turns on what's off.</summary>
    public ICommand FixCommand { get; }

    private string Reason => _watch switch
    {
        TrafficWatchState.AlertsOff => Strings.Traffic_Reason_AlertsOff,
        TrafficWatchState.OwnShipOff => Strings.Traffic_Reason_OwnShipOff,
        TrafficWatchState.NoInputReceiving => Strings.Traffic_Reason_NoInput,
        _ => Strings.Traffic_Reason_OutsideArea,
    };

    private void Fix()
    {
        if (_watch == TrafficWatchState.AlertsOff)
            _turnOnAlerts();
        else if (_watch == TrafficWatchState.OwnShipOff)
            _turnOnOwnShip();
    }

    private void Update()
    {
        var total = _alerts.Alerts.Count;
        var fresh = _alerts.Alerts.Count(a => a.Response == TrafficAlertResponse.New);
        if ((total, fresh, _alerts.WatchState) == (_total, _new, _watch))
            return;
        (_total, _new, _watch) = (total, fresh, _alerts.WatchState);
        OnPropertyChanged(string.Empty);
    }
}
