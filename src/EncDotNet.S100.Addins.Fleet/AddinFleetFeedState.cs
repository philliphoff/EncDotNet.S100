namespace EncDotNet.S100.Addins.Fleet;

/// <summary>What an <see cref="AddinFleetFeed"/> is doing.</summary>
public enum AddinFleetFeedState
{
    /// <summary>Not started, or stopped.</summary>
    Stopped,

    /// <summary>Starting the add-in or connecting to it.</summary>
    Connecting,

    /// <summary>Connected and receiving or applying a fleet sync.</summary>
    Syncing,

    /// <summary>Connected and synchronised with the fleet provider.</summary>
    Synced,

    /// <summary>
    /// The add-in reported an error, or the connection failed and the feed
    /// will try again; <see cref="AddinFleetFeed.Error"/> says why.
    /// </summary>
    Waiting,
}
