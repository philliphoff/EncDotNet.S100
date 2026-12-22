using System.Runtime.CompilerServices;
using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Interoperability;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Scripting;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// Golden drawing-instruction snapshots for every vector product and every
/// bundled catalogue edition (encoding-independent portrayal design note,
/// §8 P0). Each committed fixture is portrayed through the real processor,
/// and its display list (after rule execution and post-processing, before
/// scene building) is compared, as text, with a file under
/// <c>Snapshots/Portrayal/</c>.
/// </summary>
/// <remarks>
/// <para>
/// A fixture whose rules fail records the first line of the error instead
/// of a display list, so a fix or a new failure also shows as a change.
/// </para>
/// <para>
/// A difference fails with the first differing line. When the change is
/// intended, rerun with <c>S100_UPDATE_PORTRAYAL_SNAPSHOTS=1</c>: the test
/// rewrites the snapshot instead of failing, and the diff shows in review.
/// </para>
/// <para>
/// Portrayal runs on Lua-CSharp (the default engine) whatever
/// <c>S100_LUA_ENGINE</c> says, with the default <see cref="RenderContext"/>
/// (day palette, base ECDIS settings). <see cref="LuaEngineDifferentialTests"/>
/// covers the other engine.
/// </para>
/// </remarks>
public sealed class PortrayalSnapshotTests
{
    /// <summary>The environment variable that makes the tests rewrite their snapshots.</summary>
    public const string UpdateVariable = "S100_UPDATE_PORTRAYAL_SNAPSHOTS";

    private static readonly string[] GmlProducts =
        ["S122", "S124", "S125", "S127", "S128", "S129", "S131", "S201", "S411", "S412", "S421"];

    /// <summary>
    /// Every snapshot case: a fixture under <c>tests/datasets</c> and the
    /// catalogue edition that draws it ("latest" for the latest bundled one).
    /// </summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var root = DatasetsRoot();
            var cases = new TheoryData<string, string>();

            // S-101 under each bundled catalogue edition (Specification content/S101/<M.m.c>).
            var s101Cells = Directory.EnumerateFiles(Path.Combine(root, "S101"), "*.000", SearchOption.AllDirectories)
                .Select(p => Relative(root, p))
                .Order(StringComparer.Ordinal)
                .ToList();
            foreach (var version in CatalogueEditions.GetBundledVersions("S-101"))
            {
                foreach (var cell in s101Cells)
                {
                    cases.Add(cell, version.ToString());
                }
            }

            // S-57 is drawn through its S-101 translation; S-401 is the same
            // fixture with its DSID set to inland ENC (see InlandFixture).
            cases.Add("S57/US5MA1BO/US5MA1BO.000", Latest);
            cases.Add(InlandFixture, Latest);

            foreach (var product in GmlProducts)
            {
                foreach (var file in Directory.EnumerateFiles(Path.Combine(root, product))
                             .Where(p => p.EndsWith(".gml", StringComparison.OrdinalIgnoreCase))
                             .Select(p => Relative(root, p))
                             .Order(StringComparer.Ordinal))
                {
                    cases.Add(file, Latest);
                }
            }

            return cases;
        }
    }

    private const string Latest = "latest";

    private const string InlandFixture = "S401/U37TEST.000";

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Portrayal_matches_snapshot(string fixture, string edition)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var actual = await PortrayAsync(fixture, edition, cancellationToken);

        var snapshot = SnapshotPath(fixture, edition);
        if (Environment.GetEnvironmentVariable(UpdateVariable) is "1" or "true")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(snapshot)!);
            await File.WriteAllTextAsync(snapshot, actual, cancellationToken);
            return;
        }

        Assert.True(
            File.Exists(snapshot),
            $"No snapshot at {snapshot}. Run with {UpdateVariable}=1 to record it.");

        var expected = (await File.ReadAllTextAsync(snapshot, cancellationToken)).ReplaceLineEndings("\n");
        if (expected != actual)
        {
            Assert.Fail(Describe(fixture, edition, expected, actual));
        }
    }

    [Fact]
    public void Every_vector_product_has_a_snapshot_case()
    {
        var products = Cases
            .Select(row => row.Data.Item1.Split('/')[0])
            .ToHashSet(StringComparer.Ordinal);

        Assert.Superset(
            new HashSet<string>(["S101", "S57", "S401", .. GmlProducts], StringComparer.Ordinal),
            products);
        Assert.Equal(
            CatalogueEditions.GetBundledVersions("S-101").Select(v => v.ToString()),
            Cases.Where(row => row.Data.Item1.StartsWith("S101/", StringComparison.Ordinal))
                .Select(row => row.Data.Item2)
                .Distinct());
    }

    [Fact]
    public void Every_snapshot_file_has_a_case()
    {
        // A snapshot whose fixture was removed or renamed would never be checked.
        var root = SnapshotsRoot();
        Assert.SkipUnless(Directory.Exists(root), "No snapshots recorded.");
        var expected = Cases.Select(row => SnapshotPath(row.Data.Item1, row.Data.Item2)).ToHashSet(StringComparer.Ordinal);

        var orphans = Directory.EnumerateFiles(root, "*.txt", SearchOption.AllDirectories)
            .Where(p => !expected.Contains(p))
            .ToList();

        Assert.Empty(orphans);
    }

    private static async Task<string> PortrayAsync(string fixture, string edition, CancellationToken cancellationToken)
    {
        string? tempDir = null;
        try
        {
            var path = Path.Combine(DatasetsRoot(), fixture);
            if (fixture == InlandFixture)
            {
                tempDir = Directory.CreateTempSubdirectory("portrayal-snapshot-inland-").FullName;
                path = SyntheticS57Cell.Write(
                    tempDir, Path.GetFileName(InlandFixture),
                    Datasets.S57.S57ProductSpecification.InlandElectronicNavigationalChart);
            }

            using var portrayals = CreateCatalogueManager();
            using var features = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
            var editions = new CatalogueEditions(features, portrayals);
            if (edition != Latest)
            {
                foreach (var product in CatalogueEditions.VersionedProducts)
                {
                    editions.SetPolicy(product, CatalogueEditionPolicy.Pin(SpecVersion.Parse(edition)));
                }
            }

            var factory = new DatasetPipelineFactory(
                portrayals,
                TestLuaEngine.Create(LuaEngineKind.LuaCSharp),
                new ProjNetCrsTransformFactory(),
                features,
                new DisplayPlaneAuthorityProvider(),
                catalogueEditions: editions);

            var processor = factory.CreateProcessor(path);
            try
            {
                var vector = Assert.IsAssignableFrom<IVectorPortrayalSource>(processor);
                var result = await vector.BuildVectorPortrayalAsync(new RenderContext(), cancellationToken);
                return Render(fixture, edition, result);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("portrayal failed", StringComparison.Ordinal))
            {
                // A fixture whose rules fail is pinned too: the first line of
                // the error, so a fix (or a new failure) shows as a change.
                return $"# fixture: {fixture}\n# catalogue edition: {edition}\n# error: {ex.Message.Split('\n')[0].TrimEnd()}\n";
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

    private static string Render(string fixture, string edition, VectorPortrayalResult result)
    {
        var sb = new StringBuilder();
        sb.Append("# fixture: ").Append(fixture).Append('\n');
        sb.Append("# catalogue edition: ").Append(edition).Append('\n');
        sb.Append("# product: ").Append(result.Product).Append(" (").Append(result.Spec).Append(")\n");
        foreach (var layer in result.SubLayers)
        {
            sb.Append('\n')
                .Append("## layer ").Append(layer.LayerKey)
                .Append(" plane=").Append(layer.Plane)
                .Append(" priority=").Append(layer.WithinPlanePriority)
                .Append(" instructions=").Append(layer.Instructions.Count)
                .Append('\n');
            sb.Append(DrawingInstructionTextWriter.Write(layer.Instructions));
        }

        return sb.ToString();
    }

    private static string Describe(string fixture, string edition, string expected, string actual)
    {
        var e = expected.Split('\n');
        var a = actual.Split('\n');
        var line = 0;
        while (line < e.Length && line < a.Length && e[line] == a[line])
        {
            line++;
        }

        return $"{fixture} ({edition}): portrayal differs from its snapshot at line {line + 1} " +
               $"({e.Length} expected lines, {a.Length} actual).\n" +
               $"expected: {(line < e.Length ? e[line] : "<end>")}\n" +
               $"actual:   {(line < a.Length ? a[line] : "<end>")}\n" +
               $"If the change is intended, rerun with {UpdateVariable}=1 and review the snapshot diff.";
    }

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

    private static string SnapshotPath(string fixture, string edition)
    {
        var name = Path.GetFileName(fixture);
        var product = fixture.Split('/')[0];
        var file = edition == Latest ? $"{name}.txt" : $"{name}.{edition}.txt";
        return Path.Combine(SnapshotsRoot(), product, file);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string SnapshotsRoot([CallerFilePath] string callerFilePath = "") =>
        Path.Combine(Path.GetDirectoryName(callerFilePath) ?? ".", "Snapshots", "Portrayal");

    private static string DatasetsRoot([CallerFilePath] string callerFilePath = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(callerFilePath) ?? ".", "..", "datasets"));
}
