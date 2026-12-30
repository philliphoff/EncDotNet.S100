using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

/// <summary>The weather sources' strings in the Library, layer stack and pick report (#1075).</summary>
internal static partial class Strings
{
    public static PluralText Library_StaleRun => Plural(nameof(Library_StaleRun));
    public static PluralText Library_StaleAnalysis => Plural(nameof(Library_StaleAnalysis));
    public static PluralText Library_StaleAdvisory => Plural(nameof(Library_StaleAdvisory));
    public static string Library_StormNameFormat => Get(nameof(Library_StormNameFormat));
    public static string Library_StormAdvisoryFormat => Get(nameof(Library_StormAdvisoryFormat));
    public static string Library_StormNextFormat => Get(nameof(Library_StormNextFormat));
    public static string Library_StormNewerFormat => Get(nameof(Library_StormNewerFormat));
    public static string Library_StormForecastToFormat => Get(nameof(Library_StormForecastToFormat));
    public static string Library_StormIntensityFormat => Get(nameof(Library_StormIntensityFormat));
    public static string Toast_StormAdvisoryTitleFormat => Get(nameof(Toast_StormAdvisoryTitleFormat));
    public static string Toast_StormAdvisoryContent => Get(nameof(Toast_StormAdvisoryContent));

    public static string Library_LoadLatestRun => Get(nameof(Library_LoadLatestRun));

    public static string Library_PinRun => Get(nameof(Library_PinRun));

    public static string Library_UnpinRun => Get(nameof(Library_UnpinRun));

    public static string Library_Format_Weather => Get(nameof(Library_Format_Weather));

    public static string Library_DataCreditFormat => Get(nameof(Library_DataCreditFormat));

    public static string Library_DataCreditName => Get(nameof(Library_DataCreditName));
}
