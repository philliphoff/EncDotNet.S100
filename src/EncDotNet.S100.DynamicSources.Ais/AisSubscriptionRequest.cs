using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>
/// Filters supplied by a caller when opening a subscription to an
/// <see cref="IAisMessageSource"/>. All filters are optional;
/// <see langword="null"/> means "no filter on this axis".
/// </summary>
/// <remarks>
/// Drivers apply what they can upstream — aggregator services
/// (aisstream.io, AISHub, Spire) push the bounding box into their
/// subscribe call; antenna and recorded-log drivers apply the filter
/// client-side after decode. Either way the end-result delivered to
/// the caller is the same: only matching messages are raised.
/// </remarks>
public sealed record AisSubscriptionRequest
{
    private readonly IReadOnlyList<BoundingBox>? _areas;

    /// <summary>
    /// Spatial filter in EPSG:4326 (WGS-84): positions in any of these boxes
    /// are wanted, such as the area in view and the water around own ship.
    /// <see langword="null"/> is everywhere.
    /// </summary>
    /// <remarks>
    /// A box may be given across the antimeridian, with its west edge greater
    /// than its east edge or an edge beyond ±180°. It's split there, so a
    /// driver only sees boxes within ±180° whose west edge is the smaller one.
    /// </remarks>
    /// <exception cref="ArgumentException">The list is empty.</exception>
    public IReadOnlyList<BoundingBox>? Areas
    {
        get => _areas;
        init => _areas = value is null ? null : AisArea.Normalize(value);
    }

    /// <summary>Whether <see cref="Areas"/> wants a position.</summary>
    /// <param name="latitude">The latitude in degrees.</param>
    /// <param name="longitude">The longitude in degrees, within ±180°.</param>
    public bool Covers(double latitude, double longitude)
    {
        if (_areas is null)
        {
            return true;
        }

        foreach (var area in _areas)
        {
            if (latitude >= area.SouthLatitude && latitude <= area.NorthLatitude
                && longitude >= area.WestLongitude && longitude <= area.EastLongitude)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Optional MMSI allow-list. When <see langword="null"/> or
    /// empty, all vessels are accepted.
    /// </summary>
    public IReadOnlyCollection<uint>? Mmsis { get; init; }

    /// <summary>
    /// Optional ship-type-class allow-list. When
    /// <see langword="null"/> or empty, all classes are accepted.
    /// Filtering by class requires the driver to have already seen
    /// a matching <see cref="AisStaticVoyageData"/> for the vessel.
    /// </summary>
    public IReadOnlyCollection<AisShipTypeClass>? ShipTypes { get; init; }

    /// <summary>
    /// Which message families to receive. Defaults to both. Useful
    /// for callers that only want positions (no static / voyage
    /// merge step) or only static data (catalogue building).
    /// </summary>
    public AisMessageKinds Include { get; init; }
        = AisMessageKinds.PositionReports | AisMessageKinds.StaticVoyageData;
}

/// <summary>
/// Bit flags selecting which AIS message families to deliver on a
/// subscription.
/// </summary>
[Flags]
public enum AisMessageKinds
{
    /// <summary>No messages.</summary>
    None = 0,

    /// <summary>Class A (1/2/3) and Class B (18/19) position reports.</summary>
    PositionReports = 1,

    /// <summary>Class A (5) and Class B (24A+24B) static / voyage data.</summary>
    StaticVoyageData = 2,
}
