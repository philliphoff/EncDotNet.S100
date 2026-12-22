using System.Globalization;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Durable key for a managed fleet vessel: IMO-primary (<c>imo:9074729</c>)
/// when an IMO number is known, falling back to a provisional MMSI key
/// (<c>mmsi:366999111</c>) when IMO is absent (for example Class B vessels or
/// vessels added before an AIS Type 5 static report arrives).
/// </summary>
public readonly record struct VesselKey : IComparable<VesselKey>
{
    private const string ImoPrefix = "imo:";
    private const string MmsiPrefix = "mmsi:";

    private readonly string _value;

    private VesselKey(string value, ImoNumber? imo, uint? mmsi)
    {
        _value = value;
        Imo = imo;
        Mmsi = mmsi;
    }

    /// <summary>The canonical key string (for example <c>"imo:9074729"</c> or <c>"mmsi:366999111"</c>).</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>The IMO number when this is an IMO-keyed vessel; otherwise <see langword="null"/>.</summary>
    public ImoNumber? Imo { get; }

    /// <summary>The MMSI when this is a provisional MMSI-keyed vessel; otherwise <see langword="null"/>.</summary>
    public uint? Mmsi { get; }

    /// <summary>Whether this key is backed by an <see cref="ImoNumber"/>.</summary>
    public bool IsImoKey => Imo.HasValue;

    /// <summary>Whether this key is a provisional MMSI fallback key.</summary>
    public bool IsMmsiKey => Mmsi.HasValue;

    /// <summary>Creates an IMO-primary vessel key.</summary>
    /// <param name="imo">The validated IMO number.</param>
    public static VesselKey ForImo(ImoNumber imo) =>
        new($"{ImoPrefix}{imo}", imo, null);

    /// <summary>Creates a provisional MMSI-based vessel key.</summary>
    /// <param name="mmsi">A positive Maritime Mobile Service Identity.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="mmsi"/> is zero.</exception>
    public static VesselKey ForMmsi(uint mmsi)
    {
        if (mmsi == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mmsi), mmsi, "MMSI must be greater than zero.");
        }

        return new VesselKey($"{MmsiPrefix}{mmsi.ToString(CultureInfo.InvariantCulture)}", null, mmsi);
    }

    /// <summary>
    /// Creates a key preferring <paramref name="imo"/> when available, falling
    /// back to <paramref name="mmsi"/>.
    /// </summary>
    /// <param name="imo">Optional validated IMO number.</param>
    /// <param name="mmsi">Optional MMSI used when <paramref name="imo"/> is <see langword="null"/>.</param>
    /// <exception cref="ArgumentException">Thrown when both <paramref name="imo"/> and <paramref name="mmsi"/> are <see langword="null"/>.</exception>
    public static VesselKey FromIdentity(ImoNumber? imo, uint? mmsi)
    {
        if (imo is { } validImo)
        {
            return ForImo(validImo);
        }

        if (mmsi is { } validMmsi)
        {
            return ForMmsi(validMmsi);
        }

        throw new ArgumentException("Either an IMO number or an MMSI must be provided.");
    }

    /// <summary>Parses a canonical key string (<c>imo:...</c> or <c>mmsi:...</c>).</summary>
    /// <param name="text">The key string.</param>
    /// <exception cref="FormatException">Thrown when <paramref name="text"/> is not a valid vessel key.</exception>
    public static VesselKey Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!TryParse(text, out var key))
        {
            throw new FormatException($"'{text}' is not a valid vessel key (expected 'imo:<7 digits>' or 'mmsi:<digits>').");
        }

        return key;
    }

    /// <summary>Attempts to parse a canonical vessel key string.</summary>
    /// <param name="text">The key string.</param>
    /// <param name="key">The parsed key when valid; otherwise <see langword="default"/>.</param>
    public static bool TryParse(string? text, out VesselKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith(ImoPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (ImoNumber.TryParse(trimmed[ImoPrefix.Length..], out var imo))
            {
                key = ForImo(imo);
                return true;
            }

            return false;
        }

        if (trimmed.StartsWith(MmsiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            if (uint.TryParse(trimmed[MmsiPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi)
                && mmsi > 0)
            {
                key = ForMmsi(mmsi);
                return true;
            }

            return false;
        }

        return false;
    }

    /// <inheritdoc />
    public int CompareTo(VesselKey other) =>
        StringComparer.Ordinal.Compare(Value, other.Value);

    /// <inheritdoc />
    public bool Equals(VesselKey other) =>
        string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() =>
        StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
