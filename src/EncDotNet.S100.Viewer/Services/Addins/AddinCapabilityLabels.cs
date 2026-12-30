using System.Globalization;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>Human-readable labels for add-in capabilities and verification states.</summary>
internal static class AddinCapabilityLabels
{
    /// <summary>Returns a user-facing description of <paramref name="capability"/>.</summary>
    /// <param name="capability">The protocol capability identifier (for example <c>"ais.provider.v1"</c>).</param>
    public static string Describe(string capability) => capability.ToLowerInvariant() switch
    {
        AddinCapabilities.AisProviderV1 => $"{Strings.Addins_Capability_AisProviderV1} ({capability})",
        AddinCapabilities.PositionProviderV1 => $"{Strings.Addins_Capability_PositionProviderV1} ({capability})",
        AddinCapabilities.SonarProviderV1 => $"{Strings.Addins_Capability_SonarProviderV1} ({capability})",
        AddinCapabilities.AlertsProviderV1 => $"{Strings.Addins_Capability_AlertsProviderV1} ({capability})",
        AddinCapabilities.FleetProviderV1 => $"{Strings.Addins_Capability_FleetProviderV1} ({capability})",
        AddinCapabilities.RouteProviderV1 => $"{Strings.Addins_Capability_RouteProviderV1} ({capability})",
        _ => capability,
    };

    /// <summary>Returns a user-facing description of what reading <paramref name="hostService"/> gives the add-in.</summary>
    /// <param name="hostService">The host service identifier (for example <c>"host.ownship.v1"</c>).</param>
    public static string DescribeHostService(string hostService) => hostService switch
    {
        AddinHostServices.OwnShipV1 => $"{Strings.Addins_HostService_OwnShipV1} ({hostService})",
        AddinHostServices.EnvironmentV1 => $"{Strings.Addins_HostService_EnvironmentV1} ({hostService})",
        AddinHostServices.ViewV1 => $"{Strings.Addins_HostService_ViewV1} ({hostService})",
        AddinHostServices.FleetV1 => $"{Strings.Addins_HostService_FleetV1} ({hostService})",
        _ => string.Format(CultureInfo.CurrentCulture, Strings.Addins_HostService_UnknownFormat, hostService),
    };

    /// <summary>Returns a short user-facing list of offered services.</summary>
    /// <param name="capabilities">The declared capability identifiers.</param>
    public static string Summarize(IReadOnlyList<string> capabilities) =>
        capabilities.Count == 0
            ? string.Empty
            : string.Join(", ", capabilities.Select(c => c.ToLowerInvariant() switch
            {
                AddinCapabilities.AisProviderV1 => Strings.Addins_Capability_AisProviderV1,
                AddinCapabilities.PositionProviderV1 => Strings.Addins_Capability_PositionProviderV1,
                AddinCapabilities.SonarProviderV1 => Strings.Addins_Capability_SonarProviderV1,
                AddinCapabilities.AlertsProviderV1 => Strings.Addins_Capability_AlertsProviderV1,
                AddinCapabilities.FleetProviderV1 => Strings.Addins_Capability_FleetProviderV1,
                AddinCapabilities.RouteProviderV1 => Strings.Addins_Capability_RouteProviderV1,
                _ => c,
            }));

    /// <summary>Formats the publisher string shown in review dialogs and settings rows.</summary>
    /// <param name="verification">The verification outcome from <see cref="IAddinVerifier"/>.</param>
    public static string FormatPublisher(AddinVerificationResult? verification)
    {
        if (verification is null || string.IsNullOrWhiteSpace(verification.Publisher))
        {
            return Strings.Addins_PublisherNotVerified;
        }

        return verification.Status == AddinVerificationStatus.Verified
            ? verification.Publisher
            : string.Format(CultureInfo.CurrentCulture, Strings.Addins_PublisherUnverifiedFormat, verification.Publisher);
    }
}
