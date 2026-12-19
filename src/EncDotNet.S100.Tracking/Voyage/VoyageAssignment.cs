using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Voyage;

/// <summary>
/// Immutable assignment binding a vessel (by durable <see cref="Fleet.VesselKey"/>)
/// to an ordered planned route and schedule for monitoring by <see cref="VoyageMonitor"/>.
/// </summary>
public sealed class VoyageAssignment
{
    private readonly VoyageLeg[] _legs;
    private readonly EncounterRouteLeg[] _encounterLegs;

    /// <summary>Creates a voyage assignment for a vessel.</summary>
    /// <param name="vesselKey">Durable vessel key identifying the monitored vessel.</param>
    /// <param name="voyageId">Non-empty identifier for this voyage.</param>
    /// <param name="legs">Ordered, non-empty sequence of planned voyage legs.</param>
    /// <param name="routeName">Optional human-readable route name.</param>
    /// <param name="boundTargetId">
    /// Optional explicit <see cref="TargetId"/> in <see cref="TargetTracker"/>; when
    /// <see langword="null"/>, <see cref="VoyageMonitor"/> falls back to
    /// <see cref="TargetId.ForMmsi"/> if <paramref name="vesselKey"/> carries an MMSI.
    /// </param>
    /// <param name="departure">Optional planned UTC departure time at the start of leg 0.</param>
    /// <param name="plannedArrival">
    /// Optional planned UTC arrival time at the final waypoint. When <see langword="null"/>,
    /// derived from the final leg's <see cref="VoyageLeg.PlannedArrival"/> or from
    /// <paramref name="departure"/> (or the last anchored leg arrival) plus remaining leg
    /// lengths and planned speeds.
    /// </param>
    /// <param name="thresholds">Optional monitoring thresholds; defaults to <see cref="VoyageThresholds.Default"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="legs"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="vesselKey"/> is default/empty, <paramref name="voyageId"/> is
    /// null or whitespace, or <paramref name="legs"/> is empty or contains a <see langword="null"/> element.
    /// </exception>
    public VoyageAssignment(
        VesselKey vesselKey,
        string voyageId,
        IReadOnlyList<VoyageLeg> legs,
        string? routeName = null,
        TargetId? boundTargetId = null,
        DateTimeOffset? departure = null,
        DateTimeOffset? plannedArrival = null,
        VoyageThresholds? thresholds = null)
    {
        if (string.IsNullOrEmpty(vesselKey.Value))
        {
            throw new ArgumentException("Vessel key must not be empty.", nameof(vesselKey));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(voyageId);
        ArgumentNullException.ThrowIfNull(legs);

        if (legs.Count == 0)
        {
            throw new ArgumentException("A voyage assignment must contain at least one leg.", nameof(legs));
        }

        _legs = new VoyageLeg[legs.Count];
        _encounterLegs = new EncounterRouteLeg[legs.Count];
        var totalMetres = 0.0;

        for (var i = 0; i < legs.Count; i++)
        {
            var leg = legs[i] ?? throw new ArgumentException("Voyage legs must not contain null entries.", nameof(legs));
            _legs[i] = leg;
            _encounterLegs[i] = leg.Leg;
            totalMetres += leg.LengthMetres;
        }

        VesselKey = vesselKey;
        VoyageId = voyageId;
        RouteName = routeName;
        BoundTargetId = boundTargetId;
        Departure = departure;
        PlannedArrival = plannedArrival ?? ComputePlannedArrival(_legs, departure);
        Thresholds = thresholds ?? VoyageThresholds.Default;
        TotalDistanceMetres = totalMetres;
    }

    /// <summary>Durable key of the vessel assigned to this voyage.</summary>
    public VesselKey VesselKey { get; }

    /// <summary>Identifier of this voyage.</summary>
    public string VoyageId { get; }

    /// <summary>Optional human-readable name of the planned route.</summary>
    public string? RouteName { get; }

    /// <summary>Optional explicit <see cref="TargetId"/> bound to this voyage in a <see cref="TargetTracker"/>.</summary>
    public TargetId? BoundTargetId { get; }

    /// <summary>Ordered, non-empty list of planned voyage legs.</summary>
    public IReadOnlyList<VoyageLeg> Legs => _legs;

    /// <summary>Optional planned UTC departure time at the start of the voyage.</summary>
    public DateTimeOffset? Departure { get; }

    /// <summary>
    /// Planned UTC arrival time at the final waypoint, either supplied explicitly
    /// or derived from leg schedules and planned speeds.
    /// </summary>
    public DateTimeOffset? PlannedArrival { get; }

    /// <summary>Thresholds governing adherence evaluation for this voyage.</summary>
    public VoyageThresholds Thresholds { get; }

    /// <summary>Total planned distance across all legs of the voyage.</summary>
    public Length TotalDistance => Length.FromMetres(TotalDistanceMetres);

    internal IReadOnlyList<EncounterRouteLeg> EncounterLegs => _encounterLegs;

    internal double TotalDistanceMetres { get; }

    private static DateTimeOffset? ComputePlannedArrival(VoyageLeg[] legs, DateTimeOffset? departure)
    {
        if (legs[^1].PlannedArrival is { } finalArrival)
        {
            return finalArrival;
        }

        // Find the latest timestamp anchor (either an earlier leg's PlannedArrival or Departure).
        var anchorIndex = -1;
        DateTimeOffset? anchorTime = departure;

        for (var i = legs.Length - 2; i >= 0; i--)
        {
            if (legs[i].PlannedArrival is { } legArrival)
            {
                anchorIndex = i;
                anchorTime = legArrival;
                break;
            }
        }

        if (anchorTime is not { } startTime)
        {
            return null;
        }

        var totalSeconds = 0.0;
        for (var i = anchorIndex + 1; i < legs.Length; i++)
        {
            if (legs[i].PlannedSpeed is not { } speed || speed.TotalMetresPerSecond <= 0.0)
            {
                return null;
            }

            totalSeconds += legs[i].LengthMetres / speed.TotalMetresPerSecond;
        }

        if (!double.IsFinite(totalSeconds) || totalSeconds < 0.0)
        {
            return null;
        }

        var maxSeconds = (DateTimeOffset.MaxValue - startTime).TotalSeconds;
        if (totalSeconds > maxSeconds || totalSeconds > TimeSpan.MaxValue.TotalSeconds)
        {
            return null;
        }

        return startTime + TimeSpan.FromSeconds(totalSeconds);
    }
}
