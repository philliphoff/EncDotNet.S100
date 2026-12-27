using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

/// <summary>A feature type entry's variant table (symbol dictionary design note §4.4, C1; R13b, #1721).</summary>
internal static partial class Strings
{
    public static string Reference_HowItIsDrawn => Get(nameof(Reference_HowItIsDrawn));

    public static string Reference_Variants_Working => Get(nameof(Reference_Variants_Working));

    public static PluralText Reference_Variants_Partial => Plural(nameof(Reference_Variants_Partial));

    public static string Label_ReferenceVariantsStyle => Get(nameof(Label_ReferenceVariantsStyle));

    public static string Reference_Variants_Simplified => Get(nameof(Reference_Variants_Simplified));

    public static string Reference_Variants_PaperChart => Get(nameof(Reference_Variants_PaperChart));

    public static string Tooltip_ReferenceVariantsStyle => Get(nameof(Tooltip_ReferenceVariantsStyle));

    public static string Label_ReferenceVariants => Get(nameof(Label_ReferenceVariants));

    public static string Reference_Variants_NotGiven => Get(nameof(Reference_Variants_NotGiven));

    public static string Reference_Variants_Geometry => Get(nameof(Reference_Variants_Geometry));

    public static string Reference_Variants_On => Get(nameof(Reference_Variants_On));

    public static string Reference_Variants_Off => Get(nameof(Reference_Variants_Off));

    public static string Reference_Variants_EveryCase => Get(nameof(Reference_Variants_EveryCase));

    public static string Reference_Variants_NotDrawn => Get(nameof(Reference_Variants_NotDrawn));

    public static string Reference_Line => Get(nameof(Reference_Line));

    public static string Reference_LineNamed => Get(nameof(Reference_LineNamed));

    public static string Reference_Variants_FallbackDrawn => Get(nameof(Reference_Variants_FallbackDrawn));

    public static string Reference_Variants_InputValue => Get(nameof(Reference_Variants_InputValue));

    public static string Reference_Variants_Picked => Get(nameof(Reference_Variants_Picked));
}
