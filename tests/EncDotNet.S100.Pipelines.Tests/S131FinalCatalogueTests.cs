using EncDotNet.S100.Datasets.S131;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Runs the bundled final S-131 Edition 2.0.0 Lua rules (tag <c>ed2.0.0</c>,
/// FC 2026-09-01) against small synthetic datasets, covering behaviour the
/// final catalogue changed or relies on.
/// </summary>
public class S131FinalCatalogueTests
{
    private const string Header = """
        <?xml version="1.0" encoding="UTF-8"?>
        <S131:Dataset xmlns:S131="http://www.iho.int/S131/2.0"
                      xmlns:S100="http://www.iho.int/s100gml/5.0"
                      xmlns:gml="http://www.opengis.net/gml/3.2"
                      xmlns:xlink="http://www.w3.org/1999/xlink"
                      gml:id="DS_S131_Final">
          <S100:DatasetIdentificationInformation>
            <S100:productIdentifier>S-131</S100:productIdentifier>
          </S100:DatasetIdentificationInformation>
          <S131:members>
        """;

    private const string Footer = """
          </S131:members>
        </S131:Dataset>
        """;

    private const string BerthPoint = """
            <S131:geometry>
              <S100:pointProperty>
                <gml:Point gml:id="p1" srsName="EPSG:4326">
                  <gml:pos>44.65 -63.57</gml:pos>
                </gml:Point>
              </S100:pointProperty>
            </S131:geometry>
        """;

    /// <summary>
    /// <c>ProcessNauticalInformation</c> (S100Scripting.lua) raises the
    /// information indicator, viewing group 90020, for a feature whose own
    /// <c>information</c> attribute carries text. In the final FC only meta
    /// features such as <c>QualityOfNonBathymetricData</c> bind it.
    /// </summary>
    [Fact]
    public async Task OwnInformationText_EmitsInformationIndicator()
    {
        var gml = Header + """
                <S131:QualityOfNonBathymetricData gml:id="q1">
                  <S131:geometry>
                    <S100:surfaceProperty>
                      <gml:Polygon gml:id="s1" srsName="EPSG:4326">
                        <gml:exterior>
                          <gml:LinearRing>
                            <gml:posList>44.60 -63.60 44.60 -63.50 44.70 -63.50 44.70 -63.60 44.60 -63.60</gml:posList>
                          </gml:LinearRing>
                        </gml:exterior>
                      </gml:Polygon>
                    </S100:surfaceProperty>
                  </S131:geometry>
                  <S131:information>
                    <S131:language>eng</S131:language>
                    <S131:text>Positions from a 2025 survey.</S131:text>
                  </S131:information>
                </S131:QualityOfNonBathymetricData>
            """ + Footer;

        var instructions = await RunAsync(gml);

        Assert.Contains(instructions, i => i.Contains(",90020;", StringComparison.Ordinal)
            && i.Contains("PointInstruction:INFORM01", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoNauticalInformation_EmitsNoInformationIndicator()
    {
        var gml = Header + $"""
                <S131:Berth gml:id="f1">
            {BerthPoint}
                </S131:Berth>
            """ + Footer;

        var instructions = await RunAsync(gml);

        Assert.NotEmpty(instructions);
        Assert.DoesNotContain(instructions, i => i.Contains("INFORM01", StringComparison.Ordinal));
    }

    /// <summary>
    /// The final <c>S100Scripting.lua</c> returns early for a feature whose
    /// primitive is <c>PrimitiveType.None</c>. A geometry-less feature must
    /// not stop the rest of the dataset from portraying.
    /// </summary>
    [Fact]
    public async Task GeometrylessFeature_DoesNotStopPortrayal()
    {
        var gml = Header + $"""
                <S131:Terminal gml:id="t1">
                  <S131:featureName>
                    <S131:name>Container Terminal</S131:name>
                  </S131:featureName>
                </S131:Terminal>
                <S131:Berth gml:id="f1">
            {BerthPoint}
                </S131:Berth>
            """ + Footer;

        var instructions = await RunAsync(gml);

        Assert.Contains(instructions, i => i.Contains("PointInstruction:", StringComparison.Ordinal));
    }

    private static async Task<IReadOnlyList<string>> RunAsync(string gml)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(gml));
        var dataset = S131Dataset.Open(stream);

        using var fcStream = Specification.TryOpenFeatureCatalogue("S-131")
            ?? throw new InvalidOperationException("S-131 feature catalogue not bundled.");
        var fc = FeatureCatalogueReader.Read(fcStream);

        using var pcSource = Specification.CreatePortrayalCatalogueSource("S-131");
        var provider = await PortrayalCatalogueProvider.OpenAsync(pcSource);
        var luaEngine = TestLuaEngine.Create();
        var catalogue = new VectorPortrayalCatalogue(provider, "S-131");
        await catalogue.SwitchPaletteAsync(PaletteType.Day);

        var executor = new LuaRuleExecutor(
            luaEngine,
            catalogue,
            new PortrayalLuaDataProviderFactory(new GmlPortrayalDataView(dataset.Features, dataset.InformationTypes, fc), fc),
            "S-131",
            LuaContextParameterBindings.All);
        var emitted = await executor.ExecuteRawAsync(MarinerSettings.Default);

        return [.. emitted.Select(e => e.InstructionString)];
    }
}
