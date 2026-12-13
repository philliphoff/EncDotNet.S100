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
            host.FindAll<Button>("Datasets.Row.Findings"),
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
        var badge = host.Find<Button>("Datasets.Row.Findings", row);
        var subtitleRight = subtitle.TranslatePoint(new Point(subtitle.Bounds.Width, 0), row)!.Value.X;
        Assert.True(subtitleRight <= badge.TranslatePoint(default, row)!.Value.X);
    }

    private static void AssertBadge(ViewHost host, DatasetEntry entry, string count, string severityClass)
    {
        var badge = host.Find<Button>("Datasets.Row.Findings", Row(host, entry));
        Assert.True(badge.IsEffectivelyVisible);
        var pill = Assert.IsType<Border>(badge.Content);
        Assert.Contains(severityClass, pill.Classes);
        Assert.Equal(count, Assert.Single(Assert.IsType<StackPanel>(pill.Child).Children.OfType<TextBlock>()).Text);
        Assert.Equal(entry.RowBadgeTooltip, AutomationProperties.GetName(badge));
        Assert.Equal(entry.RowBadgeHelp, ToolTip.GetTip(badge));
    }

    [AvaloniaFact]
    public void Clicking_the_badge_selects_the_dataset_and_opens_validation()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/US5OTHER.000", "S-57");
        var entry = datasets.Add("/data/US5SEAFL.000", "S-57");
        entry.SetValidationReport(ReportOf(Finding(ValidationSeverity.Critical)));
        var shown = 0;
        var wide = true;
        datasets.AttachValidation(() => shown++, () => wide);

        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        host.Click(host.Find<TabItem>("Datasets.DatasetsTab"));
        host.Click(host.Find<Button>("Datasets.Row.Findings", Row(host, entry)));

        Assert.Same(entry, datasets.SelectedEntry);
        Assert.Equal(1, shown);

        // A window too narrow for the dock: the badge only selects (D16).
        wide = false;
        datasets.RefreshValidationAvailability();
        host.Click(host.Find<Button>("Datasets.Row.Findings", Row(host, entry)));
        Assert.Equal(1, shown);
    }

    [AvaloniaFact]
    public void The_inspector_counts_findings_in_words_and_shows_them()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US5SEAFL.000", "S-57");
        entry.IsLoaded = true;
        entry.SetValidationReport(ReportOf(
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Critical),
            Finding(ValidationSeverity.Warning)));
        var shown = 0;
        var wide = true;
        datasets.AttachValidation(() => shown++, () => wide);
        datasets.SelectDataset(entry);

        using var host = ViewHost.Show(new DatasetsView { DataContext = datasets }, width: 420, height: 900);
        Assert.Equal("2 critical, 1 warning", host.Find<TextBlock>("Datasets.Inspector.Validation").Text);
        var show = host.Find<Button>("Datasets.Inspector.ShowFindings");
        Assert.True(show.IsEffectivelyEnabled);
        host.Click(show);
        Assert.Equal(1, shown);

        wide = false;
        datasets.RefreshValidationAvailability();
        host.Settle();
        Assert.False(show.IsEffectivelyEnabled);
        Assert.Equal(EncDotNet.S100.Viewer.Resources.Strings.Validation_WidenWindow, ToolTip.GetTip(show));
    }
}
