using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>An anchored vessel in the Watch panel's Anchored tab. The row stays while the vessel does.</summary>
internal sealed class WatchAnchorRow : ViewModelBase
{
    private IReadOnlyList<VesselTagChip> _chips = [];

    /// <summary>Creates the row.</summary>
    /// <param name="anchor">The vessel.</param>
    /// <param name="alert">Its alert, or <see langword="null"/>.</param>
    public WatchAnchorRow(WatchAnchor anchor, AnchorAlert? alert) => (Anchor, Alert) = (anchor, alert);

    /// <summary>The vessel now.</summary>
    public WatchAnchor Anchor { get; private set; }

    /// <summary>Its alert, or <see langword="null"/> when nothing is wrong that needs the operator at once.</summary>
    public AnchorAlert? Alert { get; private set; }

    /// <summary>The vessel's id.</summary>
    public TargetId Id => Anchor.Vessel.Id;

    /// <summary>The vessel's name.</summary>
    public string Title => WatchAnchorText.Name(Anchor.Vessel);

    /// <summary>"0.06 NM out · Kestrel Anchorage B", "Outside an anchorage · Inner harbour" or the anchorage.</summary>
    public string Detail
    {
        get
        {
            var vessel = Anchor.Vessel;
            var place = vessel.Anchorage?.Name ?? Anchor.Place;
            return Alert?.Kind switch
            {
                AnchorAlertKind.Dragging => VesselText.Join(
                    vessel.OutsideBy is null
                        ? Strings.Watch_Anchor_BackInside
                        : VesselText.Format(Strings.Watch_Anchor_OutFormat, WatchAnchorText.Distance(vessel)),
                    place),
                AnchorAlertKind.InFairway => VesselText.Join(Strings.Watch_Anchor_InFairway, vessel.Fairway?.Name ?? place),
                _ => vessel.IsOutsideAnchorage ? VesselText.Join(Strings.Watch_Anchor_OutsideAnchorage, place) : place,
            };
        }
    }

    /// <summary>"Dragging", "Alert", "Notice", "At anchor" or "Stopped reporting".</summary>
    public string StateText =>
        Alert is { IsSignalLost: true } ? Strings.Watch_Encounter_SignalLost
        : Alert?.Kind == AnchorAlertKind.Dragging ? Strings.Watch_Anchor_Dragging
        : Alert?.Kind == AnchorAlertKind.InFairway ? Strings.Watch_Anchor_Alert
        : IsNotice ? Strings.Watch_Anchor_Notice
        : Strings.Vessels_State_AtAnchor;

    /// <summary>How long it has dragged or been at anchor: "3 h 12 min".</summary>
    public string Time { get; private set; } = string.Empty;

    /// <summary>The vessel's tags.</summary>
    public IReadOnlyList<VesselTagChip> Chips => _chips;

    /// <summary>Whether it has an alert in the operator's sectors: in red.</summary>
    public bool IsUrgent => Anchor.IsMine && Alert is not null;

    /// <summary>Whether it's only outside every anchorage, in the operator's sectors: in amber.</summary>
    public bool IsNotice => Alert is null && Anchor is { IsMine: true, Vessel.IsOutsideAnchorage: true };

    /// <summary>Whether its alert is new.</summary>
    public bool IsNew => IsUrgent && Alert?.Response == TrafficAlertResponse.New;

    /// <summary>Whether its alert was acknowledged.</summary>
    public bool IsAcknowledged => IsUrgent && !IsNew;

    /// <summary>What the row says besides the name, for a screen reader.</summary>
    public string HelpText => VesselText.Join(
        StateText,
        IsNew ? Strings.Watch_Encounter_New : IsAcknowledged ? Strings.Watch_Encounter_Acknowledged : null,
        Time,
        Detail,
        Anchor.IsMine ? null : Strings.Watch_Encounter_NotCounted,
        Chips.Count == 0 ? null : string.Join(", ", Chips.Select(c => c.Name)));

    /// <summary>Shows the latest values.</summary>
    /// <param name="anchor">The vessel.</param>
    /// <param name="alert">Its alert, or <see langword="null"/>.</param>
    /// <param name="chips">The vessel's tags.</param>
    /// <param name="now">The time now.</param>
    public void Update(WatchAnchor anchor, AnchorAlert? alert, IReadOnlyList<VesselTagChip> chips, DateTimeOffset now)
    {
        (string, string, string, bool, bool) Shown() => (Title, Detail, StateText, IsNew, IsUrgent);
        var before = Shown();
        var time = WatchAnchorText.Duration(
            now - (alert?.Kind == AnchorAlertKind.Dragging ? alert.Since : anchor.Vessel.AnchoredAt));
        (Anchor, Alert) = (anchor, alert);
        // A new list would draw the chips again.
        var hasNewChips = !chips.SequenceEqual(_chips);
        if (Shown() == before && time == Time && !hasNewChips)
            return;
        Time = time;
        if (hasNewChips)
            _chips = chips;
        OnPropertyChanged(string.Empty);
    }
}
