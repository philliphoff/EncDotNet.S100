using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

/// <summary>Tests for <see cref="ValidationCatalogueCoverage"/>.</summary>
public class ValidationCatalogueCoverageTests
{
    [Fact]
    public void Counts_implemented_and_total_checks_by_class_most_severe_first()
    {
        var coverage = new ValidationCatalogueCoverage(
            "S-58",
            "8.0.0",
            "Pack",
            [("1", ValidationSeverity.Warning), ("2", ValidationSeverity.Critical), ("3", ValidationSeverity.Critical), ("4", ValidationSeverity.Error)],
            ["2", "4", "99"]);

        Assert.Equal(
            [new(ValidationSeverity.Critical, 1, 2), new(ValidationSeverity.Error, 1, 1), new ValidationCheckCount(ValidationSeverity.Warning, 0, 1)],
            coverage.Classes);
        Assert.Equal(2, coverage.Implemented);
        Assert.Equal(4, coverage.Total);
        Assert.Equal(["1", "3"], coverage.NotImplemented);
        Assert.Equal(("S-58", "8.0.0", "Pack"), (coverage.Standard, coverage.Edition, coverage.RulePack));
    }

    [Fact]
    public void A_check_listed_twice_counts_once()
    {
        var coverage = new ValidationCatalogueCoverage("S", "1", "P", [("1", ValidationSeverity.Error), ("1", ValidationSeverity.Error)], ["1", "1"]);

        Assert.Equal(1, coverage.Total);
        Assert.Equal(1, coverage.Implemented);
    }
}
