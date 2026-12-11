using EncDotNet.S100.Tracking;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>What the user has done about a close approach alert.</summary>
internal enum TrafficAlertResponse
{
    /// <summary>Nothing yet.</summary>
    New,

    /// <summary>Acknowledged: quiet until it clears, or until the predicted distance halves.</summary>
    Acknowledged,

    /// <summary>Muted until <see cref="TrafficAlert.MutedUntil"/>.</summary>
    Muted,
}

/// <summary>One vessel's close approach alert.</summary>
internal sealed record TrafficAlert
{
    /// <summary>The vessel.</summary>
    public required uint Mmsi { get; init; }

    /// <summary>The vessel's name, or its MMSI when it hasn't sent one.</summary>
    public required string Name { get; init; }

    /// <summary>The latest prediction; the last one before the signal was lost when <see cref="IsSignalLost"/>.</summary>
    public required EncounterAssessment Assessment { get; init; }

    /// <summary>When the alert started.</summary>
    public required DateTimeOffset Since { get; init; }

    /// <summary>What the user has done about it.</summary>
    public required TrafficAlertResponse Response { get; init; }

    /// <summary>When the mute ends, if it's muted.</summary>
    public DateTimeOffset? MutedUntil { get; init; }

    /// <summary>Whether it's new again because the predicted distance halved after it was acknowledged.</summary>
    public bool IsCloserThanAcknowledged { get; init; }

    /// <summary>Whether the vessel stopped reporting during the alert, so nothing says it's clear.</summary>
    public bool IsSignalLost { get; init; }
}

/// <summary>Whether close approaches are being watched for and, if not, the first reason why.</summary>
internal enum TrafficWatchState
{
    /// <summary>AIS targets aren't added, so there's nothing to show.</summary>
    NotAvailable,

    /// <summary>Watching.</summary>
    Watching,

    /// <summary>The user turned the alerts off.</summary>
    AlertsOff,

    /// <summary>Own ship is off.</summary>
    OwnShipOff,

    /// <summary>No AIS input is receiving.</summary>
    NoInputReceiving,

    /// <summary>The inputs aren't asked for the water around own ship.</summary>
    OwnShipOutsideArea,
}

/// <summary>
/// Owns every close approach alert. The toast, the TRAFFIC cell, the rail
/// badge, the Vessels panel and the map show this list and nothing of their
/// own. Responses don't survive a restart.
/// </summary>
internal interface ITrafficAlertService
{
    /// <summary>The alerts, soonest closest approach first. Acknowledged and muted ones are included.</summary>
    IReadOnlyList<TrafficAlert> Alerts { get; }

    /// <summary>Whether close approaches are being watched for.</summary>
    TrafficWatchState WatchState { get; }

    /// <summary>
    /// Raised after either changes or a mute starts or ends, on the UI thread.
    /// Also once a second while a vessel's signal is lost, as the time to its
    /// last prediction runs on.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>Acknowledges a vessel's alert, if it has one.</summary>
    /// <param name="mmsi">The vessel.</param>
    void Acknowledge(uint mmsi);

    /// <summary>Acknowledges every new alert.</summary>
    void AcknowledgeAll();

    /// <summary>Mutes a vessel, whether or not it has an alert.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="duration">How long for.</param>
    void Mute(uint mmsi, TimeSpan duration);

    /// <summary>Ends a vessel's mute.</summary>
    /// <param name="mmsi">The vessel.</param>
    void Unmute(uint mmsi);

    /// <summary>When a vessel's mute ends, or <see langword="null"/> when it isn't muted.</summary>
    /// <param name="mmsi">The vessel.</param>
    DateTimeOffset? MutedUntil(uint mmsi);
}
