using EncDotNet.S100.Datasets.S123.Validation;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S123.Tests.Validation;

/// <summary>
/// The S-123 validation rules (S-123 PS §4.5, §4.6, §7.5, §7.7, §7.8 and
/// Feature Catalogue Edition 2.0.0 constraints) against the synthetic
/// valid and invalid fixtures.
/// </summary>
public class S123RadioServicesRulesTests
{
    private static ValidationReport Run(string name) =>
        S123RadioServicesRules.Validate(TestData.Typed(name));

    [Fact]
    public void ValidFixture_HasNoErrorsOrWarnings()
    {
        var report = Run("radio_services.gml");

        Assert.Empty(report.FindingsOfSeverity(ValidationSeverity.Error));
        Assert.Empty(report.FindingsOfSeverity(ValidationSeverity.Warning));
    }

    [Theory]
    [InlineData("S123-R-7.5", ValidationSeverity.Error)]
    [InlineData("S123-R-4.6", ValidationSeverity.Error)]
    [InlineData("S123-R-7.7", ValidationSeverity.Error)]
    [InlineData("S123-R-7.7-REF", ValidationSeverity.Error)]
    [InlineData("S123-R-FC-ROLE", ValidationSeverity.Warning)]
    [InlineData("S123-R-FC-NAVTEX", ValidationSeverity.Error)]
    [InlineData("S123-R-FC-MMSI", ValidationSeverity.Warning)]
    [InlineData("S123-R-7.8", ValidationSeverity.Warning)]
    public void InvalidFixture_RaisesRule(string ruleId, ValidationSeverity severity)
    {
        var report = Run("radio_invalid.gml");

        var findings = report.Findings.Where(f => f.RuleId == ruleId).ToList();
        Assert.NotEmpty(findings);
        Assert.All(findings, f => Assert.Equal(severity, f.Severity));
    }

    [Fact]
    public void InvalidFixture_ReportsEachMissingMandatoryAttribute()
    {
        var report = Run("radio_invalid.gml");

        var messages = report.Findings.Where(f => f.RuleId == "S123-R-7.5").Select(f => f.Message).ToList();
        Assert.Contains(messages, m => m.Contains("isMRCC", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("acceptAMVER", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("idNAVAREA", StringComparison.Ordinal));
    }

    [Fact]
    public void Default_ListsEveryRule()
    {
        Assert.Equal(11, S123RadioServicesRules.Default.Rules.Count);
    }
}
