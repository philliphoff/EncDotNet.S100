namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position;

/// <summary>User-facing status of one own-ship position input.</summary>
internal enum PositionInputState
{
    Off,

    /// <summary>On, but kept disconnected while an input set replaces the user's inputs.</summary>
    Held,

    Inactive,
    Standby,
    Connecting,
    AcquiringFix,
    Receiving,
    NoFix,
    PermissionDenied,
    Unavailable,
    Retrying,
    Restarting,
    Stopped,
    KeyNeeded,
    NeedsSettings,
    NeedsHttps,
    NeedsReview,
    Changed,
    Blocked,
}
