using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Features;
using EncDotNet.S100.Interoperability;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="S123DatasetProcessor"/>: S-123 Edition 2.0.0 portrayal through
/// the registered generic Lua host (S-123 PS §9), the radio-service pick
/// section (S-123 PS §4.2.1) and validation.
/// </summary>
public class S123DatasetProcessorTests
{
    private static S123DatasetProcessor CreateProcessor(string fileName)
    {
        var manager = new PortrayalCatalogueManager();
        foreach (var spec in Specification.AvailableSpecs)
        {
            if (Specification.HasPortrayalCatalogue(spec))
                manager.SetSource(spec, Specification.CreatePortrayalCatalogueSource(spec));
        }

        return new S123DatasetProcessor(
            Path.Combine(AppContext.BaseDirectory, "TestData", "S123", fileName),
            manager,
            new DisplayPlaneAuthorityProvider(),
            new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue),
            luaEngine: TestLuaEngine.Create());
    }

    [Fact]
    public void Processor_ReportsSpecAndEdition()
    {
        var processor = CreateProcessor("radio_services.gml");

        Assert.Equal("S-123", processor.Spec.Name);
        Assert.Equal(new SpecVersion(2, 0, 0), processor.Spec.Edition);
    }

    [Fact]
    public async Task BuildVectorPortrayal_DrawsStationsAndAreasOnTheOverlayPlane()
    {
        var processor = CreateProcessor("radio_services.gml");

        var result = await processor.BuildVectorPortrayalAsync(cancellationToken: TestContext.Current.CancellationToken);

        var instructions = result.SubLayers.SelectMany(l => l.Instructions).ToList();
        Assert.Contains(instructions, i => i is PointInstruction p && p.SymbolReference == "RDOSTA02");
        Assert.Contains(instructions, i => i is LineInstruction);
        Assert.Contains(instructions, i => i is TextInstruction t && t.Text == "NAVAREA XC");
        Assert.All(result.SubLayers, l => Assert.Equal(S98DisplayPlane.OtherChartOverlays, l.Plane));
    }

    [Fact]
    public async Task BuildVectorPortrayal_DrawsTheSameUnderEveryDisplayCategory()
    {
        // The catalogue's display modes hold none of the groups the rules draw
        // in; s123.viewing-group-layer adds them to the single layer every
        // mode lists (S-100 Part 9 §9-11.1.3, §9-13.3.16, §9-13.3.18).
        var counts = new Dictionary<EcdisDisplayCategory, (int All, int Text)>();
        foreach (var category in new[]
        {
            EcdisDisplayCategory.DisplayBase,
            EcdisDisplayCategory.Standard,
            EcdisDisplayCategory.OtherInformation,
            EcdisDisplayCategory.All,
        })
        {
            var processor = CreateProcessor("radio_services.gml");
            var context = new RenderContext { EcdisDisplay = new EcdisDisplaySettings { Category = category } };

            var result = await processor.BuildVectorPortrayalAsync(context, TestContext.Current.CancellationToken);

            var instructions = result.SubLayers.SelectMany(l => l.Instructions).ToList();
            counts[category] = (instructions.Count, instructions.OfType<TextInstruction>().Count());
            Assert.EndsWith("|wa:s123.viewing-group-layer", result.ContentScope);
        }

        var all = counts[EcdisDisplayCategory.All];
        Assert.True(all.All > 0);
        Assert.True(all.Text > 0);
        Assert.All(counts, c => Assert.Equal(all, c.Value));
    }

    [Fact]
    public async Task BuildVectorPortrayal_KeepsCategorySwitchesOnOneProcessor()
    {
        var processor = CreateProcessor("radio_services.gml");

        async Task<int> CountAsync(EcdisDisplayCategory category) =>
            (await processor.BuildVectorPortrayalAsync(
                new RenderContext { EcdisDisplay = new EcdisDisplaySettings { Category = category } },
                TestContext.Current.CancellationToken)).SubLayers.Sum(l => l.Instructions.Count);

        var standard = await CountAsync(EcdisDisplayCategory.Standard);

        Assert.True(standard > 0);
        Assert.Equal(standard, await CountAsync(EcdisDisplayCategory.All));
        Assert.Equal(standard, await CountAsync(EcdisDisplayCategory.DisplayBase));
    }

    [Fact]
    public async Task BuildVectorPortrayal_HidingAGroupTheOverlayAddsRemovesItsInstructions()
    {
        // The ECDIS panel lists 31020, which only the s123.viewing-group-layer
        // overlay declares (#2117); switching it off writes it to the hidden
        // viewing groups, which must reach the renderer (S-100 Part 9 §9-11.1.3).
        var processor = CreateProcessor("radio_services.gml");

        async Task<int> CountAsync(IReadOnlySet<int> hidden) =>
            (await processor.BuildVectorPortrayalAsync(
                new RenderContext
                {
                    EcdisDisplay = new EcdisDisplaySettings
                    {
                        Category = EcdisDisplayCategory.Standard,
                        HiddenViewingGroups = new Dictionary<string, IReadOnlySet<int>> { ["S-123"] = hidden },
                    },
                },
                TestContext.Current.CancellationToken)).SubLayers.Sum(l => l.Instructions.Count);

        var shown = await CountAsync(new HashSet<int>());
        var hidden = await CountAsync(new HashSet<int> { 31020 });

        Assert.True(shown > 0);
        Assert.True(hidden < shown, $"Hiding 31020 left {hidden} of {shown} instructions.");
        Assert.Equal(shown, await CountAsync(new HashSet<int>()));
    }

    [Fact]
    public void GetFeatureInfo_RadioStation_CarriesRadioServiceSection()
    {
        var info = CreateProcessor("radio_services.gml").GetFeatureInfo("RS.1");

        var section = Assert.Single(info?.Sections.OfType<RadioServiceSection>() ?? []);
        var service = section.Service;
        Assert.Equal("Synthetic Radio", service.Name);
        Assert.Contains(service.Frequencies, f => f.Channel == "16" && f.FrequencyText == "156.8 MHz");
        Assert.Contains(service.Schedules, s => s.Text.Contains("Monday", StringComparison.Ordinal));
        // CONT.1 carries the station's own call sign, so the station isn't listed twice.
        Assert.Single(service.Contacts, c => c.CallSign == "XXA99");
        Assert.Contains(service.Contacts, c => c.Name == "Synthetic MRCC");
    }

    [Fact]
    public void GetFeatureInfo_NavtexStation_ListsBroadcastTimes()
    {
        var info = CreateProcessor("radio_services.gml").GetFeatureInfo("RS.2");

        var service = Assert.Single(info?.Sections.OfType<RadioServiceSection>() ?? []).Service;
        Assert.Contains(service.Frequencies, f => f.FrequencyText == "518 kHz");
        Assert.Contains(service.Schedules, s => s.Text.Contains("04:40", StringComparison.Ordinal));
    }

    [Fact]
    public void GetFeatureInfo_FeatureWithoutRadioInformation_HasNoSection()
    {
        var info = CreateProcessor("radio_services.gml").GetFeatureInfo("DC.1");

        Assert.NotNull(info);
        Assert.Empty(info.Sections.OfType<RadioServiceSection>());
    }

    [Fact]
    public void Validate_InvalidFixture_ReportsS123Rules()
    {
        var report = CreateProcessor("radio_invalid.gml").Validate();

        Assert.NotNull(report);
        Assert.Contains(report.Findings, f => f.RuleId == "S158-100-100_0178" && f.Severity == ValidationSeverity.Critical);
        Assert.Contains(report.Findings, f => f.RuleId == "S123-R-7.5");
        // The processor supplies the feature catalogue: a TransmissionService
        // doesn't reach a ContactDetails.
        var unbound = Assert.Single(report.Findings, f => f.RuleId == "S158-100-100_0176");
        Assert.Contains("ContactDetails", unbound.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ValidFixture_HasNoErrors()
    {
        var report = CreateProcessor("radio_services.gml").Validate();

        Assert.NotNull(report);
        Assert.Empty(report.FindingsOfSeverity(ValidationSeverity.Error));
    }
}
