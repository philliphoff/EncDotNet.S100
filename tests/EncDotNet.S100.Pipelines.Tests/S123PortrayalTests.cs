using EncDotNet.S100.Datasets.S123;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Runs the bundled S-123 Edition 2.0.0 Lua portrayal catalogue (S-123 PS
/// §9; S-100 Part 9A) through the generic GML Lua host against the
/// synthetic fixture that holds every S-123 feature type.
/// </summary>
public class S123PortrayalTests
{
    [Fact]
    public async Task EveryFeature_EmitsInstructions()
    {
        var (dataset, emitted) = await RunAsync("radio_services.gml");

        var luaIds = emitted.Select(e => e.FeatureRef).ToHashSet();
        Assert.Equal(dataset.Features.Count, luaIds.Count);
        Assert.DoesNotContain(emitted, e => e.InstructionString.Contains("QUESMRK1", StringComparison.Ordinal));
    }

    internal static async Task<(S123Dataset Dataset, IReadOnlyList<EmittedInstruction> Emitted)> RunAsync(string fixture)
    {
        var dataset = S123Dataset.Open(Path.Combine(AppContext.BaseDirectory, "TestData", "S123", fixture));

        using var fcStream = Specification.TryOpenFeatureCatalogue("S-123")
            ?? throw new InvalidOperationException("S-123 feature catalogue not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);

        using var pcSource = Specification.CreatePortrayalCatalogueSource("S-123");
        var provider = await PortrayalCatalogueProvider.OpenAsync(pcSource);
        var catalogue = new VectorPortrayalCatalogue(provider, "S-123");
        await catalogue.SwitchPaletteAsync(PaletteType.Day);

        var executor = new LuaRuleExecutor(
            TestLuaEngine.Create(),
            catalogue,
            new PortrayalLuaDataProviderFactory(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, fc), fc),
            "S-123",
            LuaContextParameterBindings.All);
        return (dataset, await executor.ExecuteRawAsync(MarinerSettings.Default));
    }
}
