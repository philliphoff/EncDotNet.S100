using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>The Validation tab's view, driven through its automation ids (validation-findings-ux D13, D17).</summary>
public sealed class ValidationViewTests
{
    private static (DatasetsViewModel Datasets, ValidationViewModel Tab) Setup()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US1GLBDD.000", "S-57");
        entry.IsLoaded = true;
        entry.SetValidationReport(new ValidationReport(
            [
                new ValidationFinding { RuleId = "S58-507", Severity = ValidationSeverity.Critical, Message = "LNDRGN 1 has no CATLND", FeatureType = "LNDRGN", Attribute = "CATLND", RelatedFeatureId = "F1", Point = new GeoPosition(40, -70) },
                new ValidationFinding { RuleId = "S58-507", Severity = ValidationSeverity.Critical, Message = "LNDRGN 2 has no CATLND", FeatureType = "LNDRGN", Attribute = "CATLND", RelatedFeatureId = "F2" },
                new ValidationFinding { RuleId = "S58-1806", Severity = ValidationSeverity.Warning, Message = "CTNARE shares an edge" },
            ],
            RulesEvaluated: 2,
            RulesWithFindings: 2));
        datasets.SelectDataset(entry);
        return (datasets, new ValidationViewModel(datasets));
    }

    private static ListBoxItem RowOf(ViewHost host, object row) =>
        host.Find<ListBoxItem>(item => ReferenceEquals(item.DataContext, row));

    [AvaloniaFact]
    public void A_group_row_opens_through_its_expand_collapse_pattern()
    {
        var (_, tab) = Setup();
        using var host = ViewHost.Show(new ValidationView { DataContext = tab }, width: 1100, height: 300);
        var group = tab.Rows.OfType<ValidationGroupRowViewModel>().First();

        var peer = ControlAutomationPeer.CreatePeerForElement(RowOf(host, group));
        var expand = peer.GetProvider<IExpandCollapseProvider>();
        Assert.NotNull(expand);
        Assert.Equal(Avalonia.Automation.ExpandCollapseState.Collapsed, expand.ExpandCollapseState);

        expand.Expand();
        host.Settle();

        Assert.Equal(Avalonia.Automation.ExpandCollapseState.Expanded, expand.ExpandCollapseState);
        Assert.Equal(4, tab.Rows.Count);
        Assert.Equal(group.AccessibleName, peer.GetName());
        Assert.StartsWith("Critical, ", peer.GetName(), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Selecting_a_row_opens_the_details_and_escape_closes_them()
    {
        var (_, tab) = Setup();
        using var host = ViewHost.Show(new ValidationView { DataContext = tab }, width: 1100, height: 300);
        Assert.False(host.IsShown("Validation.Details"));

        host.Click(RowOf(host, tab.Rows[1]));

        Assert.True(host.IsShown("Validation.Details"));
        Assert.Equal("Warning · S58-1806", host.Find<TextBlock>("Validation.Details.Header").Text);
        Assert.Equal(EncDotNet.S100.Viewer.Resources.Strings.Validation_NoLocation, host.Find<TextBlock>("Validation.Details.Location").Text);
        Assert.False(host.IsShown("Validation.Details.ZoomTo"));

        host.Press(Avalonia.Input.PhysicalKey.Escape);
        Assert.Null(tab.SelectedRow);
        Assert.False(host.IsShown("Validation.Details"));
    }

    [AvaloniaFact]
    public void Turning_a_severity_off_shows_the_filter_line()
    {
        var (_, tab) = Setup();
        using var host = ViewHost.Show(new ValidationView { DataContext = tab }, width: 1100, height: 300);
        Assert.False(host.IsShown("Validation.Showing"));

        var warning = host.FindAll<ToggleButton>("Validation.SeverityToggle").Single(t => t.DataContext is ValidationSeverityToggle { Kind: ValidationSeverityKind.Warning });
        host.Click(warning);

        Assert.True(host.IsShown("Validation.Showing"));
        Assert.Single(tab.Rows);
        host.Click(host.Find<Button>("Validation.ClearFilters"));
        Assert.Equal(2, tab.Rows.Count);
    }
}
