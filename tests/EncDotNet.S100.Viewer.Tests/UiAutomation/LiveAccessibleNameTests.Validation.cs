using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.UiAutomation;

public sealed partial class LiveAccessibleNameTests
{
    [AvaloniaFact]
    public async Task Validation_rows_have_real_names()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        var entry = datasets.Add("/data/US1GLBDD.000", "S-57");
        entry.IsLoaded = true;
        entry.SetValidationReport(new ValidationReport(
            [
                new ValidationFinding { RuleId = "S58-507", Severity = ValidationSeverity.Critical, Message = "a", FeatureType = "LNDRGN", RelatedFeatureId = "F1", Point = new GeoPosition(40, -70) },
                new ValidationFinding { RuleId = "S58-507", Severity = ValidationSeverity.Critical, Message = "b", FeatureType = "LNDRGN", RelatedFeatureId = "F2" },
                new ValidationFinding { RuleId = "S58-1806", Severity = ValidationSeverity.Warning, Message = "c" },
            ],
            RulesEvaluated: 2,
            RulesWithFindings: 2));
        datasets.SelectDataset(entry);
        var tab = new ValidationViewModel(datasets);
        tab.Rows.OfType<ValidationGroupRowViewModel>().First().Expand();
        using var host = ViewHost.Show(new ValidationView { DataContext = tab }, width: 1100, height: 300);
        host.Click(host.Find<Avalonia.Controls.ListBoxItem>(r => ReferenceEquals(r.DataContext, tab.Rows[1])));

        await AssertRealNamesAsync(host, minimumRows: 4);
    }
}
