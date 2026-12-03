using Avalonia.Controls;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Object information for a feature of a product bundled at several catalogue
/// editions (design note <c>catalogue-versions-ux.md</c> D10): the caption
/// names the edition that drew it, a type changed by conversion gets a line,
/// and a value the drawing edition lacks is shown muted, not dropped.
/// </summary>
public sealed class PickReportEditionTests
{
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V210 = new(2, 1, 0);

    [AvaloniaFact]
    public void A_converted_feature_names_its_edition_its_chart_type_and_the_value_the_edition_lacks()
    {
        var vm = TestPickReport.Create();
        var copied = string.Empty;
        vm.CopyIdentityRequested += (_, text) => copied = text;
        vm.SetPicks([Hit(
            new FeatureEditionInfo(V210, V200, "SweptArea", "Swept Area"),
            new PickAttribute { Code = "categoryOfRestrictedArea", Name = "Category of Restricted Area", RawValue = "21", DisplayValue = "Dredging Area", IsNotInEdition = true },
            new PickAttribute { Code = "depthRangeMinimumValue", Name = "Depth Range Minimum Value", RawValue = "10", DisplayValue = "10 m" })]);

        Assert.Equal("ID 1 · S-101 · 101AA00E.000 · drawn with 2.1.0", vm.IdentityCaption);
        Assert.Equal("This 2.0.0 chart encodes it as Swept Area.", vm.ConvertedTypeNote);
        var rows = vm.AttributeRows.ToList();
        Assert.True(rows[0].IsNotInEdition);
        Assert.False(rows[0].ShowsValueTerm);
        Assert.Equal("Value Dredging Area from 2.0.0 isn't in 2.1.0", rows[0].ValueText);
        Assert.False(rows[1].IsNotInEdition);
        vm.CopyIdentityCommand.Execute(null);
        Assert.Contains("drawn with 2.1.0", copied, StringComparison.Ordinal);

        using var host = ViewHost.Show(new PickReportView { DataContext = vm }, width: 420, height: 900);
        Assert.Equal("This 2.0.0 chart encodes it as Swept Area.", host.Find<TextBlock>("PickReport.ConvertedType").Text);
        var muted = host.FindAll<TextBlock>("PickReport.Attribute.NotInEdition").Where(t => t.IsEffectivelyVisible).ToList();
        Assert.Equal("Value Dredging Area from 2.0.0 isn't in 2.1.0", Assert.Single(muted).Text);
    }

    [AvaloniaFact]
    public void A_feature_drawn_with_its_own_edition_has_only_the_caption_segment()
    {
        var vm = TestPickReport.Create();
        vm.SetPicks([Hit(new FeatureEditionInfo(V210))]);

        Assert.EndsWith(" · drawn with 2.1.0", vm.IdentityCaption, StringComparison.Ordinal);
        Assert.Null(vm.ConvertedTypeNote);
        Assert.False(vm.HasConvertedTypeNote);

        using var host = ViewHost.Show(new PickReportView { DataContext = vm }, width: 420, height: 900);
        Assert.False(host.IsShown("PickReport.ConvertedType"));
    }

    [AvaloniaFact]
    public void A_product_with_one_edition_has_no_edition_in_its_caption()
    {
        var vm = TestPickReport.Create();
        vm.SetPicks([Hit(edition: null)]);

        Assert.Equal("ID 1 · S-101 · 101AA00E.000", vm.IdentityCaption);
    }

    private static PickHit Hit(FeatureEditionInfo? edition, params PickAttribute[] attributes) => new()
    {
        FeatureType = "SweptArea",
        FeatureTypeName = "High Confidence Depth Area",
        FeatureRef = "1",
        DatasetFileName = "101AA00E.000",
        ProductSpec = "S-101",
        Attributes = attributes,
        Edition = edition,
    };
}
