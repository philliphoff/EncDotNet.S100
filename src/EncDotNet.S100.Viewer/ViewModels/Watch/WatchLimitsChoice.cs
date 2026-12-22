using System.Globalization;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels.Watch;

/// <summary>One of the limits presets in a limits list: Harbour, Standard, Coastal or Custom.</summary>
/// <param name="Preset">The preset.</param>
/// <param name="Label">Its name.</param>
internal sealed record WatchLimitsOption(WatchLimitsPreset Preset, string Label)
{
    /// <summary>The four presets, in the order the AIS settings list them.</summary>
    public static IReadOnlyList<WatchLimitsOption> All { get; } =
    [
        new(WatchLimitsPreset.Harbour, Strings.Watch_Limits_Harbour),
        new(WatchLimitsPreset.Standard, Strings.Watch_Limits_Standard),
        new(WatchLimitsPreset.Coastal, Strings.Watch_Limits_Coastal),
        new(WatchLimitsPreset.Custom, Strings.Watch_Limits_Custom),
    ];

    /// <summary>The option of a preset.</summary>
    /// <param name="preset">The preset.</param>
    public static WatchLimitsOption Of(WatchLimitsPreset preset) => All.FirstOrDefault(o => o.Preset == preset) ?? All[1];

    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>
/// The limits of a watch area as a list of presets and, for Custom, a
/// distance and a time (shore watch design note P3): shared by the Areas
/// tab's rows and the drawing popover. Each change makes new
/// <see cref="WatchLimits"/> and hands them to <c>apply</c>.
/// </summary>
internal sealed class WatchLimitsChoice : ViewModelBase
{
    private readonly Action<WatchLimits> _apply;
    private WatchLimits _limits;
    private double _distance;
    private double _minutes;

    /// <summary>Creates the choice.</summary>
    /// <param name="limits">The limits now.</param>
    /// <param name="apply">Called with each new choice.</param>
    public WatchLimitsChoice(WatchLimits limits, Action<WatchLimits> apply)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(apply);
        _apply = apply;
        _limits = limits;
        (_distance, _minutes) = WatchAreaSettingsMapping.CustomLimits(limits);
    }

    /// <summary>The presets.</summary>
    public IReadOnlyList<WatchLimitsOption> Options => WatchLimitsOption.All;

    /// <summary>The chosen preset.</summary>
    public WatchLimitsOption Selected
    {
        get => WatchLimitsOption.Of(_limits.Preset);
        set
        {
            if (value is null || value.Preset == _limits.Preset)
                return;
            Choose(WatchAreaSettingsMapping.Limits(value.Preset, _distance, _minutes));
        }
    }

    /// <summary>Whether the limits are Custom, which shows the distance and time.</summary>
    public bool IsCustom => _limits.Preset == WatchLimitsPreset.Custom;

    /// <summary>The closest approach to alert at, in nautical miles; setting it makes the limits Custom.</summary>
    public decimal? DistanceNauticalMiles
    {
        get => (decimal)_distance;
        set
        {
            if (value is not { } given || (double)given == _distance)
                return;
            _distance = Math.Clamp((double)given, WatchAreaSettings.MinDistanceNauticalMiles, WatchAreaSettings.MaxDistanceNauticalMiles);
            Choose(WatchAreaSettingsMapping.Limits(WatchLimitsPreset.Custom, _distance, _minutes));
        }
    }

    /// <summary>The time to it to alert within, in minutes; setting it makes the limits Custom.</summary>
    public decimal? TimeMinutes
    {
        get => (decimal)_minutes;
        set
        {
            if (value is not { } given || (double)given == _minutes)
                return;
            _minutes = Math.Clamp((double)given, WatchAreaSettings.MinTimeMinutes, WatchAreaSettings.MaxTimeMinutes);
            Choose(WatchAreaSettingsMapping.Limits(WatchLimitsPreset.Custom, _distance, _minutes));
        }
    }

    /// <summary>The smallest distance.</summary>
    public decimal MinDistance => (decimal)WatchAreaSettings.MinDistanceNauticalMiles;

    /// <summary>The largest distance.</summary>
    public decimal MaxDistance => (decimal)WatchAreaSettings.MaxDistanceNauticalMiles;

    /// <summary>The shortest time.</summary>
    public decimal MinTime => (decimal)WatchAreaSettings.MinTimeMinutes;

    /// <summary>The longest time.</summary>
    public decimal MaxTime => (decimal)WatchAreaSettings.MaxTimeMinutes;

    /// <summary>The limits as a line: "Harbour · 0.20 NM, 6 min".</summary>
    public string Summary => Describe(_limits);

    /// <summary>A set of limits as a line: "Harbour · 0.20 NM, 6 min".</summary>
    /// <param name="limits">The limits.</param>
    public static string Describe(WatchLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var (distance, minutes) = WatchAreaSettingsMapping.CustomLimits(limits);
        return string.Format(CultureInfo.CurrentCulture, Strings.Watch_LimitsSummaryFormat, WatchLimitsOption.Of(limits.Preset).Label, distance, minutes);
    }

    /// <summary>Shows other limits, such as after the area changed elsewhere, without applying them.</summary>
    /// <param name="limits">The limits.</param>
    public void Show(WatchLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits == _limits)
            return;
        _limits = limits;
        if (limits.Preset == WatchLimitsPreset.Custom)
            (_distance, _minutes) = WatchAreaSettingsMapping.CustomLimits(limits);
        RaiseAll();
    }

    private void Choose(WatchLimits limits)
    {
        _limits = limits;
        RaiseAll();
        _apply(limits);
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(DistanceNauticalMiles));
        OnPropertyChanged(nameof(TimeMinutes));
        OnPropertyChanged(nameof(Summary));
    }
}
