namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>Categorized transport or endpoint failure reported on <see cref="PositionConnectionStatus"/>.</summary>
public enum PositionConnectionFailure
{
    /// <summary>No categorized failure, or not yet classified.</summary>
    Unknown = 0,

    /// <summary>The hostname could not be resolved.</summary>
    HostNotFound = 1,

    /// <summary>The endpoint refused the connection or could not be reached.</summary>
    Unreachable = 2,

    /// <summary>Connecting or probing timed out.</summary>
    TimedOut = 3,

    /// <summary>TLS handshake or secure transport failed.</summary>
    SecureConnection = 4,

    /// <summary>The server's TLS certificate was not trusted.</summary>
    UntrustedCertificate = 5,

    /// <summary>The endpoint does not offer the position provider capability.</summary>
    NotOffered = 6,

    /// <summary>Operating system location permission was denied.</summary>
    PermissionDenied = 7,

    /// <summary>Location hardware or OS service is unavailable.</summary>
    Unavailable = 8,
}
