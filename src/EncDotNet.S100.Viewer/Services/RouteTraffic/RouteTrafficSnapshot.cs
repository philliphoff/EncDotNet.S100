using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;

namespace EncDotNet.S100.Viewer.Services.RouteTraffic;

/// <summary>Whether traffic along the active route can be predicted, and if not why.</summary>
internal enum RouteTrafficState
{
    /// <summary>There is no route with a leg, or AIS targets aren't added.</summary>
    None,

    /// <summary>Own ship isn't shown.</summary>
    OwnShipOff,

    /// <summary>No AIS input received a message in the last minute.</summary>
    NotReceiving,

    /// <summary>Own ship isn't moving.</summary>
    NotUnderWay,

    /// <summary>Own ship is moving, but not along this route.</summary>
    NotOnRoute,

    /// <summary>The vessels are predicted.</summary>
    Live,
}

/// <summary>The traffic predicted along the active route at one moment.</summary>
internal sealed record RouteTrafficSnapshot
{
    /// <summary>No route, or no AIS targets.</summary>
    public static RouteTrafficSnapshot Empty { get; } = new();

    /// <summary>Whether the rest applies.</summary>
    public RouteTrafficState State { get; init; }

    /// <summary>When it was evaluated.</summary>
    public DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Whether own ship's position is simulated.</summary>
    public bool IsOwnShipSimulated { get; init; }

    /// <summary>The route's planned departure, if it has one.</summary>
    public DateTimeOffset? Departure { get; init; }

    /// <summary>When an AIS input last received a message, if one has.</summary>
    public DateTimeOffset? LastReceivedAt { get; init; }

    /// <summary>The leg own ship is on, from 0, while <see cref="RouteTrafficState.Live"/>.</summary>
    public int LegIndex { get; init; }

    /// <summary>Own ship's speed, which the prediction assumes all along the route.</summary>
    public Speed Speed { get; init; }

    /// <summary>How far along the route the prediction reaches.</summary>
    public Length DistanceChecked { get; init; }

    /// <summary>How many vessels could come close within that distance.</summary>
    public int VesselsChecked { get; init; }

    /// <summary>The distance a vessel is listed within.</summary>
    public Length Limit { get; init; }

    /// <summary>The vessels predicted to pass within <see cref="Limit"/>, soonest first.</summary>
    public IReadOnlyList<RouteTrafficVessel> Vessels { get; init; } = [];

    /// <summary>
    /// The fleet vessel the prediction is made from instead of own ship, when
    /// it's selected and the active route is its route (#2151); otherwise
    /// <see langword="null"/>.
    /// </summary>
    public string? SubjectName { get; init; }
}

/// <summary>A vessel predicted to pass close to own ship on its route.</summary>
internal sealed record RouteTrafficVessel
{
    /// <summary>The vessel.</summary>
    public required uint Mmsi { get; init; }

    /// <summary>Its name, if known.</summary>
    public string? Name { get; init; }

    /// <summary>Its type, for its colour.</summary>
    public AisShipTypeClass ShipTypeClass { get; init; }

    /// <summary>Whether it's at anchor, moored or stopped.</summary>
    public bool IsStationary { get; init; }

    /// <summary>Where it is now.</summary>
    public required GeoPosition Position { get; init; }

    /// <summary>The closest approach.</summary>
    public required RouteEncounterAssessment Approach { get; init; }
}
