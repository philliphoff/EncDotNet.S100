using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// What an open dataset holds: the notification when it opens, and the line
// under its name in the Datasets panel.
internal static partial class Strings
{
    public static string Toast_DatasetOpenedFormat => Get(nameof(Toast_DatasetOpenedFormat));
    public static PluralText DatasetSummary_Features => Plural(nameof(DatasetSummary_Features));
    public static PluralText DatasetSummary_FeaturesDrawn => Plural(nameof(DatasetSummary_FeaturesDrawn));
    public static PluralText DatasetSummary_Stations => Plural(nameof(DatasetSummary_Stations));
    public static PluralText DatasetSummary_Points => Plural(nameof(DatasetSummary_Points));
    public static string DatasetSummary_GridFormat => Get(nameof(DatasetSummary_GridFormat));
    public static PluralText DatasetSummary_Times => Plural(nameof(DatasetSummary_Times));
    public static string NothingDrawn_NoFeatures => Get(nameof(NothingDrawn_NoFeatures));
    public static string NothingDrawn_NoWarningInForce => Get(nameof(NothingDrawn_NoWarningInForce));
    public static string NothingDrawn_WarningsHidden => Get(nameof(NothingDrawn_WarningsHidden));
    public static string NothingDrawn_NotYetIssued => Get(nameof(NothingDrawn_NotYetIssued));
    public static string NothingDrawn_NoDataAtTime => Get(nameof(NothingDrawn_NoDataAtTime));
    public static string NothingDrawn_NothingToPortray => Get(nameof(NothingDrawn_NothingToPortray));
    public static string NothingDrawn_HiddenByDisplaySettings => Get(nameof(NothingDrawn_HiddenByDisplaySettings));
    public static string NothingDrawn_ProductNotPortrayed => Get(nameof(NothingDrawn_ProductNotPortrayed));
}
