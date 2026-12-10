using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The Datasets row's findings badge (#1828): a dataset with Critical or Error
/// findings still loads and draws, and its row shows the Critical count, or
/// the Error count when nothing is Critical. Warnings and expected findings
/// (<see cref="ValidationFinding.ExpectedBy"/>) don't count.
/// </summary>
public sealed class FindingsBadgeViewTests
{
    private static ValidationReport ReportOf(params ValidationFinding[] findings)
        => new(findings, RulesEvaluated: findings.Length, RulesWithFindings: findings.Length);

    private static ValidationFinding Finding(ValidationSeverity severity, string? expectedBy = null)
        => new() { RuleId = "S58-1504a", Severity = severity, Message = "m", ExpectedBy = expectedBy };

    private static ListBoxItem Row(ViewHost host, DatasetEntry entry)
        => host.Find<ListBoxItem>(item => ReferenceEquals(item.DataContext, entry));

    [AvaloniaFact]
    public void A_row_shows_its_critical_count_else_its_error_count()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var critical = datasets.Add("/data/US5SEAFL.000", "S-57");
        critical.SetValidationReport(ReportOf(
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Critical, expectedBy: "S-65 Annex C §4.8.10"),
            Finding(ValidationSeverity.Error)));
        var errors = datasets.Add("/data/US5SEAFM.000", "S-57");
        errors.SetValidationReport(ReportOf(Finding(ValidationSeverity.Error), Finding(ValidationSeverity.Warning)));
        var warnings = datasets.Add("/data/US5SEAFN.000", "S-57");
        warnings.SetValidationReport(ReportOf(Finding(ValidationSeverity.Warning)));

        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));

        AssertBadge(host, critical, "2", "Critical");
        AssertBadge(host, errors, "1", "Error");
        var warningsRow = Row(host, warnings);
        Assert.DoesNotContain(
            host.FindAll<Border>("Datasets.Row.Findings"),
            b => b.IsEffectivelyVisible && b.GetVisualAncestors().Contains(warningsRow));
    }

    [AvaloniaFact]
    public void A_long_subtitle_stays_clear_of_the_badge()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US5SEAFL.000", "A product name that is far too long to fit in the row");
        entry.SetValidationReport(ReportOf(Finding(ValidationSeverity.Critical)));

        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 320, height: 900);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));

        var row = Row(host, entry);
        var subtitle = host.Find<TextBlock>("Datasets.Row.Subtitle", row);
        var badge = host.Find<Border>("Datasets.Row.Findings", row);
        var subtitleRight = subtitle.TranslatePoint(new Point(subtitle.Bounds.Width, 0), row)!.Value.X;
        Assert.True(subtitleRight <= badge.TranslatePoint(default, row)!.Value.X);
    }

    private static void AssertBadge(ViewHost host, DatasetEntry entry, string count, string severityClass)
    {
        var badge = host.Find<Border>("Datasets.Row.Findings", Row(host, entry));
        Assert.True(badge.IsEffectivelyVisible);
        Assert.Contains(severityClass, badge.Classes);
        Assert.Equal(count, Assert.Single(Assert.IsType<StackPanel>(badge.Child).Children.OfType<TextBlock>()).Text);
        Assert.Equal(entry.RowBadgeTooltip, AutomationProperties.GetName(badge));
    }
}
