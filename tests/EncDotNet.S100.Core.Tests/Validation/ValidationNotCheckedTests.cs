using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Core.Tests.Validation;

/// <summary>
/// <see cref="ValidationReport.NotChecked"/> and
/// <see cref="ValidationFinding.RelatedDatasets"/>, which rules over several
/// datasets use (<c>docs/design/s158-98-interoperability-checks.md</c> §3.4, §4).
/// </summary>
public class ValidationNotCheckedTests
{
    private static readonly ValidationRuleSet<string> Rules = new(
        ValidationRuleBuilder.RuleFor<string>("T-1")
            .Yield((model, context) =>
            {
                context.ReportNotChecked(new ValidationNotChecked { RuleId = "T-1", Reason = $"{model} has no datum.", DatasetIds = [model] });
                return [];
            })
            .Build());

    [Fact]
    public void A_check_that_could_not_be_made_is_reported_and_does_not_fail_the_report()
    {
        var report = Rules.Run("a.h5");

        var notChecked = Assert.Single(report.NotChecked);
        Assert.Equal("T-1", notChecked.RuleId);
        Assert.Equal(["a.h5"], notChecked.DatasetIds);
        Assert.Empty(report.Findings);
        Assert.True(report.IsValid);
        Assert.False(report.Fails(strict: true));
    }

    [Fact]
    public void Runs_that_share_a_context_keep_their_own_unmade_checks()
    {
        var context = new ValidationContext { ReferenceTime = DateTimeOffset.UnixEpoch };

        var first = Rules.Run("a.h5", context);
        var second = Rules.Run("b.h5", context);

        Assert.Equal(["a.h5"], Assert.Single(first.NotChecked).DatasetIds);
        Assert.Equal(["b.h5"], Assert.Single(second.NotChecked).DatasetIds);
    }

    [Fact]
    public void The_rule_sees_the_callers_context()
    {
        var services = new Services();
        var reference = DateTimeOffset.UnixEpoch;
        ValidationContext? seen = null;
        var rules = new ValidationRuleSet<string>(
            ValidationRuleBuilder.RuleFor<string>("T-2").Yield((_, context) => { seen = context; return []; }).Build());

        rules.Run("a", new ValidationContext { ReferenceTime = reference, Services = services });

        Assert.Equal(reference, seen?.ReferenceTime);
        Assert.Same(services, seen?.Services);
    }

    [Fact]
    public void Findings_about_one_dataset_have_no_related_datasets_and_compare_equal()
    {
        static ValidationFinding Finding() => new() { RuleId = "T-1", Severity = ValidationSeverity.Error, Message = "m", DatasetId = "a" };

        Assert.Empty(Finding().RelatedDatasets);
        Assert.Equal(Finding(), Finding());
        Assert.NotEqual(Finding(), Finding() with { RelatedDatasets = [new ValidationDatasetReference("b", "7")] });
    }

    private sealed class Services : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
