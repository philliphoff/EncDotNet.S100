using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>A close approach between two vessels in the Watch panel's Encounters tab. The row stays while the pair does.</summary>
internal sealed class WatchEncounterRow : ViewModelBase
{
    private IReadOnlyList<VesselTagChip> _chips = [];

    /// <summary>Creates the row.</summary>
    /// <param name="pair">The vessels.</param>
    /// <param name="alert">The alert.</param>
    /// <param name="watch">The watch's part of it.</param>
    public WatchEncounterRow(TargetPair pair, TrafficAlert alert, WatchAlert watch)
    {
        Pair = pair;
        Alert = alert;
        Watch = watch;
    }

    /// <summary>The vessels.</summary>
    public TargetPair Pair { get; }

    /// <summary>The alert now.</summary>
    public TrafficAlert Alert { get; private set; }

    /// <summary>The watch's part of the alert: the area, the sector and the vessels in order.</summary>
    public WatchAlert Watch { get; private set; }

    /// <summary>Whether it's in the operator's sectors.</summary>
    public bool IsMine => Watch.IsMine;

    /// <summary>"SEA SPRITE ↔ NORDIC STAR".</summary>
    public string Title => Alert.Name;

    /// <summary>The row's accessible name: "SEA SPRITE and NORDIC STAR".</summary>
    public string SpokenTitle => TrafficAlertText.SpokenName(Alert);

    /// <summary>"Crossing · Inner harbour".</summary>
    public string Detail => VesselText.Join(Geometry(Alert.Assessment.ColregsKind), TrafficAlertText.Place(Watch));

    /// <summary>"0.12 NM".</summary>
    public string Distance => TrafficAlertText.Distance(Alert);

    /// <summary>"in 7 min".</summary>
    public string Time { get; private set; } = string.Empty;

    /// <summary>The tags of both vessels, each once.</summary>
    public IReadOnlyList<VesselTagChip> Chips => _chips;

    /// <summary>Whether it's in the operator's sectors and new.</summary>
    public bool IsNew => IsMine && Alert.Response == TrafficAlertResponse.New;

    /// <summary>Whether it's in the operator's sectors and acknowledged.</summary>
    public bool IsAcknowledged => IsMine && Alert.Response == TrafficAlertResponse.Acknowledged;

    /// <summary>Whether it's in the operator's sectors and muted.</summary>
    public bool IsMuted => IsMine && Alert.Response == TrafficAlertResponse.Muted;

    /// <summary>Whether its bar and distance are in the alert colour: until it's muted, and never in other sectors.</summary>
    public bool IsUrgent => IsMine && !IsMuted;

    /// <summary>What the row's marks, values and chips say, for a screen reader.</summary>
    public string HelpText => VesselText.Join(
        StatusText,
        Distance,
        Time,
        Detail,
        Chips.Count == 0 ? null : string.Join(", ", Chips.Select(c => c.Name)));

    /// <summary>"Possible close approach · new".</summary>
    public string StatusText => VesselText.Join(
        Alert.IsSignalLost ? Strings.Watch_Encounter_SignalLost : Strings.Watch_Encounter_Title,
        !IsMine ? Strings.Watch_Encounter_NotCounted
        : IsNew ? Strings.Watch_Encounter_New
        : IsAcknowledged ? Strings.Watch_Encounter_Acknowledged
        : Strings.Watch_Encounter_Muted);

    /// <summary>Shows the latest values.</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="watch">The watch's part of it.</param>
    /// <param name="chips">The vessels' tags.</param>
    /// <param name="now">The time now.</param>
    public void Update(TrafficAlert alert, WatchAlert watch, IReadOnlyList<VesselTagChip> chips, DateTimeOffset now)
    {
        var time = TrafficAlertText.Time(alert, now);
        // A new list would draw the chips again.
        var hasNewChips = !chips.SequenceEqual(_chips);
        if (alert == Alert && time == Time && !hasNewChips)
            return;
        (Alert, Watch, Time) = (alert, watch, time);
        if (hasNewChips)
            _chips = chips;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>"Crossing": how two vessels meet, the same seen from either, and never who gives way.</summary>
    /// <param name="kind">The kind.</param>
    public static string? Geometry(ColregsEncounterKind kind) => kind switch
    {
        ColregsEncounterKind.HeadOn => Strings.Watch_Geometry_HeadOn,
        ColregsEncounterKind.CrossingGiveWay or ColregsEncounterKind.CrossingStandOn => Strings.Watch_Geometry_Crossing,
        ColregsEncounterKind.Overtaking or ColregsEncounterKind.BeingOvertaken => Strings.Watch_Geometry_Overtaking,
        _ => null,
    };
}

/// <summary>One of the two vessels in the selected encounter's detail.</summary>
internal sealed class WatchEncounterVessel : ViewModelBase
{
    private string _name = string.Empty;
    private string _summary = string.Empty;
    private IReadOnlyList<VesselTagChip> _chips = [];

    /// <summary>Its name.</summary>
    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>"Tanker · 084° · 11.2 kn".</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Its tags.</summary>
    public IReadOnlyList<VesselTagChip> Chips
    {
        get => _chips;
        private set
        {
            if (!value.SequenceEqual(_chips))
                SetProperty(ref _chips, value);
        }
    }

    /// <summary>Shows a vessel.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="vessel">Its values, or <see langword="null"/> when AIS no longer has it.</param>
    /// <param name="chips">Its tags.</param>
    public void Update(string name, VesselSnapshot? vessel, IReadOnlyList<VesselTagChip> chips)
    {
        Name = name;
        Summary = vessel is null
            ? Strings.Watch_Encounter_SignalLost
            : VesselText.Join(VesselText.ShipType(vessel.ShipType), VesselText.CourseAndSpeed(vessel.CourseDegrees, vessel.SpeedKnots));
        Chips = chips;
    }
}

/// <summary>A pair that doesn't alert: a service craft near another vessel, or one the user ignored.</summary>
/// <param name="Pair">The vessels.</param>
/// <param name="Title">"SEA SPRITE ↔ NORDIC STAR".</param>
/// <param name="Reason">"Tug, pilot or tow" or "Ignored until 15:07".</param>
/// <param name="IsIgnored">Whether the user ignored it, so it can be undone.</param>
/// <param name="UnignoreName">The accessible name of its button: "Stop ignoring SEA SPRITE and NORDIC STAR".</param>
internal sealed record WatchQuietPair(TargetPair Pair, string Title, string Reason, bool IsIgnored, string UnignoreName);
