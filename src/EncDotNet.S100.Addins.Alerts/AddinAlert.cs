using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Addins.Alerts;

/// <summary>
/// How urgent an alert is, after IMO's bridge alert management
/// (MSC.302(87)).
/// </summary>
public enum AddinAlertSeverity
{
    /// <summary>Needs action now.</summary>
    Alarm,

    /// <summary>Needs attention.</summary>
    Warning,

    /// <summary>For awareness.</summary>
    Caution,
}

/// <summary>An alert an add-in has raised and not cleared.</summary>
/// <param name="Id">The add-in's id for it.</param>
/// <param name="Severity">How urgent it is.</param>
/// <param name="Title">What's wrong, in a few words.</param>
/// <param name="Text">More detail; empty when there's none.</param>
/// <param name="Position">Where it is, or <see langword="null"/> when it has no place.</param>
/// <param name="Time">When the add-in found it.</param>
public sealed record AddinAlert(
    string Id,
    AddinAlertSeverity Severity,
    string Title,
    string Text,
    GeoPosition? Position,
    DateTimeOffset Time)
{
    /// <summary>Whether the user has acknowledged it since it was raised or its severity went up.</summary>
    public bool IsAcknowledged { get; init; }
}

/// <summary>What an <see cref="AddinAlertFeed"/> is doing.</summary>
public enum AddinAlertFeedState
{
    /// <summary>Not started, or stopped.</summary>
    Stopped,

    /// <summary>Starting the add-in or connecting to it.</summary>
    Connecting,

    /// <summary>Connected, and the add-in is watching.</summary>
    Watching,

    /// <summary>
    /// The add-in reported that it can't watch, or the connection failed and
    /// the feed will try again; <see cref="AddinAlertFeed.Error"/> says why.
    /// </summary>
    Waiting,
}
