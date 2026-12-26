using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Catalog;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>Datasets read from an <see cref="IAssetSource"/> rather than a file path.</summary>
public sealed class DatasetSourceFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dataset-source-file-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("junk.h5")]
    [InlineData("junk.dat")]
    [InlineData("missing.h5")]
    public void An_unrecognised_dataset_is_described_as_its_file_is(string name)
    {
        var path = Path.Combine(_root, name);
        if (!name.StartsWith("missing", StringComparison.Ordinal))
            File.WriteAllText(path, "not a dataset, whatever its name says");
        using var source = FileSystemAssetSource.Create(_root);

        var described = DatasetPipelineFactory.DescribeUnrecognizedDataset(source, name);

        Assert.Equal(DatasetPipelineFactory.DescribeUnrecognizedDataset(path), described);
        Assert.Equal(name == "junk.h5", described is not null);
    }

    [Fact]
    public void A_catalog_warns_about_a_dataset_its_source_lacks()
    {
        using var source = FileSystemAssetSource.Create(_root);

        var catalog = FileDatasetCatalog.Build(
            [new FileDatasetInput(new DatasetId("gone"), "S-124", "set.zip/gone.gml", SourceFile: new DatasetSourceFile(source, "gone.gml"))]);

        Assert.Empty(catalog.Datasets);
        Assert.Contains("set.zip/gone.gml", Assert.Single(catalog.Warnings), StringComparison.Ordinal);
    }
}
