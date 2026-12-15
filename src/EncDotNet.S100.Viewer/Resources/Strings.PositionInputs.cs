namespace EncDotNet.S100.Viewer.Resources;

/// <summary>Strings for own-ship position inputs (NMEA 0183, gpsd, remote gRPC, local add-ins, and device location).</summary>
internal static partial class Strings
{
    public static string Settings_PositionInputs_Section => Get(nameof(Settings_PositionInputs_Section));
    public static string Settings_PositionInputs_Help => Get(nameof(Settings_PositionInputs_Help));
    public static string PositionInput_DefaultNmeaName => Get(nameof(PositionInput_DefaultNmeaName));
    public static string PositionInput_DefaultDeviceLocationName => Get(nameof(PositionInput_DefaultDeviceLocationName));
    public static string PositionInput_AddressMissing => Get(nameof(PositionInput_AddressMissing));
    public static string PositionInput_GpsdAddressInvalid => Get(nameof(PositionInput_GpsdAddressInvalid));
    public static string PositionInput_DeviceLocationUnavailable => Get(nameof(PositionInput_DeviceLocationUnavailable));
    public static string PositionInput_DeviceLocation_PermissionDenied_MacOS => Get(nameof(PositionInput_DeviceLocation_PermissionDenied_MacOS));
    public static string PositionInput_DeviceLocation_PermissionDenied_Windows => Get(nameof(PositionInput_DeviceLocation_PermissionDenied_Windows));
    public static string PositionInput_DeviceLocation_PermissionDenied_Linux => Get(nameof(PositionInput_DeviceLocation_PermissionDenied_Linux));
    public static string PositionInput_DeviceLocation_PermissionDenied_Generic => Get(nameof(PositionInput_DeviceLocation_PermissionDenied_Generic));
    public static string PositionInput_DeviceLocation_Unavailable_MacOS => Get(nameof(PositionInput_DeviceLocation_Unavailable_MacOS));
    public static string PositionInput_DeviceLocation_Unavailable_Windows => Get(nameof(PositionInput_DeviceLocation_Unavailable_Windows));
    public static string PositionInput_DeviceLocation_Unavailable_Linux => Get(nameof(PositionInput_DeviceLocation_Unavailable_Linux));
    public static string PositionInputs_EmptyTitle => Get(nameof(PositionInputs_EmptyTitle));
    public static string PositionInputs_EmptyText => Get(nameof(PositionInputs_EmptyText));
    public static string PositionInputs_AddNmea => Get(nameof(PositionInputs_AddNmea));
    public static string PositionInputs_AddGpsd => Get(nameof(PositionInputs_AddGpsd));
    public static string PositionInputs_AddDeviceLocation => Get(nameof(PositionInputs_AddDeviceLocation));
    public static string PositionInputs_AddRemote => Get(nameof(PositionInputs_AddRemote));
    public static string PositionInputs_FindAddins => Get(nameof(PositionInputs_FindAddins));
    public static string PositionInputs_Retry => Get(nameof(PositionInputs_Retry));
    public static string PositionInputs_NameLabel => Get(nameof(PositionInputs_NameLabel));
    public static string PositionInputs_NameWatermark => Get(nameof(PositionInputs_NameWatermark));
    public static string PositionInputs_AddressLabel => Get(nameof(PositionInputs_AddressLabel));
    public static string PositionInputs_NmeaWatermark => Get(nameof(PositionInputs_NmeaWatermark));
    public static string PositionInputs_GpsdWatermark => Get(nameof(PositionInputs_GpsdWatermark));
    public static string PositionInputs_RemoteWatermark => Get(nameof(PositionInputs_RemoteWatermark));
    public static string PositionInputs_TestEndpoint => Get(nameof(PositionInputs_TestEndpoint));
    public static string PositionInputs_Save => Get(nameof(PositionInputs_Save));
    public static string PositionInputs_Cancel => Get(nameof(PositionInputs_Cancel));
    public static string PositionInputs_ProbeTesting => Get(nameof(PositionInputs_ProbeTesting));
    public static string PositionInputs_ProbeSuccessFormat => Get(nameof(PositionInputs_ProbeSuccessFormat));
    public static string PositionInputs_NoNewAddinsFormat => Get(nameof(PositionInputs_NoNewAddinsFormat));
    public static string PositionInputs_ActiveBadge => Get(nameof(PositionInputs_ActiveBadge));
    public static string PositionInputs_State_Off => Get(nameof(PositionInputs_State_Off));
    public static string PositionInputs_State_Inactive => Get(nameof(PositionInputs_State_Inactive));
    public static string PositionInputs_State_Standby => Get(nameof(PositionInputs_State_Standby));
    public static string PositionInputs_State_Connecting => Get(nameof(PositionInputs_State_Connecting));
    public static string PositionInputs_State_AcquiringFix => Get(nameof(PositionInputs_State_AcquiringFix));
    public static string PositionInputs_State_Receiving => Get(nameof(PositionInputs_State_Receiving));
    public static string PositionInputs_State_NoFix => Get(nameof(PositionInputs_State_NoFix));
    public static string PositionInputs_State_PermissionDenied => Get(nameof(PositionInputs_State_PermissionDenied));
    public static string PositionInputs_State_Unavailable => Get(nameof(PositionInputs_State_Unavailable));
    public static string PositionInputs_State_Retrying => Get(nameof(PositionInputs_State_Retrying));
    public static string PositionInputs_State_Restarting => Get(nameof(PositionInputs_State_Restarting));
    public static string PositionInputs_State_Stopped => Get(nameof(PositionInputs_State_Stopped));
    public static string PositionInputs_State_KeyNeeded => Get(nameof(PositionInputs_State_KeyNeeded));
    public static string PositionInputs_State_NeedsSettings => Get(nameof(PositionInputs_State_NeedsSettings));
    public static string PositionInputs_State_NeedsHttps => Get(nameof(PositionInputs_State_NeedsHttps));
}
