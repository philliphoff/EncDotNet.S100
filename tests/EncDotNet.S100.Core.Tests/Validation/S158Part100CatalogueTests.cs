using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

/// <summary>
/// Checks the generated S-158:100 Ed 1.0.0 check catalogue against counts
/// and rows read from the IHO check list.
/// </summary>
public class S158Part100CatalogueTests
{
    private static IEnumerable<S158Part100Check> DataChecks =>
        S158Part100Checks.All.Where(c => c.Collection == S158Part100Collection.DataChecks);

    [Fact]
    public void Catalogue_HasLiveChecks_ByCollectionAndClass()
    {
        var all = S158Part100Checks.All;
        var data = DataChecks.ToList();
        var productSpecification = all.Where(c => c.Collection == S158Part100Collection.ProductSpecificationChecks).ToList();

        Assert.Equal(412, all.Count);
        Assert.Equal(all.Count, all.Select(c => c.CheckId).Distinct().Count());

        Assert.Equal(324, data.Count);
        Assert.Equal(219, data.Count(c => c.Classification == S158CheckClassification.CriticalError));
        Assert.Equal(82, data.Count(c => c.Classification == S158CheckClassification.Error));
        Assert.Equal(23, data.Count(c => c.Classification == S158CheckClassification.Warning));

        Assert.Equal(88, productSpecification.Count);
        Assert.Equal(31, productSpecification.Count(c => c.Classification == S158CheckClassification.CriticalError));
        Assert.Equal(44, productSpecification.Count(c => c.Classification == S158CheckClassification.Error));
        Assert.Equal(13, productSpecification.Count(c => c.Classification == S158CheckClassification.Warning));
    }

    [Fact]
    public void DataChecks_ByPart_MatchCheckList()
    {
        var byPart = DataChecks.GroupBy(c => c.Part).ToDictionary(g => g.Key, g => g.Count());

        Assert.Equal(111, byPart["10a"]);
        Assert.Equal(66, byPart["10c"]);
        Assert.Equal(57, byPart["17"]);
        Assert.Equal(35, byPart["7"]);
        Assert.Equal(23, byPart["10b"]);
        Assert.Equal(12, byPart["15"]);
        Assert.Equal(12, byPart["5"] + byPart["5a"]);
        Assert.Equal(4, byPart["11"]);
        Assert.Equal(4, byPart["8"]);
        Assert.Equal(324, byPart.Values.Sum());
    }

    [Fact]
    public void Check_100_0004_CitesParts5And5a()
    {
        var check = S158Part100Checks.Get("100_0004");

        Assert.Equal(S158Part100Collection.DataChecks, check.Collection);
        Assert.Equal(S158CheckClassification.CriticalError, check.Classification);
        Assert.Equal(["Part 5", "Part 5a"], check.StandardsDocuments);
        Assert.Equal(["5", "5a"], check.Parts);
        Assert.Equal("5", check.Part);
        Assert.Equal("[5-4.2.7]; [App. 5-A]", check.ClauseReference);
        Assert.Equal("5.2.0", check.Introduced);
        Assert.Null(check.Modified);
        Assert.False(check.IsArcOrSplineCheck);
    }

    [Fact]
    public void Check_GivesRuleIdSeverityAndReference()
    {
        var check = S158Part100Checks.Get("100_0004");

        Assert.Equal("S158-100-100_0004", check.RuleId);
        Assert.Equal(ValidationSeverity.Critical, check.Severity);
        Assert.Equal(
            new ValidationCheckReference("S-158:100", "1.0.0", "100_0004", "S-100 Part 5, Part 5a [5-4.2.7]; [App. 5-A]"),
            check.ToReference());
        Assert.Equal("S-100 Part 5a", S158Part100Checks.Get("100_0002").ToReference().Clause);
    }

    [Fact]
    public void ForParts_ReturnsDataChecksThatCiteAnyPart()
    {
        Assert.Equal(66, S158Part100Checks.ForParts("10c").Count);
        Assert.Equal(23, S158Part100Checks.ForParts("10b").Count);
        // 57 + 12: 100_0261 cites both Parts and is returned once.
        Assert.Equal(69, S158Part100Checks.ForParts("15", "17").Count);
        Assert.Contains(S158Part100Checks.ForParts("17"), c => c.CheckId == "100_0261");
        Assert.Empty(S158Part100Checks.ForParts());
    }

    [Fact]
    public void Coverage_CountsSourceChecksAndCoveredChecks()
    {
        var scope = S158Part100Checks.ForParts("10b");
        var coverage = S158Part100Checks.Coverage(
            "Pack",
            scope,
            [scope[0].ToReference(), null, new ValidationCheckReference("S-58", "8.0.0", scope[2].CheckId)],
            [scope[1].CheckId]);

        Assert.Equal("S-158:100", coverage.Standard);
        Assert.Equal(2, coverage.Implemented);
        Assert.Equal(23, coverage.Total);
        Assert.Contains(scope[2].CheckId, coverage.NotImplemented);
    }

    [Fact]
    public void Check_WithoutClause_HasNullClauseReference()
    {
        var check = S158Part100Checks.Get("100_0002");

        Assert.Equal("S100_Dev0162", check.DevId);
        Assert.Null(check.ClauseReference);
        Assert.Equal("Logical Consistency", check.DataQualityMeasure);
    }

    [Fact]
    public void ProductSpecificationCheck_IsInCollectionB()
    {
        var check = S158Part100Checks.Get("100_5001");

        Assert.Equal(S158Part100Collection.ProductSpecificationChecks, check.Collection);
        Assert.Equal("1", check.Part);
        Assert.False(S158Part100Checks.AppliesToS101(check));
    }

    [Fact]
    public void Catalogue_ExcludesUnknownIds()
    {
        Assert.False(S158Part100Checks.TryGet("100_9999", out _));
        Assert.Throws<KeyNotFoundException>(() => S158Part100Checks.Get("100_9999"));
    }

    [Fact]
    public void ArcOrSplineChecks_AreTheArcCircleAndSplineChecks()
    {
        string[] expected =
        [
            "100_0027", "100_0028", "100_0029", // S100_ArcByCenterPoint (Part 7)
            "100_0127", "100_0128", "100_0129", // SEGH-INTP 7, CIPM/ARPM (Part 10a)
            "100_0130", "100_0131", "100_0132", "100_0133", "100_0134", // splines, PSPL/SPLI (Part 10a)
            "100_0171", // GML CircleByCenterPoint / ArcByCenterPoint (Part 10b)
        ];

        Assert.Equal(expected, S158Part100Checks.All.Where(c => c.IsArcOrSplineCheck).Select(c => c.CheckId));
    }

    [Fact]
    public void ForS101_FollowsS158Part101Section5()
    {
        var forS101 = S158Part100Checks.ForS101;
        var byPart = forS101.GroupBy(c => c.Part).ToDictionary(g => g.Key, g => g.Count());

        Assert.All(forS101, c => Assert.Equal(S158Part100Collection.DataChecks, c.Collection));
        Assert.All(forS101, c => Assert.False(c.IsArcOrSplineCheck));
        Assert.DoesNotContain(forS101, c => c.Parts.Any(p => p is "8" or "10b" or "10c"));

        // Part 7 less its 3 arc checks, Part 10a less its 8 arc/spline checks.
        Assert.Equal(32, byPart["7"]);
        Assert.Equal(103, byPart["10a"]);
        Assert.Equal(12, byPart["5"] + byPart["5a"]);
        Assert.Equal(4, byPart["11"]);
        Assert.Equal(57, byPart["17"]);
        // 100_0261 cites Parts 15 and 17; the other Part 15 checks don't apply.
        Assert.Equal(["100_0261"], forS101.Where(c => c.Part == "15").Select(c => c.CheckId));
        Assert.Equal(209, forS101.Count);

        Assert.Equal(forS101, S158Part100Checks.All.Where(S158Part100Checks.AppliesToS101));
    }

    [Theory]
    [InlineData("100_0027")] // arc
    [InlineData("100_0130")] // spline
    [InlineData("100_0047")] // Part 8
    [InlineData("100_0165")] // Part 10b
    public void ForS101_ExcludesCheck(string checkId)
    {
        Assert.False(S158Part100Checks.AppliesToS101(S158Part100Checks.Get(checkId)));
    }

    [Theory]
    [InlineData("100_0001")] // Part 5
    [InlineData("100_0015")] // Part 7 curve interpolation, not arc-specific
    [InlineData("100_0107")] // Part 10a ARCS: association roles, not arcs
    [InlineData("100_0252")] // Part 11
    public void ForS101_IncludesCheck(string checkId)
    {
        Assert.True(S158Part100Checks.AppliesToS101(S158Part100Checks.Get(checkId)));
    }
}
