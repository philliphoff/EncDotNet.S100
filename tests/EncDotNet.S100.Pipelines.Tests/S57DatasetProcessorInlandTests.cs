using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.Features;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// An S-57 cell declaring the inland ENC product specification (DSID
/// <c>PRSP</c> = 10) is translated into S-401 and portrayed with the S-401
/// catalogues, while keeping its S-57 identity (issue #608). A maritime cell
/// (<c>PRSP</c> = 1) keeps translating into, and portraying with, S-101. Both
/// cells are the committed NOAA fixture with only that one byte rewritten.
/// </summary>
public class S57DatasetProcessorInlandTests
{
    private static S57DatasetProcessor CreateProcessor(string path)
    {
        var catalogueManager = new PortrayalCatalogueManager();
        catalogueManager.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        catalogueManager.SetSource("S-401", Specification.CreatePortrayalCatalogueSource("S-401"));
        var featureCatalogueManager = new FeatureCatalogueManager(
            spec => Specification.TryOpenFeatureCatalogue(spec));
        return new S57DatasetProcessor(
            path, catalogueManager, TestLuaEngine.Create(), featureCatalogueManager);
    }

    private static T WithCell<T>(byte productSpecification, Func<S57DatasetProcessor, T> body)
    {
        var dir = Directory.CreateTempSubdirectory("s57-inland-").FullName;
        try
        {
            var path = SyntheticS57Cell.Write(dir, "U37TEST.000", productSpecification);
            return body(CreateProcessor(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(S57ProductSpecification.ElectronicNavigationalChart, "S-101")]
    [InlineData(S57ProductSpecification.InlandElectronicNavigationalChart, "S-401")]
    public void PortrayalSpec_FollowsDeclaredProductSpecification_IdentityStaysS57(
        byte productSpecification, string expectedPortrayalSpec)
    {
        var (spec, portrayal, viaInterface) = WithCell(productSpecification, p =>
            (p.Spec.Name, p.PortrayalSpec.Name, ((IDatasetProcessor)p).PortrayalSpec.Name));

        Assert.Equal("S-57", spec);
        Assert.Equal(expectedPortrayalSpec, portrayal);
        Assert.Equal(expectedPortrayalSpec, viaInterface);
    }

    [Theory]
    [InlineData(S57ProductSpecification.ElectronicNavigationalChart, "S-101")]
    [InlineData(S57ProductSpecification.InlandElectronicNavigationalChart, "S-401")]
    public async Task BuildVectorPortrayal_UsesTargetCatalogue(
        byte productSpecification, string expectedSpec)
    {
        var dir = Directory.CreateTempSubdirectory("s57-inland-").FullName;
        try
        {
            var processor = CreateProcessor(
                SyntheticS57Cell.Write(dir, "U37TEST.000", productSpecification));

            var result = await processor.BuildVectorPortrayalAsync(new RenderContext(), TestContext.Current.CancellationToken);

            Assert.Equal("S-57", result.Spec.Name);
            Assert.Equal(expectedSpec, processor.PortrayalSpec.Name);
            Assert.True(result.Summary.FeatureCount > 0);
            Assert.NotEmpty(result.SubLayers.SelectMany(s => s.Instructions));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Validate_RunsOnlyTheS58Pack_ForMaritimeAndInlandCells()
    {
        var maritime = WithCell(S57ProductSpecification.ElectronicNavigationalChart, p => p.Validate());
        var inland = WithCell(S57ProductSpecification.InlandElectronicNavigationalChart, p => p.Validate());

        Assert.NotNull(maritime);
        Assert.NotNull(inland);
        // Validate() runs S-58 on the S-57 cell itself; the S-101 or S-401
        // translation isn't judged.
        Assert.Equal(maritime.RulesEvaluated, inland.RulesEvaluated);
        Assert.All(maritime.Findings, f => Assert.StartsWith("S58-", f.RuleId, StringComparison.Ordinal));
        Assert.All(inland.Findings, f => Assert.StartsWith("S58-", f.RuleId, StringComparison.Ordinal));
    }

    [Fact]
    public void InlandCell_WhenHostHasNoS401Catalogue_FallsBackToS101()
    {
        var dir = Directory.CreateTempSubdirectory("s57-inland-").FullName;
        try
        {
            var path = SyntheticS57Cell.Write(
                dir, "U37TEST.000", S57ProductSpecification.InlandElectronicNavigationalChart);
            var catalogueManager = new PortrayalCatalogueManager();
            catalogueManager.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
            var featureCatalogueManager = new FeatureCatalogueManager(
                spec => Specification.TryOpenFeatureCatalogue(spec));

            // A host that registered only S-101 still loads the inland cell, as
            // it did before inland cells were portrayed with S-401.
            var processor = new S57DatasetProcessor(
                path, catalogueManager, TestLuaEngine.Create(), featureCatalogueManager);

            Assert.Equal("S-101", processor.PortrayalSpec.Name);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
