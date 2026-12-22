using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One choice of a segmented setting, such as "12 min".</summary>
/// <param name="label">Its text.</param>
/// <param name="name">What a screen reader says, with the unit or the setting.</param>
/// <param name="automationId">Its automation id.</param>
/// <param name="isChosen">Whether the settings hold it.</param>
/// <param name="choose">Puts it in the settings.</param>
internal sealed class VesselDisplayChoice(
    string label,
    string name,
    string automationId,
    Func<bool> isChosen,
    Action choose) : ViewModelBase
{
    /// <summary>Its text.</summary>
    public string Label { get; } = label;

    /// <summary>What a screen reader says.</summary>
    public string Name { get; } = name;

    /// <summary>Its automation id.</summary>
    public string AutomationId { get; } = automationId;

    /// <summary>Whether it's the one in use. Clearing it does nothing: choosing another one does.</summary>
    public bool IsChosen
    {
        get => isChosen();
        set
        {
            if (value && !isChosen())
                choose();
        }
    }

    /// <summary>Reads the settings again.</summary>
    public void Refresh() => OnPropertyChanged(nameof(IsChosen));
}

/// <summary>
/// The Vessel display flyout: the course vectors, past tracks and close
/// approach limits, kept in <see cref="VesselTrafficState"/> with Settings › Vessels.
/// </summary>
internal sealed class VesselDisplayViewModel : ViewModelBase
{
    private static readonly PastTrackVessels[] PastTrackOrder =
        [PastTrackVessels.SelectedAndCloseApproaches, PastTrackVessels.None, PastTrackVessels.All];

    private readonly VesselTrafficState _traffic;
    private readonly VesselDisplayChoice[] _fixedPresets;
    private readonly VesselDisplayChoice _custom;
    private IReadOnlyList<VesselDisplayChoice> _presets;

    /// <summary>Creates the flyout's view model.</summary>
    /// <param name="traffic">The settings.</param>
    /// <param name="editLimits">Opens Settings › Vessels.</param>
    public VesselDisplayViewModel(VesselTrafficState traffic, Action? editLimits)
    {
        ArgumentNullException.ThrowIfNull(traffic);
        _traffic = traffic;
        EditLimitsCommand = new RelayCommand(() => editLimits?.Invoke(), () => editLimits is not null);
        CourseVectors =
        [
            .. new[] { 0, 6, 12, 30 }.Select(minutes => Choice(
                minutes == 0 ? Strings.Vessels_Display_Off : Minutes(minutes),
                Strings.Vessels_Display_CourseVectors,
                "Vessels.Display.CourseVectors." + minutes,
                s => s.CourseVectorMinutes == minutes,
                s => s with { CourseVectorMinutes = minutes })),
        ];
        TrackLengths =
        [
            .. new[] { 6, 12, 30 }.Select(minutes => Choice(
                Minutes(minutes),
                Strings.Vessels_Display_TrackLength,
                "Vessels.Display.TrackLength." + minutes,
                s => s.PastTrackMinutes == minutes,
                s => s with { PastTrackMinutes = minutes })),
        ];
        _custom = PresetChoice(CloseApproachPreset.Custom);
        _fixedPresets =
        [
            PresetChoice(CloseApproachPreset.Harbour),
            PresetChoice(CloseApproachPreset.Standard),
            PresetChoice(CloseApproachPreset.Coastal),
        ];
        _presets = PresetsInUse();

        // The settings change on the UI thread; this lives as long as they do.
        traffic.Changed += (_, _) => Refresh();
    }

    /// <summary>How long course vectors are.</summary>
    public IReadOnlyList<VesselDisplayChoice> CourseVectors { get; }

    /// <summary>How long past tracks are.</summary>
    public IReadOnlyList<VesselDisplayChoice> TrackLengths { get; }

    /// <summary>The close approach limits, with Custom only while it's in use.</summary>
    public IReadOnlyList<VesselDisplayChoice> Presets
    {
        get => _presets;
        private set => SetProperty(ref _presets, value);
    }

    /// <summary>Which vessels can draw their past track.</summary>
    public IReadOnlyList<string> PastTracks { get; } =
    [
        Strings.Vessels_Display_TracksSelected,
        Strings.Vessels_Display_TracksNone,
        Strings.Vessels_Display_TracksAll,
    ];

    /// <summary>The choice in <see cref="PastTracks"/>.</summary>
    public int PastTracksIndex
    {
        get => Array.IndexOf(PastTrackOrder, _traffic.Current.PastTracks);
        set
        {
            if (value >= 0 && value < PastTrackOrder.Length)
                _traffic.Update(s => s with { PastTracks = PastTrackOrder[value] });
        }
    }

    /// <summary>Whether any vessel draws a past track, so the length applies.</summary>
    public bool HasPastTracks => _traffic.Current.PastTracks != PastTrackVessels.None;

    /// <summary>The limits in words: "Within 0.5 NM in the next 15 min".</summary>
    public string LimitsText
    {
        get
        {
            var (distance, minutes) = _traffic.Current.Limits(_traffic.Current.Preset);
            return VesselText.Format(Strings.Vessels_Display_LimitsFormat, distance, minutes);
        }
    }

    /// <summary>Opens Settings › Vessels.</summary>
    public RelayCommand EditLimitsCommand { get; }

    private static string Minutes(int minutes) => VesselText.Format(Strings.Vessels_Display_MinutesFormat, minutes);

    private VesselDisplayChoice PresetChoice(CloseApproachPreset preset) => Choice(
        VesselText.Preset(preset),
        Strings.Vessels_Display_Limits,
        "Vessels.Display.Limits." + preset,
        s => s.Preset == preset,
        s => s with { Preset = preset });

    private VesselDisplayChoice Choice(
        string label,
        string setting,
        string automationId,
        Func<VesselTrafficSettings, bool> isChosen,
        Func<VesselTrafficSettings, VesselTrafficSettings> choose) => new(
            label,
            VesselText.Format(Strings.Vessels_Display_ChoiceNameFormat, setting, label),
            automationId,
            () => isChosen(_traffic.Current),
            () => _traffic.Update(choose));

    private IReadOnlyList<VesselDisplayChoice> PresetsInUse() =>
        _traffic.Current.Preset == CloseApproachPreset.Custom ? [.. _fixedPresets, _custom] : _fixedPresets;

    private void Refresh()
    {
        var presets = PresetsInUse();
        if (presets.Count != Presets.Count)
            Presets = presets;
        foreach (var choice in CourseVectors.Concat(TrackLengths).Concat(Presets))
            choice.Refresh();
        OnPropertyChanged(nameof(PastTracksIndex));
        OnPropertyChanged(nameof(HasPastTracks));
        OnPropertyChanged(nameof(LimitsText));
    }
}
