using System.Runtime.CompilerServices;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>The mark a vessel's close approach alert gives its row.</summary>
internal enum VesselAlertMark
{
    /// <summary>No alert.</summary>
    None,

    /// <summary>A new alert: red, with a triangle.</summary>
    New,

    /// <summary>Acknowledged: red, with a check.</summary>
    Acknowledged,

    /// <summary>Muted: gray, with a crossed-out bell.</summary>
    Muted,
}

/// <summary>
/// A vessel's row in the Vessels panel. It stays the same object while the
/// vessel is tracked, so the selection follows the vessel, and an update
/// raises only what changed.
/// </summary>
/// <param name="id">The vessel's feature id.</param>
internal sealed class VesselListItem(string id) : ViewModelBase
{
    private string _name = string.Empty;
    private AisShipTypeClass _shipType = AisShipTypeClass.Unknown;
    private string _summary = string.Empty;
    private string? _closestText;
    private string? _timeText;
    private string? _noteText;
    private VesselAlertMark _mark;
    private IReadOnlyList<VesselTag> _tags = [];
    private IReadOnlyList<VesselTagChip> _fleetChips = [];
    private IReadOnlyList<string> _fleetIds = [];
    private IReadOnlyList<VesselTagChip> _chips = [];
    private string? _tagNote;
    private bool _isMutedRow;
    private string? _voyageText;
    private VoyageTone _voyageTone;
    private string? _riskText;
    private bool _isRiskUrgent;
    private string? _ukcText;
    private string? _ukcTooltip;
    private bool _isUkcCaution;
    private bool _isUkcWarning;

    /// <summary>The vessel's feature id, <c>ais:&lt;mmsi&gt;</c>.</summary>
    public string Id { get; } = id;

    /// <summary>The vessel's latest values.</summary>
    public VesselSnapshot Vessel { get; private set; } = new();

    /// <summary>Its alert from <see cref="ITrafficAlertService"/>, if it has one.</summary>
    public TrafficAlert? Alert { get; private set; }

    /// <summary>Evaluated fleet member snapshot when this vessel belongs to a managed fleet.</summary>
    public FleetMemberSnapshot? FleetMember { get; private set; }

    /// <summary>Latest live under-keel clearance assessment for this vessel, when available (#2318).</summary>
    public LiveUkcAssessment? LiveUkc { get; private set; }

    /// <summary>Whether it's no longer tracked: it leaves the list when the order next changes.</summary>
    public bool IsExpired { get; private set; }

    /// <summary>Whether it stopped reporting.</summary>
    public bool IsLost => Vessel.State is TargetLifecycleState.Lost or TargetLifecycleState.Silent || Alert?.IsSignalLost == true;

    /// <summary>Whether this is a fleet vessel not yet heard over AIS and with no last-known fix.</summary>
    public bool IsUnheard => FleetMember?.Presence == FleetVesselPresence.Unheard;

    /// <summary>Whether this is a fleet vessel in silent presence.</summary>
    public bool IsSilent => FleetMember?.Presence == FleetVesselPresence.Silent || Vessel.State == TargetLifecycleState.Silent;

    /// <summary>Whether the row should render with muted styling (silent, unheard, or lost).</summary>
    public bool IsMutedRow
    {
        get => _isMutedRow;
        private set => SetProperty(ref _isMutedRow, value);
    }

    /// <summary>Its encounter while it's heard and either alerts or is under way and approaching.</summary>
    public VesselEncounter? Approach =>
        !IsLost
        && Vessel.Encounter is { } encounter
        && (HasAlert || (encounter.IsApproaching && !Vessel.IsStationary))
            ? encounter
            : null;

    /// <summary>The name, or the MMSI.</summary>
    public string Name
    {
        get => _name;
        private set => Set(ref _name, value);
    }

    /// <summary>The kind of ship, which tints the symbol.</summary>
    public AisShipTypeClass ShipType
    {
        get => _shipType;
        private set => SetProperty(ref _shipType, value);
    }

    /// <summary>The second line: "Cargo · 2.9 NM · 084°", or how long ago it was heard.</summary>
    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    /// <summary>The distance at the closest approach: "0.34 NM".</summary>
    public string? ClosestText
    {
        get => _closestText;
        private set => Set(ref _closestText, value);
    }

    /// <summary>When that is: "in 6 min".</summary>
    public string? TimeText
    {
        get => _timeText;
        private set => Set(ref _timeText, value);
    }

    /// <summary>Why there's no closest approach: "At anchor", "Moving away".</summary>
    public string? NoteText
    {
        get => _noteText;
        private set => Set(ref _noteText, value);
    }

    /// <summary>The alert's mark.</summary>
    public VesselAlertMark Mark
    {
        get => _mark;
        private set
        {
            if (!Set(ref _mark, value))
                return;
            OnPropertyChanged(nameof(HasAlert));
            OnPropertyChanged(nameof(IsNew));
            OnPropertyChanged(nameof(IsAcknowledged));
            OnPropertyChanged(nameof(IsMuted));
            OnPropertyChanged(nameof(IsUrgent));
        }
    }

    /// <summary>The tags it carries, in order of importance.</summary>
    public IReadOnlyList<VesselTag> Tags
    {
        get => _tags;
        private set
        {
            _tags = value;
            RebuildChips();
        }
    }

    /// <summary>Ids of the managed fleets this vessel belongs to.</summary>
    public IReadOnlyList<string> FleetIds => _fleetIds;

    /// <summary>The chips after the name. A new list only when a tag comes, goes or changes.</summary>
    public IReadOnlyList<VesselTagChip> Chips
    {
        get => _chips;
        private set
        {
            if (!_chips.SequenceEqual(value))
                Set(ref _chips, value);
        }
    }

    /// <summary>The user's note on the vessel, shown when the pointer is over the row.</summary>
    public string? TagNote
    {
        get => _tagNote;
        private set => Set(ref _tagNote, value);
    }

    /// <summary>Whether it has an alert, whatever the user did about it.</summary>
    public bool HasAlert => Mark != VesselAlertMark.None;

    /// <summary>Whether the triangle shows.</summary>
    public bool IsNew => Mark == VesselAlertMark.New;

    /// <summary>Whether the check shows.</summary>
    public bool IsAcknowledged => Mark == VesselAlertMark.Acknowledged;

    /// <summary>How a fleet vessel is doing on its route: "On track · ETA +15 min" (#2151).</summary>
    public string? VoyageText
    {
        get => _voyageText;
        private set => Set(ref _voyageText, value);
    }

    /// <summary>The colour of <see cref="VoyageText"/>.</summary>
    public VoyageTone VoyageTone
    {
        get => _voyageTone;
        private set
        {
            if (!SetProperty(ref _voyageTone, value))
                return;
            OnPropertyChanged(nameof(IsVoyageCaution));
            OnPropertyChanged(nameof(IsVoyageWarning));
        }
    }

    /// <summary>Whether the voyage calls for attention.</summary>
    public bool IsVoyageCaution => VoyageTone == VoyageTone.Caution;

    /// <summary>Whether the voyage is off its route.</summary>
    public bool IsVoyageWarning => VoyageTone == VoyageTone.Warning;

    /// <summary>Shows how the vessel is doing on its route, or nothing.</summary>
    /// <param name="text">The status, or <see langword="null"/> when it has no route.</param>
    /// <param name="tone">Its colour.</param>
    public void SetVoyage(string? text, VoyageTone tone)
    {
        VoyageText = text;
        VoyageTone = tone;
    }

    /// <summary>What lies ahead on the vessel's route that needs a look (#2152), or <see langword="null"/>.</summary>
    public string? RiskText
    {
        get => _riskText;
        private set => Set(ref _riskText, value);
    }

    /// <summary>Whether something ahead must be reviewed.</summary>
    public bool IsRiskUrgent
    {
        get => _isRiskUrgent;
        private set => SetProperty(ref _isRiskUrgent, value);
    }

    /// <summary>Shows what lies ahead on the vessel's route.</summary>
    /// <param name="summary">The summary, or <see langword="null"/> for none.</param>
    public void SetRisk(VoyageRiskSummary? summary)
    {
        RiskText = summary?.Text;
        IsRiskUrgent = summary?.Tone == VoyageTone.Warning;
    }

    /// <summary>Concise live UKC readout for the vessel row, e.g. "UKC 2.1 m", or <see langword="null"/> when unavailable (#2318).</summary>
    public string? UkcText
    {
        get => _ukcText;
        private set => Set(ref _ukcText, value);
    }

    /// <summary>Tooltip showing under-hull UKC, required UKC, corridor minimum, and depth basis (#2318).</summary>
    public string? UkcTooltip
    {
        get => _ukcTooltip;
        private set => SetProperty(ref _ukcTooltip, value);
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

    /// <summary>Updates the row's live UKC readout from <paramref name="assessment"/>.</summary>
    /// <param name="assessment">The live UKC assessment, or <see langword="null"/> when unavailable.</param>
    public void SetLiveUkc(LiveUkcAssessment? assessment)
    {
        LiveUkc = assessment;
        if (assessment is null)
        {
            UkcText = null;
            UkcTooltip = null;
            IsUkcCaution = false;
            IsUkcWarning = false;
            return;
        }

        var underHull = assessment.UnderHull.Clearance;
        var corridor = assessment.MinimumCorridorClearance;
        Length? controlling = (underHull, corridor) switch
        {
            ({ } u, { } c) => u.TotalMetres <= c.TotalMetres ? u : c,
            ({ } u, null) => u,
            (null, { } c) => c,
            _ => null,
        };

        LiveUkcFinding? grounding = null;
        for (var i = 0; i < assessment.Findings.Count; i++)
        {
            var f = assessment.Findings[i];
            if (f.Kind is LiveUkcFindingKind.LookAheadLand or LiveUkcFindingKind.LookAheadHazard or LiveUkcFindingKind.LookAheadSafetyContour)
            {
                grounding = f;
                break;
            }
        }

        var worstBand = WorstBand(assessment.UnderHull.Band, assessment.WorstCorridorSample?.Band);
        var isWarning = grounding is not null || worstBand == ClearanceBand.Below;
        var isCaution = !isWarning && worstBand == ClearanceBand.Tight;

        if (controlling is { } ctrl)
        {
            UkcText = WatchComplianceText.ShortUkc(ctrl);
        }
        else if (grounding is not null)
        {
            UkcText = Strings.Watch_Compliance_Rule_GroundingAhead;
        }
        else
        {
            UkcText = null;
            UkcTooltip = null;
            IsUkcCaution = false;
            IsUkcWarning = false;
            return;
        }

        string? tooltip;
        if (underHull is { } uh)
        {
            var primary = VesselText.Format(Strings.Vessels_LiveUkc_TooltipFormat, uh.TotalMetres, assessment.EffectiveRequiredUkc.TotalMetres);
            var corridorClause = corridor is { } cc && cc.TotalMetres < uh.TotalMetres
                ? VesselText.Format(Strings.Vessels_LiveUkc_TooltipCorridorFormat, cc.TotalMetres)
                : null;
            var basisLabel = WatchComplianceText.BasisLabel(assessment.UnderHull.Basis);
            tooltip = VesselText.Join(primary, corridorClause, basisLabel);
        }
        else if (grounding is not null)
        {
            tooltip = grounding.LocalizableSummary is { } summary ? LocalizedText.Of(summary) : grounding.Summary;
        }
        else
        {
            var corridorClause = VesselText.Format(Strings.Vessels_LiveUkc_TooltipCorridorFormat, corridor!.Value.TotalMetres);
            var basisLabel = WatchComplianceText.BasisLabel(assessment.WorstCorridorSample?.Basis ?? LiveUkcBasis.ChartedOnly);
            tooltip = VesselText.Join(corridorClause, basisLabel);
        }

        UkcTooltip = tooltip;
        IsUkcCaution = isCaution;
        IsUkcWarning = isWarning;
    }

    private static ClearanceBand? WorstBand(ClearanceBand? a, ClearanceBand? b) => (a, b) switch
    {
        ({ } x, { } y) => x >= y ? x : y,
        ({ } x, null) => x,
        (null, { } y) => y,
        _ => null,
    };

    /// <summary>Whether the crossed-out bell shows.</summary>
    public bool IsMuted => Mark == VesselAlertMark.Muted;

    /// <summary>Whether the bar and the distance are red.</summary>
    public bool IsUrgent => IsNew || IsAcknowledged;

    /// <summary>Everything the row says besides the name, marks included, for a screen reader.</summary>
    public string HelpText => VesselText.Join(
        MarkText,
        ClosestText,
        TimeText,
        NoteText,
        Summary,
        VoyageText,
        RiskText,
        UkcText,
        Chips.Count == 0 ? null : string.Join(", ", Chips.Select(c => c.Name)),
        TagNote);

    private string? MarkText => Mark switch
    {
        VesselAlertMark.New => Strings.Vessels_Mark_New,
        VesselAlertMark.Acknowledged => Strings.Vessels_Mark_Acknowledged,
        VesselAlertMark.Muted => Strings.Vessels_Mark_Muted,
        _ => null,
    };

    /// <summary>Shows the vessel's latest values.</summary>
    /// <param name="vessel">The values.</param>
    /// <param name="alert">Its alert from the alert service.</param>
    /// <param name="mark">The alert's mark.</param>
    /// <param name="context">What the text depends on besides the vessel.</param>
    public void Update(VesselSnapshot vessel, TrafficAlert? alert, VesselAlertMark mark, VesselTextContext context)
    {
        ArgumentNullException.ThrowIfNull(vessel);
        ArgumentNullException.ThrowIfNull(context);
        Vessel = vessel;
        Alert = alert;
        FleetMember = null;
        IsExpired = false;
        Mark = mark;
        Name = VesselText.Name(vessel.Name, vessel.Mmsi);
        ShipType = vessel.ShipType;
        Summary = SummaryOf(vessel, context.Now);
        IsMutedRow = IsLost;

        // At the horizon the prediction stops short of the closest approach.
        var approach = Approach;
        var isPredicted = approach is not null && approach.TimeToClosest < context.Horizon;
        ClosestText = isPredicted && approach is not null ? VesselText.Closest(approach.ClosestMetres) : null;
        TimeText = isPredicted && approach is not null ? VesselText.In(approach.TimeToClosest) : null;
        if (isPredicted)
            NoteText = null;
        else if (approach is not null)
            NoteText = VesselText.Format(Strings.Vessels_BeyondHorizonFormat, context.Horizon.TotalMinutes);
        else
            NoteText = NoteOf(vessel);
    }

    /// <summary>Shows a silent or unheard managed fleet vessel that is not currently live in the AIS feed.</summary>
    /// <param name="member">The evaluated fleet member snapshot.</param>
    /// <param name="context">Formatting context.</param>
    public void UpdateFleetMember(FleetMemberSnapshot member, VesselTextContext context)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(context);
        FleetMember = member;
        Alert = null;
        IsExpired = false;
        Mark = VesselAlertMark.None;

        var profile = member.Profile;
        Vessel = new VesselSnapshot
        {
            Mmsi = member.BoundMmsi,
            Name = profile.Name,
            Imo = profile.Imo is { } imo ? (uint)imo.Value : null,
            CallSign = profile.CallSign,
            DraughtMetres = member.ReportedDraught?.TotalMetres,
            LengthMetres = profile.Length?.TotalMetres,
            BeamMetres = profile.Beam?.TotalMetres,
            Position = member.LastKnown?.Position,
            CourseDegrees = member.LastKnown?.CourseOverGround?.TotalDegrees,
            HeadingDegrees = member.LastKnown?.Heading?.TotalDegrees,
            SpeedKnots = member.LastKnown?.SpeedOverGround?.TotalKnots,
            LastHeard = member.LastSeenAt ?? DateTimeOffset.MinValue,
            IsStationary = true,
            State = member.Presence == FleetVesselPresence.Silent
                ? TargetLifecycleState.Silent
                : TargetLifecycleState.Lost,
        };

        Name = !string.IsNullOrWhiteSpace(profile.Name)
            ? profile.Name.Trim()
            : member.BoundMmsi is { } bound
                ? VesselText.Name(null, bound)
                : profile.Imo is { } vesselImo
                    ? vesselImo.ToPrefixedString()
                    : Strings.Vessels_Unnamed;
        ShipType = AisShipTypeClass.Unknown;
        Summary = FleetSummaryOf(member, context.Now);
        ClosestText = null;
        TimeText = null;
        NoteText = null;
        IsMutedRow = true;
        SetLiveUkc(null);
    }

    /// <summary>Attaches fleet membership chips and optional evaluated fleet snapshot to this row.</summary>
    /// <param name="fleets">The fleets this vessel belongs to.</param>
    /// <param name="member">Optional evaluated fleet member snapshot.</param>
    public void SetFleets(IReadOnlyList<FleetDefinition> fleets, FleetMemberSnapshot? member = null)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        if (member is not null)
            FleetMember = member;

        _fleetIds = fleets.Count == 0 ? [] : [.. fleets.Select(f => f.Id)];
        _fleetChips = fleets.Count == 0
            ? []
            :
            [
                .. fleets.Select(f => new VesselTagChip(
                    FleetState.ShortLabelOf(f),
                    f.Name,
                    FleetState.ColourOf(f),
                    VesselText.Format(Strings.Fleet_Chip_ToolTipFormat, f.Name))),
            ];
        RebuildChips();
    }

    /// <summary>Shows the vessel's tags and the user's note.</summary>
    /// <param name="tags">The tags, in order of importance.</param>
    /// <param name="note">The note.</param>
    public void SetTags(IReadOnlyList<VesselTag> tags, string? note)
    {
        ArgumentNullException.ThrowIfNull(tags);
        Tags = tags;
        TagNote = note;
    }

    private void RebuildChips()
    {
        var tagChips = VesselTagChip.From(_tags);
        if (_fleetChips.Count == 0)
            Chips = tagChips;
        else if (tagChips.Count == 0)
            Chips = _fleetChips;
        else
            Chips = [.. tagChips, .. _fleetChips];
    }

    private static string FleetSummaryOf(FleetMemberSnapshot member, DateTimeOffset now)
    {
        if (member.Presence == FleetVesselPresence.Silent)
        {
            var ago = member.LastSeenAt is { } seen ? VesselText.Ago(seen, now) : null;
            var pos = member.LastKnown is { } lk
                ? VesselText.Position(lk.Position.Latitude, lk.Position.Longitude)
                : null;
            return (ago, pos) switch
            {
                ({ } a, { } p) => VesselText.Format(Strings.Fleet_Row_SilentFormat, a, p),
                ({ } a, null) => VesselText.Format(Strings.Fleet_Row_SilentNoPosFormat, a),
                (null, { } p) => VesselText.Format(Strings.Fleet_Row_SilentNoPosFormat, p),
                _ => Strings.Fleet_Presence_Silent,
            };
        }

        return member.BindingStatus == VesselBindingStatus.Unbound && member.Profile.Imo.HasValue
            ? Strings.Fleet_Presence_WaitingImo
            : Strings.Fleet_Presence_WaitingAis;
    }

    /// <summary>Says the vessel is no longer tracked.</summary>
    public void Expire()
    {
        if (IsExpired)
            return;
        IsExpired = true;
        Alert = null;
        Vessel = Vessel.AsLost();
        Mark = VesselAlertMark.None;
        Summary = Strings.Vessels_NoLongerTracked;
        ClosestText = null;
        TimeText = null;
        NoteText = null;
        SetLiveUkc(null);
    }

    private string SummaryOf(VesselSnapshot vessel, DateTimeOffset now)
    {
        if (IsLost)
            return VesselText.Join(Strings.Vessels_SignalLost, VesselText.LastHeard(vessel.LastHeard, now));
        if (vessel.State == TargetLifecycleState.Coasting)
            return VesselText.Join(Strings.Vessels_Estimated, VesselText.LastHeard(vessel.LastHeard, now));
        var type = VesselText.ShipType(vessel.ShipType);
        if (vessel is { RangeMetres: { } range, BearingDegrees: { } bearing })
            return VesselText.Join(type, VesselText.Range(range), VesselText.Degrees(bearing));
        return VesselText.Join(type, vessel.IsStationary
            ? VesselText.Stationary(vessel.Status)
            : VesselText.CourseAndSpeed(vessel.CourseDegrees, vessel.SpeedKnots));
    }

    private string? NoteOf(VesselSnapshot vessel)
    {
        if (IsLost)
            return HasAlert ? Strings.Vessels_NoPrediction : null;
        if (vessel.IsOwnTransponder)
            return Strings.Vessels_OwnTransponder;
        // While own ship is off, the second line says what the vessel is doing.
        if (vessel.RangeMetres is null)
            return null;
        if (vessel.IsStationary)
            return VesselText.Stationary(vessel.Status);
        return vessel.Encounter is null ? null : Strings.Vessels_MovingAway;
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, value, name))
            return false;
        OnPropertyChanged(nameof(HelpText));
        return true;
    }
}
