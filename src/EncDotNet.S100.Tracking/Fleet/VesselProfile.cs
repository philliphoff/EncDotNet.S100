using System.Collections.ObjectModel;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Static profile and operational limits for a managed fleet vessel.
/// </summary>
public sealed class VesselProfile
{
    private readonly VesselKey _key;
    private readonly uint? _boundMmsi;
    private IReadOnlyDictionary<string, string> _metadata = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>Durable vessel identity key (IMO-primary, or provisional MMSI fallback).</summary>
    /// <exception cref="ArgumentException">Thrown when initialized with an empty default <see cref="VesselKey"/>.</exception>
    public required VesselKey Key
    {
        get => _key;
        init
        {
            if (string.IsNullOrEmpty(value.Value))
            {
                throw new ArgumentException("Vessel key must not be empty.", nameof(value));
            }

            _key = value;
        }
    }

    /// <summary>Validated 7-digit IMO ship identification number, when known.</summary>
    public ImoNumber? Imo { get; init; }

    /// <summary>Currently bound AIS Maritime Mobile Service Identity, when known.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when initialized to zero.</exception>
    public uint? BoundMmsi
    {
        get => _boundMmsi;
        init
        {
            if (value == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "MMSI must be greater than zero.");
            }

            _boundMmsi = value;
        }
    }

    /// <summary>Tracked target identifier for <see cref="BoundMmsi"/>, or <see langword="null"/> when unbound.</summary>
    public TargetId? BoundTargetId => BoundMmsi is { } mmsi ? TargetId.ForMmsi(mmsi) : null;

    /// <summary>Vessel name.</summary>
    public string? Name { get; init; }

    /// <summary>Radio call sign.</summary>
    public string? CallSign { get; init; }

    /// <summary>Overall length (LOA).</summary>
    public Length? Length { get; init; }

    /// <summary>Extreme breadth (beam).</summary>
    public Length? Beam { get; init; }

    /// <summary>Static design or operational draft.</summary>
    public Depth? Draft { get; init; }

    /// <summary>Allowance for hydrodynamic squat.</summary>
    public Depth? Squat { get; init; }

    /// <summary>Required minimum under-keel clearance (UKC).</summary>
    public Depth? RequiredUkc { get; init; }

    /// <summary>Height from waterline to highest mast or structure (air draft).</summary>
    public Length? AirDraft { get; init; }

    /// <summary>Required minimum vertical clearance margin (air gap) beneath overhead obstructions.</summary>
    public Length? RequiredAirGap { get; init; }

    /// <summary>Maximum operational wind speed limit.</summary>
    public Speed? MaxWindSpeed { get; init; }

    /// <summary>Maximum operational significant wave height limit.</summary>
    public Length? MaxWaveHeight { get; init; }

    /// <summary>Free-form operator notes for this vessel.</summary>
    public string? Notes { get; init; }

    /// <summary>Arbitrary operator-defined key/value metadata.</summary>
    /// <exception cref="ArgumentNullException">Thrown when initialized to <see langword="null"/>.</exception>
    public IReadOnlyDictionary<string, string> Metadata
    {
        get => _metadata;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _metadata = value.Count == 0
                ? ReadOnlyDictionary<string, string>.Empty
                : new ReadOnlyDictionary<string, string>(
                    new Dictionary<string, string>(value, StringComparer.Ordinal));
        }
    }

    /// <summary>Returns a copy of this profile with <see cref="BoundMmsi"/> updated to <paramref name="mmsi"/>.</summary>
    /// <param name="mmsi">The new MMSI to bind, or <see langword="null"/> to clear the binding.</param>
    /// <returns>A new <see cref="VesselProfile"/> carrying the updated MMSI binding.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="mmsi"/> is zero.</exception>
    public VesselProfile WithBoundMmsi(uint? mmsi)
    {
        if (mmsi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mmsi), mmsi, "MMSI must be greater than zero.");
        }

        return new VesselProfile
        {
            Key = Key,
            Imo = Imo,
            BoundMmsi = mmsi,
            Name = Name,
            CallSign = CallSign,
            Length = Length,
            Beam = Beam,
            Draft = Draft,
            Squat = Squat,
            RequiredUkc = RequiredUkc,
            AirDraft = AirDraft,
            RequiredAirGap = RequiredAirGap,
            MaxWindSpeed = MaxWindSpeed,
            MaxWaveHeight = MaxWaveHeight,
            Notes = Notes,
            Metadata = _metadata,
        };
    }
}
