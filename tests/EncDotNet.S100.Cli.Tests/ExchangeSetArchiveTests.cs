using System.IO.Compression;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Tiles;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Catalog;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Exchange sets in a ZIP archive (S-100 Part 17) are read in place, through
/// their <see cref="IAssetSource"/>, and never extracted to disk (issue #518).
/// </summary>
public sealed class ExchangeSetArchiveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("exchange-set-archive-").FullName;

    private static string SetFolder => Path.Combine(AppContext.BaseDirectory, "TestData", "ExchangeSet");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Archive(Func<string, string>? rename = null)
    {
        var path = Path.Combine(_root, "set.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var file in Directory.EnumerateFiles(SetFolder, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(SetFolder, file).Replace(Path.DirectorySeparatorChar, '/');
            archive.CreateEntryFromFile(file, rename?.Invoke(name) ?? name);
        }

        return path;
    }

    private static List<FileDatasetInput> Resolve(string path, out IDisposable? resolution) =>
        DatasetInputResolver.Resolve(path, [], exchangeSet: null, only: null, new List<string>(), out resolution);

    [Fact]
    public void Datasets_are_read_from_the_archive_and_not_from_extracted_files()
    {
        var zip = Archive();

        var inputs = Resolve(zip, out var resolution);
        using var _ = resolution;

        Assert.Equal(["S-124", "S-125"], inputs.Select(i => i.Spec));
        Assert.All(inputs, input =>
        {
            Assert.IsType<ZipAssetSource>(input.SourceFile?.Source);
            Assert.StartsWith(zip + Path.DirectorySeparatorChar, input.Path, StringComparison.Ordinal);
            Assert.False(File.Exists(input.Path));
        });
    }

    [Fact]
    public void An_archive_and_its_folder_give_the_same_catalog()
    {
        var fromArchive = Resolve(Archive(), out var archive);
        var fromFolder = Resolve(SetFolder, out var folder);
        using var first = archive;
        using var second = folder;

        var expected = FileDatasetCatalog.Build(fromFolder);
        var actual = FileDatasetCatalog.Build(fromArchive);

        Assert.Empty(actual.Warnings);
        Assert.Equal(2, actual.Datasets.Count);
        Assert.Equal(
            expected.Datasets.Select(d => (d.Id, d.Spec, d.Bounds)),
            actual.Datasets.Select(d => (d.Id, d.Spec, d.Bounds)));
    }

    [Fact]
    public void Entry_names_match_the_catalogue_ignoring_case()
    {
        var inputs = Resolve(Archive(name => name == "CATALOG.XML" ? name : name.ToLowerInvariant()), out var resolution);
        using var _ = resolution;

        Assert.Equal(2, FileDatasetCatalog.Build(inputs).Datasets.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_catalogued_path_outside_the_set_is_missing(bool zipped)
    {
        // The file exists beside the set, but a set may only name its own files.
        var folder = Directory.CreateDirectory(Path.Combine(_root, "set")).FullName;
        File.Copy(Path.Combine(SetFolder, "S125", "aton_point.gml"), Path.Combine(_root, "aton_point.gml"));
        File.WriteAllText(
            Path.Combine(folder, "CATALOG.XML"),
            File.ReadAllText(Path.Combine(SetFolder, "CATALOG.XML")).Replace("S125/aton_point.gml", "../aton_point.gml", StringComparison.Ordinal));
        var path = folder;
        if (zipped)
        {
            path = Path.Combine(_root, "outside.zip");
            ZipFile.CreateFromDirectory(folder, path);
        }

        using var resolution = ExchangeSetLayerResolution.Resolve(path);

        Assert.Empty(resolution.Layers);
        Assert.Contains(resolution.Skipped, s => s.Kind == SkippedDatasetKind.Missing && s.Warning.Contains("../aton_point.gml", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_mcp_session_loads_an_archive_and_closes_it_when_disposed()
    {
        var zip = Archive();
        using var factory = BundledDatasetProcessorFactory.Create();
        using (var catalog = new HeadlessMutableCatalog(new ProjNetCrsTransformFactory(), factory))
        {
            var outcome = await catalog.LoadAsync(zip, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(2, outcome.Added.Count);
            Assert.Equal(2, catalog.Reopen(_ => true).Count);
        }

        // Opening it exclusively fails on Windows while the session still holds it.
        using var exclusive = new FileStream(zip, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void Tiled_datasets_keep_their_path_and_fingerprint_until_the_archive_changes()
    {
        var zip = Archive();
        var settings = new TilesServeCommand.Settings { ExchangeSet = zip, MinZoom = 3, MaxZoom = 3 };

        var (paths, fingerprints) = Open(settings);
        var again = Open(settings);
        Assert.Equal(2, paths.Count);
        Assert.Equal(paths, again.Paths);
        Assert.Equal(fingerprints, again.Fingerprints);
        Assert.Equal(2, fingerprints.Distinct().Count());

        File.SetLastWriteTimeUtc(zip, DateTime.UtcNow.AddHours(1));
        var changed = Open(settings);
        Assert.Equal(paths, changed.Paths);
        Assert.All(changed.Fingerprints.Zip(fingerprints), pair => Assert.NotEqual(pair.Second, pair.First));

        // A path that identifies the dataset lets a removal outlast a reload.
        var (left, _) = Open(settings, DatasetChanges.None.WithRemoved(paths[0]));
        Assert.Equal([paths[1]], left);
    }

    private static (IReadOnlyList<string> Paths, IReadOnlyList<string> Fingerprints) Open(
        TilesServeCommand.Settings settings, DatasetChanges? changes = null)
    {
        Assert.Equal(0, TileRenderSession.TryOpen(settings, out var session, changes));
        using (session)
        {
            Assert.NotNull(session);
            return (session.Paths, session.DatasetFingerprints);
        }
    }
}
