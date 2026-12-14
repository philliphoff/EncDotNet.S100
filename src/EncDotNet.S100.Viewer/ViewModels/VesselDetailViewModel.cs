using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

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
    }

    /// <summary>Raised when the Tags and note editor is done, so the view closes it.</summary>
    public event EventHandler? EditorClosed;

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
        _mmsi = vessel.Mmsi;
        Name = item.Name;
        var lastHeard = VesselText.LastHeard(vessel.LastHeard, context.Now);
        var type = VesselText.ShipType(vessel.ShipType);
        if (item.IsLost)
            Subtitle = VesselText.Join(type, Strings.Vessels_SignalLost, lastHeard);
        else if (vessel.State == TargetLifecycleState.Coasting)
            Subtitle = VesselText.Join(type, Strings.Vessels_Estimated, lastHeard);
        else
            Subtitle = VesselText.Join(type, VesselText.Activity(vessel));
        Notice = notice;
        ShowTags(item, context);

        // A vessel can be muted before it alerts, such as one that keeps company.
        var mutedUntil = vessel.Mmsi is { } mmsi ? _actions.Alerts?.MutedUntil(mmsi) : null;
        var canRespond = _actions.Alerts is not null && vessel.Mmsi is not null && !item.IsExpired;
        CanAcknowledge = canRespond && item.IsNew;
        CanMute = canRespond && mutedUntil is null;
        CanUnmute = canRespond && mutedUntil is not null;
        CanTakeHelm = _actions.TakeHelm is not null && vessel.Mmsi is not null && !item.IsLost;
        CanShadow = CanTakeHelm;
        CanReleaseHelm = false;
        ResponseText = ResponseOf(item, mutedUntil, context);

        SetSections(
            Section(Strings.Vessels_Detail_Encounter, EncounterRows(item, context)),
            Section(Strings.Vessels_Detail_Motion, MotionRows(vessel)),
            Section(Strings.Vessels_Detail_HeardFrom, vessel.Reports
                .OrderByDescending(r => r.IsUsed)
                .Select(r => Row(
                    context.Inputs.FirstOrDefault(i => i.ProviderId == r.ProviderId)?.DisplayName ?? r.ProviderId,
                    VesselText.Join(
                        VesselText.Ago(r.LastReceivedAt, context.Now),
                        r.IsUsed ? Strings.Vessels_InputUsed : null)))),
            Section(Strings.Vessels_Detail_Identity,
            [
                Row(Strings.Vessels_Label_Mmsi, vessel.Mmsi is { } m ? VesselText.Mmsi(m) : null, isNumeric: true),
                Row(Strings.Vessels_Label_CallSign, vessel.CallSign, isNumeric: true),
                Row(Strings.Vessels_Label_Imo, vessel.Imo?.ToString(CultureInfo.InvariantCulture), isNumeric: true),
            ]),
            Section(Strings.Vessels_Detail_Voyage,
            [
                Row(Strings.Vessels_Label_Destination, vessel.Destination),
                Row(Strings.Vessels_Label_Eta, vessel.Eta is { } eta
                    ? VesselText.Format(Strings.Vessels_EtaFormat, eta.UtcDateTime)
                    : null),
            ]),
            Section(Strings.Vessels_Detail_Dimensions,
            [
                Row(Strings.Vessels_Label_Dimensions, vessel is { LengthMetres: { } length, BeamMetres: { } beam }
                    ? VesselText.Format(Strings.Vessels_DimensionsFormat, length, beam)
                    : null, isNumeric: true),
                Row(Strings.Vessels_Label_Draught, vessel.DraughtMetres is { } draught
                    ? VesselText.Format(Strings.Vessels_DraughtFormat, draught)
                    : null, isNumeric: true),
            ]));

        var isPredicted = !item.IsLost && vessel.Encounter is { IsApproaching: true };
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
        Name = Strings.Vessels_OwnShip_Name;
        Chips = [];
        TagNote = null;
        TagExpiryText = null;
        CanEditTags = false;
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
