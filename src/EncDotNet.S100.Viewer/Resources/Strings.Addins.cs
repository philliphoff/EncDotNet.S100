using EncDotNet.S100.Collections.Library;

namespace EncDotNet.S100.Viewer.Resources;

/// <summary>Strings for generic local add-in discovery, review/consent, and Settings → Add-ins (#1999).</summary>
internal static partial class Strings
{
    public static string Settings_Category_Addins => Get(nameof(Settings_Category_Addins));
    public static string Settings_Category_Addins_Help => Get(nameof(Settings_Category_Addins_Help));
    public static string Addins_Refresh => Get(nameof(Addins_Refresh));
    public static string Addins_RefreshTooltip => Get(nameof(Addins_RefreshTooltip));
    public static string Addins_OpenFolder => Get(nameof(Addins_OpenFolder));
    public static string Addins_OpenFolderTooltip => Get(nameof(Addins_OpenFolderTooltip));
    public static string Addins_EmptyTitle => Get(nameof(Addins_EmptyTitle));
    public static string Addins_EmptyTextFormat => Get(nameof(Addins_EmptyTextFormat));
    public static PluralText Addins_NeedsReviewStatus => Plural(nameof(Addins_NeedsReviewStatus));
    public static string Addins_Capability_AisProviderV1 => Get(nameof(Addins_Capability_AisProviderV1));
    public static string Addins_Capability_PositionProviderV1 => Get(nameof(Addins_Capability_PositionProviderV1));
    public static string Addins_Capability_AlertsProviderV1 => Get(nameof(Addins_Capability_AlertsProviderV1));
    public static string Addins_RaiseAlerts => Get(nameof(Addins_RaiseAlerts));
    public static string Addins_RaiseAlertsTooltip => Get(nameof(Addins_RaiseAlertsTooltip));
    public static string AddinAlert_Acknowledge => Get(nameof(AddinAlert_Acknowledge));
    public static string AddinAlert_Show => Get(nameof(AddinAlert_Show));
    public static string AddinAlert_FromFormat => Get(nameof(AddinAlert_FromFormat));
    public static string AddinAlert_MessageFormat => Get(nameof(AddinAlert_MessageFormat));
    public static string Addins_Capability_SonarProviderV1 => Get(nameof(Addins_Capability_SonarProviderV1));
    public static string Addins_Capability_FleetProviderV1 => Get(nameof(Addins_Capability_FleetProviderV1));
    public static string Addins_Capability_RouteProviderV1 => Get(nameof(Addins_Capability_RouteProviderV1));
    public static string Addins_PublisherNotVerified => Get(nameof(Addins_PublisherNotVerified));
    public static string Addins_PublisherUnverifiedFormat => Get(nameof(Addins_PublisherUnverifiedFormat));
    public static string Addins_State_PendingReview => Get(nameof(Addins_State_PendingReview));
    public static string Addins_State_Changed => Get(nameof(Addins_State_Changed));
    public static string Addins_State_Denied => Get(nameof(Addins_State_Denied));
    public static string Addins_State_Invalid => Get(nameof(Addins_State_Invalid));
    public static string Addins_State_AllowedIdle => Get(nameof(Addins_State_AllowedIdle));
    public static string Addins_State_AllowedRunning => Get(nameof(Addins_State_AllowedRunning));
    public static string Addins_State_AllowedSession => Get(nameof(Addins_State_AllowedSession));
    public static string Addins_Action_Review => Get(nameof(Addins_Action_Review));
    public static string Addins_Action_Revoke => Get(nameof(Addins_Action_Revoke));
    public static string Addins_Action_Details => Get(nameof(Addins_Action_Details));
    public static string Addins_FolderLabel => Get(nameof(Addins_FolderLabel));
    public static string Addins_ServicesLabel => Get(nameof(Addins_ServicesLabel));
    public static string Addins_VersionFormat => Get(nameof(Addins_VersionFormat));

    public static string AddinReview_Title => Get(nameof(AddinReview_Title));
    public static string AddinReview_ChangedWarning => Get(nameof(AddinReview_ChangedWarning));
    public static string AddinReview_SecurityNote => Get(nameof(AddinReview_SecurityNote));
    public static string AddinReview_PublisherLabel => Get(nameof(AddinReview_PublisherLabel));
    public static string AddinReview_VersionLabel => Get(nameof(AddinReview_VersionLabel));
    public static string AddinReview_IdLabel => Get(nameof(AddinReview_IdLabel));
    public static string AddinReview_ServicesLabel => Get(nameof(AddinReview_ServicesLabel));
    public static string AddinReview_ReadsLabel => Get(nameof(AddinReview_ReadsLabel));
    public static string Addins_HostService_OwnShipV1 => Get(nameof(Addins_HostService_OwnShipV1));
    public static string Addins_HostService_EnvironmentV1 => Get(nameof(Addins_HostService_EnvironmentV1));
    public static string Addins_HostService_ViewV1 => Get(nameof(Addins_HostService_ViewV1));
    public static string Addins_HostService_FleetV1 => Get(nameof(Addins_HostService_FleetV1));
    public static string Addins_HostService_UnknownFormat => Get(nameof(Addins_HostService_UnknownFormat));
    public static string AddinReview_CommandLabel => Get(nameof(AddinReview_CommandLabel));
    public static string AddinReview_LocationLabel => Get(nameof(AddinReview_LocationLabel));
    public static string AddinReview_FingerprintLabel => Get(nameof(AddinReview_FingerprintLabel));
    public static string AddinReview_OptionsLabel => Get(nameof(AddinReview_OptionsLabel));
    public static string AddinReview_OptionsNone => Get(nameof(AddinReview_OptionsNone));
    public static string AddinReview_OptionSecretTag => Get(nameof(AddinReview_OptionSecretTag));
    public static string AddinReview_OptionRequiredTag => Get(nameof(AddinReview_OptionRequiredTag));
    public static string AddinReview_EnvLabel => Get(nameof(AddinReview_EnvLabel));
    public static string AddinReview_SigningNote => Get(nameof(AddinReview_SigningNote));
    public static string AddinReview_DontRun => Get(nameof(AddinReview_DontRun));
    public static string AddinReview_Allow => Get(nameof(AddinReview_Allow));

    public static string AisInputs_State_NeedsReview => Get(nameof(AisInputs_State_NeedsReview));
    public static string AisInputs_State_Changed => Get(nameof(AisInputs_State_Changed));
    public static string AisInputs_State_Blocked => Get(nameof(AisInputs_State_Blocked));
    public static string AisInputs_Problem_NeedsReview => Get(nameof(AisInputs_Problem_NeedsReview));
    public static string AisInputs_Problem_Changed => Get(nameof(AisInputs_Problem_Changed));
    public static string AisInputs_Problem_Blocked => Get(nameof(AisInputs_Problem_Blocked));
    public static string AisInputs_Review => Get(nameof(AisInputs_Review));
    public static string AisInputs_ReviewTooltip => Get(nameof(AisInputs_ReviewTooltip));
}
