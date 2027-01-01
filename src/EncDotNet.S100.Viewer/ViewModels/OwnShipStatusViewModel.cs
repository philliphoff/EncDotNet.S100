using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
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
    private readonly IOwnShipSourceController? _sourceController;
    private readonly TimeProvider _time;
    private readonly IOwnShipLookAhead? _lookAhead;
    private readonly IMarinerSettingsProvider? _mariner;
    private readonly DispatcherTimer? _timer;
    private int _dirty;
    private bool _showsValues = true;
    private string _tag = string.Empty;
    private bool _isWarningTag;
    private string _text = string.Empty;
    private string _tooltip = string.Empty;

    /// <summary>Creates the cell.</summary>
    /// <param name="provider">Own ship's live fix.</param>
    /// <param name="state">Its engine order and ordered course.</param>
    /// <param name="settings">Whether own ship is on.</param>
    /// <param name="vesselLink">The AIS vessel own ship started from or shadows.</param>
    /// <param name="openPanel">Opens the Own ship panel.</param>
    /// <param name="sourceController">Optional live position source controller.</param>
    /// <param name="timeProvider">Clock for fix age display; defaults to <see cref="TimeProvider.System"/>.</param>
    /// <param name="lookAhead">Optional own-ship live UKC and look-ahead service.</param>
    /// <param name="mariner">Optional mariner depth unit settings.</param>
    public OwnShipStatusViewModel(
        IOwnShipPositionProvider provider,
        IOwnShipHelmState state,
        ViewerSettingsService settings,
        IOwnShipVesselLink vesselLink,
        Action openPanel,
        IOwnShipSourceController? sourceController = null,
        TimeProvider? timeProvider = null,
        IOwnShipLookAhead? lookAhead = null,
        IMarinerSettingsProvider? mariner = null)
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
        _sourceController = sourceController;
        _time = timeProvider ?? TimeProvider.System;
        _lookAhead = lookAhead;
        _mariner = mariner;
        OpenCommand = new RelayCommand(openPanel);

        _provider.Updated += OnUpdated;
        _vesselLink.Changed += OnVesselLinkChanged;
        if (_sourceController is not null)
            _sourceController.SourceChanged += OnSourceChanged;
        if (_lookAhead is not null)
            _lookAhead.Changed += OnLookAheadChanged;
        if (_mariner is not null)
            _mariner.Changed += OnMarinerChanged;
        _settings.OwnShipOverlayEnabledChanged += OnEnabledChanged;
        if (Application.Current is not null)
        {
            _timer = new DispatcherTimer { Interval = RefreshInterval };
            _timer.Tick += (_, _) =>
            {
                if (Interlocked.Exchange(ref _dirty, 0) == 1
                    || (_sourceController is { IsPositionInput: true } && _settings.OwnShipOverlayEnabled))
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

    /// <summary>"SIM", "TRK" while following a route, "AIS" while shadowing a vessel, or "GPS" / "NO FIX" / "STALE" in live mode.</summary>
    public string Tag
    {
        get => _tag;
        private set => SetProperty(ref _tag, value);
    }

    /// <summary>Whether the tag indicates a warning condition (<c>NO FIX</c> or <c>STALE</c>).</summary>
    public bool IsWarningTag
    {
        get => _isWarningTag;
        private set => SetProperty(ref _isWarningTag, value);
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

        if (_sourceController is { IsPositionInput: true } controller)
        {
            RefreshLive(controller);
            ApplyLookAheadStatus();
            return;
        }

        IsWarningTag = false;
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

        ApplyLookAheadStatus();
    }

    private void ApplyLookAheadStatus()
    {
        if (_lookAhead?.Current is not { IsEnabled: true, Assessment: { } assessment } snapshot)
            return;

        var unit = _mariner?.Current.DepthUnit ?? DepthUnit.Metres;
        var ukc = OwnShipLookAheadText.UnderHullUkc(assessment.UnderHull, unit);
        var summary = OwnShipLookAheadText.StatusSummary(snapshot, hasPosition: true);
        var line = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_TooltipUkcFormat, ukc, summary);
        Tooltip = string.Join(Environment.NewLine, Tooltip, line);

        if (snapshot.ActiveAlerts.Any(static a => !a.IsAcknowledged && a.Severity >= LiveUkcSeverity.Warning))
            IsWarningTag = true;
    }

    private void RefreshLive(IOwnShipSourceController controller)
    {
        var liveFix = controller.LastLiveFix;
        var isStale = controller.IsLiveFixStale;
        var sourceName = controller.ActiveProviderName ?? controller.LastLiveFixProviderName;
        var title = string.IsNullOrWhiteSpace(sourceName)
            ? Strings.OwnShipStatus_TooltipLiveDefault
            : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_TooltipLiveFormat, sourceName);

        if (liveFix is null)
        {
            Tag = Strings.OwnShipStatus_TagNoFix;
            IsWarningTag = true;
            Text = Strings.OwnShipStatus_NoFixText;
            var stateText = controller.HasConfiguredProviders
                ? OwnShipText.LiveConnectionState(controller.ConnectionState)
                : Strings.OwnShipPanel_LiveNoEnabledInputs;
            Tooltip = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_TooltipLiveNoFixFormat, title, stateText);
            return;
        }

        Tag = isStale ? Strings.OwnShipStatus_TagStale : Strings.OwnShipStatus_TagGps;
        IsWarningTag = isStale;

        var cog = liveFix.CourseOverGround?.TotalDegrees ?? liveFix.Heading?.TotalDegrees ?? 0.0;
        var sog = (liveFix.SpeedOverGround ?? Speed.Zero).TotalKnots;
        Text = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipStatus_UnderWayFormat, OwnShipText.Degrees(cog), sog);

        var position = LatLonFormatter.Format(liveFix.Latitude, liveFix.Longitude);
        var body = string.Format(
            CultureInfo.CurrentCulture,
            Strings.OwnShipStatus_TooltipLiveBodyFormat,
            title,
            position,
            SteerableOwnShipPositionProvider.Normalize360(cog),
            sog);

        var detailParts = new List<string>(2);
        var fixDetails = OwnShipText.LiveFixDetails(
            liveFix.Quality,
            liveFix.HorizontalAccuracy?.TotalMetres,
            liveFix.SatellitesInUse,
            liveFix.Hdop);
        if (fixDetails.Length > 0)
            detailParts.Add(fixDetails);
        if (controller.LastLiveFixReceivedAt is { } receivedAt)
        {
            var age = OwnShipText.FixAge(receivedAt, _time.GetUtcNow());
            detailParts.Add(isStale
                ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_LiveStatusStaleFormat, age)
                : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_LiveStatusLiveFormat, age));
        }
        else if (isStale)
        {
            detailParts.Add(Strings.OwnShipPanel_LiveStatusStale);
        }

        Tooltip = detailParts.Count > 0
            ? string.Join(Environment.NewLine, body, string.Join(" · ", detailParts))
            : body;
    }

    private void OnUpdated(object? sender, OwnShipPosition? position)
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
    }

    private void OnVesselLinkChanged(object? sender, EventArgs e) => OnUpdated(sender, null);

    private void OnSourceChanged(object? sender, EventArgs e) => OnUpdated(sender, null);

    private void OnLookAheadChanged(object? sender, EventArgs e) => OnUpdated(sender, null);

    private void OnMarinerChanged(MarinerSettings settings) => OnUpdated(null, null);

    private void OnEnabledChanged(bool enabled) => OnPropertyChanged(nameof(IsVisible));

    /// <inheritdoc />
    public void Dispose()
    {
        _provider.Updated -= OnUpdated;
        _vesselLink.Changed -= OnVesselLinkChanged;
        if (_sourceController is not null)
            _sourceController.SourceChanged -= OnSourceChanged;
        if (_lookAhead is not null)
            _lookAhead.Changed -= OnLookAheadChanged;
        if (_mariner is not null)
            _mariner.Changed -= OnMarinerChanged;
        _settings.OwnShipOverlayEnabledChanged -= OnEnabledChanged;
        _timer?.Stop();
    }
}
