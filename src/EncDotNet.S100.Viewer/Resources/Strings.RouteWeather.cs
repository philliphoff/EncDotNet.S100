using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// Route weather check (#1093): the Settings rows, the verdict card's Weather row,
// the Weather filter chip and the weather findings' wording.
internal static partial class Strings
{
    public static string Settings_RouteWeather => Get(nameof(Settings_RouteWeather));
    public static string Settings_RouteWeather_Help => Get(nameof(Settings_RouteWeather_Help));
    public static string Settings_RouteMaxWind => Get(nameof(Settings_RouteMaxWind));
    public static string Settings_RouteMaxWaveFormat => Get(nameof(Settings_RouteMaxWaveFormat));
    public static string Settings_RouteLimitOff => Get(nameof(Settings_RouteLimitOff));
    public static string Tooltip_RouteMaxWind => Get(nameof(Tooltip_RouteMaxWind));
    public static string Tooltip_RouteMaxWave => Get(nameof(Tooltip_RouteMaxWave));
    public static string Check_SummaryWeather => Get(nameof(Check_SummaryWeather));
    public static string Check_SummaryWeatherNoLimits => Get(nameof(Check_SummaryWeatherNoLimits));
    public static string Check_SummaryWeatherWithin => Get(nameof(Check_SummaryWeatherWithin));
    public static PluralText Check_SummaryWeatherAbove => Plural(nameof(Check_SummaryWeatherAbove));
    public static PluralText Check_SummaryWeatherNotChecked => Plural(nameof(Check_SummaryWeatherNotChecked));
    public static string Check_SummaryWeatherForecastEnds => Get(nameof(Check_SummaryWeatherForecastEnds));
    public static string Tooltip_CheckSummaryWeatherNoLimits => Get(nameof(Tooltip_CheckSummaryWeatherNoLimits));
    public static string Tooltip_CheckSummaryWeatherFormat => Get(nameof(Tooltip_CheckSummaryWeatherFormat));
    public static string Check_WeatherLimitWindFormat => Get(nameof(Check_WeatherLimitWindFormat));
    public static string Check_WeatherLimitWavesFormat => Get(nameof(Check_WeatherLimitWavesFormat));
    public static string Check_WeatherLimitFromSettings => Get(nameof(Check_WeatherLimitFromSettings));
    public static string Check_WeatherLimitFromRoute => Get(nameof(Check_WeatherLimitFromRoute));
    public static string Check_FooterWeather => Get(nameof(Check_FooterWeather));
    public static string Findings_TagWeather => Get(nameof(Findings_TagWeather));
    public static string Findings_FilterWeatherFormat => Get(nameof(Findings_FilterWeatherFormat));
    public static string Findings_WindAboveForFormat => Get(nameof(Findings_WindAboveForFormat));
    public static string Findings_WavesAboveForFormat => Get(nameof(Findings_WavesAboveForFormat));
    public static string Findings_WindAboveDistanceFormat => Get(nameof(Findings_WindAboveDistanceFormat));
    public static string Findings_WavesAboveDistanceFormat => Get(nameof(Findings_WavesAboveDistanceFormat));
    public static string Findings_WindNoun => Get(nameof(Findings_WindNoun));
    public static string Findings_WavesNoun => Get(nameof(Findings_WavesNoun));
    public static string Findings_WeatherForecastEndsFormat => Get(nameof(Findings_WeatherForecastEndsFormat));
    public static string Findings_WeatherForecastStartsLateFormat => Get(nameof(Findings_WeatherForecastStartsLateFormat));
    public static string Findings_NoWeatherCoverageFormat => Get(nameof(Findings_NoWeatherCoverageFormat));
    public static string Findings_WeatherNoDataFormat => Get(nameof(Findings_WeatherNoDataFormat));
    public static string Findings_WeatherMaxAtFormat => Get(nameof(Findings_WeatherMaxAtFormat));
    public static string Findings_WeatherMaxFormat => Get(nameof(Findings_WeatherMaxFormat));
    public static string Findings_TimeWindowFormat => Get(nameof(Findings_TimeWindowFormat));
    public static string Findings_ForecastEndsAtFormat => Get(nameof(Findings_ForecastEndsAtFormat));
    public static string Findings_ForecastStartsAtFormat => Get(nameof(Findings_ForecastStartsAtFormat));
    public static string Findings_MinutesFormat => Get(nameof(Findings_MinutesFormat));
    public static string Findings_HoursFormat => Get(nameof(Findings_HoursFormat));
}
