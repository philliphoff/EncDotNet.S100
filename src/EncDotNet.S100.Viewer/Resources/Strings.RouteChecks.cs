using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

// Check route's verdict card and findings list (#959). Kept in their own
// part so concurrent Routes work doesn't collide.
internal static partial class Strings
{
    public static PluralText Check_ToReview => Plural(nameof(Check_ToReview));
    public static PluralText Check_ToCheck => Plural(nameof(Check_ToCheck));
    public static string Check_MoreFormat => Get(nameof(Check_MoreFormat));
    public static PluralText Check_VerdictCheck => Plural(nameof(Check_VerdictCheck));
    public static PluralText Check_AndMoreToReview => Plural(nameof(Check_AndMoreToReview));
    public static string Check_ClearNoDraft => Get(nameof(Check_ClearNoDraft));
    public static string Check_SummaryClearance => Get(nameof(Check_SummaryClearance));
    public static string Check_SummaryRoute => Get(nameof(Check_SummaryRoute));
    public static string Check_SummaryWarnings => Get(nameof(Check_SummaryWarnings));
    public static string Check_SummaryNotChecked => Get(nameof(Check_SummaryNotChecked));
    public static string Check_SummaryAddDraft => Get(nameof(Check_SummaryAddDraft));
    public static string Check_SummaryClearanceFormat => Get(nameof(Check_SummaryClearanceFormat));
    public static string Check_SummaryClearanceNoMarginFormat => Get(nameof(Check_SummaryClearanceNoMarginFormat));
    public static string Check_SummaryNothingFound => Get(nameof(Check_SummaryNothingFound));
    public static string Check_SummaryNothingOnRoute => Get(nameof(Check_SummaryNothingOnRoute));
    public static PluralText Check_SummaryInForce => Plural(nameof(Check_SummaryInForce));
    public static PluralText Check_SummaryNear => Plural(nameof(Check_SummaryNear));
    public static PluralText Check_SummaryNearRoute => Plural(nameof(Check_SummaryNearRoute));
    public static PluralText Check_ChipBelow => Plural(nameof(Check_ChipBelow));
    public static string Check_ChipTight => Get(nameof(Check_ChipTight));
    public static string Check_ChipMeets => Get(nameof(Check_ChipMeets));
    public static string Check_WindowRouteFindings => Get(nameof(Check_WindowRouteFindings));
    public static string Check_NoDraftHeader => Get(nameof(Check_NoDraftHeader));
    public static string Tooltip_CheckSummaryRow => Get(nameof(Tooltip_CheckSummaryRow));
    public static string Tooltip_CheckAddDraft => Get(nameof(Tooltip_CheckAddDraft));
    public static string Findings_FilterAllFormat => Get(nameof(Findings_FilterAllFormat));
    public static string Findings_FilterClearanceFormat => Get(nameof(Findings_FilterClearanceFormat));
    public static string Findings_FilterRouteFormat => Get(nameof(Findings_FilterRouteFormat));
    public static string Findings_FilterWarningsFormat => Get(nameof(Findings_FilterWarningsFormat));
    public static string Findings_FilterEmpty => Get(nameof(Findings_FilterEmpty));
    public static string Findings_MergedCountFormat => Get(nameof(Findings_MergedCountFormat));
    public static PluralText Findings_MergedStretches => Plural(nameof(Findings_MergedStretches));
    public static PluralText Findings_MergedPlaces => Plural(nameof(Findings_MergedPlaces));
    public static string Tooltip_FindingMerged => Get(nameof(Tooltip_FindingMerged));
    public static string Tooltip_FindingsInfoToggle => Get(nameof(Tooltip_FindingsInfoToggle));
    public static string Tooltip_CheckLegBadge => Get(nameof(Tooltip_CheckLegBadge));
}
