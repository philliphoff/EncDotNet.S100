using System.Collections.ObjectModel;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Tracking.Voyage;

namespace EncDotNet.S100.Addins.Fleet;

/// <summary>
/// A planned voyage route assignment supplied by a <c>fleet.provider.v1</c>
/// service for a managed vessel.
/// </summary>
public sealed class AddinFleetVoyage
{
    private readonly IReadOnlyList<AddinFleetWaypoint> _waypoints;

    /// <summary>Creates an immutable voyage assignment received from a fleet add-in.</summary>
    /// <param name="vesselKey">Durable vessel key identifying the assigned vessel.</param>
    /// <param name="routeId">Stable identifier for the route or voyage.</param>
    /// <param name="routeName">Optional human-readable route name.</param>
    /// <param name="waypoints">Ordered planned waypoints; may be empty when only raw RTZ or S-421 data is supplied.</param>
    /// <param name="rtzXml">Optional raw IEC 61174 RTZ XML route document.</param>
    /// <param name="s421Payload">Optional raw IHO S-421 route plan payload.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="vesselKey"/> is empty or <paramref name="routeId"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="waypoints"/> is <see langword="null"/>.</exception>
    public AddinFleetVoyage(
        VesselKey vesselKey,
        string routeId,
        string? routeName = null,
        IReadOnlyList<AddinFleetWaypoint>? waypoints = null,
        string? rtzXml = null,
        ReadOnlyMemory<byte> s421Payload = default)
    {
        if (string.IsNullOrEmpty(vesselKey.Value))
        {
            throw new ArgumentException("Vessel key must not be empty.", nameof(vesselKey));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(routeId);
        VesselKey = vesselKey;
        RouteId = routeId;
        RouteName = routeName;
        _waypoints = waypoints is null || waypoints.Count == 0
            ? ReadOnlyCollection<AddinFleetWaypoint>.Empty
            : Array.AsReadOnly([.. waypoints]);
        RtzXml = rtzXml;
        S421Payload = s421Payload.IsEmpty ? ReadOnlyMemory<byte>.Empty : s421Payload.ToArray();
    }

    /// <summary>Durable key of the vessel assigned to this voyage.</summary>
    public VesselKey VesselKey { get; }

    /// <summary>Stable identifier for the route or voyage.</summary>
    public string RouteId { get; }

    /// <summary>Optional human-readable route name.</summary>
    public string? RouteName { get; }

    /// <summary>Ordered planned waypoints for the voyage.</summary>
    public IReadOnlyList<AddinFleetWaypoint> Waypoints => _waypoints;

    /// <summary>Optional raw IEC 61174 RTZ XML route document.</summary>
    public string? RtzXml { get; }

    /// <summary>Optional raw IHO S-421 route plan payload.</summary>
    public ReadOnlyMemory<byte> S421Payload { get; }

    /// <summary>
    /// Converts structured <see cref="Waypoints"/> into a
    /// <see cref="VoyageAssignment"/> for <see cref="VoyageMonitor"/>, or
    /// returns <see langword="null"/> when fewer than two waypoints are present.
    /// </summary>
    /// <param name="boundTargetId">Optional explicit AIS <see cref="TargetId"/> for the vessel.</param>
    /// <param name="thresholds">Optional monitoring thresholds.</param>
    /// <returns>The constructed <see cref="VoyageAssignment"/>, or <see langword="null"/>.</returns>
    public VoyageAssignment? TryToVoyageAssignment(TargetId? boundTargetId = null, VoyageThresholds? thresholds = null)
    {
        if (_waypoints.Count < 2)
        {
            return null;
        }

        var legs = new VoyageLeg[_waypoints.Count - 1];
        for (var i = 0; i < legs.Length; i++)
        {
            var start = _waypoints[i];
            var end = _waypoints[i + 1];
            var routeLeg = new EncounterRouteLeg
            {
                Start = start.Position,
                End = end.Position,
                PortLimit = end.PortCrossTrackLimit,
                StarboardLimit = end.StarboardCrossTrackLimit,
            };
            legs[i] = new VoyageLeg(routeLeg, end.PlannedSpeed, end.PlannedEta, end.Name);
        }

        return new VoyageAssignment(
            VesselKey,
            RouteId,
            legs,
            routeName: RouteName,
            boundTargetId: boundTargetId,
            departure: _waypoints[0].PlannedEta,
            thresholds: thresholds);
    }
}
