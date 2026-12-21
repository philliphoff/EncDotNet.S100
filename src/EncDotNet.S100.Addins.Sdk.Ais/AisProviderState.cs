namespace EncDotNet.S100.Addins.Sdk.Ais;

/// <summary>What an AIS provider is doing, as the host shows it.</summary>
public enum AisProviderState
{
    /// <summary>Connecting to its source.</summary>
    Connecting,

    /// <summary>Connected and sending targets, whether or not there are any.</summary>
    Streaming,

    /// <summary>Lost its source and trying again.</summary>
    Reconnecting,

    /// <summary>Its source refused the credentials. The host asks the user to check them.</summary>
    AuthenticationFailed,

    /// <summary>Its source is limiting how often it can ask.</summary>
    RateLimited,

    /// <summary>Something else is wrong; the message says what.</summary>
    Error,
}
