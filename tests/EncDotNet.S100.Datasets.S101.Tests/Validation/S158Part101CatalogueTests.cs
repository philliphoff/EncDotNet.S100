using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S101.Tests.Validation;

/// <summary>
/// Checks the generated S-158:101 Ed 1.1.0 check catalogue and linked
/// tables against counts and rows read from the IHO check list.
/// </summary>
public class S158Part101CatalogueTests
{
    [Fact]
    public void Catalogue_HasLiveChecksOnly_ByClass()
    {
        var all = S158Part101Checks.All;

        Assert.Equal(391, all.Count);
        Assert.Equal(71, all.Count(c => c.Classification == S158CheckClassification.CriticalError));
        Assert.Equal(214, all.Count(c => c.Classification == S158CheckClassification.Error));
        Assert.Equal(106, all.Count(c => c.Classification == S158CheckClassification.Warning));
        Assert.Equal(all.Count, all.Select(c => c.CheckId).Distinct().Count());
    }

    [Fact]
    public void Coverage_counts_every_live_check_as_implemented()
    {
        var coverage = S101DatasetRules.S158Part101CheckCoverage;

        Assert.Equal((S101DatasetRules.S158Part101Standard, "1.1.0"), (coverage.Standard, coverage.Edition));
        Assert.Equal(S158Part101Checks.All.Count, coverage.Total);
        Assert.Equal(coverage.Total, coverage.Implemented);
        Assert.Empty(coverage.NotImplemented);
    }

    [Fact]
    public void Part100_coverage_counts_the_rules_and_the_checks_they_cover()
    {
        var coverage = S158Part100Rules.CheckCoverage;
        var implemented = S158Part100Rules.Default.Rules.Select(r => r.SourceCheck?.CheckId).OfType<string>()
            .Concat(S158Part100Rules.CoveredBy.Keys).ToHashSet();

        // The Part 17 checks are on the exchange set: S158Part100ExchangeSetRules counts them.
        Assert.Equal(S158Part100Checks.ForS101.Count(c => !c.Parts.Contains("17")), coverage.Total);
        Assert.Equal(implemented.Count, coverage.Implemented);
        Assert.DoesNotContain(coverage.NotImplemented, implemented.Contains);
        Assert.All(S158Part100Rules.NotImplemented.Keys, id => Assert.Contains(id, coverage.NotImplemented));
    }

    [Fact]
    public void Check_101_0001_IsCriticalWithS58Parent42()
    {
        var check = S158Part101Checks.Get("101_0001");

        Assert.Equal("S101_Dev2003", check.DevId);
        Assert.Equal(S158CheckClassification.CriticalError, check.Classification);
        Assert.Equal(["PS", "Annex B"], check.StandardsDocuments);
        Assert.Equal("[4.3.2.1.1]; [5.1.28, 6.1.27]", check.ClauseReference);
        Assert.Equal("Logical Consistency", check.DataQualityMeasure);
        Assert.Equal(["42"], check.S58Checks);
        Assert.False(check.HasLinkedTable);
    }

    [Fact]
    public void Check_WithLetteredS58Parent_KeepsSuffix()
    {
        Assert.Equal(["519a"], S158Part101Checks.Get("101_0002").S58Checks);
    }

    [Fact]
    public void Check_NotApplicableS58Parent_IsEmpty()
    {
        var check = S158Part101Checks.Get("101_1087A");

        Assert.Null(check.DevId);
        Assert.Empty(check.S58Checks);
    }

    [Fact]
    public void Catalogue_ExcludesUnknownIds()
    {
        Assert.False(S158Part101Checks.TryGet("101_9999", out _));
        Assert.Throws<KeyNotFoundException>(() => S158Part101Checks.Get("101_9999"));
    }

    [Fact]
    public void LinkedTableChecks_AreTheEightTables()
    {
        string[] expected = ["101_1004", "101_1116", "101_1226", "101_1236", "101_1247", "101_1261", "101_1272", "101_1324"];

        Assert.Equal(expected, S158Part101Checks.All.Where(c => c.HasLinkedTable).Select(c => c.CheckId));
    }

    [Fact]
    public void NatureOfSurfaceMatrix_Matches101_1226()
    {
        // Rows of sheet 101_1226: natureOfSurface -> qualifying terms marked "x".
        var expected = new Dictionary<int, int[]>
        {
            [1] = [5, 6, 7, 8, 9],
            [2] = [5, 6, 7],
            [3] = [5, 6, 7],
            [4] = [1, 2, 3, 8, 9],
            [5] = [8, 9],
            [6] = [8, 9],
            [7] = [8, 9],
            [8] = [8, 9],
            [9] = [8, 9],
            [11] = [8],
            [14] = [4, 6],
            [17] = [4, 9],
            [18] = [8, 9],
        };
        var pairs = S158Part101LinkedTables.NatureOfSurfaceCombinations;

        Assert.Equal(expected.Sum(e => e.Value.Length), pairs.Count);
        foreach (var (nature, terms) in expected)
        {
            for (var term = 1; term <= 9; term++)
            {
                Assert.Equal(terms.Contains(term), S158Part101LinkedTables.IsLogicalNatureOfSurface(nature, term));
            }
        }

        Assert.False(S158Part101LinkedTables.IsLogicalNatureOfSurface(10, 8));
    }

    [Fact]
    public void UnderwaterAwashRock_FirstRowOf101_1236()
    {
        // unknown | 2, or not present | 3, 4, 5, or unknown | not present
        var rows = S158Part101LinkedTables.UnderwaterAwashRockCombinations;
        var row = rows[0];

        Assert.Equal(8, rows.Count);
        Assert.Equal(S158SoundingCondition.Unknown, row.ValueOfSounding);
        Assert.True(row.QualityOfVerticalMeasurement.Matches(present: true, 2));
        Assert.True(row.QualityOfVerticalMeasurement.Matches(present: false, null));
        Assert.False(row.QualityOfVerticalMeasurement.Matches(present: true, 1));
        Assert.True(row.WaterLevelEffect.Matches(present: true, 4));
        Assert.True(row.WaterLevelEffect.Matches(present: true, null));
        Assert.False(row.WaterLevelEffect.Matches(present: false, null));
        Assert.False(row.WaterLevelEffect.Matches(present: true, 1));
        Assert.True(row.TechniqueOfVerticalMeasurement.Matches(present: false, null));
        Assert.False(row.TechniqueOfVerticalMeasurement.Matches(present: true, 1));
        Assert.Same(S158ValueCondition.Optional, row.CategoryOfWreck);
    }

    [Fact]
    public void UnderwaterAwashRock_GroupedRow_InheritsSounding()
    {
        // Row 4 of 101_1236 leaves valueOfSounding blank under "< 0".
        var row = S158Part101LinkedTables.UnderwaterAwashRockCombinations[3];

        Assert.Equal(S158SoundingCondition.Negative, row.ValueOfSounding);
        Assert.True(row.ValueOfSounding.Matches(present: true, -0.5));
        Assert.False(row.ValueOfSounding.Matches(present: true, 0));
        Assert.Equal([7], row.QualityOfVerticalMeasurement.Values);
    }

    [Fact]
    public void SoundingTables_HaveTheirRowCounts()
    {
        Assert.Equal(11, S158Part101LinkedTables.WreckCombinations.Count);
        Assert.Equal(8, S158Part101LinkedTables.ObstructionCombinations.Count);
        Assert.Equal(9, S158Part101LinkedTables.MarineFarmCultureCombinations.Count);
        Assert.Equal(
            S158SoundingCondition.NotPresent | S158SoundingCondition.Unknown,
            S158Part101LinkedTables.MarineFarmCultureCombinations[3].ValueOfSounding);
    }

    [Fact]
    public void MandatoryAttributes_ResolveToFeatureCatalogueCodes()
    {
        var table = S158Part101LinkedTables.MandatoryAttributesByTypeCode;

        Assert.Equal(32, table.Count);
        Assert.Equal(S158TypeCategory.Info, table["NonStandardWorkingDay"].Category);
        Assert.Equal([["dateFixed"], ["dateVariable"]], table["NonStandardWorkingDay"].Alternatives);
        Assert.Equal([["maximumDisplayScale", "optimumDisplayScale"]], table["DataCoverage"].Alternatives);
        Assert.True(table.ContainsKey("NavigationalSystemOfMarks"));
    }

    [Fact]
    public void LandAreaBoundaries_ConditionalRowHasWaterLevelEffects()
    {
        var rows = S158Part101LinkedTables.LandAreaBoundaries;

        Assert.Equal(3, rows.Count);
        Assert.Null(rows[0].WaterLevelEffects);
        Assert.Equal(S158Primitives.Curve | S158Primitives.Surface, rows[2].Primitives);
        Assert.Equal([1, 2, 6], rows[2].WaterLevelEffects?.Order());
        Assert.Contains("PylonBridgeSupport", rows[2].FeatureTypes);
    }

    [Fact]
    public void LightSignalGroups_Match101_1324()
    {
        var table = S158Part101LinkedTables.LightSignalGroups;

        Assert.Equal(6, table.Count);
        Assert.Equal("(1)", table[6]);
        Assert.Equal("()", table[28]);
    }
}
