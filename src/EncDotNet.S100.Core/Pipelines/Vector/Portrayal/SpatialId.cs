using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// Identifies one spatial object of an <see cref="IPortrayalDataView"/>: its
/// <see cref="SpatialType"/> and an identifier unique within that type.
/// </summary>
/// <remarks>
/// <para>
/// For ISO 8211 data the pair is the spatial record's record name and record
/// identifier (<c>RCNM</c>, <c>RCID</c>; S-100 Part 10a §10a-5.1). A GML view
/// assigns identifiers per geometry instance (S-100 Part 10b §10b-10.1.4).
/// </para>
/// <para>
/// <see cref="ToString"/> writes <c>"RCNM:RCID"</c>, for example
/// <c>"120:42"</c>, which is the spatial identifier string the Part 13 host
/// functions pass to Lua (S-100 Part 13 §13-8.2.1); <see cref="TryParse"/>
/// reads it back.
/// </para>
/// </remarks>
/// <param name="Type">The spatial type.</param>
/// <param name="Id">The identifier, unique among spatial objects of <paramref name="Type"/>.</param>
public readonly record struct SpatialId(SpatialType Type, uint Id)
{
    /// <summary>
    /// Parses the <c>"RCNM:RCID"</c> form written by <see cref="ToString"/>.
    /// </summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="id">The identifier, when parsed.</param>
    /// <returns><c>true</c> when <paramref name="value"/> is well formed.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out SpatialId id)
    {
        id = default;
        if (string.IsNullOrEmpty(value))
            return false;

        var span = value.AsSpan();
        var colon = span.IndexOf(':');
        if (colon <= 0
            || !byte.TryParse(span[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out var type)
            || !uint.TryParse(span[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var rcid))
        {
            return false;
        }

        id = new SpatialId((SpatialType)type, rcid);
        return true;
    }

    /// <summary>Writes the identifier as <c>"RCNM:RCID"</c>, for example <c>"120:42"</c>.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{(byte)Type}:{Id}");
}
