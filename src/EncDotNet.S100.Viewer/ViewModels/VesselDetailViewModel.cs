using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Routing;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One label and value of a vessel's detail.</summary>
/// <param name="label">The label.</param>
/// <param name="isNumeric">Whether the value is set in the monospaced font, so it doesn't jitter.</param>
internal sealed class VesselDetailRow(string label, bool isNumeric) : ViewModelBase
{
    private string _value = string.Empty;
    private bool _isUrgent;

    /// <summary>The label.</summary>
    public string Label { get; } = label;

    /// <summary>Whether the value is set in the monospaced font.</summary>
    public bool IsNumeric { get; } = isNumeric;

    /// <summary>The value.</summary>
    public string Value
    {
        get => _value;
        set => SetProperty(ref _value, value);
    }

    /// <summary>Whether the value belongs to a close approach alert.</summary>
    public bool IsUrgent
    {
        get => _isUrgent;
        set => SetProperty(ref _isUrgent, value);
    }

    /// <summary>Whether <paramref name="other"/> is the same row, whatever its value.</summary>
    /// <param name="other">The other row.</param>
    public bool IsSameRow(VesselDetailRow other) => Label == other.Label && IsNumeric == other.IsNumeric;
}

/// <summary>A section of a vessel's detail, such as Encounter.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Rows">The rows that have a value.</param>
internal sealed record VesselDetailSection(string Heading, IReadOnlyList<VesselDetailRow> Rows);

/// <summary>What a vessel's detail can do. An action without a delegate isn't offered.</summary>
internal sealed record VesselDetailActions
{
    /// <summary>The alerts, to acknowledge and mute.</summary>
    public ITrafficAlertService? Alerts { get; init; }

    /// <summary>Makes own ship start from or shadow a vessel (own-ship UX design P7).</summary>
    public Action<uint, HelmVesselMode>? TakeHelm { get; init; }

    /// <summary>Stops own ship following a vessel.</summary>
    public Action? ReleaseHelm { get; init; }

    /// <summary>Selects a vessel in the Vessels panel.</summary>
    public Action<uint>? ShowInVessels { get; init; }

    /// <summary>The tags and notes, to edit a vessel's.</summary>
    public VesselTagState? Tags { get; init; }

    /// <summary>Managed fleets, to add/edit a vessel's fleet memberships and operational profile.</summary>
    public FleetState? Fleets { get; init; }

    /// <summary>The routes assigned to fleet vessels, for the Voyage card (#2151).</summary>
    public VoyageBindingService? Voyages { get; init; }

    /// <summary>What lies ahead on those routes (#2152).</summary>
    public VoyageRiskService? VoyageRisks { get; init; }

    /// <summary>Makes a route the active route and zooms to it.</summary>
    public Action<Route>? ShowRoute { get; init; }
}

/// <summary>An open route a fleet vessel can be assigned, in the Voyage card's menu.</summary>
internal sealed class VoyageRouteChoice
{
    /// <summary>Creates the choice.</summary>
    /// <param name="route">The route.</param>
    /// <param name="isCurrent">Whether it's the vessel's route now.</param>
    /// <param name="choose">Assigns it.</param>
    /// <param name="idPrefix">The automation id prefix of the card it's on.</param>
    public VoyageRouteChoice(Route route, bool isCurrent, Action<Route> choose, string idPrefix)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(choose);
        Route = route;
        IsCurrent = isCurrent;
        Name = string.IsNullOrWhiteSpace(route.Name) ? Strings.Voyage_UnnamedRoute : route.Name.Trim();
        ChooseCommand = new RelayCommand(() => choose(route), () => !isCurrent);
        AutomationId = idPrefix + ".Voyage.RouteChoice";
    }

    /// <summary>The choice's automation id, after the card it's on.</summary>
    public string AutomationId { get; }

    /// <summary>The route.</summary>
    public Route Route { get; }

    /// <summary>The route's name.</summary>
    public string Name { get; }

    /// <summary>Whether it's the vessel's route now.</summary>
    public bool IsCurrent { get; }

    /// <summary>Assigns the route to the vessel.</summary>
    public RelayCommand ChooseCommand { get; }

    /// <summary>Whether <paramref name="other"/> offers the same route the same way.</summary>
    /// <param name="other">The other choice.</param>
    public bool IsSameAs(VoyageRouteChoice other) =>
        ReferenceEquals(Route, other.Route) && IsCurrent == other.IsCurrent && Name == other.Name;
}

/// <summary>
/// One vessel's encounter, motion, inputs, identity and size, with what the
/// user can do about it. The Vessels panel and the pick report both show it.
/// </summary>
internal sealed class VesselDetailViewModel : ViewModelBase, IDynamicPickCard
{
    private readonly VesselDetailActions _actions;
    private readonly Action<VesselDetailViewModel>? _released;
    private uint? _mmsi;
    private string _name = string.Empty;
    private string _subtitle = string.Empty;
    private string? _notice;
    private string? _responseText;
    private string? _note;
    private IReadOnlyList<VesselDetailSection> _sections = [];
    private bool _canAcknowledge;
    private bool _canMute;
    private bool _canUnmute;
    private bool _canTakeHelm;
    private bool _canShadow;
    private bool _canReleaseHelm;
    private IReadOnlyList<VesselTagChip> _chips = [];
    private string? _tagNote;
    private string? _tagExpiryText;
    private bool _canEditTags;
    private VesselTagEditorViewModel? _editor;
    private VesselTagFacts _facts;
    private FleetMemberSnapshot? _fleetMember;
    private VesselSnapshot? _lastVessel;
    private bool _isFleetMember;
    private bool _canEditFleetProfile;
    private string? _draftDiscrepancyText;
    private string? _bindingChangeText;
    private FleetProfileEditorViewModel? _fleetProfileEditor;
    private VesselKey? _voyageVessel;
    private Route? _voyageRoute;
    private bool _hasVoyageCard;
    private bool _isVoyageAssigned;
    private string? _voyageRouteName;
    private string? _voyageStatusText;
    private VoyageTone _voyageTone;
    private string? _voyageProgressText;
    private string? _voyageEtaText;
    private string? _voyageNote;
    private string? _riskText;
    private VoyageTone _riskTone;
    private IReadOnlyList<VoyageRouteChoice> _routeChoices = [];
    private string? _ukcText;
    private string? _ukcTooltip;
    private bool _isUkcGood;
    private bool _isUkcCaution;
    private bool _isUkcWarning;

    /// <summary>Creates an empty detail.</summary>
    /// <param name="actions">What it can do.</param>
    /// <param name="idPrefix">What its controls' automation ids start with.</param>
    /// <param name="released">Told when the pick report no longer shows it.</param>
    public VesselDetailViewModel(
        VesselDetailActions actions,
        string idPrefix,
        Action<VesselDetailViewModel>? released = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentException.ThrowIfNullOrWhiteSpace(idPrefix);
        IdPrefix = idPrefix;
        _actions = actions;
        _released = released;
        AcknowledgeCommand = new RelayCommand(() => WithMmsi(m => _actions.Alerts?.Acknowledge(m)));
        MuteCommand = new RelayCommand<int>(minutes =>
            WithMmsi(m => _actions.Alerts?.Mute(m, TimeSpan.FromMinutes(minutes))));
        UnmuteCommand = new RelayCommand(() => WithMmsi(m => _actions.Alerts?.Unmute(m)));
        TakeHelmCommand = new RelayCommand(() => WithMmsi(m => _actions.TakeHelm?.Invoke(m, HelmVesselMode.StartFrom)));
        ShadowCommand = new RelayCommand(() => WithMmsi(m => _actions.TakeHelm?.Invoke(m, HelmVesselMode.Shadow)));
        ReleaseHelmCommand = new RelayCommand(() => _actions.ReleaseHelm?.Invoke());
        ShowInVesselsCommand = new RelayCommand(() => WithMmsi(m => _actions.ShowInVessels?.Invoke(m)));
        EditTagsCommand = new RelayCommand(BeginEditTags);
        EditFleetProfileCommand = new RelayCommand(BeginEditFleetProfile);
        UnassignRouteCommand = new RelayCommand(() =>
        {
            if (_voyageVessel is { } vessel)
                _actions.Voyages?.Unassign(vessel);
        });
        ReviewFindingsCommand = new RelayCommand(() =>
        {
            if (_voyageVessel is { } vessel)
                _actions.VoyageRisks?.Review(vessel);
        });
        ShowRouteCommand = new RelayCommand(
            () =>
            {
                if (_voyageRoute is { } route)
                    _actions.ShowRoute?.Invoke(route);
            },
            () => _voyageRoute is not null && _actions.ShowRoute is not null);
    }

    /// <summary>What lies ahead: "2 new S-124 warnings · Wind above 30 kn for 3 h on leg 6"; <see langword="null"/> before the first check.</summary>
    public string? RiskText
    {
        get => _riskText;
        private set => SetProperty(ref _riskText, value);
    }

    /// <summary>Whether something ahead must be reviewed.</summary>
    public bool IsRiskWarning => _riskTone == VoyageTone.Warning;

    /// <summary>Whether something ahead should be checked, or the check failed.</summary>
    public bool IsRiskCaution => _riskTone == VoyageTone.Caution;

    /// <summary>Opens the route's findings for what the vessel has left of it.</summary>
    public RelayCommand ReviewFindingsCommand { get; }

    /// <summary>Raised when a route was chosen in the Voyage card, so the view closes its menu.</summary>
    public event EventHandler? RouteChosen;

    /// <summary>Whether the Voyage card shows: the vessel is in a fleet.</summary>
    public bool HasVoyageCard
    {
        get => _hasVoyageCard;
        private set => SetProperty(ref _hasVoyageCard, value);
    }

    /// <summary>Whether the vessel has a route.</summary>
    public bool IsVoyageAssigned
    {
        get => _isVoyageAssigned;
        private set
        {
            if (!SetProperty(ref _isVoyageAssigned, value))
                return;
            OnPropertyChanged(nameof(IsVoyageUnassigned));
            OnPropertyChanged(nameof(AssignRouteText));
            OnPropertyChanged(nameof(AssignRouteTooltip));
        }
    }

    /// <summary>The route menu's button: Assign route, or Change route when it has one.</summary>
    public string AssignRouteText => IsVoyageAssigned ? Strings.Voyage_ChangeRoute : Strings.Voyage_AssignRoute;

    /// <summary>The route menu button's tooltip.</summary>
    public string AssignRouteTooltip => IsVoyageAssigned ? Strings.Tooltip_Voyage_ChangeRoute : Strings.Tooltip_Voyage_AssignRoute;

    /// <summary>Whether the vessel is in a fleet and has no route.</summary>
    public bool IsVoyageUnassigned => HasVoyageCard && !IsVoyageAssigned;

    /// <summary>The name of the vessel's route.</summary>
    public string? VoyageRouteName
    {
        get => _voyageRouteName;
        private set => SetProperty(ref _voyageRouteName, value);
    }

    /// <summary>The voyage's status: "On track · ETA +15 min".</summary>
    public string? VoyageStatusText
    {
        get => _voyageStatusText;
        private set => SetProperty(ref _voyageStatusText, value);
    }

    /// <summary>How the status is coloured.</summary>
    public VoyageTone VoyageTone
    {
        get => _voyageTone;
        private set
        {
            if (!SetProperty(ref _voyageTone, value))
                return;
            OnPropertyChanged(nameof(IsVoyageGood));
            OnPropertyChanged(nameof(IsVoyageCaution));
            OnPropertyChanged(nameof(IsVoyageWarning));
        }
    }

    /// <summary>Whether the status is good news, for its colour.</summary>
    public bool IsVoyageGood => VoyageTone == VoyageTone.Good;

    /// <summary>Whether the status calls for attention, for its colour.</summary>
    public bool IsVoyageCaution => VoyageTone == VoyageTone.Caution;

    /// <summary>Whether the status is a warning, for its colour.</summary>
    public bool IsVoyageWarning => VoyageTone == VoyageTone.Warning;

    /// <summary>Where the vessel is on its route: "WP 4 of 11 · 142 NM to go".</summary>
    public string? VoyageProgressText
    {
        get => _voyageProgressText;
        private set => SetProperty(ref _voyageProgressText, value);
    }

    /// <summary>The estimated and planned arrival.</summary>
    public string? VoyageEtaText
    {
        get => _voyageEtaText;
        private set => SetProperty(ref _voyageEtaText, value);
    }

    /// <summary>Why there's nothing to show: no route is open, or the vessel's isn't.</summary>
    public string? VoyageNote
    {
        get => _voyageNote;
        private set => SetProperty(ref _voyageNote, value);
    }

    /// <summary>The open routes the vessel can be assigned.</summary>
    public IReadOnlyList<VoyageRouteChoice> RouteChoices
    {
        get => _routeChoices;
        private set
        {
            if (_routeChoices.Count == value.Count && _routeChoices.Zip(value).All(p => p.First.IsSameAs(p.Second)))
                return;
            _routeChoices = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasRouteChoices));
        }
    }

    /// <summary>Whether a route is open to assign.</summary>
    public bool HasRouteChoices => RouteChoices.Count > 0;

    /// <summary>Takes the vessel's route away.</summary>
    public RelayCommand UnassignRouteCommand { get; }

    /// <summary>Makes the vessel's route the active route and zooms to it.</summary>
    public RelayCommand ShowRouteCommand { get; }

    /// <summary>Raised when the Tags and note editor is done, so the view closes it.</summary>
    public event EventHandler? EditorClosed;

    /// <summary>Raised when the Fleet profile editor is done, so the view closes it.</summary>
    public event EventHandler? FleetProfileEditorClosed;

    /// <summary>What its controls' automation ids start with: the panel and the pick report can show at once.</summary>
    public string IdPrefix { get; }

    /// <summary>The name, or the MMSI.</summary>
    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>The kind of ship and what it's doing, or how long ago it was heard.</summary>
    public string Subtitle
    {
        get => _subtitle;
        private set => SetProperty(ref _subtitle, value);
    }

    /// <summary>Why the vessel isn't in the list, if it isn't.</summary>
    public string? Notice
    {
        get => _notice;
        private set => SetProperty(ref _notice, value);
    }

    /// <summary>What acknowledging or muting did, if the user did.</summary>
    public string? ResponseText
    {
        get => _responseText;
        private set => SetProperty(ref _responseText, value);
    }

    /// <summary>What the prediction assumes.</summary>
    public string? Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    /// <summary>The vessel's tags as chips.</summary>
    public IReadOnlyList<VesselTagChip> Chips
    {
        get => _chips;
        private set
        {
            if (_chips.SequenceEqual(value))
                return;
            _chips = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTags));
        }
    }

    /// <summary>Whether the vessel has a tag or a note.</summary>
    public bool HasTags => Chips.Count > 0 || TagNote is not null;

    /// <summary>The user's note on the vessel.</summary>
    public string? TagNote
    {
        get => _tagNote;
        private set
        {
            if (SetProperty(ref _tagNote, value))
                OnPropertyChanged(nameof(HasTags));
        }
    }

    /// <summary>"Tags and note expire at the end of the shift (18:00)."; <see langword="null"/> without either.</summary>
    public string? TagExpiryText
    {
        get => _tagExpiryText;
        private set => SetProperty(ref _tagExpiryText, value);
    }

    /// <summary>Whether the vessel's tags and note can be edited.</summary>
    public bool CanEditTags
    {
        get => _canEditTags;
        private set => SetProperty(ref _canEditTags, value);
    }

    /// <summary>The Tags and note editor while it's open.</summary>
    public VesselTagEditorViewModel? Editor
    {
        get => _editor;
        private set => SetProperty(ref _editor, value);
    }

    /// <summary>Opens the Tags and note editor on the vessel's tags as they are now.</summary>
    public RelayCommand EditTagsCommand { get; }

    /// <summary>Whether the vessel can be added to a fleet or have its fleet profile edited.</summary>
    public bool CanEditFleetProfile
    {
        get => _canEditFleetProfile;
        private set => SetProperty(ref _canEditFleetProfile, value);
    }

    /// <summary>"Add to fleet…" or "Fleet profile…".</summary>
    public string EditFleetProfileText => _isFleetMember ? Strings.Fleet_EditProfile : Strings.Fleet_AddToFleet;

    /// <summary>Draught discrepancy cue when AIS draught differs from profile draft.</summary>
    public string? DraftDiscrepancyText
    {
        get => _draftDiscrepancyText;
        private set => SetProperty(ref _draftDiscrepancyText, value);
    }

    /// <summary>Informational notice when an IMO-matched vessel was bound or re-bound to a new MMSI.</summary>
    public string? BindingChangeText
    {
        get => _bindingChangeText;
        private set => SetProperty(ref _bindingChangeText, value);
    }

    /// <summary>The Fleet profile editor while it's open.</summary>
    public FleetProfileEditorViewModel? FleetProfileEditor
    {
        get => _fleetProfileEditor;
        private set => SetProperty(ref _fleetProfileEditor, value);
    }

    /// <summary>Opens the Fleet profile editor flyout.</summary>
    public RelayCommand EditFleetProfileCommand { get; }

    /// <summary>Concise live UKC pill text for the vessel detail card, e.g. "UKC 2.1 m", or <see langword="null"/> (#2318).</summary>
    public string? UkcText
    {
        get => _ukcText;
        private set => SetProperty(ref _ukcText, value);
    }

    /// <summary>Tooltip describing the live UKC values and depth basis (#2318).</summary>
    public string? UkcTooltip
    {
        get => _ukcTooltip;
        private set => SetProperty(ref _ukcTooltip, value);
    }

    /// <summary>Whether live UKC meets the required margin with comfortable clearance.</summary>
    public bool IsUkcGood
    {
        get => _isUkcGood;
        private set => SetProperty(ref _isUkcGood, value);
    }

    /// <summary>Whether live UKC is within the tight clearance margin (amber cue).</summary>
    public bool IsUkcCaution
    {
        get => _isUkcCaution;
        private set => SetProperty(ref _isUkcCaution, value);
    }

    /// <summary>Whether live UKC is below required clearance or a grounding hazard lies ahead (red cue).</summary>
    public bool IsUkcWarning
    {
        get => _isUkcWarning;
        private set => SetProperty(ref _isUkcWarning, value);
    }

    /// <summary>The sections. A new list only when a row comes or goes; otherwise the rows' values change.</summary>
    public IReadOnlyList<VesselDetailSection> Sections
    {
        get => _sections;
        private set => SetProperty(ref _sections, value);
    }

    /// <summary>Whether the vessel has a new alert to acknowledge.</summary>
    public bool CanAcknowledge
    {
        get => _canAcknowledge;
        private set => SetActions(ref _canAcknowledge, value, nameof(CanAcknowledge));
    }

    /// <summary>Whether the vessel can be muted.</summary>
    public bool CanMute
    {
        get => _canMute;
        private set => SetActions(ref _canMute, value, nameof(CanMute));
    }

    /// <summary>Whether the vessel is muted.</summary>
    public bool CanUnmute
    {
        get => _canUnmute;
        private set => SetActions(ref _canUnmute, value, nameof(CanUnmute));
    }

    /// <summary>Whether own ship can start from the vessel.</summary>
    public bool CanTakeHelm
    {
        get => _canTakeHelm;
        private set => SetActions(ref _canTakeHelm, value, nameof(CanTakeHelm));
    }

    /// <summary>Whether own ship can shadow the vessel.</summary>
    public bool CanShadow
    {
        get => _canShadow;
        private set => SetActions(ref _canShadow, value, nameof(CanShadow));
    }

    /// <summary>Whether own ship is following a vessel.</summary>
    public bool CanReleaseHelm
    {
        get => _canReleaseHelm;
        private set => SetActions(ref _canReleaseHelm, value, nameof(CanReleaseHelm));
    }

    /// <summary>Whether any button shows.</summary>
    public bool HasActions => CanAcknowledge || CanMute || CanUnmute || CanTakeHelm || CanShadow || CanReleaseHelm;

    /// <summary>Acknowledges the vessel's alert.</summary>
    public RelayCommand AcknowledgeCommand { get; }

    /// <summary>Mutes the vessel; the parameter is the minutes.</summary>
    public RelayCommand<int> MuteCommand { get; }

    /// <summary>Ends the vessel's mute.</summary>
    public RelayCommand UnmuteCommand { get; }

    /// <summary>Makes own ship start from the vessel: copy it once, then steer.</summary>
    public RelayCommand TakeHelmCommand { get; }

    /// <summary>Makes own ship shadow the vessel: take each of its reports.</summary>
    public RelayCommand ShadowCommand { get; }

    /// <summary>Stops own ship following a vessel.</summary>
    public RelayCommand ReleaseHelmCommand { get; }

    /// <summary>Selects the vessel in the Vessels panel.</summary>
    public RelayCommand ShowInVesselsCommand { get; }

    /// <inheritdoc />
    public IReadOnlyList<GeoPosition>? Outline => null;

    /// <inheritdoc />
    public void Release() => _released?.Invoke(this);

    /// <summary>Shows a vessel's latest values.</summary>
    /// <param name="item">The vessel.</param>
    /// <param name="context">What the text depends on besides the vessel.</param>
    /// <param name="notice">Why it isn't in the list, if it isn't.</param>
    public void Show(VesselListItem item, VesselTextContext context, string? notice = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(context);
        var vessel = item.Vessel;
        var member = item.FleetMember;
        _mmsi = vessel.Mmsi;
        _fleetMember = member;
        _lastVessel = vessel;
        Name = item.Name;
        var lastHeard = vessel.LastHeard > DateTimeOffset.MinValue
            ? VesselText.LastHeard(vessel.LastHeard, context.Now)
            : null;
        var type = VesselText.ShipType(vessel.ShipType);
        if (item.IsUnheard && member is not null)
        {
            Subtitle = member.BindingStatus == VesselBindingStatus.Unbound && member.Profile.Imo.HasValue
                ? Strings.Fleet_Presence_WaitingImo
                : Strings.Fleet_Presence_WaitingAis;
        }
        else if (item.IsSilent && member is not null)
        {
            Subtitle = VesselText.Join(
                Strings.Fleet_Presence_Silent,
                member.LastSeenAt is { } seen ? VesselText.LastHeard(seen, context.Now) : lastHeard);
        }
        else if (item.IsLost)
        {
            Subtitle = VesselText.Join(type, Strings.Vessels_SignalLost, lastHeard);
        }
        else if (vessel.State == TargetLifecycleState.Coasting)
        {
            Subtitle = VesselText.Join(type, Strings.Vessels_Estimated, lastHeard);
        }
        else
        {
            Subtitle = VesselText.Join(type, VesselText.Activity(vessel));
        }

        Notice = notice;
        ShowLiveUkc(item);
        ShowTags(item, context);
        ShowFleetCues(item);
        ShowVoyage(item, context);

        // A vessel can be muted before it alerts, such as one that keeps company.
        var mutedUntil = vessel.Mmsi is { } mmsi ? _actions.Alerts?.MutedUntil(mmsi) : null;
        var canRespond = _actions.Alerts is not null && vessel.Mmsi is not null && !item.IsExpired && !item.IsUnheard && !item.IsSilent;
        CanAcknowledge = canRespond && item.IsNew;
        CanMute = canRespond && mutedUntil is null;
        CanUnmute = canRespond && mutedUntil is not null;
        CanTakeHelm = _actions.TakeHelm is not null && vessel.Mmsi is not null && !item.IsLost && !item.IsUnheard && !item.IsSilent;
        CanShadow = CanTakeHelm;
        CanReleaseHelm = false;
        ResponseText = ResponseOf(item, mutedUntil, context);

        var profile = member?.Profile;
        var effectiveCallSign = vessel.CallSign ?? profile?.CallSign;
        var effectiveImo = vessel.Imo?.ToString(CultureInfo.InvariantCulture) ?? profile?.Imo?.ToString();
        var effectiveLength = vessel.LengthMetres ?? profile?.Length?.TotalMetres;
        var effectiveBeam = vessel.BeamMetres ?? profile?.Beam?.TotalMetres;

        var sections = new List<VesselDetailSection>();
        if (!item.IsUnheard && !(item.IsSilent && member is not null))
        {
            if (item.LiveUkc is { } ukc)
                sections.Add(Section(Strings.Vessels_LiveUkc_DetailSection, LiveUkcRows(ukc)));
            sections.Add(Section(Strings.Vessels_Detail_Encounter, EncounterRows(item, context)));
            sections.Add(Section(Strings.Vessels_Detail_Motion, MotionRows(vessel)));
        }
        else if (item.IsSilent && member?.LastKnown is { } lastKnown)
        {
            sections.Add(Section(Strings.Fleet_Detail_LastKnown, LastKnownRows(lastKnown, context)));
        }

        sections.Add(Section(Strings.Vessels_Detail_HeardFrom, vessel.Reports
            .OrderByDescending(r => r.IsUsed)
            .Select(r => Row(
                context.Inputs.FirstOrDefault(i => i.ProviderId == r.ProviderId)?.DisplayName ?? r.ProviderId,
                VesselText.Join(
                    VesselText.Ago(r.LastReceivedAt, context.Now),
                    r.IsUsed ? Strings.Vessels_InputUsed : null)))));

        sections.Add(Section(Strings.Vessels_Detail_Identity,
        [
            Row(Strings.Vessels_Label_Mmsi, vessel.Mmsi is { } m ? VesselText.Mmsi(m) : null, isNumeric: true),
            Row(Strings.Vessels_Label_CallSign, effectiveCallSign, isNumeric: true),
            Row(Strings.Vessels_Label_Imo, effectiveImo, isNumeric: true),
        ]));

        sections.Add(Section(Strings.Vessels_Detail_Voyage,
        [
            Row(Strings.Vessels_Label_Destination, vessel.Destination),
            Row(Strings.Vessels_Label_Eta, vessel.Eta is { } eta
                ? VesselText.Format(Strings.Vessels_EtaFormat, eta.UtcDateTime)
                : null),
        ]));

        sections.Add(Section(Strings.Vessels_Detail_Dimensions,
        [
            Row(Strings.Vessels_Label_Dimensions, effectiveLength is { } length && effectiveBeam is { } beam
                ? VesselText.Format(Strings.Vessels_DimensionsFormat, length, beam)
                : null, isNumeric: true),
            Row(Strings.Vessels_Label_Draught, vessel.DraughtMetres is { } draught
                ? VesselText.Format(Strings.Vessels_DraughtFormat, draught)
                : null, isNumeric: true),
        ]));

        if (profile is not null)
        {
            sections.Add(Section(Strings.Fleet_Detail_Profile, FleetProfileRows(profile)));
        }

        SetSections(sections);

        var isPredicted = !item.IsLost && !item.IsUnheard && vessel.Encounter is { IsApproaching: true };
        Note = JoinSentences(
            isPredicted ? Strings.Vessels_Note_Assumes : null,
            context.IsOwnShipSimulated && vessel.RangeMetres is not null ? Strings.Vessels_Note_Simulated : null);
    }

    /// <summary>Shows own ship.</summary>
    /// <param name="own">Own ship's values.</param>
    /// <param name="subtitle">Whether it's simulated or follows a vessel.</param>
    /// <param name="isFollowing">Whether it follows a vessel.</param>
    public void ShowOwnShip(VesselSnapshot own, string subtitle, bool isFollowing)
    {
        ArgumentNullException.ThrowIfNull(own);
        _mmsi = null;
        _fleetMember = null;
        _lastVessel = null;
        Name = Strings.Vessels_OwnShip_Name;
        Chips = [];
        TagNote = null;
        TagExpiryText = null;
        CanEditTags = false;
        CanEditFleetProfile = false;
        DraftDiscrepancyText = null;
        BindingChangeText = null;
        UkcText = null;
        UkcTooltip = null;
        IsUkcGood = false;
        IsUkcCaution = false;
        IsUkcWarning = false;
        ClearVoyage();
        if (_isFleetMember)
        {
            _isFleetMember = false;
            OnPropertyChanged(nameof(EditFleetProfileText));
        }
        Subtitle = subtitle;
        Notice = null;
        ResponseText = null;
        Note = null;
        CanAcknowledge = false;
        CanMute = false;
        CanUnmute = false;
        CanTakeHelm = false;
        CanShadow = false;
        CanReleaseHelm = _actions.ReleaseHelm is not null && isFollowing;
        SetSections(Section(Strings.Vessels_Detail_Motion, MotionRows(own)));
    }

    private void ShowLiveUkc(VesselListItem item)
    {
        UkcText = item.UkcText;
        UkcTooltip = item.UkcTooltip;
        IsUkcWarning = item.IsUkcWarning;
        IsUkcCaution = item.IsUkcCaution;
        IsUkcGood = item.UkcText is not null && !item.IsUkcWarning && !item.IsUkcCaution;
    }

    private static IEnumerable<VesselDetailRow?> LiveUkcRows(LiveUkcAssessment ukc)
    {
        if (ukc.UnderHull.Clearance is { } underHull)
        {
            yield return Row(
                Strings.Vessels_LiveUkc_Label_UnderHull,
                VesselText.Format(Strings.Fleet_MetresFormat, underHull.TotalMetres),
                isNumeric: true,
                isUrgent: ukc.UnderHull.Band == ClearanceBand.Below);
        }

        if (ukc.MinimumCorridorClearance is { } corridorMin)
        {
            yield return Row(
                Strings.Vessels_LiveUkc_Label_LookAhead,
                VesselText.Format(Strings.Fleet_MetresFormat, corridorMin.TotalMetres),
                isNumeric: true,
                isUrgent: ukc.WorstCorridorSample?.Band == ClearanceBand.Below);
        }

        yield return Row(
            Strings.Fleet_Label_RequiredUkc,
            VesselText.Format(Strings.Fleet_MetresFormat, ukc.EffectiveRequiredUkc.TotalMetres),
            isNumeric: true);

        var waterDepth = ukc.WorstCorridorSample?.WaterDepth ?? ukc.UnderHull.WaterDepth;
        if (waterDepth is { } depth)
        {
            yield return Row(
                Strings.Vessels_LiveUkc_Label_WaterDepth,
                VesselText.Format(Strings.Fleet_MetresFormat, depth.TotalMetres),
                isNumeric: true);
        }

        var basis = ukc.UnderHull.Basis != LiveUkcBasis.NoChartData
            ? ukc.UnderHull.Basis
            : ukc.WorstCorridorSample?.Basis ?? LiveUkcBasis.NoChartData;
        if (WatchComplianceText.BasisLabel(basis) is { } basisText)
            yield return Row(Strings.Vessels_LiveUkc_Label_DepthBasis, basisText);
    }

    private void ShowTags(VesselListItem item, VesselTextContext context)
    {
        _facts = item.Vessel.TagFacts;
        Chips = item.Chips;
        TagNote = item.TagNote;
        CanEditTags = _actions.Tags is not null && _mmsi is not null;
        var entry = _mmsi is { } mmsi ? _actions.Tags?.Entry(mmsi) : null;
        TagExpiryText = entry is null || (entry.Tags.Count == 0 && entry.Note is null)
            ? null
            : entry.ExpiresAt is not { } at
                ? Strings.VesselTag_KeptUntilCleared
                : VesselText.Format(
                    entry.Expiry == VesselTagExpiry.EndOfShift ? Strings.VesselTag_ExpiresEndOfShiftFormat : Strings.VesselTag_ExpiresAtFormat,
                    TimeFormatting.FormatClock(at.UtcDateTime, context.TimeFormat));
    }

    private void BeginEditTags()
    {
        if (_actions.Tags is not { } tags || _mmsi is not { } mmsi)
            return;
        if (Editor is { } previous)
            previous.Closed -= OnEditorClosed;
        var editor = new VesselTagEditorViewModel(tags, mmsi, Name, _facts);
        editor.Closed += OnEditorClosed;
        Editor = editor;
    }

    private void OnEditorClosed(object? sender, EventArgs e)
    {
        if (sender is VesselTagEditorViewModel editor)
            editor.Closed -= OnEditorClosed;
        EditorClosed?.Invoke(this, EventArgs.Empty);
    }

    private void ShowFleetCues(VesselListItem item)
    {
        var member = item.FleetMember;
        var isMember = item.FleetIds.Count > 0 || member is not null;
        if (_isFleetMember != isMember)
        {
            _isFleetMember = isMember;
            OnPropertyChanged(nameof(EditFleetProfileText));
        }

        CanEditFleetProfile = _actions.Fleets is not null && (_mmsi is not null || member is not null);

        DraftDiscrepancyText = member is { HasDraftDiscrepancy: true, Profile.Draft: { } profileDraft, ReportedDraught: { } reported }
            ? VesselText.Format(Strings.Fleet_DraftDiscrepancyFormat, profileDraft.TotalMetres, reported.TotalMetres)
            : null;

        BindingChangeText = member?.LastBindingChange switch
        {
            { IsReflag: true, PreviousMmsi: { } previous } change =>
                VesselText.Format(Strings.Fleet_MmsiReboundFormat, VesselText.Mmsi(previous), VesselText.Mmsi(change.NewMmsi)),
            { } boundChange =>
                VesselText.Format(Strings.Fleet_MmsiBoundFormat, VesselText.Mmsi(boundChange.NewMmsi)),
            _ => null,
        };
    }

    private void ShowVoyage(VesselListItem item, VesselTextContext context)
    {
        var vessel = item.FleetMember?.Profile.Key
            ?? (_mmsi is { } mmsi ? _actions.Fleets?.FindProfile(mmsi)?.Key : null);
        if (_actions.Voyages is not { } voyages || vessel is not { } key)
        {
            ClearVoyage();
            return;
        }

        _voyageVessel = key;
        var binding = voyages.BindingOf(key);
        var route = voyages.RouteOf(key);
        _voyageRoute = route;
        HasVoyageCard = true;
        IsVoyageAssigned = binding is not null;
        OnPropertyChanged(nameof(IsVoyageUnassigned));
        VoyageRouteName = route is not null
            ? (string.IsNullOrWhiteSpace(route.Name) ? Strings.Voyage_UnnamedRoute : route.Name.Trim())
            : binding?.RouteName ?? (binding is null ? null : Strings.Voyage_UnnamedRoute);
        RouteChoices =
        [
            .. voyages.OpenRoutes
                .Where(r => r.Legs.Count > 0)
                .Select(r => new VoyageRouteChoice(r, ReferenceEquals(r, route), Assign, IdPrefix)),
        ];

        var assessment = route is null ? null : voyages.AssessmentOf(key);
        if (binding is null)
        {
            SetVoyageStatus(null, VoyageTone.Neutral, null, null);
            VoyageNote = HasRouteChoices ? null : Strings.Voyage_NoRoutes;
        }
        else if (route is null)
        {
            SetVoyageStatus(Strings.Voyage_Status_RouteNotOpen, VoyageTone.Neutral, null, null);
            VoyageNote = VesselText.Format(Strings.Voyage_RouteNotOpenFormat, VoyageRouteName);
        }
        else if (assessment is null)
        {
            SetVoyageStatus(null, VoyageTone.Neutral, null, null);
            VoyageNote = null;
        }
        else
        {
            SetVoyageStatus(
                VoyageText.Status(assessment),
                VoyageText.Tone(assessment),
                VoyageText.Progress(assessment, route.Legs.Count),
                VoyageText.Eta(assessment, context.TimeFormat));
            VoyageNote = null;
        }

        SetRisk(assessment is null ? null : _actions.VoyageRisks?.SummaryOf(key));
        ShowRouteCommand.NotifyCanExecuteChanged();
    }

    private void Assign(Route route)
    {
        if (_voyageVessel is { } vessel && _actions.Voyages is { } voyages && voyages.Fleets.FindProfile(vessel) is not null)
            voyages.Assign(vessel, route);
        RouteChosen?.Invoke(this, EventArgs.Empty);
    }

    private void SetVoyageStatus(string? status, VoyageTone tone, string? progress, string? eta)
    {
        VoyageStatusText = status;
        VoyageTone = tone;
        VoyageProgressText = progress;
        VoyageEtaText = eta;
    }

    private void SetRisk(VoyageRiskSummary? summary)
    {
        RiskText = summary?.Text;
        _riskTone = summary?.Tone ?? VoyageTone.Neutral;
        OnPropertyChanged(nameof(IsRiskWarning));
        OnPropertyChanged(nameof(IsRiskCaution));
    }

    private void ClearVoyage()
    {
        SetRisk(null);
        _voyageVessel = null;
        _voyageRoute = null;
        HasVoyageCard = false;
        IsVoyageAssigned = false;
        OnPropertyChanged(nameof(IsVoyageUnassigned));
        VoyageRouteName = null;
        SetVoyageStatus(null, VoyageTone.Neutral, null, null);
        VoyageNote = null;
        RouteChoices = [];
        ShowRouteCommand.NotifyCanExecuteChanged();
    }

    private void BeginEditFleetProfile()
    {
        if (_actions.Fleets is not { } fleets)
            return;

        var existing = _fleetMember?.Profile
            ?? (_mmsi is { } m ? fleets.FindProfile(m) : null);
        if (existing is null && _mmsi is null)
            return;

        ImoNumber? observedImo = existing?.Imo;
        if (observedImo is null && _lastVessel?.Imo is { } rawImo && rawImo <= int.MaxValue && ImoNumber.TryCreate((int)rawImo, out var parsed))
            observedImo = parsed;

        if (FleetProfileEditor is { } previous)
            previous.Closed -= OnFleetProfileEditorClosed;

        var editor = new FleetProfileEditorViewModel(
            fleets,
            existing,
            _mmsi,
            observedImo,
            Name,
            _lastVessel?.CallSign,
            _lastVessel?.DraughtMetres,
            _lastVessel?.LengthMetres,
            _lastVessel?.BeamMetres);
        editor.Closed += OnFleetProfileEditorClosed;
        FleetProfileEditor = editor;
    }

    private void OnFleetProfileEditorClosed(object? sender, EventArgs e)
    {
        if (sender is FleetProfileEditorViewModel editor)
            editor.Closed -= OnFleetProfileEditorClosed;
        FleetProfileEditorClosed?.Invoke(this, EventArgs.Empty);
    }

    private static IEnumerable<VesselDetailRow?> LastKnownRows(VesselLastKnownState lastKnown, VesselTextContext context) =>
    [
        Row(Strings.Fleet_Label_Position, VesselText.Position(lastKnown.Position.Latitude, lastKnown.Position.Longitude), isNumeric: true),
        Row(Strings.Fleet_Label_LastHeard, VesselText.Ago(lastKnown.ObservedAt, context.Now)),
        Row(Strings.Vessels_Label_CourseSpeed, VesselText.CourseAndSpeed(lastKnown.CourseOverGround?.TotalDegrees, lastKnown.SpeedOverGround?.TotalKnots), isNumeric: true),
        Row(Strings.Vessels_Label_Heading, lastKnown.Heading is { } hdg ? VesselText.Degrees(hdg.TotalDegrees) : null, isNumeric: true),
    ];

    private static IEnumerable<VesselDetailRow?> FleetProfileRows(VesselProfile profile) =>
    [
        Row(Strings.Fleet_Label_Draft, profile.Draft is { } draft ? VesselText.Format(Strings.Fleet_MetresFormat, draft.TotalMetres) : null, isNumeric: true),
        Row(Strings.Fleet_Label_Squat, profile.Squat is { } squat ? VesselText.Format(Strings.Fleet_MetresFormat, squat.TotalMetres) : null, isNumeric: true),
        Row(Strings.Fleet_Label_RequiredUkc, profile.RequiredUkc is { } ukc ? VesselText.Format(Strings.Fleet_MetresFormat, ukc.TotalMetres) : null, isNumeric: true),
        Row(Strings.Fleet_Label_AirDraft, profile.AirDraft is { } air ? VesselText.Format(Strings.Fleet_MetresFormat, air.TotalMetres) : null, isNumeric: true),
        Row(Strings.Fleet_Label_RequiredAirGap, profile.RequiredAirGap is { } gap ? VesselText.Format(Strings.Fleet_MetresFormat, gap.TotalMetres) : null, isNumeric: true),
        Row(Strings.Fleet_Label_MaxWind, profile.MaxWindSpeed is { } wind ? VesselText.Format(Strings.Fleet_KnotsFormat, wind.TotalKnots) : null, isNumeric: true),
        Row(Strings.Fleet_Label_MaxWave, profile.MaxWaveHeight is { } wave ? VesselText.Format(Strings.Fleet_MetresFormat, wave.TotalMetres) : null, isNumeric: true),
        Row(Strings.Fleet_Label_Notes, profile.Notes),
    ];

    private static IEnumerable<VesselDetailRow?> EncounterRows(VesselListItem item, VesselTextContext context)
    {
        var vessel = item.Vessel;
        if (item.IsLost)
        {
            yield return Row(Strings.Vessels_Label_ClosestApproach, Strings.Vessels_NoPrediction, isUrgent: item.IsUrgent);
            yield break;
        }

        // Own ship can close on a vessel at anchor, so unlike the row this
        // shows the prediction for one.
        if (vessel.Encounter is { } encounter && !vessel.IsOwnTransponder)
        {
            if (!encounter.IsApproaching && !item.HasAlert)
            {
                yield return Row(Strings.Vessels_Label_ClosestApproach, Strings.Vessels_MovingAway);
            }
            else if (encounter.TimeToClosest >= context.Horizon)
            {
                yield return Row(
                    Strings.Vessels_Label_Time,
                    VesselText.Format(Strings.Vessels_BeyondHorizonFormat, context.Horizon.TotalMinutes));
            }
            else
            {
                yield return Row(
                    Strings.Vessels_Label_ClosestApproach,
                    VesselText.Format(Strings.Vessels_PredictedFormat, VesselText.Closest(encounter.ClosestMetres)),
                    isNumeric: true,
                    item.IsUrgent);
                yield return Row(
                    Strings.Vessels_Label_Time,
                    VesselText.Format(
                        Strings.Vessels_InAtFormat,
                        VesselText.In(encounter.TimeToClosest),
                        TimeFormatting.FormatClock((context.Now + encounter.TimeToClosest).UtcDateTime, context.TimeFormat)),
                    isNumeric: true);
                yield return Row(
                    Strings.Vessels_Label_Passes,
                    encounter.BowCrossingMetres is { } bow ? VesselText.Passes(bow) : null,
                    isNumeric: true);
                yield return Row(
                    Strings.Vessels_Label_Geometry,
                    vessel.IsStationary ? VesselText.Stationary(vessel.Status) : VesselText.Geometry(encounter.Kind));
            }
        }

        if (vessel is { RangeMetres: { } range, BearingDegrees: { } bearing })
            yield return Row(Strings.Vessels_Label_RangeBearing, VesselText.RangeAndBearing(range, bearing), isNumeric: true);
    }

    private static IEnumerable<VesselDetailRow?> MotionRows(VesselSnapshot vessel) =>
    [
        Row(Strings.Vessels_Label_CourseSpeed, VesselText.CourseAndSpeed(vessel.CourseDegrees, vessel.SpeedKnots), isNumeric: true),
        Row(Strings.Vessels_Label_Heading, vessel.HeadingDegrees is { } heading ? VesselText.Degrees(heading) : null, isNumeric: true),
        Row(Strings.Vessels_Label_RateOfTurn, vessel.TurnDegreesPerMinute is { } turn
            ? VesselText.Format(Strings.Vessels_RateOfTurnFormat, turn)
            : null, isNumeric: true),
    ];

    private static string? ResponseOf(VesselListItem item, DateTimeOffset? mutedUntil, VesselTextContext context)
    {
        if (item.IsExpired)
            return null;
        if (mutedUntil is { } until)
        {
            return JoinSentences(
                VesselText.Format(Strings.Vessels_MutedUntilFormat, TimeFormatting.FormatClock(until.UtcDateTime, context.TimeFormat)),
                item.HasAlert ? Strings.Vessels_MutedStillCounted : null);
        }

        if (item.IsAcknowledged)
            return Strings.Vessels_AcknowledgedNote;
        return item is { IsNew: true, Alert.IsCloserThanAcknowledged: true } ? Strings.Vessels_CloserThanAcknowledged : null;
    }

    private static string? JoinSentences(string? first, string? second) =>
        first is null ? second : second is null ? first : first + " " + second;

    private static VesselDetailRow? Row(string label, string? value, bool isNumeric = false, bool isUrgent = false) =>
        string.IsNullOrEmpty(value) ? null : new VesselDetailRow(label, isNumeric) { Value = value, IsUrgent = isUrgent };

    private static VesselDetailSection Section(string heading, IEnumerable<VesselDetailRow?> rows) =>
        new(heading, [.. rows.OfType<VesselDetailRow>()]);

    // Keeps the rows while they're the same ones, so a refresh changes a few
    // texts and a screen reader keeps its place.
    private void SetSections(params IEnumerable<VesselDetailSection> sections)
    {
        var next = sections.Where(s => s.Rows.Count > 0).ToArray();
        var isSame = next.Length == Sections.Count
            && next.Zip(Sections).All(pair =>
                pair.First.Heading == pair.Second.Heading
                && pair.First.Rows.Count == pair.Second.Rows.Count
                && pair.First.Rows.Zip(pair.Second.Rows).All(rows => rows.First.IsSameRow(rows.Second)));
        if (!isSame)
        {
            Sections = next;
            return;
        }

        foreach (var (from, to) in next.SelectMany(s => s.Rows).Zip(Sections.SelectMany(s => s.Rows)))
        {
            to.Value = from.Value;
            to.IsUrgent = from.IsUrgent;
        }
    }

    private void SetActions(ref bool field, bool value, string name)
    {
        if (SetProperty(ref field, value, name))
            OnPropertyChanged(nameof(HasActions));
    }

    private void WithMmsi(Action<uint> action)
    {
        if (_mmsi is { } mmsi)
            action(mmsi);
    }
}
