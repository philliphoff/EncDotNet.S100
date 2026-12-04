using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Portrayal;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Caching;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// A chart cell's <see cref="IVectorCellSummary"/> (issue #1933) is read
/// without portraying it, and carries the cell-wide values its portrayal does,
/// so <c>s100 tiles serve</c> can index cells and portray only those it draws.
/// </summary>
public sealed class VectorCellSummaryTests : IDisposable
{
    private readonly PortrayalCatalogueManager _portrayals = new();
    private readonly FeatureCatalogueManager _features = new(Specification.TryOpenFeatureCatalogue);

    public VectorCellSummaryTests()
    {
        _portrayals.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
    }

    public void Dispose()
    {
        _portrayals.Dispose();
        _features.Dispose();
    }

    [Fact]
    public async Task An_S57_cell_summary_is_read_without_portrayal_and_matches_it()
    {
        var path = Fixture("S57", "US5MA1BO", "US5MA1BO.000");
        Assert.SkipUnless(File.Exists(path), "S-57 fixture not present.");
        var processor = new S57DatasetProcessor(path, _portrayals, TestLuaEngine.Create(), _features, new InMemoryPortrayalInstructionCache());

        var summary = processor.CellSummary;
        Assert.Equal(0, processor.RuleRunCount);
        Assert.NotNull(summary.MinimumDisplayScale);
        Assert.NotEmpty(summary.CoverageAreas);

        var result = await processor.BuildVectorPortrayalAsync(cancellationToken: TestContext.Current.CancellationToken);
        AssertCarries(summary, result);
    }

    [Fact]
    public async Task An_S101_cell_summary_matches_its_portrayal()
    {
        var path = Fixture("S101", "S-101", "DATASET_FILES", "101AA00DS0006.000");
        Assert.SkipUnless(File.Exists(path), "S-101 fixture not present.");
        var processor = new S101DatasetProcessor(path, _portrayals, TestLuaEngine.Create(), _features);

        var summary = processor.CellSummary;
        var result = await processor.BuildVectorPortrayalAsync(cancellationToken: TestContext.Current.CancellationToken);
        AssertCarries(summary, result);
    }

    private static void AssertCarries(VectorCellSummary summary, VectorPortrayalResult result)
    {
        Assert.Equal(summary.MinimumDisplayScale, result.CellMinimumDisplayScale);
        Assert.Equal(summary.MaximumDisplayScale, result.CellMaximumDisplayScale);
        Assert.Equal(summary.CompilationScale, result.CellCompilationScale);
        Assert.Same(summary.CoverageAreas, result.CoverageAreas);
    }

    private static string Fixture(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, "tests", "datasets", .. parts]);
            if (File.Exists(candidate))
                return candidate;
        }

        return Path.Combine(parts);
    }
}
