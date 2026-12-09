using System.Globalization;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// One vertical clearance complex attribute of a feature
/// (<c>verticalClearanceFixed</c>, <c>verticalClearanceClosed</c>,
/// <c>verticalClearanceOpen</c> or <c>verticalClearanceSafe</c>; S-101 FC
/// 2.0.0 and 2.1.0) with its sub-attributes.
/// </summary>
/// <param name="AttributeCode">The complex attribute's code, such as <c>verticalClearanceFixed</c>.</param>
/// <param name="ValueMeters"><c>verticalClearanceValue</c> in metres, or <see langword="null"/> when it isn't encoded.</param>
/// <param name="Unlimited"><c>verticalClearanceUnlimited</c> (only in <c>verticalClearanceOpen</c>), or <see langword="null"/>.</param>
/// <param name="UncertaintyMeters"><c>verticalUncertainty.uncertaintyFixed</c> in metres, or <see langword="null"/>.</param>
/// <param name="DatumCode">
/// <c>datumDifferenceInformation.verticalDatum</c> (S-101 FC 2.1.0): the S-100
/// vertical datum code the clearance is measured from, or <see langword="null"/>.
/// </param>
/// <param name="DatumSeparationMeters"><c>datumDifferenceInformation.datumSeparationValue</c> in metres, or <see langword="null"/>.</param>
/// <param name="DatumStationName"><c>datumDifferenceInformation.stationName</c>, or <see langword="null"/>.</param>
public sealed record S101VerticalClearance(
    string AttributeCode,
    double? ValueMeters,
    bool? Unlimited = null,
    double? UncertaintyMeters = null,
    int? DatumCode = null,
    double? DatumSeparationMeters = null,
    string? DatumStationName = null);

/// <summary>
/// Reads a feature's vertical clearances and the datum information they carry
/// from its ISO 8211 attribute rows, keeping the complex attribute structure
/// (<c>PAIX</c>, S-100 Part 10a) that a flattened attribute dictionary loses.
/// </summary>
/// <remarks>
/// Used by the water level adjustment of clearances
/// (<c>docs/design/clearance-water-level-adjustment.md</c>), the route check's
/// span clearance and the pick report.
/// </remarks>
public static class S101VerticalClearances
{
    /// <summary>The complex attributes that hold a vertical clearance (S-101 FC 2.0.0 and 2.1.0).</summary>
    public static IReadOnlySet<string> ComplexAttributes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "verticalClearanceFixed",
        "verticalClearanceClosed",
        "verticalClearanceOpen",
        "verticalClearanceSafe",
    };

    /// <summary>The feature's vertical clearances, in attribute order.</summary>
    /// <param name="document">The document the feature belongs to, for its attribute code catalogue.</param>
    /// <param name="feature">The feature record.</param>
    /// <returns>One entry per clearance complex; empty when the feature has none.</returns>
    public static IReadOnlyList<S101VerticalClearance> Read(S101Document document, S101FeatureRecord feature)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(feature);
        var rows = feature.Attributes;
        var codes = new string?[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            codes[i] = document.AttributeTypeCatalogue.TryGetValue(rows[i].NumericCode, out var name) ? name : null;
        }

        List<S101VerticalClearance>? result = null;
        for (var i = 0; i < rows.Count; i++)
        {
            if (codes[i] is not { } code || !ComplexAttributes.Contains(code))
            {
                continue;
            }

            // PAIX is the parent's 1-based row position.
            var position = i + 1;
            double? value = null;
            bool? unlimited = null;
            double? uncertainty = null;
            int? datum = null;
            double? separation = null;
            string? station = null;
            for (var j = 0; j < rows.Count; j++)
            {
                if (rows[j].ParentIndex != position)
                {
                    continue;
                }

                switch (codes[j])
                {
                    case "verticalClearanceValue":
                        value = Number(rows[j].Value);
                        break;
                    case "verticalClearanceUnlimited":
                        unlimited = Boolean(rows[j].Value);
                        break;
                    case "verticalUncertainty":
                        uncertainty = Child(rows, codes, j + 1, "uncertaintyFixed") is { } fixedValue ? Number(fixedValue) : null;
                        break;
                    case "datumDifferenceInformation":
                        datum = Child(rows, codes, j + 1, "verticalDatum") is { } datumValue && Number(datumValue) is { } d ? (int)d : null;
                        separation = Child(rows, codes, j + 1, "datumSeparationValue") is { } s ? Number(s) : null;
                        station = Child(rows, codes, j + 1, "stationName") is { Length: > 0 } n ? n : null;
                        break;
                }
            }

            (result ??= []).Add(new S101VerticalClearance(code, value, unlimited, uncertainty, datum, separation, station));
        }

        return result ?? [];
    }

    /// <summary>
    /// The feature's own <c>verticalDatum</c> attribute: the datum of its
    /// clearances and heights in S-101 FC 2.0.0 and earlier, which bound it on
    /// structures, lights and gates. 2.1.0 moved it into
    /// <c>datumDifferenceInformation</c>.
    /// </summary>
    /// <param name="document">The document the feature belongs to.</param>
    /// <param name="feature">The feature record.</param>
    /// <returns>The S-100 vertical datum code, or <see langword="null"/> when the feature has none.</returns>
    public static int? FeatureVerticalDatum(S101Document document, S101FeatureRecord feature)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(feature);
        foreach (var row in feature.Attributes)
        {
            if (row.ParentIndex == 0
                && document.AttributeTypeCatalogue.TryGetValue(row.NumericCode, out var name)
                && name == "verticalDatum"
                && Number(row.Value) is { } code)
            {
                return (int)code;
            }
        }

        return null;
    }

    private static string? Child(IReadOnlyList<S101Attribute> rows, string?[] codes, int parentPosition, string code)
    {
        for (var k = 0; k < rows.Count; k++)
        {
            if (rows[k].ParentIndex == parentPosition && codes[k] == code)
            {
                return rows[k].Value;
            }
        }

        return null;
    }

    private static double? Number(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number
            : null;

    private static bool? Boolean(string value) => value.Trim() switch
    {
        "1" or "true" or "True" or "TRUE" => true,
        "0" or "false" or "False" or "FALSE" => false,
        _ => null,
    };
}
