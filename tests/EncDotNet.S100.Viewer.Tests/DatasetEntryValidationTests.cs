using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Unit tests for the validation surface added to
/// <see cref="DatasetEntry"/> and the
/// <see cref="ValidationFindingViewModel"/> wrapper. These tests do not
/// touch Avalonia — they exercise pure view-model logic so they can run
/// on any CI without a display.
/// </summary>
public class DatasetEntryValidationTests
{
    private static ValidationFinding Finding(string ruleId, ValidationSeverity severity,
        string message = "msg", string? relatedFeatureId = null, string? expectedBy = null)
        => new()
        {
            RuleId = ruleId,
            Severity = severity,
            Message = message,
            RelatedFeatureId = relatedFeatureId,
            ExpectedBy = expectedBy,
        };

    private static ValidationReport ReportOf(params ValidationFinding[] findings)
        => new(findings.ToArray(), RulesEvaluated: findings.Length,
            RulesWithFindings: findings.Length);

    [Fact]
    public void Defaults_AreNotCheckedYet()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");

        Assert.Null(entry.Validation);
        Assert.Equal(DatasetValidationState.NotLoaded, entry.ValidationState);
        Assert.False(entry.HasValidationFindings);
        Assert.False(entry.HasRowBadge);
        Assert.Equal(0, entry.ValidationFindingCount);
        Assert.Empty(entry.Findings);
        Assert.StartsWith("Not checked yet.", entry.ValidationEmptyStateMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void EachState_HasItsOwnEmptyStateMessage()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");
        var messages = new List<string> { entry.ValidationEmptyStateMessage };

        entry.BeginValidation();
        Assert.Equal(DatasetValidationState.Checking, entry.ValidationState);
        messages.Add(entry.ValidationEmptyStateMessage);

        entry.FailValidation();
        Assert.Equal(DatasetValidationState.Failed, entry.ValidationState);
        messages.Add(entry.ValidationEmptyStateMessage);

        entry.SetValidationReport(null);
        Assert.Equal(DatasetValidationState.NoRulePack, entry.ValidationState);
        messages.Add(entry.ValidationEmptyStateMessage);

        entry.SetValidationReport(new ValidationReport([], RulesEvaluated: 24, RulesWithFindings: 0));
        Assert.Equal(DatasetValidationState.Ready, entry.ValidationState);
        Assert.Contains("24", entry.ValidationEmptyStateMessage, StringComparison.Ordinal);
        messages.Add(entry.ValidationEmptyStateMessage);

        Assert.Equal(5, messages.Distinct().Count());
    }

    [Fact]
    public void BeginValidation_KeepsAnEarlierReport()
    {
        var entry = new DatasetEntry("/tmp/x.000", "S-57");
        entry.SetValidationReport(ReportOf(Finding("R1", ValidationSeverity.Error)));

        entry.BeginValidation();

        Assert.Equal(DatasetValidationState.Ready, entry.ValidationState);
        Assert.True(entry.HasRowBadge);
    }

    [Fact]
    public void Unloading_AbandonsARunningCheck()
    {
        var entry = new DatasetEntry("/tmp/x.000", "S-57") { IsLoaded = true };
        entry.BeginValidation();

        entry.IsLoaded = false;

        Assert.Equal(DatasetValidationState.NotLoaded, entry.ValidationState);
    }

    [Fact]
    public void FailAndReset_DropTheReport()
    {
        var entry = new DatasetEntry("/tmp/x.000", "S-57");
        entry.SetValidationReport(ReportOf(Finding("R1", ValidationSeverity.Error)));

        entry.FailValidation();
        Assert.Null(entry.Validation);
        Assert.False(entry.HasRowBadge);

        entry.SetValidationReport(ReportOf(Finding("R1", ValidationSeverity.Error)));
        entry.ResetValidation();
        Assert.Null(entry.Validation);
        Assert.Equal(DatasetValidationState.NotLoaded, entry.ValidationState);
    }

    [Theory]
    [InlineData(1, 5, 1, "1 critical finding")]
    [InlineData(2, 5, 2, "2 critical findings")]
    [InlineData(0, 1, 1, "1 error finding")]
    [InlineData(0, 5, 5, "5 error findings")]
    public void RowBadge_CountsCriticalElseError(int criticals, int errors, int count, string tooltip)
    {
        var entry = new DatasetEntry("/tmp/x.000", "S-57");

        entry.SetValidationReport(ReportOf([
            .. Enumerable.Repeat(Finding("C", ValidationSeverity.Critical), criticals),
            .. Enumerable.Repeat(Finding("E", ValidationSeverity.Error), errors),
            Finding("W", ValidationSeverity.Warning)]));

        Assert.True(entry.HasRowBadge);
        Assert.Equal(count, entry.RowBadgeCount);
        Assert.Equal(tooltip, entry.RowBadgeTooltip);
    }

    [Fact]
    public void SetValidationReport_WithErrorsAndWarnings_PopulatesCountsAndBadgeFlags()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");
        var observed = new List<string?>();
        entry.PropertyChanged += (_, e) => observed.Add(e.PropertyName);

        entry.SetValidationReport(ReportOf(
            Finding("S125-R-1.1", ValidationSeverity.Error),
            Finding("S125-R-1.2", ValidationSeverity.Warning),
            Finding("S125-R-1.3", ValidationSeverity.Warning),
            Finding("S125-R-1.4", ValidationSeverity.Info)));

        Assert.Equal(DatasetValidationState.Ready, entry.ValidationState);
        Assert.True(entry.HasValidationFindings);
        Assert.Equal(4, entry.ValidationFindingCount);
        Assert.Equal(1, entry.ValidationErrorCount);
        Assert.Equal(2, entry.ValidationWarningCount);
        Assert.Equal(1, entry.ValidationInfoCount);
        Assert.True(entry.BadgeIsError);
        Assert.False(entry.BadgeIsWarning);
        Assert.False(entry.BadgeIsInfo);
        Assert.Equal(4, entry.Findings.Count);
        Assert.Contains(nameof(DatasetEntry.ValidationFindingCount), observed);
        Assert.Contains(nameof(DatasetEntry.HasValidationFindings), observed);
    }

    [Fact]
    public void SetValidationReport_WithCritical_SelectsCriticalBadgeAndCountsExpectedApart()
    {
        var entry = new DatasetEntry("/tmp/x.000", "S-57");

        entry.SetValidationReport(ReportOf(
            Finding("S58-1504a", ValidationSeverity.Critical),
            Finding("S58-2000", ValidationSeverity.Error, expectedBy: "S-65 Annex C §4.8.10"),
            Finding("S58-2000", ValidationSeverity.Error)));

        Assert.Equal(3, entry.ValidationFindingCount);
        Assert.Equal(1, entry.ValidationCriticalCount);
        Assert.Equal(1, entry.ValidationErrorCount);
        Assert.Equal(1, entry.ValidationExpectedCount);
        Assert.True(entry.BadgeIsCritical);
        Assert.False(entry.BadgeIsError);
        Assert.Contains("critical: 1", entry.ValidationCountsSummary);
        Assert.Contains("expected: 1", entry.ValidationCountsSummary);
    }

    [Fact]
    public void SetValidationReport_WithOnlyExpectedFindings_SelectsInfoBadge()
    {
        var entry = new DatasetEntry("/tmp/x.000", "S-57");

        entry.SetValidationReport(ReportOf(
            Finding("S58-2000", ValidationSeverity.Error, expectedBy: "S-65 Annex C §4.8.10")));

        Assert.Equal(0, entry.ValidationErrorCount);
        Assert.Equal(1, entry.ValidationExpectedCount);
        Assert.False(entry.BadgeIsError);
        Assert.True(entry.BadgeIsInfo);
    }

    [Fact]
    public void ValidationFindingViewModel_ExpectedFinding_IsGreyedAndNamesClause()
    {
        var vm = new ValidationFindingViewModel(
            Finding("S58-2000", ValidationSeverity.Error, expectedBy: "S-65 Annex C §4.8.10"));

        Assert.True(vm.IsExpected);
        Assert.False(vm.IsError);
        Assert.Contains("S-65 Annex C §4.8.10", vm.ExpectedByLine);
        Assert.Contains("(expected)", vm.SeverityLabel);
    }

    [Fact]
    public void SetValidationReport_WithOnlyWarnings_SelectsWarningBadge()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");

        entry.SetValidationReport(ReportOf(
            Finding("R1", ValidationSeverity.Warning),
            Finding("R2", ValidationSeverity.Info)));

        Assert.False(entry.BadgeIsError);
        Assert.True(entry.BadgeIsWarning);
        Assert.False(entry.BadgeIsInfo);
        Assert.False(entry.HasRowBadge);
        Assert.Empty(entry.RowBadgeTooltip);
    }

    [Fact]
    public void SetValidationReport_WithOnlyInfo_SelectsInfoBadge()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");

        entry.SetValidationReport(ReportOf(Finding("R1", ValidationSeverity.Info)));

        Assert.False(entry.BadgeIsError);
        Assert.False(entry.BadgeIsWarning);
        Assert.True(entry.BadgeIsInfo);
    }

    [Fact]
    public void SetValidationReport_Empty_ShowsNoFindingsEmptyState()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");

        entry.SetValidationReport(ValidationReport.Empty);

        Assert.Equal(DatasetValidationState.Ready, entry.ValidationState);
        Assert.False(entry.HasValidationFindings);
        Assert.Equal(0, entry.ValidationFindingCount);
        // The "no findings" message must not include the spec name —
        // that's reserved for the "no rule pack" empty state.
        Assert.DoesNotContain("S-125", entry.ValidationEmptyStateMessage);
    }

    [Fact]
    public void SetValidationReport_Null_ResetsToNoRulePackState()
    {
        var entry = new DatasetEntry("/tmp/x.gml", "S-125");
        entry.SetValidationReport(ReportOf(Finding("R1", ValidationSeverity.Error)));
        Assert.True(entry.HasValidationFindings);

        entry.SetValidationReport(null);

        Assert.Null(entry.Validation);
        Assert.Equal(DatasetValidationState.NoRulePack, entry.ValidationState);
        Assert.False(entry.HasValidationFindings);
        Assert.Equal(0, entry.ValidationFindingCount);
        Assert.Empty(entry.Findings);
        Assert.Contains("S-125", entry.ValidationEmptyStateMessage);
    }

    [Theory]
    [InlineData(ValidationSeverity.Critical, "Critical", "ShieldError", false, false, false)]
    [InlineData(ValidationSeverity.Error, "Error", "ErrorCircle", true, false, false)]
    [InlineData(ValidationSeverity.Warning, "Warning", "Warning", false, true, false)]
    [InlineData(ValidationSeverity.Info, "Info", "Info", false, false, true)]
    public void ValidationFindingViewModel_MapsSeverityToIconAndFlags(
        ValidationSeverity severity, string expectedClass, string expectedIcon,
        bool isError, bool isWarning, bool isInfo)
    {
        var vm = new ValidationFindingViewModel(Finding("R1", severity));

        Assert.Equal(expectedClass, vm.SeverityClass);
        Assert.Equal(expectedIcon, vm.SeverityIcon);
        Assert.Equal(isError, vm.IsError);
        Assert.Equal(isWarning, vm.IsWarning);
        Assert.Equal(isInfo, vm.IsInfo);
        Assert.Equal(severity == ValidationSeverity.Critical, vm.IsCritical);
        Assert.False(vm.IsExpected);
        Assert.Equal(string.Empty, vm.ExpectedByLine);
    }

    [Fact]
    public void ValidationFindingViewModel_NoRelatedFeature_HidesRelatedLine()
    {
        var vm = new ValidationFindingViewModel(Finding("R1", ValidationSeverity.Error));

        Assert.False(vm.HasRelatedFeature);
        Assert.Equal(string.Empty, vm.RelatedFeatureLine);
    }

    [Fact]
    public void ValidationFindingViewModel_WithRelatedFeature_FormatsLine()
    {
        var vm = new ValidationFindingViewModel(
            Finding("R1", ValidationSeverity.Warning, relatedFeatureId: "BUOYAGE.42"));

        Assert.True(vm.HasRelatedFeature);
        Assert.Contains("BUOYAGE.42", vm.RelatedFeatureLine);
    }
}
