using System.Runtime.CompilerServices;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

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
    private IReadOnlyList<VesselTagChip> _chips = [];
    private string? _tagNote;

    /// <summary>The vessel's feature id, <c>ais:&lt;mmsi&gt;</c>.</summary>
    public string Id { get; } = id;

    /// <summary>The vessel's latest values.</summary>
    public VesselSnapshot Vessel { get; private set; } = new();

    /// <summary>Its alert from <see cref="ITrafficAlertService"/>, if it has one.</summary>
    public TrafficAlert? Alert { get; private set; }

    /// <summary>Whether it's no longer tracked: it leaves the list when the order next changes.</summary>
    public bool IsExpired { get; private set; }

    /// <summary>Whether it stopped reporting.</summary>
    public bool IsLost => Vessel.State is TargetLifecycleState.Lost or TargetLifecycleState.Silent || Alert?.IsSignalLost == true;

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
            Chips = VesselTagChip.From(value);
        }
    }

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
        IsExpired = false;
        Mark = mark;
        Name = VesselText.Name(vessel.Name, vessel.Mmsi);
        ShipType = vessel.ShipType;
        Summary = SummaryOf(vessel, context.Now);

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

    /// <summary>Shows the vessel's tags and the user's note.</summary>
    /// <param name="tags">The tags, in order of importance.</param>
    /// <param name="note">The note.</param>
    public void SetTags(IReadOnlyList<VesselTag> tags, string? note)
    {
        ArgumentNullException.ThrowIfNull(tags);
        Tags = tags;
        TagNote = note;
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
