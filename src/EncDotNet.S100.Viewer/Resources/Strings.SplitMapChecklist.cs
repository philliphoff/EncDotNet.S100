using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

/// <summary>The pane header's dataset count and checklist strings (split map step 2 §2.6, D18).</summary>
internal static partial class Strings
{
    public static PluralText SplitMap_DatasetCount => Plural(nameof(SplitMap_DatasetCount));

    public static string SplitMap_DatasetChecklistToolTipFormat => Get(nameof(SplitMap_DatasetChecklistToolTipFormat));

    public static string SplitMap_DatasetChecklistHeadingFormat => Get(nameof(SplitMap_DatasetChecklistHeadingFormat));

    public static string SplitMap_DatasetChecklistSetCountFormat => Get(nameof(SplitMap_DatasetChecklistSetCountFormat));

    public static string SplitMap_DatasetChecklistEmpty => Get(nameof(SplitMap_DatasetChecklistEmpty));

    public static string SplitMap_OpenDatasets => Get(nameof(SplitMap_OpenDatasets));

    public static string SplitMap_OpenDatasetsToolTip => Get(nameof(SplitMap_OpenDatasetsToolTip));
}
