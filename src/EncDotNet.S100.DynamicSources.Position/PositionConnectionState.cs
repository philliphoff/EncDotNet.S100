namespace EncDotNet.S100.DynamicSources.Position;

/// <summary>What an <see cref="IPositionSubscription"/>'s connection or receiver is doing.</summary>
public enum PositionConnectionState
{
    /// <summary>Not subscribed yet (or dormant in <see cref="PositionStandbyMode.WakeOnFailover"/>).</summary>
    NotStarted = 0,

    /// <summary>Opening the transport, process, or OS location session.</summary>
    Connecting = 1,

    /// <summary>Connected to the receiver or OS service and waiting for the first valid fix.</summary>
    AcquiringFix = 2,

    /// <summary>Connected and receiving valid fixes.</summary>
    Connected = 3,

    /// <summary>Connected to the receiver, which explicitly reports no valid fix.</summary>
    NoFix = 4,

    /// <summary>Operating system location permission was denied or restricted.</summary>
    PermissionDenied = 5,

    /// <summary>Location hardware or service is unavailable on this device.</summary>
    Unavailable = 6,

    /// <summary>Connection failed or dropped; waiting to retry.</summary>
    WaitingToRetry = 7,

    /// <summary>The out-of-process add-in behind this provider exited and is restarting.</summary>
    Restarting = 8,

    /// <summary>Ended or given up.</summary>
    Stopped = 9,
}
