using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.CrossSections;
using EncDotNet.S100.Viewer.Services.Depth;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// The rows and names the libraries word are in SoundCharts' language in
/// Object Information, and in English everywhere else (#2253).
/// </summary>
[Collection(nameof(ProductRegistryDefaultCollection))]
public sealed partial class LocalizedPickRowTests : IDisposable
{
    private readonly CultureInfo _before = Strings.Culture;
    private readonly string _dir = Directory.CreateTempSubdirectory("pick-text-").FullName;

    public void Dispose()
    {
        Strings.Culture = _before;
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void A_weather_grid_s_rows_are_in_the_app_s_language_and_the_library_s_stay_English()
    {
        using var processor = new NetCdfDatasetProcessor(
            NetCdfFixtures.WriteWaveNetCdf4(Path.Combine(_dir, "waves.nc")), new ProjNetCrsTransformFactory());
        var grid = NetCdfFixtures.ChartGrid;
        var info = processor.GetCoverageInfo(grid.South + 4 * grid.Spacing, grid.West + 7 * grid.Spacing, NetCdfFixtures.Run)!;
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");

        var hit = new PickHit
        {
            FeatureType = info.FeatureType,
            FeatureTypeName = info.FeatureTypeName,
            FeatureTypeNameText = info.FeatureTypeNameText,
            FeatureRef = info.FeatureRef,
            Attributes = info.Attributes,
        };
        var shown = PickAttributeFormatter.Format(
            PickAttributeFormatter.WithoutNavigationNotice(info.Attributes), TimeFormat.Utc, DepthUnit.Metres);

        Assert.Equal("Weather grid point", hit.FeatureTypeName);
        Assert.StartsWith("[", hit.DisplayLabel, StringComparison.Ordinal);
        Assert.NotEmpty(shown);
        Assert.All(shown, r => Assert.StartsWith("[", r.DisplayName, StringComparison.Ordinal));
        Assert.Contains(info.Attributes, a => a.Name == "Significant wave height");
        Assert.DoesNotContain(info.Attributes, a => a.DisplayName.StartsWith('['));
    }

    [Fact]
    public void A_text_in_a_text_and_a_list_are_in_the_app_s_language_too()
    {
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");
        var datum = VerticalDatums.GetText((int)VerticalDatum.MeanLowerLowWater)!;
        var row = new PickAttribute { Code = "a", Name = "Catalogue name", RawValue = "1", ValueText = Core.LocalizableText.Join(" / ", ["5 m", datum]) };

        var shown = Assert.Single(PickAttributeFormatter.Format([row], TimeFormat.Utc, DepthUnit.Metres));

        Assert.Equal("Catalogue name", shown.Name);
        Assert.StartsWith("5 m / [", shown.DisplayValue, StringComparison.Ordinal);
        Assert.Equal(DepthBasisText.DatumLabel((int)VerticalDatum.MeanLowerLowWater), LocalizedText.Of(datum));
        Assert.Equal("Mean Lower Low Water", VerticalDatums.GetLabel((int)VerticalDatum.MeanLowerLowWater));
    }

    [AvaloniaFact]
    public void A_long_value_wraps_instead_of_being_cut_off()
    {
        const string value = "+1.24 m above Mean Lower Low Water (highest over the feature, rounded up to 0.1 m)";
        var vm = TestPickReport.Create();
        vm.SetPick("SpanFixed", "Span Fixed", "1", "test.000", "S-101", [new PickAttribute { Code = "a", Name = "Water level", RawValue = value }]);

        using var host = ViewHost.Show(new PickReportView { DataContext = vm }, width: 420, height: 600);

        var shown = Assert.Single(host.All<ReferenceTerm>(), t => t.IsEffectivelyVisible && t.Text == value);
        Assert.Equal(Avalonia.Media.TextWrapping.Wrap, shown.TextWrapping);
        Assert.True(shown.Bounds.Height > 2 * shown.FontSize, $"{shown.Bounds.Height}");
    }

    [Fact]
    public void Formatting_twice_does_not_translate_twice()
    {
        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");
        var row = new PickAttribute { Code = "a", NameText = VerticalDatums.GetText(1), RawValue = "1", ValueText = VerticalDatums.GetText(2) };

        var once = PickAttributeFormatter.Format([row], TimeFormat.Utc, DepthUnit.Metres);
        var twice = PickAttributeFormatter.Format(once, TimeFormat.Utc, DepthUnit.Metres);

        Assert.Equal(once[0].Name, twice[0].Name);
        Assert.Equal(once[0].DisplayValue, twice[0].DisplayValue);
    }

    [Fact]
    public void A_danger_in_a_cross_section_and_an_unopened_file_s_reason_are_in_the_app_s_language()
    {
        var path = Path.Combine(_dir, "encrypted.h5");
        File.WriteAllBytes(path, [.. Enumerable.Range(0, 4096).Select(i => (byte)(i * 37 + 11))]);
        var reason = DatasetPipelineFactory.DescribeUnrecognizedDataset(path)!;
        string[] dangers = ["Wreck", "Obstruction", "UnderwaterAwashRock"];

        Strings.Culture = CultureInfo.GetCultureInfo("en");
        Assert.Equal(["Wreck", "Obstruction", "Underwater awash rock"], dangers.Select(CrossSectionText.DangerName));
        Assert.Contains(reason.ToString(), UnrecognizedFileMessage.For(path), StringComparison.Ordinal);

        Strings.Culture = CultureInfo.GetCultureInfo("qps-ploc");
        Assert.All(dangers, d => Assert.StartsWith("[", CrossSectionText.DangerName(d), StringComparison.Ordinal));
        Assert.Contains(LocalizedText.Of(reason), UnrecognizedFileMessage.For(path), StringComparison.Ordinal);
        Assert.DoesNotContain(reason.ToString(), UnrecognizedFileMessage.For(path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_clearance_reason_keeps_its_translation()
    {
        Strings.Culture = CultureInfo.GetCultureInfo("de");

        foreach (var status in Enum.GetValues<ClearanceAdjustmentStatus>().Where(s => s != ClearanceAdjustmentStatus.Adjusted))
            Assert.NotEqual(ClearanceAdjustmentText.Reason(status), DepthBasisText.ClearanceReason(status));
    }

    [Theory]
    [InlineData("EncDotNet.S100.Core", "CoreText")]
    [InlineData("EncDotNet.S100.Datasets.Pipelines", "PickText")]
    [InlineData("EncDotNet.S100.DynamicSources.Ndbc", "PickText")]
    [InlineData("EncDotNet.S100.DynamicSources.Nmea", "PickText")]
    [InlineData("EncDotNet.S100.Navigation", "NavigationText")]
    [InlineData("EncDotNet.S100.Tracking", "TrackingText")]
    [InlineData("EncDotNet.S100.Datasets.S57", "S57Text")]
    [InlineData("EncDotNet.S100.Datasets.S101", "S101Text")]
    [InlineData("EncDotNet.S100.Datasets.Pipelines", "FileText")]
    [InlineData("EncDotNet.S100.Datasets.Pipelines", "LegendText")]
    [InlineData("EncDotNet.S100.Datasets.Pipelines", "ConditionText")]
    [InlineData("EncDotNet.S100.Datasets.S102", "S102Text")]
    [InlineData("EncDotNet.S100.Datasets.S104", "S104Text")]
    [InlineData("EncDotNet.S100.Datasets.S111", "S111Text")]
    [InlineData("EncDotNet.S100.Datasets.Weather", "WeatherText")]
    public void Every_text_is_used_and_every_text_used_exists(string project, string file)
    {
        var folder = Path.Combine(SourceFolder(), project);
        var keys = XDocument.Load(Path.Combine(folder, file + ".resx")).Root!.Elements("data")
            .Select(d => d.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
        var code = string.Join('\n', Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText));

        // A code in a list ("Cap_Severity_Minor", "VerticalDatum_12") is put together from the list and the code.
        Assert.DoesNotContain(keys, k => !code.Contains($"\"{k}\"", StringComparison.Ordinal)
            && !code.Contains($"\"{k[(k.LastIndexOf('_') + 1)..]}\"", StringComparison.Ordinal)
            && !k.StartsWith("VerticalDatum_", StringComparison.Ordinal)
            && !RouteFindingCodeKey().IsMatch(k));
        Assert.DoesNotContain(UsedKey().Matches(code).Where(m => m.Groups[1].Value == file).Select(m => m.Groups[2].Value), k => !keys.Contains(k));
    }

    [GeneratedRegex("""(CoreText|PickText|LegendText|NavigationText|TrackingText|S57Text|S101Text|FileText|S102Text|S104Text|S111Text|WeatherText)\.Of\(\s*"(\w+)"(?! \+)""")]
    private static partial Regex UsedKey();

    // Checked against the catalogues by RouteFindingTextTests.
    [GeneratedRegex("^(Restriction|RestrictedAreaCategory|MilitaryPracticeAreaCategory|AnchorageCategory|Hazard)_")]
    private static partial Regex RouteFindingCodeKey();

    private static string SourceFolder([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "src"));
}
