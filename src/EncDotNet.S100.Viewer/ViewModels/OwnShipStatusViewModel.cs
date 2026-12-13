using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The status bar's own-ship cell (own-ship UX design P8, decision Q5): a
/// compact cell, shown whenever own ship is on, with the ship glyph, a source
/// tag (SIM, TRK while following a route, or AIS while shadowing a vessel,
/// P7) and two values: "057° 9.0 kn" under way, "STOP 045°" when held,
/// "XTE 0.03 S" in Track. Position, COG, SOG and the
/// engine order are in its tooltip; clicking it opens the Own ship panel. In
/// a narrow status bar only the glyph and tag show.
/// </summary>
internal sealed class OwnShipStatusViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(500);

    private readonly IOwnShipPositionProvider _provider;
    private readonly IOwnShipHelmState _state;
    private readonly ViewerSettingsService _settings;
    private readonly IOwnShipVesselLink _vesselLink;
    private readonly DispatcherTimer? _timer;
    private int _dirty;
    private bool _showsValues = true;
    private string _tag = string.Empty;
    private string _text = string.Empty;
    private string _tooltip = string.Empty;

    /// <summary>Creates the cell.</summary>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="state">Its engine order and ordered course.</param>
    /// <param name="settings">Whether own ship is on.</param>
    /// <param name="vesselLink">The AIS vessel own ship started from or shadows.</param>
    /// <param name="openPanel">Opens the Own ship panel.</param>
    public OwnShipStatusViewModel(
        IOwnShipPositionProvider provider,
        IOwnShipHelmState state,
        ViewerSettingsService settings,
        IOwnShipVesselLink vesselLink,
        Action openPanel)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(vesselLink);
        ArgumentNullException.ThrowIfNull(openPanel);
        _provider = provider;
        _state = state;
        _settings = settings;
        _vesselLink = vesselLink;
        OpenCommand = new RelayCommand(openPanel);

        _provider.Updated += OnUpdated;
        _vesselLink.Changed += OnVesselLinkChanged;
        _settings.OwnShipOverlayEnabledChanged += OnEnabledChanged;
        if (Application.Current is not null)
        {
            _timer = new DispatcherTimer { Interval = RefreshInterval };
            _timer.Tick += (_, _) =>
            {
                if (Interlocked.Exchange(ref _dirty, 0) == 1)
                    Refresh();
            };
            _timer.Start();
        }
        Refresh();
    }

    /// <summary>Whether own ship is on.</summary>
    public bool IsVisible => _settings.OwnShipOverlayEnabled;

    /// <summary>Whether the two values show; false when the status bar is short of room.</summary>
    public bool ShowsValues
    {
        get => _showsValues;
        set => SetProperty(ref _showsValues, value);
    }

    /// <summary>"SIM", "TRK" while following a route, or "AIS" while shadowing a vessel.</summary>
    public string Tag
    {
        get => _tag;
        private set => SetProperty(ref _tag, value);
    }

    /// <summary>"057° 9.0 kn", "STOP 045°" or "XTE 0.03 S".</summary>
    public string Text
    {
        get => _text;
        private set
        {
            if (SetProperty(ref _text, value))
                OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>"Own ship: 057° 9.0 kn".</summary>
    public string AccessibleName =>
        string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_AccessibleNameFormat, _text);

    /// <summary>What own ship is, where, and its course, speed and order; click to open.</summary>
    public string Tooltip
    {
        get => _tooltip;
        private set => SetProperty(ref _tooltip, value);
    }

    /// <summary>Opens the Own ship panel.</summary>
    public ICommand OpenCommand { get; }

    /// <summary>Re-reads the fix and the orders.</summary>
    internal void Refresh()
    {
        Interlocked.Exchange(ref _dirty, 0);
        OnPropertyChanged(nameof(IsVisible));
        var vessel = _vesselLink.Status;
        var track = _state.Track;
        Tag = vessel is { IsShadowing: true } ? Strings.OwnShipStatus_TagAis
            : track is not null ? Strings.OwnShipStatus_TagTrack
            : Strings.OwnShipStatus_TagSimulated;

        var fix = _provider.Current;
        var order = _state.EngineOrder;
        var cog = fix?.CourseOverGround?.TotalDegrees ?? _state.OrderedCourseDeg;
        var sog = (fix?.SpeedOverGround ?? Speed.Zero).TotalKnots;
        Text = track is not null
            ? OwnShipText.CrossTrack(Strings.OwnShipStatus_TrackFormat, track.CrossTrackMetres)
            : order == EngineOrder.Stop && sog < 0.05
            ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_StoppedFormat, OwnShipText.Order(EngineOrder.Stop), OwnShipText.Degrees(_state.OrderedCourseDeg))
            : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_UnderWayFormat, OwnShipText.Degrees(cog), sog);

        var title = vessel is null
            ? Strings.OwnShipStatus_TooltipSimulated
            : string.Format(
                CultureInfo.CurrentCulture,
                vessel.IsShadowing ? Strings.OwnShipStatus_TooltipShadowingFormat : Strings.OwnShipStatus_TooltipStartedFromFormat,
                VesselText.Name(vessel.Name, vessel.Mmsi));
        if (vessel is not null && OwnShipText.VesselState(vessel) is { Length: > 0 } state)
            title = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_TooltipVesselStateFormat, title, state);
        var position = fix is null ? LatLonFormatter.Placeholder : LatLonFormatter.Format(fix.Latitude, fix.Longitude);
        Tooltip = string.Format(
            CultureInfo.CurrentCulture,
            Strings.OwnShipStatus_TooltipFormat,
            title,
            position,
            SteerableOwnShipPositionProvider.Normalize360(cog),
            sog,
            OwnShipText.Order(order));
        if (track is not null)
        {
            Tooltip = string.Join(
                Environment.NewLine,
                Tooltip,
                string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.OwnShipStatus_TooltipTrackFormat,
                    OwnShipText.RouteName(track.RouteName),
                    track.NextWaypointLabel,
                    Quantities.Length.FromMetres(track.DistanceToNextMetres).TotalNauticalMiles));
        }
    }

    private void OnUpdated(object? sender, OwnShipPosition? position)
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
    }

    private void OnVesselLinkChanged(object? sender, EventArgs e) => OnUpdated(sender, null);

    private void OnEnabledChanged(bool enabled) => OnPropertyChanged(nameof(IsVisible));

    /// <inheritdoc />
    public void Dispose()
    {
        _provider.Updated -= OnUpdated;
        _vesselLink.Changed -= OnVesselLinkChanged;
        _settings.OwnShipOverlayEnabledChanged -= OnEnabledChanged;
        _timer?.Stop();
    }
}
