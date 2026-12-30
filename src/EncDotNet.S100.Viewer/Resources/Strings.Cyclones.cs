using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

/// <summary>The tropical cyclone strings in the Datasets panel and the Timeline (#1297).</summary>
internal static partial class Strings
{
    public static string LayerTime_EstimatedFormat => Get(nameof(LayerTime_EstimatedFormat));
    public static string LayerTime_BestTrackFormat => Get(nameof(LayerTime_BestTrackFormat));
    public static string LayerTime_BeyondForecastFormat => Get(nameof(LayerTime_BeyondForecastFormat));
    public static string LayerTime_BeforeTrackFormat => Get(nameof(LayerTime_BeforeTrackFormat));
    public static string LayerTime_BeyondForecast => Get(nameof(LayerTime_BeyondForecast));
    public static string LayerTime_BeforeTrack => Get(nameof(LayerTime_BeforeTrack));
    public static string TimelinePanel_GroupTropicalCyclones => Get(nameof(TimelinePanel_GroupTropicalCyclones));
    public static PluralText TimelinePanel_LaneCycloneTooltip => Plural(nameof(TimelinePanel_LaneCycloneTooltip));
    public static string Tooltip_TimelineLaneMarks => Get(nameof(Tooltip_TimelineLaneMarks));
}
