using System.Runtime.CompilerServices;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The engine-swap test: every registered vector product draws its fixture
/// with a minimal XSLT catalogue (S-100 Part 9 §9-13) and with a minimal Lua
/// catalogue (Part 9a §9a-13), both under <c>TestCatalogues/</c>. The
/// processor picks the engine from the catalogue's rule file formats
/// (§9-13.3.31) through <see cref="PortrayalEngineSelector"/>, so no
/// product is tied to the engine its bundled catalogue uses.
/// </summary>
public sealed class PortrayalCatalogueSwapTests
{
    private const string InlandFixture = "S401/U37TEST.000";

    /// <summary>One fixture per registered vector product, keyed by the registration's spec.</summary>
    private static readonly IReadOnlyDictionary<string, string> Fixtures = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["S-101"] = "S101/S-101/DATASET_FILES/101AA00DS0003.000",
        ["S-401"] = InlandFixture,
        ["S-57"] = "S57/US5MA1BO/US5MA1BO.000",
        ["S-122"] = "S122/122TESTDATASET.gml",
        ["S-123"] = "S123/radio_services.gml",
        ["S-124"] = "S124/navwarn_bulletin_auscoast_190_26.gml",
        ["S-125"] = "S125/aton_chesapeake.gml",
        ["S-127"] = "S127/marine_curve.gml",
        ["S-128"] = "S128/S128_TDS_sample.gml",
        ["S-129"] = "S129/12900MCTDS130TS.gml",
        ["S-131"] = "S131/harbour_curve.gml",
        ["S-201"] = "S201/aton_ais.gml",
        ["S-411"] = "S411/cis_seaice_eggcode_permutations.gml",
        ["S-412"] = "S412/synthetic_all_warnings.gml",
        ["S-421"] = "S421/RTE-TEST-GBASIC.s421.gml",
    };

    /// <summary>Every registration with a portrayal profile, crossed with both test catalogues.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (var registration in VectorRegistrations())
            {
                cases.Add(registration.Spec, "Xslt");
                cases.Add(registration.Spec, "Lua");
            }

            return cases;
        }
    }

    [Fact]
    public void Every_vector_registration_has_a_swap_fixture()
    {
        var missing = VectorRegistrations()
            .Select(r => r.Spec)
            .Where(spec => !Fixtures.ContainsKey(spec))
            .ToList();

        Assert.Empty(missing);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Product_draws_its_fixture_with_the_test_catalogue(string spec, string engine)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var registration = VectorRegistrations().Single(r => r.Spec == spec);
        var catalogueSpec = registration.PortrayalSpec ?? registration.Spec;

        string? tempDir = null;
        try
        {
            var path = Path.Combine(DatasetsRoot(), Fixtures[spec]);
            if (Fixtures[spec] == InlandFixture)
            {
                tempDir = Directory.CreateTempSubdirectory("portrayal-swap-inland-").FullName;
                path = SyntheticS57Cell.Write(
                    tempDir, Path.GetFileName(InlandFixture),
                    Datasets.S57.S57ProductSpecification.InlandElectronicNavigationalChart);
            }

            using var portrayals = CreateCatalogueManager();
            var testCatalogue = FileSystemAssetSource.Create(Path.Combine(TestCataloguesRoot(), engine));
            portrayals.SetSource(catalogueSpec, testCatalogue);
            if (spec == "S-401")
            {
                // An S-57 inland cell is drawn as S-401.
                portrayals.SetSource("S-401", testCatalogue);
            }

            using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
            var factory = new DatasetPipelineFactory(
                portrayals,
                TestLuaEngine.Create(),
                new ProjNetCrsTransformFactory(),
                features,
                new DisplayPlaneAuthorityProvider());

            var processor = factory.CreateProcessor(path);
            try
            {
                var vector = Assert.IsAssignableFrom<IVectorPortrayalSource>(processor);
                var result = await vector.BuildVectorPortrayalAsync(new RenderContext(), cancellationToken);

                var symbols = result.SubLayers
                    .SelectMany(layer => layer.Instructions)
                    .OfType<PointInstruction>()
                    .Where(p => p.SymbolReference == "TESTSYM")
                    .ToList();
                Assert.NotEmpty(symbols);
            }
            finally
            {
                (processor as IDisposable)?.Dispose();
            }
        }
        finally
        {
            if (tempDir is not null)
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static IEnumerable<ProductRegistration> VectorRegistrations() =>
        S100Products.All.Where(r => r.PortrayalProfile is not null);

    private static PortrayalCatalogueManager CreateCatalogueManager()
    {
        var manager = new PortrayalCatalogueManager();
        foreach (var spec in Specification.AvailableSpecs)
        {
            if (Specification.HasPortrayalCatalogue(spec))
            {
                manager.SetSource(spec, Specification.CreatePortrayalCatalogueSource(spec));
            }
        }

        return manager;
    }

    private static string TestCataloguesRoot([CallerFilePath] string callerFilePath = "") =>
        Path.Combine(Path.GetDirectoryName(callerFilePath) ?? ".", "TestCatalogues");

    private static string DatasetsRoot([CallerFilePath] string callerFilePath = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(callerFilePath) ?? ".", "..", "datasets"));
}
