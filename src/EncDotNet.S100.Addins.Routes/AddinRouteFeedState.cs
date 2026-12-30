namespace EncDotNet.S100.Addins.Routes;

/// <summary>What an <see cref="AddinRouteFeed"/> is doing.</summary>
public enum AddinRouteFeedState
{
    /// <summary>Not started, or stopped.</summary>
    Stopped,

    /// <summary>Starting the add-in or connecting to it.</summary>
    Connecting,

    /// <summary>Connected and receiving or applying a route sync.</summary>
    Syncing,

    /// <summary>Connected and synchronised with the route provider.</summary>
    Synced,

    /// <summary>
    /// The add-in reported an error, or the connection failed and the feed
    /// will try again; <see cref="AddinRouteFeed.Error"/> says why.
    /// </summary>
    Waiting,
}
