using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Caching;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Renderers.Mapsui;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Testing;
using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// A dataset decrypted as it's read (S-100 Edition 5.2.1 Part 15) leaves
/// nothing in the disk caches, whichever processor opens it.
/// </summary>
public sealed class ProtectedDatasetPersistenceTests : IDisposable
{
    private const string Cell = "S-101/DATASET_FILES/101ZZ00MIXSW.000";

    private readonly string _root = Directory.CreateTempSubdirectory("s100-protected-cache-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_decrypted_cell_is_drawn_without_writing_to_a_disk_cache(bool throughUpdatesPath)
    {
        using var source = await OpenDecryptingAsync();

        var (result, files) = await RenderAsync(source, throughUpdatesPath);

        Assert.NotEmpty(result.Layers);
        Assert.Null(result.SceneLayers);
        Assert.Empty(files);
    }

    /// <summary>The control: the same content from a source that doesn't decrypt is cached.</summary>
    [Fact]
    public async Task The_same_cell_from_a_plain_source_is_cached()
    {
        using var source = new PlainSource(await OpenDecryptingAsync());

        var (result, files) = await RenderAsync(source, throughUpdatesPath: false);

        Assert.NotNull(result.SceneLayers);
        Assert.NotEmpty(files);
    }

    [Fact]
    public async Task Only_protected_datasets_are_reported_as_decrypted()
    {
        using var source = await OpenDecryptingAsync();

        Assert.True(source.IsDecrypted(Cell));
        Assert.True(source.IsDecrypted(Cell.Replace('/', '\\')));
        Assert.False(source.IsDecrypted("S-104/DATASET_FILES/104ZZ00SPIT_STN.h5"));
        Assert.False(source.IsDecrypted("CATALOG.XML"));

        // A cache over the source must not hide it.
        using var cached = new CachingAssetSource(source);
        Assert.True(cached.IsDecrypted(Cell));
    }

    private async Task<(MapsuiDatasetResult Result, string[] Files)> RenderAsync(IAssetSource source, bool throughUpdatesPath)
    {
        var portrayal = Path.Combine(_root, "portrayal");
        var clips = Path.Combine(_root, "clips");
        Directory.CreateDirectory(portrayal);
        Directory.CreateDirectory(clips);

        var catalogues = new PortrayalCatalogueManager();
        catalogues.SetSource("S-101", Specification.CreatePortrayalCatalogueSource("S-101"));
        var crs = new ProjNetCrsTransformFactory();
        var factory = new DatasetPipelineFactory(
            catalogues,
            TestLuaEngine.Create(),
            crs,
            new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue),
            new EncDotNet.S100.Datasets.Pipelines.Interoperability.DisplayPlaneAuthorityProvider(),
            sharedInstructionCache: new DiskPortrayalInstructionCache(
                TestContentKinds.Open(portrayal, 64L << 20, DiskPortrayalInstructionCache.KindOptions)));
        var renderer = new MapsuiDatasetRenderer(
            crs, new DiskPatternClipCache(TestContentKinds.Open(clips, 64L << 20, DiskPatternClipCache.KindOptions)));

        var processor = throughUpdatesPath
            ? factory.CreateS101ProcessorWithUpdates(source, Cell, [])
            : factory.CreateProcessor(source, Cell, "S-101");
        var result = await renderer.RenderAsync(processor, cancellationToken: TestContext.Current.CancellationToken);
        return (result, Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }

    private static async Task<DecryptingAssetSource> OpenDecryptingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var folder = Path.Combine(AppContext.BaseDirectory, "TestData", "ExchangeSets", "Protected-Mixed");
        var stored = FileSystemAssetSource.Create(folder);
        var set = await ExchangeSet.OpenAsync(stored, "CATALOG.XML", ct);
        var roots = SchemeAdministratorRoots.LoadFile(Path.Combine(folder, "TEST-ONLY", "scheme-administrator.crt"));
        var permit = await PermitSignatureVerifier.AuthenticateExchangeSetAsync(
            stored, new TrustAnchorOptions { TrustedRoots = [.. roots] }, ct);
        Assert.NotNull(permit?.PermitFile);
        var hardwareId = HardwareId.Parse((await File.ReadAllTextAsync(Path.Combine(folder, "TEST-ONLY", "hardware-id.txt"), ct)).Trim());
        return new DecryptingAssetSource(stored, new PermitKeyProvider(permit.PermitFile, hardwareId, set.Catalogue), set.Catalogue);
    }

    /// <summary>Hides that the source decrypts.</summary>
    private sealed class PlainSource(IAssetSource inner) : IAssetSource
    {
        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default) =>
            inner.OpenAsync(relativePath, cancellationToken);

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
