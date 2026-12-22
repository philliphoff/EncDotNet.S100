using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>
/// Provides OS-appropriate privacy and settings guidance when device location
/// permission is denied or OS location services are unavailable.
/// </summary>
internal static class DeviceLocationGuidance
{
    /// <summary>Returns guidance text for the current operating system, or <see langword="null"/> when none applies.</summary>
    public static string? ForCurrentPlatform(PlatformLocationStatus status) =>
        ForPlatform(status, OperatingSystem.IsMacOS(), OperatingSystem.IsWindows(), OperatingSystem.IsLinux());

    /// <summary>Returns guidance text for the specified platform flags.</summary>
    internal static string? ForPlatform(PlatformLocationStatus status, bool isMacOs, bool isWindows, bool isLinux) =>
        status switch
        {
            PlatformLocationStatus.PermissionDenied when isMacOs => Strings.PositionInput_DeviceLocation_PermissionDenied_MacOS,
            PlatformLocationStatus.PermissionDenied when isWindows => Strings.PositionInput_DeviceLocation_PermissionDenied_Windows,
            PlatformLocationStatus.PermissionDenied when isLinux => Strings.PositionInput_DeviceLocation_PermissionDenied_Linux,
            PlatformLocationStatus.PermissionDenied => Strings.PositionInput_DeviceLocation_PermissionDenied_Generic,
            PlatformLocationStatus.Unavailable when isMacOs => Strings.PositionInput_DeviceLocation_Unavailable_MacOS,
            PlatformLocationStatus.Unavailable when isWindows => Strings.PositionInput_DeviceLocation_Unavailable_Windows,
            PlatformLocationStatus.Unavailable when isLinux => Strings.PositionInput_DeviceLocation_Unavailable_Linux,
            PlatformLocationStatus.Unavailable => Strings.PositionInput_DeviceLocationUnavailable,
            _ => null,
        };
}
