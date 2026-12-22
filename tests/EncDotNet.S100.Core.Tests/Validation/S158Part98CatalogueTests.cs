using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

/// <summary>
/// Checks the generated S-158:98 Ed 1.0.0 check catalogue and its linked
/// tables against counts and rows read from the IHO check list.
/// </summary>
public class S158Part98CatalogueTests
{
    [Fact]
    public void Catalogue_HasLiveChecks_ByClass()
    {
        var all = S158Part98Checks.All;

        Assert.Equal(18, all.Count);
        Assert.Equal(all.Count, all.Select(c => c.CheckId).Distinct().Count());
        Assert.Equal(4, all.Count(c => c.Classification == S158CheckClassification.CriticalError));
        Assert.Equal(7, all.Count(c => c.Classification == S158CheckClassification.Error));
        Assert.Equal(7, all.Count(c => c.Classification == S158CheckClassification.Warning));
    }

    [Fact]
    public void CriticalChecks_AreOverlapsAndDatums()
    {
        Assert.Equal(
            ["98_3001", "98_3003", "98_7001", "98_7002"],
            S158Part98Checks.All.Where(c => c.Severity == ValidationSeverity.Critical).Select(c => c.CheckId));
    }

    [Fact]
    public void Checks_ByInput_MatchCheckList()
    {
        int Count(S158Part98Input input) => S158Part98Checks.All.Count(c => c.Input == input);

        Assert.Equal(5, Count(S158Part98Input.Dataset));
        Assert.Equal(2, Count(S158Part98Input.DatasetsOfOneProduct));
        Assert.Equal(6, Count(S158Part98Input.DatasetsOfDifferentProducts));
        Assert.Equal(1, Count(S158Part98Input.DiscoveryMetadata));
        Assert.Equal(1, Count(S158Part98Input.ExchangeSet));
        Assert.Equal(2, Count(S158Part98Input.ExchangeCatalogue));
        Assert.Equal(["98_5002"], S158Part98Checks.All.Where(c => c.Input is null).Select(c => c.CheckId));
    }

    [Fact]
    public void Check_98_7002_ComparesDatumsOfThreeProducts()
    {
        var check = S158Part98Checks.Get("98_7002");

        Assert.Equal("S98_Dev7010", check.DevId);
        Assert.False(check.AppliesToAllProducts);
        Assert.Equal(["S-101", "S-102", "S-104"], check.Products);
        Assert.Equal(S158Part98Input.DatasetsOfDifferentProducts, check.Input);
        Assert.Equal(["S-98"], check.StandardsDocuments);
        Assert.Equal("D-1.1, D-2.2", check.ClauseReference);
        Assert.Null(check.LinkedTable);
        Assert.Empty(check.Notes);
        Assert.Equal("1.8.0", check.Introduced);
        Assert.Null(check.Modified);
    }

    [Fact]
    public void Check_GivesRuleIdSeverityAndReference()
    {
        var check = S158Part98Checks.Get("98_7001");

        Assert.Equal("S158-98-98_7001", check.RuleId);
        Assert.Equal(ValidationSeverity.Critical, check.Severity);
        Assert.Equal(
            new ValidationCheckReference("S-158:98", "1.0.0", "98_7001", "S-98 D-1.1, D-2.2"),
            check.ToReference());
    }

    [Fact]
    public void Check_WithoutStandardsReference_HasNoClause()
    {
        var check = S158Part98Checks.Get("98_4001");

        Assert.Empty(check.StandardsDocuments);
        Assert.Null(check.ClauseReference);
        Assert.Null(check.ToReference().Clause);
    }

    [Fact]
    public void Check_ForAllProducts_NamesNone()
    {
        var check = S158Part98Checks.Get("98_1001");

        Assert.True(check.AppliesToAllProducts);
        Assert.Empty(check.Products);
        Assert.Equal(["S-98", "S-98 Annex A", "S-100 Part 10c"], check.StandardsDocuments);

        // The list leaves the products of 98_5002 blank.
        Assert.False(S158Part98Checks.Get("98_5002").AppliesToAllProducts);
        Assert.Empty(S158Part98Checks.Get("98_5002").Products);
    }

    [Fact]
    public void Checks_CiteLinkedTablesAndNotes()
    {
        Assert.Equal(
            [
                ("98_2001", "DataDynamicity"),
                ("98_3001", "OverlapNotes"),
                ("98_3002", "OverlapNotes"),
                ("98_3003", "OverlapNotes"),
                ("98_7007", "Datums"),
            ],
            S158Part98Checks.All.Where(c => c.LinkedTable is not null).Select(c => (c.CheckId, c.LinkedTable ?? "")));

        Assert.Equal(
            [S158Part98Note.SuccessiveForecasts, S158Part98Note.FillValueCells],
            S158Part98Checks.Get("98_3001").Notes);
        Assert.Equal(
            [S158Part98Note.SuccessiveForecasts, S158Part98Note.BoundingBoxTolerance, S158Part98Note.NoDataCoverageRegions],
            S158Part98Checks.Get("98_3002").Notes);
        Assert.Equal([S158Part98Note.NoDataCoverageRegions], S158Part98Checks.Get("98_3003").Notes);
        Assert.Equal([S158Part98Note.OutsideDomainExtent], S158Part98Checks.Get("98_7007").Notes);
    }

    [Fact]
    public void LinkedTables_HaveCodesAndTolerances()
    {
        Assert.Equal(
            [(2, "astronomicalPrediction"), (3, "analysisOrHybrid"), (5, "hydrodynamicForecast")],
            S158Part98LinkedTables.WaterLevelAdjustmentDynamicities.OrderBy(d => d.Key).Select(d => (d.Key, d.Value)));
        Assert.Equal(0.01, S158Part98LinkedTables.BoundingBoxToleranceDegrees);
        Assert.Equal(5, S158Part98LinkedTables.DefaultVectorOverlapMetres);
    }

    [Fact]
    public void Get_UnknownCheck_Throws()
    {
        Assert.False(S158Part98Checks.TryGet("98_9999", out _));
        Assert.Throws<KeyNotFoundException>(() => S158Part98Checks.Get("98_9999"));
    }
}
