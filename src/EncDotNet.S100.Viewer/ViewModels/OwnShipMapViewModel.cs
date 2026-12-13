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

    /// <summary>"Steer by heading", "Following Solent approach" in Track, or "Shadowing NORTHERN PETREL".</summary>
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
