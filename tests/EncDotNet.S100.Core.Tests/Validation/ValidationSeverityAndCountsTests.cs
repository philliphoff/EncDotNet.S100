using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

/// <summary>
/// Tests for <see cref="ValidationSeverity"/> ordering, <see cref="ValidationCounts"/>
/// and how <see cref="ValidationFinding.ExpectedBy"/> keeps a finding out of
/// the pass/fail decision (docs/design/enc-validation-checks.md §4.1).
/// </summary>
public class ValidationSeverityAndCountsTests
{
    private static ValidationFinding Finding(ValidationSeverity severity, string? expectedBy = null) =>
        new() { RuleId = "r", Severity = severity, Message = "m", ExpectedBy = expectedBy };

    [Fact]
    public void Severity_IsOrderedInfoWarningErrorCritical()
    {
        Assert.True(ValidationSeverity.Info < ValidationSeverity.Warning);
        Assert.True(ValidationSeverity.Warning < ValidationSeverity.Error);
        Assert.True(ValidationSeverity.Error < ValidationSeverity.Critical);
        Assert.Equal(
            [ValidationSeverity.Info, ValidationSeverity.Warning, ValidationSeverity.Error, ValidationSeverity.Critical],
            Enum.GetValues<ValidationSeverity>().Order());
    }

    [Fact]
    public void Count_SplitsBySeverity()
    {
        var counts = ValidationCounts.Count([
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Error),
            Finding(ValidationSeverity.Error),
            Finding(ValidationSeverity.Warning),
            Finding(ValidationSeverity.Info)]);

        Assert.Equal(new ValidationCounts(Critical: 1, Error: 2, Warning: 1, Info: 1, Expected: 0), counts);
        Assert.Equal(5, counts.Total);
        Assert.Equal(2, counts.Of(ValidationSeverity.Error));
    }

    [Fact]
    public void Count_ExpectedFindingsAreCountedApart()
    {
        var counts = ValidationCounts.Count([
            Finding(ValidationSeverity.Critical, expectedBy: "S-65 Annex C §4.8.10"),
            Finding(ValidationSeverity.Error, expectedBy: "S-65 Annex C §4.8.10"),
            Finding(ValidationSeverity.Warning)]);

        Assert.Equal(0, counts.Critical);
        Assert.Equal(0, counts.Error);
        Assert.Equal(1, counts.Warning);
        Assert.Equal(2, counts.Expected);
        Assert.Equal(1, counts.Unexpected);
        Assert.Equal(3, counts.Total);
    }

    [Theory]
    [InlineData(ValidationSeverity.Critical, false, true)]
    [InlineData(ValidationSeverity.Error, false, true)]
    [InlineData(ValidationSeverity.Warning, false, false)]
    [InlineData(ValidationSeverity.Warning, true, true)]
    [InlineData(ValidationSeverity.Info, false, false)]
    [InlineData(ValidationSeverity.Info, true, false)]
    public void Fails_BySeverityAndStrict(ValidationSeverity severity, bool strict, bool fails)
    {
        var report = new ValidationReport([Finding(severity)], RulesEvaluated: 1, RulesWithFindings: 1);

        Assert.Equal(fails, report.Fails(strict));
        Assert.False(report.IsValid);
    }

    [Theory]
    [InlineData(ValidationSeverity.Critical)]
    [InlineData(ValidationSeverity.Error)]
    [InlineData(ValidationSeverity.Warning)]
    public void Fails_IgnoresExpectedFindings(ValidationSeverity severity)
    {
        var report = new ValidationReport(
            [Finding(severity, expectedBy: "S-65 Annex C §4.8.10")], RulesEvaluated: 1, RulesWithFindings: 1);

        Assert.False(report.Fails(strict: true));
        Assert.True(report.IsValid);
        Assert.True(report.Findings[0].IsExpected);
        Assert.Equal(1, report.Counts.Expected);
    }

    [Fact]
    public void Builder_WithSourceCheck_SetsRuleSourceCheck()
    {
        var check = new ValidationCheckReference("S-58", "8.0.0", "1504a", Clause: "S-57 Appendix B.1 §3.4");
        var rule = ValidationRuleBuilder.RuleFor<int>("S58-1504a")
            .WithSeverity(ValidationSeverity.Critical)
            .WithSourceCheck(check)
            .Check(_ => true)
            .Build();

        Assert.Equal(check, rule.SourceCheck);
        Assert.Equal(ValidationSeverity.Critical, rule.DefaultSeverity);
        Assert.Equal("S-58 Ed 8.0.0 check 1504a", check.ToString());
    }

    [Fact]
    public void Builder_WithoutSourceCheck_LeavesItNull()
    {
        var rule = ValidationRuleBuilder.RuleFor<int>("S101-R-1.1").Check(_ => true).Build();

        Assert.Null(rule.SourceCheck);
    }
}
