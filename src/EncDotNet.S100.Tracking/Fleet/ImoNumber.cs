using System.Globalization;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// Validated 7-digit International Maritime Organization (IMO) ship
/// identification number (IMO Resolution A.1117(30)).
/// </summary>
/// <remarks>
/// The check digit (the seventh digit) equals the units digit of the weighted
/// sum of the first six digits multiplied by 7, 6, 5, 4, 3, and 2 respectively.
/// </remarks>
public readonly record struct ImoNumber : IComparable<ImoNumber>
{
    private const int MinValue = 1_000_000;
    private const int MaxValue = 9_999_999;

    /// <summary>Creates a validated IMO number.</summary>
    /// <param name="value">A 7-digit integer passing the IMO check-digit test.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="value"/> is not a valid 7-digit IMO number.
    /// </exception>
    public ImoNumber(int value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "IMO number must be a 7-digit integer satisfying the IMO check-digit rule.");
        }

        Value = value;
    }

    /// <summary>The numeric 7-digit IMO value.</summary>
    public int Value { get; }

    /// <summary>Whether <paramref name="value"/> is a 7-digit integer passing the IMO check-digit rule.</summary>
    /// <param name="value">The candidate integer value.</param>
    public static bool IsValid(int value)
    {
        if (value is < MinValue or > MaxValue)
        {
            return false;
        }

        var checkDigit = value % 10;
        var remaining = value / 10;
        var sum = 0;
        for (var weight = 2; weight <= 7; weight++)
        {
            sum += (remaining % 10) * weight;
            remaining /= 10;
        }

        return (sum % 10) == checkDigit;
    }

    /// <summary>Attempts to create a validated <see cref="ImoNumber"/> from an integer.</summary>
    /// <param name="value">The candidate integer value.</param>
    /// <param name="imo">The validated IMO number when valid; otherwise <see langword="default"/>.</param>
    public static bool TryCreate(int value, out ImoNumber imo)
    {
        if (IsValid(value))
        {
            imo = new ImoNumber(value);
            return true;
        }

        imo = default;
        return false;
    }

    /// <summary>
    /// Parses an IMO number string (for example <c>"9074729"</c>,
    /// <c>"IMO9074729"</c>, or <c>"IMO 9074729"</c>).
    /// </summary>
    /// <param name="text">The input string.</param>
    /// <exception cref="FormatException">Thrown when <paramref name="text"/> is not a valid IMO number.</exception>
    public static ImoNumber Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!TryParse(text, out var imo))
        {
            throw new FormatException($"'{text}' is not a valid 7-digit IMO number.");
        }

        return imo;
    }

    /// <summary>
    /// Attempts to parse an IMO number string (with or without an <c>"IMO"</c> prefix).
    /// </summary>
    /// <param name="text">The input string.</param>
    /// <param name="imo">The parsed IMO number when valid; otherwise <see langword="default"/>.</param>
    public static bool TryParse(string? text, out ImoNumber imo)
    {
        imo = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var span = text.AsSpan().Trim();
        if (span.StartsWith("IMO", StringComparison.OrdinalIgnoreCase))
        {
            span = span[3..].TrimStart();
        }

        if (span.Length != 7)
        {
            return false;
        }

        if (!int.TryParse(span, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        return TryCreate(value, out imo);
    }

    /// <summary>Returns the IMO number formatted with the standard prefix (for example <c>"IMO 9074729"</c>).</summary>
    public string ToPrefixedString() => $"IMO {Value.ToString("D7", CultureInfo.InvariantCulture)}";

    /// <inheritdoc />
    public int CompareTo(ImoNumber other) => Value.CompareTo(other.Value);

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D7", CultureInfo.InvariantCulture);
}
