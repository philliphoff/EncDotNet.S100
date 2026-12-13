using System.Globalization;
using System.Text;
using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Datasets.S102.Writing;

/// <summary>
/// Resolves a vertical datum given as text, such as a source file's datum
/// name or a command-line option, to an S-100 <c>verticalDatum</c> code
/// that S-102 allows (S-102 Ed 3.0.0 Table 10-2: codes 1 to 30 and 44).
/// </summary>
/// <remarks>
/// Only names that identify one datum are resolved: a code, an S-100 register
/// label (<see cref="VerticalDatums"/>) or a common abbreviation such as
/// <c>MLLW</c>. Names that could mean several datums, such as <c>Chart
/// Datum</c>, <c>Low Water Datum</c> or <c>Local Datum</c>, and geodetic
/// datums such as <c>NAVD88</c>, aren't resolved: a wrong datum gives a file
/// that validates but reports wrong depths. Matching ignores case, spaces and
/// punctuation, and a trailing <c>depth</c> or <c>height</c>
/// (<c>MLLW depth</c>).
/// </remarks>
public static class S102VerticalDatumNames
{
    private static readonly Dictionary<string, int> Names = BuildNames();

    /// <summary>Resolves a code, register label or abbreviation to an S-100 vertical datum code.</summary>
    /// <param name="text">The text, such as <c>12</c>, <c>MLLW</c> or <c>Mean Lower Low Water</c>.</param>
    /// <param name="code">The S-100 code, when the text names one datum S-102 allows.</param>
    /// <returns><see langword="true"/> when the text names one datum S-102 allows.</returns>
    public static bool TryResolve(string? text, out int code)
    {
        code = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
        {
            code = number;
            return S102DatasetWriter.IsS102VerticalDatum(number);
        }

        return Names.TryGetValue(Normalize(text), out code);
    }

    private static Dictionary<string, int> BuildNames()
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int code = 1; code <= 44; code++)
        {
            // Local Datum (24) names no particular level.
            if (code != (int)VerticalDatum.LocalDatum && S102DatasetWriter.IsS102VerticalDatum(code) &&
                VerticalDatums.TryGetLabel(code, out var label))
            {
                names[Normalize(label)] = code;
            }
        }

        (string Name, VerticalDatum Datum)[] abbreviations =
        [
            ("MLWS", VerticalDatum.MeanLowWaterSprings),
            ("MLLWS", VerticalDatum.MeanLowerLowWaterSprings),
            ("MSL", VerticalDatum.MeanSeaLevel),
            ("LLW", VerticalDatum.LowestLowWater),
            ("MLW", VerticalDatum.MeanLowWater),
            ("LLWS", VerticalDatum.LowestLowWaterSprings),
            ("ISLW", VerticalDatum.IndianSpringLowWater),
            ("LWS", VerticalDatum.LowWaterSprings),
            ("MLLW", VerticalDatum.MeanLowerLowWater),
            ("MHW", VerticalDatum.MeanHighWater),
            ("MHWS", VerticalDatum.MeanHighWaterSprings),
            ("HWS", VerticalDatum.HighWaterSprings),
            ("MHHW", VerticalDatum.MeanHigherHighWater),
            ("LAT", VerticalDatum.LowestAstronomicalTide),
            ("IGLD85", VerticalDatum.InternationalGreatLakesDatum1985),
            ("IGLD 1985", VerticalDatum.InternationalGreatLakesDatum1985),
            ("MWL", VerticalDatum.MeanWaterLevel),
            ("LLWLT", VerticalDatum.LowerLowWaterLargeTide),
            ("HHWLT", VerticalDatum.HigherHighWaterLargeTide),
            ("HAT", VerticalDatum.HighestAstronomicalTide),
        ];
        foreach (var (name, datum) in abbreviations)
        {
            names[Normalize(name)] = (int)datum;
        }

        return names;
    }

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        var normalized = builder.ToString();
        foreach (var suffix in (string[])["depth", "height"])
        {
            if (normalized.Length > suffix.Length && normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                return normalized[..^suffix.Length];
            }
        }

        return normalized;
    }
}
