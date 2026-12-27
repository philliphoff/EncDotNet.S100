using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;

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

/// <summary>What's wrong with a vessel at anchor.</summary>
internal enum AnchorAlertKind
{
    /// <summary>It's dragging its anchor.</summary>
    Dragging,

    /// <summary>It's anchored in a fairway or a traffic separation scheme.</summary>
    InFairway,
}

/// <summary>
/// What an alert is about: one vessel close to own ship, two vessels close
/// to each other in a watch area, a vessel at anchor in one, or a chart
/// compliance violation. Acknowledging and muting go by it.
/// </summary>
internal readonly record struct TrafficAlertSubject
{
    private TrafficAlertSubject(
        uint? mmsi,
        TargetPair? pair,
        (TargetId Vessel, AnchorAlertKind Kind)? anchor,
        ComplianceViolationKey? compliance) =>
        (Mmsi, Pair, Anchor, Compliance) = (mmsi, pair, anchor, compliance);

    /// <summary>The vessel close to own ship, or <see langword="null"/> for another alert.</summary>
    public uint? Mmsi { get; }

    /// <summary>The two vessels close to each other, or <see langword="null"/> for another alert.</summary>
    public TargetPair? Pair { get; }

    /// <summary>The vessel at anchor and what's wrong, or <see langword="null"/> for another alert.</summary>
    public (TargetId Vessel, AnchorAlertKind Kind)? Anchor { get; }

    /// <summary>The chart compliance violation key, or <see langword="null"/> for another alert.</summary>
    public ComplianceViolationKey? Compliance { get; }

    /// <summary>A vessel close to own ship.</summary>
    /// <param name="mmsi">The vessel.</param>
    public static implicit operator TrafficAlertSubject(uint mmsi) => new(mmsi, null, null, null);

    /// <summary>Two vessels close to each other.</summary>
    /// <param name="pair">The vessels.</param>
    public static implicit operator TrafficAlertSubject(TargetPair pair) => new(null, pair, null, null);

    /// <summary>A vessel at anchor.</summary>
    /// <param name="vessel">The vessel.</param>
    /// <param name="kind">What's wrong.</param>
    public static TrafficAlertSubject AtAnchor(TargetId vessel, AnchorAlertKind kind) => new(null, null, (vessel, kind), null);

    /// <summary>A chart compliance violation.</summary>
    /// <param name="key">The deterministic violation key.</param>
    public static TrafficAlertSubject ForCompliance(ComplianceViolationKey key) => new(null, null, null, key);

    /// <summary>The AIS targets it's about.</summary>
    public IEnumerable<TargetId> Targets =>
        Pair is { } pair ? [pair.First, pair.Second]
        : Mmsi is { } mmsi ? [TargetId.ForMmsi(mmsi)]
        : Anchor is { } anchor ? [anchor.Vessel]
        : Compliance is { } compliance ? [compliance.VesselId]
        : [];
}

/// <summary>One of the two vessels of a watch alert.</summary>
/// <param name="Id">The vessel.</param>
/// <param name="Name">Its name, or its MMSI when it hasn't sent one.</param>
internal sealed record WatchAlertVessel(TargetId Id, string Name);

/// <summary>What an alert between two vessels in a watch area has besides its prediction.</summary>
/// <param name="Encounter">The close approach, with its area and sector; the last one before a signal was lost.</param>
/// <param name="First">The vessel named first: the one in the operator's sectors, else by name.</param>
/// <param name="Second">The other vessel.</param>
/// <param name="IsMine">Whether the closest approach is in the operator's sectors, so it counts.</param>
internal sealed record WatchAlert(AreaEncounter Encounter, WatchAlertVessel First, WatchAlertVessel Second, bool IsMine);

/// <summary>A close approach alert: between own ship and a vessel, or between two vessels in a watch area.</summary>
internal sealed record TrafficAlert
{
    /// <summary>What it's about.</summary>
    public required TrafficAlertSubject Subject { get; init; }

    /// <summary>The vessel close to own ship, or <see langword="null"/> for a watch alert.</summary>
    public uint? Mmsi => Subject.Mmsi;

    /// <summary>The watch area's part, or <see langword="null"/> for an own-ship alert.</summary>
    public WatchAlert? Watch { get; init; }

    /// <summary>The vessel's name, or its MMSI when it hasn't sent one; both vessels' for a watch alert.</summary>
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

/// <summary>An alert about a vessel at anchor in a watch area.</summary>
internal sealed record AnchorAlert
{
    /// <summary>What it's about.</summary>
    public required TrafficAlertSubject Subject { get; init; }

    /// <summary>What's wrong.</summary>
    public required AnchorAlertKind Kind { get; init; }

    /// <summary>The vessel; as last heard when <see cref="IsSignalLost"/>.</summary>
    public required WatchAnchor Anchor { get; init; }

    /// <summary>The vessel's name, or its MMSI when it hasn't sent one.</summary>
    public required string Name { get; init; }

    /// <summary>When it started: for dragging, when the vessel left its swing circle.</summary>
    public required DateTimeOffset Since { get; init; }

    /// <summary>What the user has done about it. Never muted.</summary>
    public required TrafficAlertResponse Response { get; init; }

    /// <summary>Whether the vessel stopped reporting during the alert, so nothing says it's clear.</summary>
    public bool IsSignalLost { get; init; }
}

/// <summary>An alert about a chart-driven compliance violation (#2220).</summary>
internal sealed record ComplianceAlert
{
    /// <summary>What it's about.</summary>
    public required TrafficAlertSubject Subject { get; init; }

    /// <summary>The underlying violation; as last heard when <see cref="IsSignalLost"/>.</summary>
    public required ComplianceViolation Violation { get; init; }

    /// <summary>The vessel's name, or its MMSI when it hasn't sent one.</summary>
    public required string Name { get; init; }

    /// <summary>When the violation was raised.</summary>
    public required DateTimeOffset Since { get; init; }

    /// <summary>What the user has done about it.</summary>
    public required TrafficAlertResponse Response { get; init; }

    /// <summary>When the mute ends, if it's muted.</summary>
    public DateTimeOffset? MutedUntil { get; init; }

    /// <summary>Whether the vessel stopped reporting during the violation, so nothing says it cleared.</summary>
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

/// <summary>Whether the watch areas are being watched.</summary>
internal enum AreaWatchState
{
    /// <summary>There are no watch areas, or AIS targets aren't added.</summary>
    None,

    /// <summary>Watching.</summary>
    Watching,

    /// <summary>No AIS input is receiving.</summary>
    NoInputReceiving,
}

/// <summary>
/// Owns every close approach alert, of own ship and of the watch areas, and the alerts about vessels at anchor. The toast, the TRAFFIC cell, the rail
/// badges, the Vessels and Watch panels and the map show this list and nothing of their
/// own. Responses don't survive a restart.
/// </summary>
internal interface ITrafficAlertService
{
    /// <summary>
    /// The alerts of own ship and of the operator's sectors, soonest closest
    /// approach first. Acknowledged and muted ones are included.
    /// </summary>
    IReadOnlyList<TrafficAlert> Alerts { get; }

    /// <summary>The watch alerts in other operators' sectors, soonest first. They're never counted or announced.</summary>
    IReadOnlyList<TrafficAlert> OtherSectorAlerts { get; }

    /// <summary>
    /// The alerts about vessels at anchor in the operator's sectors, dragging
    /// ones first, then the oldest. One vessel has one: that it's dragging
    /// comes before where it is.
    /// </summary>
    IReadOnlyList<AnchorAlert> AnchorAlerts { get; }

    /// <summary>Those in other operators' sectors. They're never counted or announced.</summary>
    IReadOnlyList<AnchorAlert> OtherSectorAnchorAlerts { get; }

    /// <summary>Active chart-driven compliance violation alerts, most severe first.</summary>
    IReadOnlyList<ComplianceAlert> ComplianceAlerts { get; }

    /// <summary>Whether close approaches to own ship are being watched for.</summary>
    TrafficWatchState WatchState { get; }

    /// <summary>Whether the watch areas are being watched. Doesn't depend on own ship or its alerts setting.</summary>
    AreaWatchState AreaWatch { get; }

    /// <summary>
    /// Raised after any of these changes or a mute starts or ends, on the UI thread.
    /// Also once a second while a vessel's signal is lost or an anchor alert
    /// stands, as their times run on.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>
    /// Acknowledges an alert, if there is one. Acknowledging that a vessel
    /// drags also acknowledges that it's in a fairway.
    /// </summary>
    /// <param name="subject">What it's about.</param>
    void Acknowledge(TrafficAlertSubject subject);

    /// <summary>Acknowledges every new alert in <see cref="Alerts"/> and <see cref="AnchorAlerts"/>.</summary>
    void AcknowledgeAll();

    /// <summary>Mutes a vessel or a pair, whether or not it has an alert. Muting a vessel doesn't mute its pairs, and anchor alerts can't be muted.</summary>
    /// <param name="subject">The vessel or pair.</param>
    /// <param name="duration">How long for.</param>
    void Mute(TrafficAlertSubject subject, TimeSpan duration);

    /// <summary>Ends a mute.</summary>
    /// <param name="subject">The vessel or pair.</param>
    void Unmute(TrafficAlertSubject subject);

    /// <summary>When a mute ends, or <see langword="null"/> when it isn't muted.</summary>
    /// <param name="subject">The vessel or pair.</param>
    DateTimeOffset? MutedUntil(TrafficAlertSubject subject);
}
