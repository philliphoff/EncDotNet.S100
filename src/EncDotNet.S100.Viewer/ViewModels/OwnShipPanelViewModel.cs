using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Own ship panel (own-ship UX design P4, P5a), which replaced Helm:
/// whether own ship is on, its source, how it is steered, the helm
/// instruments (heading dial, autopilot keypad, engine telegraph, turn
/// presets and rate-of-turn bar), its position with Pick on map and Move to,
/// and Centre and Follow.
/// </summary>
/// <remarks>
/// <para>
/// Steer by Track follows the active route (P6): the keypad, heading dial
/// and telegraph lock (decision Q8), the turn bar shows the cross-track
/// error within the leg's limit, and a readout gives the route, XTE, the next
/// waypoint and the distance and time to it. When own ship is outside the
/// route's cross-track limit the panel asks how to join it.
/// </para>
/// </remarks>
/// <remarks>
/// <para>
/// The instruments show what the user <em>ordered</em>, read from
/// <see cref="IOwnShipHelmState"/>, beside what the ship is doing, read from
/// the live fix: the ship answers, so the heading swings toward the set
/// heading at the turn rate and the speed ramps toward the order.
/// </para>
/// <para>
/// <see cref="IOwnShipPositionProvider.Updated"/> may fire on any thread;
/// the handler only flips a dirty flag and a UI-thread
/// <see cref="DispatcherTimer"/> pumps <see cref="Refresh"/>. With no Avalonia
/// application running (unit tests) the timer is not created and the
/// handler refreshes at once.
/// </para>
/// </remarks>
internal sealed class OwnShipPanelViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>How much one press of a trim button changes the ordered speed, in knots.</summary>
    public const double TrimStepKnots = 0.5;

    private readonly IOwnShipPositionProvider _provider;
    private readonly IOwnShipHelm _helm;
    private readonly IOwnShipHelmState _state;
    private readonly ViewerSettingsService _settings;
    private readonly OwnShipPanelServices _services;
    private readonly DispatcherTimer? _timer;
    private readonly RelayCommand[] _moveCommands;
    private readonly AsyncRelayCommand _moveToMyLocationCommand;
    private readonly RelayCommand _showLookAheadFindingCommand;

    private int _dirty;
    private int _liveTickCounter;
    private bool _disposed;
    private bool _suppress;
    private bool _isLocating;

    private double _heading;
    private double _setHeading;
    private string _setHeadingEntry = string.Empty;
    private bool _isEditingHeading;
    private double _rateOfTurn;
    private string _rateOfTurnText = string.Empty;
    private string _orderText = string.Empty;
    private string _trimText = string.Empty;
    private string _sogText = string.Empty;
    private string _headingText = string.Empty;
    private string _resumeText = string.Empty;
    private bool _isHeld;
    private string _positionText = LatLonFormatter.Placeholder;
    private HelmVesselStatus? _vessel;
    private bool _isTracking;
    private bool _canSteerByTrack;
    private string _steerByTrackTooltip = string.Empty;
    private string _trackText = string.Empty;
    private string _xteText = string.Empty;
    private string _nextWaypointText = string.Empty;
    private string _joinPromptText = string.Empty;
    private bool _hasJoinPrompt;
    private double _rateOfTurnScale = 1.0;
    private string _turnBarName = string.Empty;
    private string _liveChipText = Strings.OwnShip_LiveChip;
    private bool _isLiveWarning;
    private string _liveSourceNameText = string.Empty;
    private string _liveStateText = string.Empty;
    private string _liveDetailsText = string.Empty;
    private bool _isLiveFixStale;
    private string _ukcText = Strings.OwnShipLookAhead_UkcUnknown;
    private string _ukcBasisText = string.Empty;
    private string _lookAheadStatusText = string.Empty;
    private bool _isLookAheadWarning;
    private bool _isLookAheadCritical;
    private GeoPosition? _worstFindingPosition;

    /// <summary>Creates the panel over own ship's helm.</summary>
    /// <param name="provider">The live fix.</param>
    /// <param name="helm">Where orders go.</param>
    /// <param name="state">The orders the instruments show.</param>
    /// <param name="settings">Whether own ship is on, and how it handles.</param>
    /// <param name="services">The chart, the places to move to, the source and Settings.</param>
    public OwnShipPanelViewModel(
        IOwnShipPositionProvider provider,
        IOwnShipHelm helm,
        IOwnShipHelmState state,
        ViewerSettingsService settings,
        OwnShipPanelServices services)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(helm);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(services);
        _provider = provider;
        _helm = helm;
        _state = state;
        _settings = settings;
        _services = services;

        Detents = [.. Enum.GetValues<EngineOrder>().Reverse().Select(o => new EngineOrderDetentViewModel(o, _helm))];
        TurnPresets =
        [
            new TurnPresetViewModel(TurnPreset.Gentle, this),
            new TurnPresetViewModel(TurnPreset.Standard, this),
            new TurnPresetViewModel(TurnPreset.Hard, this),
        ];

        ShowOwnShipCommand = new RelayCommand(() => _settings.OwnShipOverlayEnabled = true);
        PortTenCommand = new RelayCommand(() => _helm.NudgeCourse(-10.0));
        PortOneCommand = new RelayCommand(() => _helm.NudgeCourse(-1.0));
        StarboardOneCommand = new RelayCommand(() => _helm.NudgeCourse(1.0));
        StarboardTenCommand = new RelayCommand(() => _helm.NudgeCourse(10.0));
        TrimDownCommand = new RelayCommand(() => _helm.TrimSpeed(-TrimStepKnots));
        TrimUpCommand = new RelayCommand(() => _helm.TrimSpeed(TrimStepKnots));
        // Through the follower: held in Track (restored, #2032) it asks how to
        // join when own ship is off the route.
        ResumeCommand = new RelayCommand(_services.RouteFollower.Resume);
        CommitSetHeadingCommand = new RelayCommand(CommitSetHeading);
        CancelSetHeadingCommand = new RelayCommand(CancelSetHeading);
        CentreCommand = new RelayCommand(() => _services.MapEditor.Centre());
        OpenVesselSettingsCommand = new RelayCommand(_services.OpenVesselSettings);
        CopyPositionCommand = new RelayCommand(CopyPosition);
        ReleaseCommand = new RelayCommand(() => _services.VesselLink.Release());
        StartFromVesselCommand = new RelayCommand(() => Relink(HelmVesselMode.StartFrom));
        ShadowVesselCommand = new RelayCommand(() => Relink(HelmVesselMode.Shadow));
        JoinNearestCommand = new RelayCommand(() => _services.RouteFollower.Join(OwnShipTrackJoin.NearestPoint));
        JoinStartCommand = new RelayCommand(() => _services.RouteFollower.Join(OwnShipTrackJoin.FirstWaypoint));
        JoinCancelCommand = new RelayCommand(_services.RouteFollower.Cancel);

        var viewCentre = new RelayCommand(() => MoveTo(_services.ViewCentre()), () => _services.ViewCentre() is not null);
        var routeStart = new RelayCommand(() => MoveTo(_services.RouteStart()), () => _services.RouteStart() is not null);
        var waypoint = new RelayCommand(() => MoveTo(_services.SelectedWaypoint()), () => _services.SelectedWaypoint() is not null);
        var vessel = new RelayCommand(() => MoveTo(_services.SelectedVessel()), () => _services.SelectedVessel() is not null);
        MoveToViewCentreCommand = viewCentre;
        MoveToRouteStartCommand = routeStart;
        MoveToWaypointCommand = waypoint;
        MoveToVesselCommand = vessel;
        _moveCommands = [viewCentre, routeStart, waypoint, vessel];
        _moveToMyLocationCommand = new AsyncRelayCommand(MoveToMyLocationAsync, CanMoveToMyLocation);
        MoveToMyLocationCommand = _moveToMyLocationCommand;
        _showLookAheadFindingCommand = new RelayCommand(
            ShowLookAheadFinding,
            () => _worstFindingPosition.HasValue && _services.CentreOn is not null);
        ShowLookAheadFindingCommand = _showLookAheadFindingCommand;

        _provider.Updated += OnProviderUpdated;
        _settings.OwnShipOverlayEnabledChanged += OnOwnShipOverlayEnabledChanged;
        _settings.OwnShipHandlingChanged += OnHandlingChanged;
        _services.Picker.Changed += OnPickerChanged;
        _services.MapEditor.Changed += OnMapEditorChanged;
        _services.VesselLink.Changed += OnVesselLinkChanged;
        _services.RouteFollower.Changed += OnRouteFollowerChanged;
        if (_services.SourceController is not null)
            _services.SourceController.SourceChanged += OnSourceControllerChanged;
        if (_services.PositionInputs is not null)
            _services.PositionInputs.Changed += OnPositionInputsChanged;
        if (_services.LookAhead is not null)
            _services.LookAhead.Changed += OnLookAheadChanged;
        if (_services.Mariner is not null)
            _services.Mariner.Changed += OnMarinerChanged;

        if (Application.Current is not null)
        {
            _timer = new DispatcherTimer { Interval = RefreshInterval };
            _timer.Tick += (_, _) =>
            {
                var shouldTickAge = IsSourcePositionInput && ++_liveTickCounter >= 4;
                if (shouldTickAge)
                    _liveTickCounter = 0;
                if (Interlocked.Exchange(ref _dirty, 0) == 1 || shouldTickAge)
                    Refresh();
            };
            _timer.Start();
        }

        Refresh();
    }

    /// <summary>Raised when the user asks to copy text (Copy position); the view puts it on the clipboard.</summary>
    public event EventHandler<string>? CopyRequested;

    // ---- On / off ------------------------------------------------------

    /// <summary>Whether own ship is shown; with it off the panel shows one line and Show own ship.</summary>
    public bool IsOn => _settings.OwnShipOverlayEnabled;

    /// <summary>Turns own ship on.</summary>
    public ICommand ShowOwnShipCommand { get; }

    // ---- Header --------------------------------------------------------

    /// <summary>Opens Settings › Vessels (⋯ › Vessel dimensions…).</summary>
    public ICommand OpenVesselSettingsCommand { get; }

    /// <summary>Copies own ship's position (⋯ › Copy position).</summary>
    public ICommand CopyPositionCommand { get; }

    // ---- Source ----------------------------------------------------------

    /// <summary>
    /// Whether own ship is simulated, not linked to an AIS vessel or live
    /// position input. Choosing it releases the AIS vessel or leaves live
    /// Position input mode, seeding the helm at the last known position.
    /// </summary>
    public bool IsSourceSimulated
    {
        get => !IsSourcePositionInput && _vessel is null;
        set
        {
            if (!value || _suppress)
                return;
            if (IsSourcePositionInput)
                _services.SourceController?.UseSimulated();
            else if (_vessel is not null)
                _services.VesselLink.Release();
        }
    }

    /// <summary>Whether own ship started from or shadows an AIS vessel.</summary>
    public bool IsSourceAis
    {
        get => !IsSourcePositionInput && _vessel is not null;
        set { }
    }

    /// <summary>Whether own ship is driven by live configured position inputs.</summary>
    public bool IsSourcePositionInput
    {
        get => _services.SourceController?.IsPositionInput == true;
        set
        {
            if (value && !_suppress && !IsSourcePositionInput && CanUsePositionInput)
                _services.SourceController?.UsePositionInput();
        }
    }

    /// <summary>Whether at least one enabled position input is configured.</summary>
    public bool HasEnabledPositionInputs =>
        _services.PositionInputs?.HasEnabledInputs == true
        || _services.SourceController?.HasConfiguredProviders == true;

    /// <summary>Whether the Position input segment can be selected.</summary>
    public bool CanUsePositionInput =>
        _services.SourceController is not null && (HasEnabledPositionInputs || IsSourcePositionInput);

    /// <summary>Whether the "no position input configured" prompt with a Settings link is shown.</summary>
    public bool ShowNoPositionInputPrompt => !HasEnabledPositionInputs && !IsSourcePositionInput;

    /// <summary>Tooltip for the Position input segment.</summary>
    public string PositionInputTooltip =>
        CanUsePositionInput ? Strings.Tooltip_OwnShipPanel_Source_Input : Strings.OwnShipPanel_NoPositionInput;

    /// <summary>Header chip text in live mode: "LIVE", "STALE", or "NO FIX".</summary>
    public string LiveChipText
    {
        get => _liveChipText;
        private set => SetProperty(ref _liveChipText, value);
    }

    /// <summary>Whether the live header chip should show warning styling (STALE or NO FIX).</summary>
    public bool IsLiveWarning
    {
        get => _isLiveWarning;
        private set => SetProperty(ref _isLiveWarning, value);
    }

    /// <summary>Active live source name ("From Boat NMEA") or waiting message.</summary>
    public string LiveSourceNameText
    {
        get => _liveSourceNameText;
        private set => SetProperty(ref _liveSourceNameText, value);
    }

    /// <summary>Live status / fix age line ("Live · 2 s ago", "Stale · frozen · 20 s ago", "Acquiring fix…").</summary>
    public string LiveStateText
    {
        get => _liveStateText;
        private set
        {
            if (SetProperty(ref _liveStateText, value))
                OnPropertyChanged(nameof(HasLiveState));
        }
    }

    /// <summary>Whether <see cref="LiveStateText"/> has text to show.</summary>
    public bool HasLiveState => _liveStateText.Length > 0;

    /// <summary>Whether live positioning is currently stale or waiting for a fix.</summary>
    public bool IsLiveFixStale
    {
        get => _isLiveFixStale;
        private set => SetProperty(ref _isLiveFixStale, value);
    }

    /// <summary>Fix quality, horizontal accuracy, satellites and HDOP ("DGPS · ±2.4 m · 11 sats · HDOP 0.8").</summary>
    public string LiveDetailsText
    {
        get => _liveDetailsText;
        private set
        {
            if (SetProperty(ref _liveDetailsText, value))
                OnPropertyChanged(nameof(HasLiveDetails));
        }
    }

    /// <summary>Whether <see cref="LiveDetailsText"/> has text to show.</summary>
    public bool HasLiveDetails => _liveDetailsText.Length > 0;

    /// <summary>"Shadowing NORTHERN PETREL", "Started from NORTHERN PETREL", or empty.</summary>
    public string FollowedVesselText => _vessel is { } vessel ? OwnShipText.VesselSource(vessel) : string.Empty;

    /// <summary>"Lost 3 min ago, dead-reckoning", "Waiting for its first report", or empty.</summary>
    public string VesselStateText => _vessel is { } vessel ? OwnShipText.VesselState(vessel) : string.Empty;

    /// <summary>Whether <see cref="VesselStateText"/> has something to say.</summary>
    public bool HasVesselState => VesselStateText.Length > 0;

    /// <summary>Whether a shadowed vessel is lost and own ship dead-reckons.</summary>
    public bool IsVesselLost => _vessel?.IsLost == true;

    /// <summary>
    /// Whether own ship shadows a vessel. Its reports move own ship, so the
    /// helm instruments are greyed until it is released.
    /// </summary>
    public bool IsShadowing => !IsSourcePositionInput && _vessel?.IsShadowing == true;

    /// <summary>Whether own ship started from a vessel, so Shadow it is offered.</summary>
    public bool IsStartedFrom => !IsSourcePositionInput && _vessel is { IsShadowing: false };

    /// <summary>Whether the helm instruments take orders: not while shadowing or in live Position input mode.</summary>
    public bool CanSteer => !IsShadowing && !IsSourcePositionInput;

    /// <summary>Lets go of the AIS vessel; own ship stays simulated where it is.</summary>
    public ICommand ReleaseCommand { get; }

    /// <summary>Stops shadowing and copies the vessel once more, so the user steers from there.</summary>
    public ICommand StartFromVesselCommand { get; }

    /// <summary>Shadows the vessel own ship started from.</summary>
    public ICommand ShadowVesselCommand { get; }

    // ---- Steer by -----------------------------------------------------------

    /// <summary>
    /// Whether own ship steers by Heading, and no join prompt waits. Choosing
    /// it takes control at the current heading and speed, or cancels the prompt.
    /// </summary>
    public bool IsSteerByHeading
    {
        get => !IsSteerByTrack;
        set
        {
            if (value && !_suppress && IsSteerByTrack)
                _services.RouteFollower.SteerByHeading();
        }
    }

    /// <summary>
    /// Whether own ship follows the active route by Track, or Track was chosen
    /// and the join prompt waits. Choosing it starts following, or asks how
    /// to join when own ship is off the route.
    /// </summary>
    public bool IsSteerByTrack
    {
        get => _isTracking || _hasJoinPrompt;
        set
        {
            if (value && !_suppress && !IsSteerByTrack)
            {
                _services.RouteFollower.FollowActiveRoute();
                Refresh();
            }
        }
    }

    /// <summary>Whether Track can be chosen: there is an active route, or own ship already follows one.</summary>
    public bool CanSteerByTrack
    {
        get => _canSteerByTrack;
        private set => SetProperty(ref _canSteerByTrack, value);
    }

    /// <summary>What Track does, or why it can't be chosen.</summary>
    public string SteerByTrackTooltip
    {
        get => _steerByTrackTooltip;
        private set => SetProperty(ref _steerByTrackTooltip, value);
    }

    /// <summary>Whether own ship follows a route by Track.</summary>
    public bool IsTracking
    {
        get => _isTracking;
        private set
        {
            if (SetProperty(ref _isTracking, value))
            {
                OnPropertyChanged(nameof(IsHelmEnabled));
                OnPropertyChanged(nameof(IsSteerByHeading));
                OnPropertyChanged(nameof(IsSteerByTrack));
            }
        }
    }

    /// <summary>
    /// Whether the keypad, dial and telegraph take orders: not in Track, where
    /// they lock (decision Q8), nor while shadowing a vessel, whose reports
    /// steer (P7).
    /// </summary>
    public bool IsHelmEnabled => !_isTracking && CanSteer;

    /// <summary>"Following Solent approach", or empty.</summary>
    public string TrackText
    {
        get => _trackText;
        private set => SetProperty(ref _trackText, value);
    }

    /// <summary>"XTE 0.03 NM S", or empty.</summary>
    public string XteText
    {
        get => _xteText;
        private set => SetProperty(ref _xteText, value);
    }

    /// <summary>"Next WP 3 · 1.24 NM · 8 min", or empty.</summary>
    public string NextWaypointText
    {
        get => _nextWaypointText;
        private set => SetProperty(ref _nextWaypointText, value);
    }

    /// <summary>Whether the join prompt shows: own ship is outside the route's cross-track limit.</summary>
    public bool HasJoinPrompt
    {
        get => _hasJoinPrompt;
        private set
        {
            if (SetProperty(ref _hasJoinPrompt, value))
            {
                OnPropertyChanged(nameof(IsSteerByHeading));
                OnPropertyChanged(nameof(IsSteerByTrack));
            }
        }
    }

    /// <summary>"Own ship is 1.20 NM from Solent approach, outside its cross-track limit."</summary>
    public string JoinPromptText
    {
        get => _joinPromptText;
        private set => SetProperty(ref _joinPromptText, value);
    }

    /// <summary>Joins the route at the nearest point and follows it.</summary>
    public ICommand JoinNearestCommand { get; }

    /// <summary>Puts own ship at the first waypoint and follows the route.</summary>
    public ICommand JoinStartCommand { get; }

    /// <summary>Keeps steering by heading.</summary>
    public ICommand JoinCancelCommand { get; }

    // ---- Heading dial and keypad ----------------------------------------

    /// <summary>The ship's heading now, degrees true: the dial's card turns under the lubber line to it.</summary>
    public double Heading
    {
        get => _heading;
        private set => SetProperty(ref _heading, value);
    }

    /// <summary>
    /// The set heading, degrees true: the dial's orange bug. Setting it (the
    /// bug dragged) orders the course.
    /// </summary>
    public double SetHeading
    {
        get => _setHeading;
        set
        {
            var normalised = SteerableOwnShipPositionProvider.Normalize360(value);
            if (SetProperty(ref _setHeading, normalised) && !_suppress)
            {
                _helm.SetCourse(normalised);
                if (!_isEditingHeading)
                    SetHeadingEntry = OwnShipText.Whole(normalised).ToString("000", CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>
    /// What is typed in the dial's centre. It is the set heading, "045",
    /// until the user types; Enter (<see cref="CommitSetHeadingCommand"/>)
    /// orders it and Esc puts the set heading back.
    /// </summary>
    public string SetHeadingEntry
    {
        get => _setHeadingEntry;
        set
        {
            if (SetProperty(ref _setHeadingEntry, value ?? string.Empty) && !_suppress)
                _isEditingHeading = true;
        }
    }

    /// <summary>Orders the heading typed in the centre of the dial, if it is one.</summary>
    public ICommand CommitSetHeadingCommand { get; }

    /// <summary>Puts the set heading back in the centre of the dial.</summary>
    public ICommand CancelSetHeadingCommand { get; }

    /// <summary>"HDG 032°": the ship's heading now.</summary>
    public string HeadingText
    {
        get => _headingText;
        private set => SetProperty(ref _headingText, value);
    }

    /// <summary>Changes the set heading 10° to port.</summary>
    public ICommand PortTenCommand { get; }

    /// <summary>Changes the set heading 1° to port.</summary>
    public ICommand PortOneCommand { get; }

    /// <summary>Changes the set heading 1° to starboard.</summary>
    public ICommand StarboardOneCommand { get; }

    /// <summary>Changes the set heading 10° to starboard.</summary>
    public ICommand StarboardTenCommand { get; }

    // ---- Engine telegraph ------------------------------------------------

    /// <summary>The telegraph's detents, FULL first, as the lever reads top to bottom.</summary>
    public IReadOnlyList<EngineOrderDetentViewModel> Detents { get; }

    /// <summary>"HALF 9.0 kn": the order and its speed with any trim.</summary>
    public string OrderText
    {
        get => _orderText;
        private set => SetProperty(ref _orderText, value);
    }

    /// <summary>"+0.5 kn trim", or empty at a detent.</summary>
    public string TrimText
    {
        get => _trimText;
        private set => SetProperty(ref _trimText, value);
    }

    /// <summary>"SOG 8.4 kn": the speed now, ramping toward the order.</summary>
    public string SogText
    {
        get => _sogText;
        private set => SetProperty(ref _sogText, value);
    }

    /// <summary>Trims the ordered speed by −0.5 kn.</summary>
    public ICommand TrimDownCommand { get; }

    /// <summary>Trims the ordered speed by +0.5 kn.</summary>
    public ICommand TrimUpCommand { get; }

    /// <summary>Whether the telegraph is at STOP (own ship held).</summary>
    public bool IsHeld
    {
        get => _isHeld;
        private set => SetProperty(ref _isHeld, value);
    }

    /// <summary>"Resume · HALF 9.0 kn": what Resume returns to.</summary>
    public string ResumeText
    {
        get => _resumeText;
        private set => SetProperty(ref _resumeText, value);
    }

    /// <summary>Returns to the order left at STOP.</summary>
    public ICommand ResumeCommand { get; }

    // ---- Turn --------------------------------------------------------------

    /// <summary>Gentle, Standard and Hard: each a rate of turn of the vessel.</summary>
    public IReadOnlyList<TurnPresetViewModel> TurnPresets { get; }

    /// <summary>
    /// The turn bar's value: the rate of turn now, degrees per minute, or in
    /// Track the cross-track error, metres; positive to starboard.
    /// </summary>
    public double RateOfTurn
    {
        get => _rateOfTurn;
        private set => SetProperty(ref _rateOfTurn, value);
    }

    /// <summary>The turn bar's full scale: the Hard rate, degrees per minute, or in Track the leg's cross-track limit, metres.</summary>
    public double RateOfTurnScale
    {
        get => _rateOfTurnScale;
        private set => SetProperty(ref _rateOfTurnScale, value);
    }

    /// <summary>"Rate of turn", or "Cross-track error" in Track: the bar's accessible name.</summary>
    public string TurnBarName
    {
        get => _turnBarName;
        private set => SetProperty(ref _turnBarName, value);
    }

    /// <summary>"180°/min S", "0°/min", or in Track "XTE 0.03 NM S".</summary>
    public string RateOfTurnText
    {
        get => _rateOfTurnText;
        private set => SetProperty(ref _rateOfTurnText, value);
    }

    // ---- Position ------------------------------------------------------------

    /// <summary>Own ship's position in degrees and decimal minutes.</summary>
    public string PositionText
    {
        get => _positionText;
        private set => SetProperty(ref _positionText, value);
    }

    /// <summary>
    /// Whether the chart is waiting for a click to put own ship there (Pick
    /// on map). Setting it starts or cancels; Esc also cancels.
    /// </summary>
    public bool IsPickingOnMap
    {
        get => _services.Picker.IsActive;
        set
        {
            if (value == _services.Picker.IsActive)
                return;
            if (value)
                _services.Picker.Start();
            else
                _services.Picker.Cancel();
        }
    }

    /// <summary>Moves own ship to the centre of the view.</summary>
    public ICommand MoveToViewCentreCommand { get; }

    /// <summary>Moves own ship to the start of the active route.</summary>
    public ICommand MoveToRouteStartCommand { get; }

    /// <summary>Moves own ship to the selected waypoint.</summary>
    public ICommand MoveToWaypointCommand { get; }

    /// <summary>Moves own ship to the selected vessel.</summary>
    public ICommand MoveToVesselCommand { get; }

    /// <summary>Queries the highest-priority enabled position input once and moves the simulated own ship there.</summary>
    public IAsyncRelayCommand MoveToMyLocationCommand { get; }

    // ---- Keep in view ------------------------------------------------------------

    /// <summary>Centres the chart on own ship.</summary>
    public ICommand CentreCommand { get; }

    /// <summary>Whether the chart follows own ship.</summary>
    public bool IsFollowing
    {
        get => _services.MapEditor.IsFollowing;
        set => _services.MapEditor.IsFollowing = value;
    }

    // ---- Live UKC & look-ahead (#2317) --------------------------------------

    /// <summary>Whether own-ship chart look-ahead monitoring is wired.</summary>
    public bool HasLookAhead => _services.LookAhead is not null;

    /// <summary>Whether chart look-ahead monitoring is enabled for own ship.</summary>
    public bool IsLookAheadEnabled
    {
        get => _services.LookAhead?.IsEnabled ?? _settings.OwnShipLookAheadEnabled;
        set
        {
            if (_suppress)
                return;
            if (_services.LookAhead is { } lookAhead)
            {
                if (lookAhead.IsEnabled == value)
                    return;
                lookAhead.IsEnabled = value;
            }
            else
            {
                if (_settings.OwnShipLookAheadEnabled == value)
                    return;
                _settings.OwnShipLookAheadEnabled = value;
            }

            OnPropertyChanged();
            RefreshLookAhead();
        }
    }

    /// <summary>Current under-hull UKC formatted in the mariner's depth unit ("UKC 5.2 m" or "UKC —").</summary>
    public string UkcText
    {
        get => _ukcText;
        private set => SetProperty(ref _ukcText, value);
    }

    /// <summary>Depth basis badge ("Adjusted", "Charted only", "Datum unverified", "No chart data").</summary>
    public string UkcBasisText
    {
        get => _ukcBasisText;
        private set
        {
            if (SetProperty(ref _ukcBasisText, value))
                OnPropertyChanged(nameof(HasUkcBasis));
        }
    }

    /// <summary>Whether <see cref="UkcBasisText"/> has a badge to show.</summary>
    public bool HasUkcBasis => _ukcBasisText.Length > 0;

    /// <summary>Concise look-ahead status ("Clear", "Tight UKC ahead", "Hazard in 1m 30s").</summary>
    public string LookAheadStatusText
    {
        get => _lookAheadStatusText;
        private set => SetProperty(ref _lookAheadStatusText, value);
    }

    /// <summary>Whether the look-ahead readout should highlight in warning (amber) styling.</summary>
    public bool IsLookAheadWarning
    {
        get => _isLookAheadWarning;
        private set => SetProperty(ref _isLookAheadWarning, value);
    }

    /// <summary>Whether the look-ahead readout should highlight in critical (red) styling.</summary>
    public bool IsLookAheadCritical
    {
        get => _isLookAheadCritical;
        private set => SetProperty(ref _isLookAheadCritical, value);
    }

    /// <summary>Whether a finding position is available to centre the map on.</summary>
    public bool HasLookAheadFinding => _worstFindingPosition.HasValue && _services.CentreOn is not null;

    /// <summary>Centres the active map on the worst look-ahead finding.</summary>
    public ICommand ShowLookAheadFindingCommand { get; }

    // ---- Refresh -------------------------------------------------------------

    /// <summary>The Gentle, Standard or Hard rate, in degrees per minute.</summary>
    internal double RateFor(TurnPreset preset) => preset switch
    {
        TurnPreset.Gentle => _settings.OwnShipHandling.GentleTurnDegPerMin,
        TurnPreset.Hard => _settings.OwnShipHandling.HardTurnDegPerMin,
        _ => _settings.OwnShipHandling.StandardTurnDegPerMin,
    };

    /// <summary>Orders the rate of turn of a preset.</summary>
    internal void ChooseTurn(TurnPreset preset)
    {
        if (!_suppress)
            _helm.SetTurnRate(RateFor(preset) / 60.0);
    }

    /// <summary>
    /// Re-reads the orders and the live fix into the instruments. Runs on the
    /// UI thread in the running app. Guarded so refreshing never orders
    /// anything.
    /// </summary>
    internal void Refresh()
    {
        Interlocked.Exchange(ref _dirty, 0);
        var fix = _provider.Current;
        _suppress = true;
        try
        {
            _vessel = _services.VesselLink.Status;
            OnPropertyChanged(nameof(IsSourceSimulated));
            OnPropertyChanged(nameof(IsSourceAis));
            OnPropertyChanged(nameof(IsSourcePositionInput));
            OnPropertyChanged(nameof(HasEnabledPositionInputs));
            OnPropertyChanged(nameof(CanUsePositionInput));
            OnPropertyChanged(nameof(ShowNoPositionInputPrompt));
            OnPropertyChanged(nameof(PositionInputTooltip));
            OnPropertyChanged(nameof(FollowedVesselText));
            OnPropertyChanged(nameof(VesselStateText));
            OnPropertyChanged(nameof(HasVesselState));
            OnPropertyChanged(nameof(IsVesselLost));
            OnPropertyChanged(nameof(IsShadowing));
            OnPropertyChanged(nameof(IsStartedFrom));
            OnPropertyChanged(nameof(CanSteer));
            OnPropertyChanged(nameof(IsHelmEnabled));
            OnPropertyChanged(nameof(IsOn));

            RefreshLiveMetadata();

            SetHeading = Math.Round(_state.OrderedCourseDeg, 1);
            if (!_isEditingHeading)
                SetHeadingEntry = OwnShipText.Whole(_state.OrderedCourseDeg).ToString("000", CultureInfo.InvariantCulture);

            var heading = fix is null ? _state.OrderedCourseDeg : fix.Heading?.TotalDegrees ?? fix.CourseOverGround?.TotalDegrees ?? 0.0;
            Heading = heading;
            HeadingText = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_HeadingFormat, OwnShipText.Whole(heading));

            var order = _state.EngineOrder;
            var trim = _state.TrimKnots;
            var orderedKnots = Speed.FromMetresPerSecond(_state.OrderedSpeedMs).TotalKnots;
            foreach (var detent in Detents)
                detent.Update(order, _state.EngineOrderSpeeds);
            OrderText = OwnShipText.OrderWithSpeed(order, orderedKnots);
            TrimText = order == EngineOrder.Stop || Math.Abs(trim) < 0.005
                ? string.Empty
                : string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_TrimFormat, trim);
            var sog = (fix?.SpeedOverGround ?? Speed.Zero).TotalKnots;
            SogText = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_SogFormat, sog);
            IsHeld = order == EngineOrder.Stop;
            ResumeText = string.Format(
                CultureInfo.CurrentCulture,
                Strings.OwnShipPanel_ResumeFormat,
                OwnShipText.OrderWithSpeed(_state.ResumeEngineOrder, Speed.FromMetresPerSecond(_state.ResumeSpeedMs).TotalKnots));

            var turnRatePerMin = _state.TurnRateDegPerSec * 60.0;
            foreach (var preset in TurnPresets)
                preset.Update(Math.Abs(RateFor(preset.Preset) - turnRatePerMin) < 0.5);
            var rot = IsSourcePositionInput && fix?.RateOfTurnDegPerMin is { } liveRot
                ? liveRot
                : _state.RateOfTurnDegPerMin;
            var track = _state.Track;
            IsTracking = track is not null;
            OnPropertyChanged(nameof(IsSteerByHeading));
            OnPropertyChanged(nameof(IsSteerByTrack));
            var follower = _services.RouteFollower;
            // A shadowed vessel's reports steer, so Track waits for Release.
            CanSteerByTrack = CanSteer && (IsTracking || follower.CanFollowActiveRoute);
            SteerByTrackTooltip = CanSteerByTrack
                ? Strings.Tooltip_OwnShipPanel_SteerBy_Track
                : Strings.Tooltip_OwnShipPanel_SteerBy_TrackNone;
            if (follower.Pending is { } pending)
            {
                HasJoinPrompt = true;
                JoinPromptText = string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.OwnShipPanel_JoinPromptFormat,
                    Length.FromMetres(pending.OffTrackMetres).TotalNauticalMiles,
                    OwnShipText.RouteName(pending.Track.RouteName));
            }
            else
            {
                HasJoinPrompt = false;
                JoinPromptText = string.Empty;
            }

            if (track is not null)
            {
                TrackText = string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_FollowingFormat, OwnShipText.RouteName(track.RouteName));
                XteText = OwnShipText.CrossTrack(Strings.OwnShipPanel_XteFormat, track.CrossTrackMetres);
                NextWaypointText = string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.OwnShipPanel_NextWaypointFormat,
                    track.NextWaypointLabel,
                    Length.FromMetres(track.DistanceToNextMetres).TotalNauticalMiles,
                    OwnShipText.TimeToGo(track.TimeToNext));
                RateOfTurn = Math.Clamp(track.CrossTrackMetres, -track.CrossTrackLimitMetres, track.CrossTrackLimitMetres);
                RateOfTurnScale = Math.Max(1.0, track.CrossTrackLimitMetres);
                TurnBarName = Strings.Label_OwnShipPanel_CrossTrack;
            }
            else
            {
                TrackText = XteText = NextWaypointText = string.Empty;
                RateOfTurn = rot;
                RateOfTurnScale = _settings.OwnShipHandling.HardTurnDegPerMin;
                TurnBarName = Strings.Label_OwnShipPanel_RateOfTurn;
            }
            RateOfTurnText = track is not null ? XteText : rot == 0.0
                ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_RotSteadyFormat, 0)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    rot > 0.0 ? Strings.OwnShipPanel_RotStarboardFormat : Strings.OwnShipPanel_RotPortFormat,
                    Math.Abs(rot));

            if (fix is not null)
                PositionText = LatLonFormatter.Format(fix.Latitude, fix.Longitude);

            RefreshLookAhead();

            foreach (var command in _moveCommands)
                command.NotifyCanExecuteChanged();
            _moveToMyLocationCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            _suppress = false;
        }
    }

    private void RefreshLiveMetadata()
    {
        if (!IsSourcePositionInput || _services.SourceController is not { } controller)
        {
            LiveChipText = Strings.OwnShip_LiveChip;
            IsLiveWarning = false;
            IsLiveFixStale = false;
            LiveSourceNameText = string.Empty;
            LiveStateText = string.Empty;
            LiveDetailsText = string.Empty;
            return;
        }

        var liveFix = controller.LastLiveFix;
        var isStale = controller.IsLiveFixStale;
        var sourceName = controller.ActiveProviderName ?? controller.LastLiveFixProviderName;

        if (liveFix is null)
        {
            LiveChipText = Strings.OwnShip_NoFixChip;
            IsLiveWarning = true;
            IsLiveFixStale = true;
            LiveSourceNameText = !string.IsNullOrWhiteSpace(sourceName)
                ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_LiveFromFormat, sourceName)
                : HasEnabledPositionInputs
                    ? Strings.OwnShipPanel_LiveWaiting
                    : Strings.OwnShipPanel_LiveNoEnabledInputs;
            LiveStateText = HasEnabledPositionInputs
                ? OwnShipText.LiveConnectionState(controller.ConnectionState)
                : Strings.OwnShipPanel_NoPositionInput;
            LiveDetailsText = string.Empty;
            return;
        }

        LiveChipText = isStale ? Strings.OwnShip_StaleChip : Strings.OwnShip_LiveChip;
        IsLiveWarning = isStale;
        IsLiveFixStale = isStale;
        LiveSourceNameText = !string.IsNullOrWhiteSpace(sourceName)
            ? string.Format(CultureInfo.CurrentCulture, Strings.OwnShipPanel_LiveFromFormat, sourceName)
            : Strings.OwnShipMap_LivePositionInput;

        if (controller.LastLiveFixReceivedAt is { } receivedAt)
        {
            var age = OwnShipText.FixAge(receivedAt, _services.Time.GetUtcNow());
            LiveStateText = string.Format(
                CultureInfo.CurrentCulture,
                isStale ? Strings.OwnShipPanel_LiveStatusStaleFormat : Strings.OwnShipPanel_LiveStatusLiveFormat,
                age);
        }
        else
        {
            LiveStateText = isStale
                ? Strings.OwnShipPanel_LiveStatusStale
                : Strings.OwnShipPanel_FixAgeJustNow;
        }

        LiveDetailsText = OwnShipText.LiveFixDetails(
            liveFix.Quality,
            liveFix.HorizontalAccuracy?.TotalMetres,
            liveFix.SatellitesInUse,
            liveFix.Hdop);
    }

    private bool CanMoveToMyLocation() => CanSteer && CanUsePositionInput && !_isLocating;

    private async Task MoveToMyLocationAsync()
    {
        if (!CanMoveToMyLocation() || _services.SourceController is not { } controller)
            return;

        _isLocating = true;
        _moveToMyLocationCommand.NotifyCanExecuteChanged();
        try
        {
            using var cts = new CancellationTokenSource(_services.OneShotLocationTimeout);
            var fix = await controller.GetCurrentPositionAsync(cts.Token).ConfigureAwait(false);
            if (fix is not null)
            {
                if (Application.Current is not null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (CanSteer)
                            _helm.SetState(fix.Latitude, fix.Longitude);
                    });
                }
                else if (CanSteer)
                {
                    _helm.SetState(fix.Latitude, fix.Longitude);
                }
            }
            else
            {
                NotifyLocationUnavailable();
            }
        }
        catch (OperationCanceledException)
        {
            NotifyLocationUnavailable();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            NotifyLocationUnavailable();
        }
        finally
        {
            _isLocating = false;
            if (Application.Current is not null)
                Dispatcher.UIThread.Post(() => _moveToMyLocationCommand.NotifyCanExecuteChanged());
            else
                _moveToMyLocationCommand.NotifyCanExecuteChanged();
        }
    }

    private void NotifyLocationUnavailable()
    {
        _services.Notifications?.Create(Strings.OwnShip_LocationUnavailableTitle)
            .WithSeverity(NotificationSeverity.Warning)
            .WithContent(Strings.OwnShip_LocationUnavailableMessage)
            .AutoDismiss(TimeSpan.FromSeconds(5))
            .Show();
    }

    private void CommitSetHeading()
    {
        if (!_isEditingHeading)
            return;
        var text = _setHeadingEntry.Trim().TrimEnd('°');
        _isEditingHeading = false;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var degrees)
            && double.IsFinite(degrees) && degrees >= 0.0 && degrees <= 360.0)
        {
            SetHeading = degrees;
        }
        Refresh();
    }

    private void CancelSetHeading()
    {
        _isEditingHeading = false;
        Refresh();
    }

    private void MoveTo(GeoPosition? position)
    {
        if (position is { } p)
            _helm.SetState(p.Latitude, p.Longitude);
    }

    private void CopyPosition()
    {
        if (_provider.Current is { } fix)
            CopyRequested?.Invoke(this, LatLonFormatter.Format(fix.Latitude, fix.Longitude));
    }

    private void Relink(HelmVesselMode mode)
    {
        if (_vessel is { } vessel)
            _services.VesselLink.Engage(vessel.Mmsi, mode);
    }

    private void OnVesselLinkChanged(object? sender, EventArgs e)
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
    }

    private void OnSourceControllerChanged(object? sender, EventArgs e)
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
    }

    private void OnPositionInputsChanged(object? sender, EventArgs e)
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
    }

    private void OnProviderUpdated(object? sender, OwnShipPosition position)
    {
        Interlocked.Exchange(ref _dirty, 1);
        if (_timer is null)
            Refresh();
    }

    private void OnOwnShipOverlayEnabledChanged(bool enabled) => OnPropertyChanged(nameof(IsOn));

    private void OnHandlingChanged() => Refresh();

    private void OnPickerChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(IsPickingOnMap));

    private void OnMapEditorChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(IsFollowing));

    private void OnRouteFollowerChanged(object? sender, EventArgs e) => Refresh();

    private void OnLookAheadChanged(object? sender, EventArgs e) => RefreshLookAhead();

    private void OnMarinerChanged(MarinerSettings settings) => RefreshLookAhead();

    private void ShowLookAheadFinding()
    {
        if (_worstFindingPosition is { } pos)
            _services.CentreOn?.Invoke(pos);
    }

    private void RefreshLookAhead()
    {
        if (_services.LookAhead is not { } lookAhead)
            return;

        var snapshot = lookAhead.Current;
        var unit = _services.Mariner?.Current.DepthUnit ?? DepthUnit.Metres;
        var enabled = lookAhead.IsEnabled;

        var wasSuppressed = _suppress;
        _suppress = true;
        try
        {
            OnPropertyChanged(nameof(IsLookAheadEnabled));
            if (!enabled)
            {
                UkcText = Strings.OwnShipLookAhead_UkcUnknown;
                UkcBasisText = string.Empty;
                LookAheadStatusText = Strings.OwnShipLookAhead_Off;
                IsLookAheadWarning = false;
                IsLookAheadCritical = false;
                _worstFindingPosition = null;
            }
            else
            {
                var assessment = snapshot.Assessment;
                UkcText = OwnShipLookAheadText.UnderHullUkc(assessment?.UnderHull, unit);
                UkcBasisText = assessment is not null
                    ? OwnShipLookAheadText.BasisLabel(assessment.UnderHull.Basis)
                    : string.Empty;
                LookAheadStatusText = OwnShipLookAheadText.StatusSummary(
                    snapshot,
                    _provider.Current is { IsStale: false });

                var worst = assessment?.Findings.Count > 0 ? assessment.Findings[0] : null;
                IsLookAheadCritical = worst?.Severity == LiveUkcSeverity.Critical
                    || assessment?.UnderHull.Band == ClearanceBand.Below;
                IsLookAheadWarning = !IsLookAheadCritical
                    && (worst is not null || assessment?.UnderHull.Band == ClearanceBand.Tight);
                _worstFindingPosition = worst?.Position;
            }

            OnPropertyChanged(nameof(HasLookAheadFinding));
            _showLookAheadFindingCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            _suppress = wasSuppressed;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _provider.Updated -= OnProviderUpdated;
        _settings.OwnShipOverlayEnabledChanged -= OnOwnShipOverlayEnabledChanged;
        _settings.OwnShipHandlingChanged -= OnHandlingChanged;
        _services.Picker.Changed -= OnPickerChanged;
        _services.MapEditor.Changed -= OnMapEditorChanged;
        _services.VesselLink.Changed -= OnVesselLinkChanged;
        _services.RouteFollower.Changed -= OnRouteFollowerChanged;
        if (_services.SourceController is not null)
            _services.SourceController.SourceChanged -= OnSourceControllerChanged;
        if (_services.PositionInputs is not null)
            _services.PositionInputs.Changed -= OnPositionInputsChanged;
        if (_services.LookAhead is not null)
            _services.LookAhead.Changed -= OnLookAheadChanged;
        if (_services.Mariner is not null)
            _services.Mariner.Changed -= OnMarinerChanged;
        _timer?.Stop();
    }
}

/// <summary>A turn preset: a rate of turn of the vessel, set in Settings › Vessels.</summary>
internal enum TurnPreset
{
    /// <summary>The slowest.</summary>
    Gentle,

    /// <summary>The default.</summary>
    Standard,

    /// <summary>The fastest.</summary>
    Hard,
}

/// <summary>One detent of the engine telegraph.</summary>
internal sealed class EngineOrderDetentViewModel : ViewModelBase
{
    private readonly IOwnShipHelm _helm;
    private bool _isSelected;
    private string _tooltip = string.Empty;
    private bool _updating;

    /// <summary>Creates the detent.</summary>
    /// <param name="order">Its order.</param>
    /// <param name="helm">Where choosing it goes.</param>
    public EngineOrderDetentViewModel(EngineOrder order, IOwnShipHelm helm)
    {
        ArgumentNullException.ThrowIfNull(helm);
        Order = order;
        _helm = helm;
    }

    /// <summary>The order.</summary>
    public EngineOrder Order { get; }

    /// <summary>"HALF", as the telegraph reads.</summary>
    public string Label => OwnShipText.Order(Order);

    /// <summary>"Half", its accessible name.</summary>
    public string Name => OwnShipText.OrderName(Order);

    /// <summary>"OwnShip.Telegraph.Half".</summary>
    public string AutomationId => "OwnShip.Telegraph." + Order;

    /// <summary>"Half ahead: 9 kn".</summary>
    public string Tooltip
    {
        get => _tooltip;
        private set => SetProperty(ref _tooltip, value);
    }

    /// <summary>Whether the lever is at this detent. Choosing it orders it.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value && !_updating)
                _helm.SetEngineOrder(Order);
        }
    }

    /// <summary>Shows the telegraph at <paramref name="current"/>, without ordering anything.</summary>
    internal void Update(EngineOrder current, EngineOrderSpeeds speeds)
    {
        _updating = true;
        try
        {
            IsSelected = current == Order;
            Tooltip = Order == EngineOrder.Stop
                ? Strings.Tooltip_OwnShipPanel_Stop
                : string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_OwnShipPanel_OrderFormat, Name, speeds.KnotsFor(Order));
        }
        finally
        {
            _updating = false;
        }
    }
}

/// <summary>One of the Gentle, Standard and Hard turn presets.</summary>
internal sealed class TurnPresetViewModel : ViewModelBase
{
    private readonly OwnShipPanelViewModel _panel;
    private bool _isSelected;
    private bool _updating;

    /// <summary>Creates the preset.</summary>
    /// <param name="preset">Which.</param>
    /// <param name="panel">The panel, which knows the vessel's rates.</param>
    public TurnPresetViewModel(TurnPreset preset, OwnShipPanelViewModel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        Preset = preset;
        _panel = panel;
    }

    /// <summary>The preset.</summary>
    public TurnPreset Preset { get; }

    /// <summary>"Gentle", "Standard" or "Hard".</summary>
    public string Label => Preset switch
    {
        TurnPreset.Gentle => Strings.OwnShipPanel_Turn_Gentle,
        TurnPreset.Hard => Strings.OwnShipPanel_Turn_Hard,
        _ => Strings.OwnShipPanel_Turn_Standard,
    };

    /// <summary>"OwnShip.Turn.Gentle".</summary>
    public string AutomationId => "OwnShip.Turn." + Preset;

    /// <summary>"Turn at 60°/min".</summary>
    public string Tooltip =>
        string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_OwnShipPanel_TurnFormat, _panel.RateFor(Preset));

    /// <summary>Whether own ship turns at this preset's rate. Choosing it orders the rate.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value && !_updating)
                _panel.ChooseTurn(Preset);
        }
    }

    /// <summary>Shows whether this preset is in use, without ordering anything.</summary>
    internal void Update(bool isSelected)
    {
        _updating = true;
        try
        {
            IsSelected = isSelected;
            OnPropertyChanged(nameof(Tooltip));
        }
        finally
        {
            _updating = false;
        }
    }
}
