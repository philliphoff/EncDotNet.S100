using Avalonia.Controls;
using Avalonia.Threading;
using EncDotNet.S100.Datasets.Pipelines.Reference;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.ChartReference;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels.ChartReference;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// A feature type the rules never draw, such as Data Coverage, says "Not
/// drawn" on its tile, and one they draw as text only, such as Deep Water
/// Route, "Text only", instead of the "No symbol of its own" dash (#1750).
/// </summary>
public sealed class ChartReferenceNotDrawnTests
{
    [AvaloniaFact]
    public async Task Data_Coverages_row_says_Not_drawn_and_a_drawn_row_does_not()
    {
        using var f = new ChartReferenceServiceTests.Fixture("S-101");
        using var vm = new ChartReferenceViewModel(f.Service, new ChartReferenceGlyphCache(PaletteType.Day), post: a => Dispatcher.UIThread.Post(a));
        vm.Activate();
        await vm.Loading;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(vm.Index);
        using var host = ViewHost.Show(new ChartReferenceView { DataContext = vm }, 320, 800);
        var list = host.Find<ListBox>("ChartReference.List");

        vm.Open(new ReferenceKey(vm.Index.Spec, ReferenceKind.FeatureType, "DataCoverage"));
        host.Settle();
        var coverage = Assert.IsType<ChartReferenceRowViewModel>(vm.SelectedItem);
        Assert.True(coverage.ShowsLabel);
        Assert.False(coverage.HasNoGlyph);
        Assert.False(coverage.HasGlyph);
        var row = Assert.IsType<ListBoxItem>(list.ContainerFromItem(coverage));
        var label = host.Find<TextBlock>("ChartReference.Row.TileLabel", row);
        Assert.Equal(Strings.ChartReference_NotDrawn, label.Text);
        Assert.Equal(Strings.ChartReference_NotDrawnTip, ToolTip.GetTip(label));

        vm.Open(new ReferenceKey(vm.Index.Spec, ReferenceKind.FeatureType, "DeepWaterRoute"));
        host.Settle();
        var route = Assert.IsType<ChartReferenceRowViewModel>(vm.SelectedItem);
        row = Assert.IsType<ListBoxItem>(list.ContainerFromItem(route));
        Assert.Equal(Strings.ChartReference_TextOnly, host.Find<TextBlock>("ChartReference.Row.TileLabel", row).Text);

        vm.Open(new ReferenceKey(vm.Index.Spec, ReferenceKind.FeatureType, "DepthContour"));
        host.Settle();
        var contour = Assert.IsType<ChartReferenceRowViewModel>(vm.SelectedItem);
        Assert.False(contour.ShowsLabel);
        Assert.True(contour.HasGlyph);
        Assert.Equal(LeadGlyphKind.Pen, contour.Lead.Kind);
        row = Assert.IsType<ListBoxItem>(list.ContainerFromItem(contour));
        // Find matches visible controls only: the contour's tile has no "Not drawn".
        Assert.Throws<InvalidOperationException>(() => host.Find<TextBlock>("ChartReference.Row.TileLabel", row));
    }
}
