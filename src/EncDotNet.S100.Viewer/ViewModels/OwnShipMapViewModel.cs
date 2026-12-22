using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The map's right-rail <b>Own ship</b> button and its popover (own-ship UX
/// design P1): the button turns own ship on and off; the popover says it's
/// simulated, shows the ordered course and speed and how it's steered, and
/// offers Centre, Follow, Open own ship and Hide (or Show).
/// </summary>
/// <remarks>
/// Like <see cref="HelmViewModel"/>, a UI-thread timer pumps
/// <see cref="Refresh"/> after the provider reports; with no Avalonia
/// application (unit tests) it refreshes inline.
/// </remarks>
internal sealed class OwnShipMapViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);

    private readonly OwnShipMapEditor _editor;
    private readonly IOwnShipPositionProvider _provider;
    private readonly IOwnShipHelmState _state;
    private readonly DispatcherTimer? _timer;
    private int _dirty;
    private bool _isShown;
    private bool _isFollowing;
    private bool _isHeld;
    private string _orderText = string.Empty;
    private string _holdResumeText = Strings.Map_OwnShip_Hold;
    private bool _isTracking;
    private bool _canHold = true;
    private bool _canCentreOnMyLocation;
    private string _sourceBadgeText = Strings.OwnShipMap_Simulated;
    private string _steerByText = Strings.OwnShipMap_SteerByHeading;
    private bool _disposed;

    /// <summary>Creates the view-model.</summary>
    /// <param name="editor">The own-ship editor the commands act through.</param>
    /// <param name="provider">Own ship's live fix, to refresh on.</param>
    /// <param name="state">The ordered course and speed shown.</param>
    public OwnShipMapViewModel(OwnShipMapEditor editor, IOwnShipPositionProvider provider, IOwnShipHelmState state)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(state);
        _editor = editor;
        _provider = provider;
        _state = state;

        ToggleShownCommand = new RelayCommand(() => _editor.SetShown(!_editor.IsShown));
        ShowCommand = new RelayCommand(() => _editor.SetShown(true));
        HideCommand = new RelayCommand(() => _editor.SetShown(false));
        CentreCommand = new RelayCommand(_editor.Centre);
        CentreOnMyLocationCommand = new AsyncRelayCommand(() => _editor.CentreOnMyLocationAsync());
        OpenCommand = new RelayCommand(_editor.OpenOwnShip);
        HoldResumeCommand = new RelayCommand(_editor.ToggleHold);

        _editor.Changed += OnChanged;
        _provider.Updated += OnUpdated;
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
    public bool IsShown
    {
        get => _isShown;
        private set => SetProperty(ref _isShown, value);
    }

    /// <summary>Whether the map keeps own ship in its middle third.</summary>
    public bool IsFollowing
    {
        get => _isFollowing;
        set
        {
            if (SetProperty(ref _isFollowing, value))
                _editor.IsFollowing = value;
        }
    }

    /// <summary>Whether own ship is held.</summary>
    public bool IsHeld
    {
        get => _isHeld;
        private set => SetProperty(ref _isHeld, value);
    }

    /// <summary>The ordered course and speed, "057° · 9.0 kn", or the held line.</summary>
    public string OrderText
    {
        get => _orderText;
        private set => SetProperty(ref _orderText, value);
    }

    /// <summary>Whether own ship follows a route by Track; Hold is then not offered (the lever is locked).</summary>
    public bool IsTracking
    {
        get => _isTracking;
        private set => SetProperty(ref _isTracking, value);
    }

    /// <summary>
    /// Whether Hold or Resume is offered: not in Track (the lever is locked)
    /// nor while own ship shadows an AIS vessel (its reports move it).
    /// </summary>
    public bool CanHold
    {
        get => _canHold;
        private set => SetProperty(ref _canHold, value);
    }

    /// <summary>Whether one-shot "My location" centering is available.</summary>
    public bool CanCentreOnMyLocation
    {
        get => _canCentreOnMyLocation;
        private set => SetProperty(ref _canCentreOnMyLocation, value);
    }

    /// <summary>"SIM", "GPS", "STALE", or "NO FIX" badge shown in the popover header.</summary>
    public string SourceBadgeText
    {
        get => _sourceBadgeText;
        private set => SetProperty(ref _sourceBadgeText, value);
    }

    /// <summary>"Steer by heading", "Following Solent approach" in Track, "Shadowing …", or active live source.</summary>
    public string SteerByText
    {
        get => _steerByText;
        private set => SetProperty(ref _steerByText, value);
    }

    /// <summary>"Hold" or "Resume".</summary>
    public string HoldResumeText
    {
        get => _holdResumeText;
        private set => SetProperty(ref _holdResumeText, value);
    }

    /// <summary>Turns own ship on or off (the rail button).</summary>
    public ICommand ToggleShownCommand { get; }

    /// <summary>Turns own ship on.</summary>
    public ICommand ShowCommand { get; }

    /// <summary>Turns own ship off.</summary>
    public ICommand HideCommand { get; }

    /// <summary>Centres the map on own ship once.</summary>
    public ICommand CentreCommand { get; }

    /// <summary>Centres the map on the user's current position once without switching to continuous live mode.</summary>
    public ICommand CentreOnMyLocationCommand { get; }

    /// <summary>Opens own ship's panel.</summary>
    public ICommand OpenCommand { get; }

    /// <summary>Holds own ship, or resumes it.</summary>
    public ICommand HoldResumeCommand { get; }

    private void OnChanged(object? sender, EventArgs e) => MarkDirty();

    private void OnUpdated(object? sender, OwnShipPosition e) => MarkDirty();

    private void MarkDirty()
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
        else if (Dispatcher.UIThread.CheckAccess())
            Refresh();
    }

    /// <summary>Re-reads own ship's state.</summary>
    internal void Refresh()
    {
        Interlocked.Exchange(ref _dirty, 0);
        IsShown = _editor.IsShown;
        _isFollowing = _editor.IsFollowing;
        OnPropertyChanged(nameof(IsFollowing));
        IsHeld = _state.IsHeld;
        var track = _state.Track;
        IsTracking = track is not null;
        CanHold = !_editor.IsSteeringLocked;
        CanCentreOnMyLocation = _editor.CanCentreOnMyLocation;
        if (_editor.IsPositionInput && _editor.SourceController is { } controller)
        {
            var liveFix = controller.LastLiveFix;
            var sourceName = controller.ActiveProviderName ?? controller.LastLiveFixProviderName;
            SourceBadgeText = liveFix is null
                ? Strings.OwnShipStatus_TagNoFix
                : controller.IsLiveFixStale
                    ? Strings.OwnShipStatus_TagStale
                    : Strings.OwnShipStatus_TagGps;
            SteerByText = !string.IsNullOrWhiteSpace(sourceName)
                ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_LiveFromFormat, sourceName)
                : Strings.OwnShipMap_LivePositionInput;
            OrderText = liveFix is null
                ? Strings.OwnShipStatus_NoFixText
                : OwnShipMapEditor.CourseSpeed(
                    liveFix.CourseOverGround?.TotalDegrees ?? liveFix.Heading?.TotalDegrees ?? 0.0,
                    Math.Round((liveFix.SpeedOverGround ?? Speed.Zero).TotalKnots, 1));
            HoldResumeText = Strings.Map_OwnShip_Hold;
            return;
        }

        SourceBadgeText = Strings.OwnShipMap_Simulated;
        SteerByText = _editor.IsShadowing && _editor.VesselLink?.Status is { } vessel
            ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_ShadowingFormat, VesselText.Name(vessel.Name, vessel.Mmsi))
            : track is null
                ? Strings.OwnShipMap_SteerByHeading
                : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_FollowingFormat, OwnShipText.RouteName(track.RouteName));
        HoldResumeText = IsHeld ? Strings.Map_OwnShip_Resume : Strings.Map_OwnShip_Hold;
        OrderText = IsHeld
            ? string.Format(CultureInfo.CurrentCulture, Strings.Map_OwnShip_HeldFormat,
                OwnShipText.OrderWithSpeed(_state.ResumeEngineOrder, Speed.FromMetresPerSecond(_state.ResumeSpeedMs).TotalKnots))
            : OwnShipMapEditor.CourseSpeed(
                _state.OrderedCourseDeg,
                Math.Round(Speed.FromMetresPerSecond(_state.OrderedSpeedMs).TotalKnots, 1));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _editor.Changed -= OnChanged;
        _provider.Updated -= OnUpdated;
        _timer?.Stop();
    }
}
