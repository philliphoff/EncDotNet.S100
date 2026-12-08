namespace EncDotNet.S100.Tracking;

/// <summary>
/// Stable, source-agnostic identifier for a tracked maritime target (for
/// example <c>"ais:366999111"</c> or <c>"ownship"</c>).
/// </summary>
public readonly record struct TargetId : IComparable<TargetId>
{
    private readonly string _value;

    /// <summary>Creates a target identifier from a non-empty string.</summary>
    /// <param name="value">The stable target identifier string.</param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="value"/> is null, empty, or whitespace.
    /// </exception>
    public TargetId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        _value = value;
    }

    /// <summary>The canonical identifier for own-ship.</summary>
    public static TargetId OwnShip { get; } = new("ownship");

    /// <summary>The underlying identifier string.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Creates the conventional AIS target identifier (<c>ais:{mmsi}</c>).</summary>
    /// <param name="mmsi">The vessel's Maritime Mobile Service Identity.</param>
    public static TargetId ForMmsi(uint mmsi) => new($"ais:{mmsi}");

    /// <inheritdoc />
    public int CompareTo(TargetId other) =>
        StringComparer.Ordinal.Compare(Value, other.Value);

    /// <inheritdoc />
    public bool Equals(TargetId other) =>
        string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() =>
        StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
