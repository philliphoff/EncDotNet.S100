using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// AML in the Datasets panel, on the map, in the status bar and in the
// first-open notification (#1371).
internal static partial class Strings
{
    public static string Aml_TagFormat => Get(nameof(Aml_TagFormat));
    public static string Aml_Row_ProductFormat => Get(nameof(Aml_Row_ProductFormat));
    public static string Aml_Row_Opening => Get(nameof(Aml_Row_Opening));
    public static PluralText Aml_Row_Drawn => Plural(nameof(Aml_Row_Drawn));
    public static string Aml_Row_NotDrawnOutlinedFormat => Get(nameof(Aml_Row_NotDrawnOutlinedFormat));
    public static string Aml_Row_NotDrawnIconToolTip => Get(nameof(Aml_Row_NotDrawnIconToolTip));
    public static string Aml_Header_HighestOfFormat => Get(nameof(Aml_Header_HighestOfFormat));
    public static string Aml_Outline_NotDrawn => Get(nameof(Aml_Outline_NotDrawn));
    public static string Aml_Outline_Hidden => Get(nameof(Aml_Outline_Hidden));
    public static string Aml_Pill_ToolTip => Get(nameof(Aml_Pill_ToolTip));
    public static string Aml_Pill_AccessibleNameFormat => Get(nameof(Aml_Pill_AccessibleNameFormat));
    public static string Aml_Pill_FlyoutHeader => Get(nameof(Aml_Pill_FlyoutHeader));
    public static string Aml_Pill_FlyoutRule => Get(nameof(Aml_Pill_FlyoutRule));
    public static string Aml_Pill_SetCellsFormat => Get(nameof(Aml_Pill_SetCellsFormat));
    public static PluralText Aml_CellCount => Plural(nameof(Aml_CellCount));
    public static string Aml_Notice_TitleFormat => Get(nameof(Aml_Notice_TitleFormat));
    public static PluralText Aml_Notice_NotDrawn => Plural(nameof(Aml_Notice_NotDrawn));
    public static PluralText Aml_Notice_Drawn => Plural(nameof(Aml_Notice_Drawn));
    public static string Aml_Notice_MarkedFormat => Get(nameof(Aml_Notice_MarkedFormat));
    public static string Aml_Notice_Details => Get(nameof(Aml_Notice_Details));
}
