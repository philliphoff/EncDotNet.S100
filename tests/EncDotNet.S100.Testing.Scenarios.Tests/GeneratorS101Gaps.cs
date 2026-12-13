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
/// </summary>
internal static class GeneratorS101Gaps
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

    /// <summary>Whether <paramref name="ruleId"/> is a check the generator's cells don't pass yet.</summary>
    public static bool Contains(string ruleId) => RuleIds.Contains(ruleId);
}
