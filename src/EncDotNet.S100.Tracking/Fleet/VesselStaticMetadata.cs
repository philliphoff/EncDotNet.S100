using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Vessel static and voyage-related metadata reported by an AIS static message
/// (for example AIS Type 5 or Type 24) or equivalent feed.
/// </summary>
public sealed class VesselStaticMetadata
{
    private readonly uint _mmsi;

    /// <summary>Maritime Mobile Service Identity that transmitted this static report.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when initialized to zero.</exception>
    public required uint Mmsi
    {
        get => _mmsi;
        init
        {
            if (value == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "MMSI must be greater than zero.");
            }

            _mmsi = value;
        }
    }

    /// <summary>Validated 7-digit IMO ship identification number reported in the static message, when present.</summary>
    public ImoNumber? Imo { get; init; }

    /// <summary>Reported vessel name, when present.</summary>
    public string? Name { get; init; }

    /// <summary>Reported radio call sign, when present.</summary>
    public string? CallSign { get; init; }

    /// <summary>Reported maximum present static draught, when present.</summary>
    public Depth? Draught { get; init; }

    /// <summary>Reported voyage destination, when present.</summary>
    public string? Destination { get; init; }

    /// <summary>Reported AIS ship and cargo type code, when present.</summary>
    public int? ShipType { get; init; }

    /// <summary>UTC timestamp when this static metadata was observed.</summary>
    public required DateTimeOffset ObservedAt { get; init; }
}
