using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The Datasets row's Critical badge (#1828): a dataset with Critical
/// findings still loads and draws, and its row shows their count. Expected
/// findings (<see cref="ValidationFinding.ExpectedBy"/>) don't count.
/// </summary>
public sealed class CriticalFindingsBadgeViewTests
{
    private static ValidationReport ReportOf(params ValidationFinding[] findings)
        => new(findings, RulesEvaluated: findings.Length, RulesWithFindings: findings.Length);

    private static ValidationFinding Finding(ValidationSeverity severity, string? expectedBy = null)
        => new() { RuleId = "S58-1504a", Severity = severity, Message = "m", ExpectedBy = expectedBy };

    private static ListBoxItem Row(ViewHost host, DatasetEntry entry)
        => host.Find<ListBoxItem>(item => ReferenceEquals(item.DataContext, entry));

    [AvaloniaFact]
    public void A_row_with_critical_findings_shows_their_count()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var critical = datasets.Add("/data/US5SEAFL.000", "S-57");
        critical.SetValidationReport(ReportOf(
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Critical, expectedBy: "S-65 Annex C §4.8.10"),
            Finding(ValidationSeverity.Error)));
        var errorsOnly = datasets.Add("/data/US5SEAFM.000", "S-57");
        errorsOnly.SetValidationReport(ReportOf(Finding(ValidationSeverity.Error)));

        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));

        var badge = host.Find<Border>("Datasets.Row.CriticalFindings", Row(host, critical));
        Assert.True(badge.IsEffectivelyVisible);
        Assert.Equal("2", Assert.IsType<TextBlock>(badge.Child).Text);
        Assert.Equal(critical.ValidationCriticalBadgeTooltip, AutomationProperties.GetName(badge));
        var errorsRow = Row(host, errorsOnly);
        Assert.DoesNotContain(
            host.FindAll<Border>("Datasets.Row.CriticalFindings"),
            b => b.GetVisualAncestors().Contains(errorsRow));
    }
}
