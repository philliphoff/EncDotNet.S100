using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// The measure card (#1130, design note D1–D10, D17). Kept in their own part so
// the Range & bearing tool's strings don't collide.
internal static partial class Strings
{
    public static string Measure_CardTitle => Get(nameof(Measure_CardTitle));
    public static string Measure_Geometry => Get(nameof(Measure_Geometry));
    public static string Measure_Rhumb => Get(nameof(Measure_Rhumb));
    public static string Measure_GreatCircle => Get(nameof(Measure_GreatCircle));
    public static string Tooltip_MeasureGeometry => Get(nameof(Tooltip_MeasureGeometry));
    public static string Measure_From => Get(nameof(Measure_From));
    public static string Measure_To => Get(nameof(Measure_To));
    public static string Measure_Distance => Get(nameof(Measure_Distance));
    public static string Measure_Bearing => Get(nameof(Measure_Bearing));
    public static string Measure_Reverse => Get(nameof(Measure_Reverse));
    public static string Measure_Total => Get(nameof(Measure_Total));
    public static string Measure_TrueBearing => Get(nameof(Measure_TrueBearing));
    public static string Measure_TotalValue => Get(nameof(Measure_TotalValue));
    public static string Tooltip_MeasureReverse => Get(nameof(Tooltip_MeasureReverse));
    public static string Measure_PositionError => Get(nameof(Measure_PositionError));
    public static string Measure_LegOf => Get(nameof(Measure_LegOf));
    public static string Measure_PreviousLeg => Get(nameof(Measure_PreviousLeg));
    public static string Measure_NextLeg => Get(nameof(Measure_NextLeg));
    public static string Measure_Copy => Get(nameof(Measure_Copy));
    public static string Tooltip_MeasureCopy => Get(nameof(Tooltip_MeasureCopy));
    public static string Measure_Close => Get(nameof(Measure_Close));
    public static string Measure_Model => Get(nameof(Measure_Model));
    public static string Tooltip_MeasureModel => Get(nameof(Tooltip_MeasureModel));
    public static string Label_MeasureToggleDetails => Get(nameof(Label_MeasureToggleDetails));
    public static string Tooltip_MeasureToggleDetails => Get(nameof(Tooltip_MeasureToggleDetails));
    public static string Measure_TotalFormat => Get(nameof(Measure_TotalFormat));
    public static string Measure_ValueName => Get(nameof(Measure_ValueName));
    public static string Measure_CopyLeg => Get(nameof(Measure_CopyLeg));
    public static string Measure_CopyPosition => Get(nameof(Measure_CopyPosition));
    public static string Measure_CopyDistance => Get(nameof(Measure_CopyDistance));
    public static string Measure_CopyBearings => Get(nameof(Measure_CopyBearings));
    public static string Measure_CopyTotal => Get(nameof(Measure_CopyTotal));
    public static string Measure_CopyModel => Get(nameof(Measure_CopyModel));
    public static string Measure_SpokenNauticalMilesFormat => Get(nameof(Measure_SpokenNauticalMilesFormat));
    public static string Measure_SpokenKilometresFormat => Get(nameof(Measure_SpokenKilometresFormat));
    public static PluralText Measure_SpokenMetres => Plural(nameof(Measure_SpokenMetres));
    public static string Measure_SpokenStatuteMilesFormat => Get(nameof(Measure_SpokenStatuteMilesFormat));
    public static string Measure_SpokenDegreesTrueFormat => Get(nameof(Measure_SpokenDegreesTrueFormat));
}
