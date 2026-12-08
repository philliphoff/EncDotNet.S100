namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>Why a connection failed, for a host that explains it in its own words.</summary>
public enum AisConnectionFailure
{
    /// <summary>It didn't fail, or nothing more is known than <see cref="AisConnectionStatus.Error"/>.</summary>
    Unknown,

    /// <summary>The address's host name doesn't exist, or can't be looked up.</summary>
    HostNotFound,

    /// <summary>Nothing answers at the address.</summary>
    Unreachable,

    /// <summary>The other side didn't answer in time.</summary>
    TimedOut,

    /// <summary>The other side's certificate isn't trusted by this computer, or is for another address.</summary>
    UntrustedCertificate,

    /// <summary>An encrypted connection couldn't be made for another reason, such as a server that doesn't use https.</summary>
    SecureConnection,

    /// <summary>Something answered, but it doesn't offer the expected service.</summary>
    NotOffered,
}
