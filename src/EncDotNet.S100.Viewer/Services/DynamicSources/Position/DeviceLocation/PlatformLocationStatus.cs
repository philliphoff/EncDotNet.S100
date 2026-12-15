namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>Lifecycle and authorization status reported by an <see cref="IPlatformLocationBackend"/>.</summary>
internal enum PlatformLocationStatus
{
    /// <summary>Location session is active and waiting for the OS to deliver a fix.</summary>
    Acquiring,

    /// <summary>Location hardware/service is active and ready to report readings.</summary>
    Ready,

    /// <summary>The user or system policy denied location access to this application.</summary>
    PermissionDenied,

    /// <summary>Location services are disabled, unsupported, or not installed on this machine.</summary>
    Unavailable,

    /// <summary>A transient or provider-specific error occurred while acquiring location.</summary>
    Error,
}
