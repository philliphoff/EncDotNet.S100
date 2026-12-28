using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// Tropical cyclones on a route (#1299): the Settings rows, the Weather row, the
// cyclone findings' wording and the storm-at-ETA ghost and legend.
internal static partial class Strings
{
    public static string Settings_RouteCyclones => Get(nameof(Settings_RouteCyclones));
    public static string Settings_RouteCyclones_Help => Get(nameof(Settings_RouteCyclones_Help));
    public static string Settings_CycloneCheckAgainst => Get(nameof(Settings_CycloneCheckAgainst));
    public static string Settings_CycloneReportClosestApproach => Get(nameof(Settings_CycloneReportClosestApproach));
    public static string Settings_CycloneMustReviewInside => Get(nameof(Settings_CycloneMustReviewInside));
    public static string Settings_CycloneRadiusFormat => Get(nameof(Settings_CycloneRadiusFormat));
    public static string Settings_CycloneNever => Get(nameof(Settings_CycloneNever));
    public static string Tooltip_CycloneCheckAgainst => Get(nameof(Tooltip_CycloneCheckAgainst));
    public static string Tooltip_CycloneReportClosestApproach => Get(nameof(Tooltip_CycloneReportClosestApproach));
    public static string Tooltip_CycloneMustReviewInside => Get(nameof(Tooltip_CycloneMustReviewInside));
    public static string Settings_CycloneMappingFormat => Get(nameof(Settings_CycloneMappingFormat));
    public static string Settings_CycloneMappingNever => Get(nameof(Settings_CycloneMappingNever));
    public static string Settings_CycloneOneRadiusFormat => Get(nameof(Settings_CycloneOneRadiusFormat));
    public static string Settings_CycloneTwoRadiiFormat => Get(nameof(Settings_CycloneTwoRadiiFormat));
    public static string Settings_CycloneThreeRadiiFormat => Get(nameof(Settings_CycloneThreeRadiiFormat));
    public static string Settings_CycloneRestFormat => Get(nameof(Settings_CycloneRestFormat));
    public static string Settings_CycloneConeOnly => Get(nameof(Settings_CycloneConeOnly));
    public static string Check_CycloneSettingsFormat => Get(nameof(Check_CycloneSettingsFormat));
    public static string Check_CycloneSettingsNeverFormat => Get(nameof(Check_CycloneSettingsNeverFormat));
    public static PluralText Check_SummaryWeatherMustReview => Plural(nameof(Check_SummaryWeatherMustReview));
    public static PluralText Check_SummaryWeatherToCheck => Plural(nameof(Check_SummaryWeatherToCheck));
    public static string Check_SummaryWeatherCpaFormat => Get(nameof(Check_SummaryWeatherCpaFormat));
    public static string Check_SummaryWeatherNoStorm => Get(nameof(Check_SummaryWeatherNoStorm));
    public static string Check_FooterCyclones => Get(nameof(Check_FooterCyclones));
    public static string Findings_CycloneRadiusFormat => Get(nameof(Findings_CycloneRadiusFormat));
    public static string Findings_CycloneConeTitle => Get(nameof(Findings_CycloneConeTitle));
    public static string Findings_CycloneClosestFormat => Get(nameof(Findings_CycloneClosestFormat));
    public static string Findings_CycloneBeyondFormat => Get(nameof(Findings_CycloneBeyondFormat));
    public static string Findings_CycloneStormFormat => Get(nameof(Findings_CycloneStormFormat));
    public static string Findings_CycloneEstimated => Get(nameof(Findings_CycloneEstimated));
    public static string Findings_CycloneBestTrack => Get(nameof(Findings_CycloneBestTrack));
    public static string Legend_Weather => Get(nameof(Legend_Weather));
    public static string Legend_StormAtEta => Get(nameof(Legend_StormAtEta));
    public static string Map_StormAtEtaFormat => Get(nameof(Map_StormAtEtaFormat));
}
