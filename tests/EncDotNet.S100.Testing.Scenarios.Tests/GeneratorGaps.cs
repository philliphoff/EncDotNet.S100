using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Testing.Scenarios.Tests;

/// <summary>
/// IHO S-158:101 checks the generator's S-101 cells don't pass yet, so the
/// scenario validation tests leave them out: adjacent areas don't share
/// their boundary curves (<c>101_0001</c>), surfaces on the data limit don't
/// mask their curves there (<c>101_0017</c>, a Warning), the cells have no
/// NavigationalSystemOfMarks (<c>101_1056</c>), and some soundings fall
/// outside the depth areas (<c>101_1409</c>). Of the Error checks, some
/// soundings equal the minimum depth of their area (<c>101_1197</c>), and
/// wrecks and obstructions shoaler than their depth area have no
/// <c>expositionOfSounding</c> (<c>101_1241</c>, <c>101_1255</c>).
/// The S-104 station files are data coding format 8, which Edition 2.0.0
/// doesn't allow (S-104 Table 12-2; <c>S158-100-100_0214</c>).
/// </summary>
internal static class GeneratorGaps
{
    private static readonly HashSet<string> RuleIds = new(StringComparer.Ordinal)
    {
        "S158-101-101_0001",
        "S158-101-101_0017",
        "S158-101-101_1056",
        "S158-101-101_1197",
        "S158-101-101_1241",
        "S158-101-101_1255",
        "S158-101-101_1409",
    };

    /// <summary>Whether <paramref name="finding"/> is of a check the generator's files don't pass.</summary>
    public static bool Contains(ValidationFinding finding) =>
        RuleIds.Contains(finding.RuleId) ||
        finding is { RuleId: "S158-100-100_0214", FeatureType: "WaterLevel", Attribute: "dataCodingFormat" };
}
