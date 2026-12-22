using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

public class ValidationReportCombineTests
{
    [Fact]
    public void Combine_KeepsFindingsInOrderAndAddsTheCounts()
    {
        var first = Report("A-1", rulesEvaluated: 3);
        var second = Report("B-1", rulesEvaluated: 4);

        var combined = ValidationReport.Combine(first, second, ValidationReport.Empty);

        Assert.Equal(["A-1", "B-1"], combined.Findings.Select(f => f.RuleId));
        Assert.Equal(7, combined.RulesEvaluated);
        Assert.Equal(2, combined.RulesWithFindings);
        Assert.Equal(["A-1", "B-1"], combined.Rules.Select(r => r.RuleId));
    }

    [Fact]
    public void Combine_DescribesARuleInTwoReportsOnce()
    {
        var combined = ValidationReport.Combine(Report("A-1", 1), Report("A-1", 1));

        Assert.Equal(2, combined.Findings.Count);
        Assert.Single(combined.Rules);
    }

    private static ValidationReport Report(string ruleId, int rulesEvaluated) => new(
        [new ValidationFinding { RuleId = ruleId, Severity = ValidationSeverity.Error, Message = "Problem." }],
        rulesEvaluated,
        1)
    {
        Rules = [new ValidationRuleInfo(ruleId, "Description")],
    };
}
