using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The Display controls list the viewing groups a portrayal workaround's
/// catalogue overlay adds (S-123's 31020 and others, #2117), each marked with
/// the workaround's id, and switching one off hides it.
/// </summary>
public sealed class EcdisWorkaroundViewingGroupViewTests
{
    private const string Workaround = "s123.viewing-group-layer";

    [AvaloniaFact]
    public void Added_groups_are_marked_with_the_workaround_and_switch_off()
    {
        var datasets = new DatasetsViewModel(new FakeDatasetLoaderService());
        datasets.Add("/data/radio_services.gml", "S-123");
        var state = new EcdisDisplayState();
        using var catalogues = new PortrayalCatalogueManager(ProductRegistry.Default.ResolveEffectiveCatalogueAsync);
        catalogues.SetSource("S-123", Specification.CreatePortrayalCatalogueSource("S-123"));
        using var panel = new EcdisDisplayPanelViewModel(
            state, catalogues, datasets, labelOverrides: new EcdisLabelOverrideProvider(), displayModeToolbar: null, displayCombinations: null, amlDisplay: null);
        using var host = ViewHost.Show(new EcdisDisplayPanelView { DataContext = panel }, width: 360, height: 1600);
        host.Settle();

        var marks = host.FindAll<TextBlock>("Ecdis.Group.AddedBy").Where(t => t.IsVisible).ToList();
        Assert.Equal(6, marks.Count); // 21010, 31020, 32, 90020, 90021, 90022
        Assert.All(marks, t => Assert.Contains(Workaround, t.Text, StringComparison.Ordinal));

        var toggle = host.FindAll<ToggleSwitch>("Ecdis.Group.Visible")
            .Single(t => AutomationProperties.GetName(t) == "Viewing group 31020");
        Assert.Contains(Workaround, AutomationProperties.GetHelpText(toggle), StringComparison.Ordinal);
        Assert.True(toggle.IsChecked);

        host.Click(toggle);
        host.Settle();

        Assert.Contains(31020, state.GetHidden("S-123"));
    }
}
