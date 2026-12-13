using EncDotNet.S100.Validation;

namespace EncDotNet.S100.S164.Tests;

/// <summary>
/// Validates every S-101 base cell in the pinned S-164 release with the
/// default rule pack and compares its Critical findings from the IHO
/// S-158:100 Ed 1.0.0 and S-158:101 Ed 1.1.0 checks with the ones the
/// data is known to have (issues #1832 and #1840; design note
/// <c>docs/design/enc-validation-checks.md</c> §5).
/// Like the other S-164 tests, it skips when the data isn't cached.
/// </summary>
public sealed class ValidationSmokeTests
{
    /// <summary>
    /// The Critical findings the S-164 data has, by exchange set and rule:
    /// the count across the set's base cells. The S-164 cells are built to
    /// test ECDIS display, not to pass S-158:101, and these are faults in the
    /// data rather than in the checks: Chart1Feature in the Chart 1 cells
    /// (101_1408), no NavigationalSystemOfMarks (101_1056), DockArea and
    /// LockBasin holes in the skin of the earth (101_0001, 101_0002), hazards
    /// with both a sounding and a default clearance depth (101_1229), wrecks
    /// with both a sounding and a category (101_1251), equipment in open
    /// water (101_1318), a one-way RecommendedTrack drawn against its
    /// orientationValue (101_1286), display scales outside S-101 Table 3-1 (101_1024),
    /// spatial records no feature uses (100_0030), and attributes that are
    /// unbound or have unlisted values (100_0004, 100_0005).
    /// The table guards against changes in the checks; a set or rule not
    /// listed must have none.
    /// </summary>
    private static readonly Dictionary<(string ExchangeSet, string Rule), int> Expected = new()
    {
        [("Chart1", "S158-100-100_0030")] = 30,
        [("Chart1", "S158-100-100_0055")] = 1,
        [("Chart1", "S158-100-100_0057")] = 1,
        [("Chart1", "S158-101-101_0001")] = 39,
        [("Chart1", "S158-101-101_0002")] = 2,
        [("Chart1", "S158-101-101_0003")] = 4,
        [("Chart1", "S158-101-101_0004")] = 1,
        [("Chart1", "S158-101-101_1056")] = 14,
        [("Chart1", "S158-101-101_1140")] = 1,
        [("Chart1", "S158-101-101_1205")] = 1,
        [("Chart1", "S158-101-101_1229")] = 7,
        [("Chart1", "S158-101-101_1251")] = 1,
        [("Chart1", "S158-101-101_1286")] = 1,
        [("Chart1", "S158-101-101_1318")] = 6,
        [("Chart1", "S158-101-101_1408")] = 300,
        [("DisplayBase", "S158-100-100_0030")] = 6,
        [("DisplayBase", "S158-101-101_0001")] = 3,
        [("DisplayBase", "S158-101-101_0002")] = 1,
        [("DisplayBase", "S158-101-101_1024")] = 1,
        [("DisplayBase", "S158-101-101_1040")] = 2,
        [("DisplayBase", "S158-101-101_1056")] = 1,
        [("DisplayBase", "S158-101-101_1229")] = 3,
        [("DisplayOther", "S158-100-100_0030")] = 1,
        [("DisplayOther", "S158-101-101_1024")] = 1,
        [("DisplayOther", "S158-101-101_1056")] = 1,
        [("DisplayOther", "S158-101-101_1219")] = 1,
        [("DisplayOther", "S158-101-101_1229")] = 8,
        [("DisplayOther", "S158-101-101_1251")] = 2,
        // DisplayOther_FC210 declares S-101 2.1.0 and is checked against FC
        // 2.1.0, which binds the attributes FC 2.0.0 lacked (no 100_0004).
        [("DisplayOther_FC210", "S158-100-100_0030")] = 1,
        [("DisplayOther_FC210", "S158-101-101_1024")] = 1,
        [("DisplayOther_FC210", "S158-101-101_1056")] = 1,
        [("DisplayOther_FC210", "S158-101-101_1219")] = 1,
        [("DisplayOther_FC210", "S158-101-101_1229")] = 8,
        [("DisplayOther_FC210", "S158-101-101_1251")] = 2,
        [("DisplayStandard", "S158-100-100_0030")] = 5,
        [("DisplayStandard", "S158-101-101_1024")] = 1,
        [("DisplayStandard", "S158-101-101_1050")] = 1,
        [("DisplayStandard", "S158-101-101_1183")] = 1,
        [("DisplayStandard", "S158-101-101_1318")] = 2,
        [("GoodBaseCells", "S158-100-100_0030")] = 54,
        [("GoodBaseCells", "S158-101-101_1021")] = 1,
        [("GoodBaseCells", "S158-101-101_1229")] = 13,
        [("GoodBaseCells", "S158-101-101_1239")] = 1,
        [("GoodBaseCells", "S158-101-101_1251")] = 1,
        [("GoodBaseCells", "S158-101-101_1318")] = 1,
        [("InitialPowerUp", "S158-101-101_1023")] = 1,
        [("InitialPowerUp", "S158-101-101_1051")] = 1,
        [("InitialPowerUp", "S158-101-101_1229")] = 45,
        [("InitialPowerUp", "S158-101-101_1251")] = 13,
        [("MultipleRevisions", "S158-100-100_0005")] = 4,
        [("MultipleRevisions", "S158-100-100_0030")] = 3,
        [("NavigationalHazards", "S158-100-100_0030")] = 3,
        [("NavigationalHazards", "S158-101-101_1229")] = 22,
        [("NavigationalHazardsOverview", "S158-101-101_1408")] = 26,
        [("OutOfCatalogueSequenceDataset", "S158-101-101_1229")] = 5,
        [("OutOfCatalogueSequenceDataset", "S158-101-101_1251")] = 1,
        [("PowerUp", "S158-100-100_0030")] = 54,
        [("PowerUp", "S158-101-101_1021")] = 1,
        [("PowerUp", "S158-101-101_1023")] = 1,
        [("PowerUp", "S158-101-101_1051")] = 1,
        [("PowerUp", "S158-101-101_1229")] = 63,
        [("PowerUp", "S158-101-101_1239")] = 1,
        [("PowerUp", "S158-101-101_1251")] = 15,
        [("PowerUp", "S158-101-101_1318")] = 1,
        [("Settings", "S158-100-100_0071")] = 2,
        [("Settings", "S158-101-101_1229")] = 1,
        [("Settings", "S158-101-101_1239")] = 1,
        [("Settings", "S158-101-101_1251")] = 1,
        [("UpdateInformation", "S158-100-100_0030")] = 54,
        [("UpdateInformation", "S158-101-101_1021")] = 1,
        [("UpdateInformation", "S158-101-101_1229")] = 13,
        [("UpdateInformation", "S158-101-101_1239")] = 1,
        [("UpdateInformation", "S158-101-101_1251")] = 1,
        [("UpdateInformation", "S158-101-101_1318")] = 1,
        [("UpdatedCatalogueData", "S158-101-101_1229")] = 5,
        [("UpdatedCatalogueData", "S158-101-101_1251")] = 1,
        // Conditional mandatory attributes (101_1005): mostly obstructions,
        // marine farms and wrecks with neither height nor valueOfSounding.
        [("Chart1", "S158-101-101_1005")] = 4,
        [("DisplayBase", "S158-101-101_1005")] = 14,
        [("DisplayOther", "S158-101-101_1005")] = 4,
        [("DisplayOther_FC210", "S158-101-101_1005")] = 4,
        [("DisplayStandard", "S158-101-101_1005")] = 9,
        [("EnhancedSafetyContour", "S158-101-101_1005")] = 41,
        [("GoodBaseCells", "S158-101-101_1005")] = 20,
        [("InitialPowerUp", "S158-101-101_1005")] = 51,
        [("NavigationalHazards", "S158-101-101_1005")] = 29,
        [("NavigationalHazardsOverview", "S158-101-101_1005")] = 7,
        [("OutOfCatalogueSequenceDataset", "S158-101-101_1005")] = 5,
        [("PowerUp", "S158-101-101_1005")] = 76,
        [("Settings", "S158-101-101_1005")] = 3,
        [("SpecialConditions", "S158-101-101_1005")] = 1,
        [("UpdateInformation", "S158-101-101_1005")] = 20,
        [("UpdatedCatalogueData", "S158-101-101_1005")] = 5,
        [("WLAOverlap", "S158-101-101_1005")] = 41,
        [("WaterLevelAdjustment", "S158-101-101_1005")] = 41,
    };

    /// <summary>Exchange sets with no S-101 base cell to validate.</summary>
    private static readonly HashSet<string> NoBaseCells =
    [
        "InitialCatalogues", "PowerUpCatalogues",
        "SequentialUpdate1", "SequentialUpdate2", "SequentialUpdate3", "SequentialUpdate4", "SequentialUpdate5",
        "InvalidSequence001", "InvalidSequence002", "InvalidSequence003",
        "NewUpdate", "OldUpdate",
    ];

    public static TheoryData<string> ExchangeSets() => S164TestData.ExchangeSetNames();

    [Theory]
    [MemberData(nameof(ExchangeSets))]
    public async Task S101CellsHaveOnlyKnownCriticalFindings(string name)
    {
        Assert.SkipWhen(NoBaseCells.Contains(name), $"{name} has no S-101 base cells.");
        var ct = TestContext.Current.CancellationToken;
        var zip = await S164TestData.GetExchangeSetAsync(name, ct);

        await using var exchangeSet = await S100ExchangeSet.OpenAsync(zip, ct);
        var critical = new List<(string Cell, ValidationFinding Finding)>();
        foreach (var entry in exchangeSet.Datasets.Where(e => e.Metadata.RelativePath.EndsWith(".000", StringComparison.Ordinal)))
        {
            using var dataset = await entry.OpenAsync(ct);
            if (dataset.Spec.Name != "S-101") continue;
            var report = dataset.Validate();
            Assert.NotNull(report);
            critical.AddRange(report.Findings
                .Where(f => f.Severity == ValidationSeverity.Critical && f.RuleId.StartsWith("S158-", StringComparison.Ordinal))
                .Select(f => (Path.GetFileName(entry.Metadata.RelativePath), f)));
        }

        var actual = critical.GroupBy(c => c.Finding.RuleId).ToDictionary(g => g.Key, g => g.Count());
        var expected = Expected.Where(e => e.Key.ExchangeSet == name).ToDictionary(e => e.Key.Rule, e => e.Value);
        Assert.True(expected.OrderBy(e => e.Key).SequenceEqual(actual.OrderBy(a => a.Key)),
            $"Critical findings in {name} by rule: {string.Join(", ", actual.OrderBy(a => a.Key).Select(a => $"{a.Key}={a.Value}"))}; " +
            $"expected {string.Join(", ", expected.OrderBy(e => e.Key).Select(e => $"{e.Key}={e.Value}"))}.\n" +
            string.Join('\n', critical.Where(c => !expected.ContainsKey(c.Finding.RuleId)).Take(20).Select(c => $"{c.Cell} {c.Finding.RuleId}: {c.Finding.Message}")));
    }
}
